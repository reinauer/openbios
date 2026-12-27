/* OpenBIOS domains with serialized VM entry. See COPYING for license details. */
#include "hype.h"
#include "kernel/stack.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "libc/byteorder.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "hype-image.h"

#define MIB (1UL << 20)
#define MAX_MB 256
#define DOMAINS 4

enum state { FREE, STOPPED, RUNNING, FAULTED };

struct domain {
	struct hype_pages cpu;
	struct hype_disk disk;
	struct domain *peer, *owner;
	unsigned long budget;
	int service, pinned;
	uint64_t requests;
	uint8_t tx[PAGE_SIZE] __attribute__((aligned(PAGE_SIZE)));
	unsigned int pending;
	uint64_t sent;
	uint64_t leaves[MAX_MB / 2][512] __attribute__((aligned(PAGE_SIZE)));
	uint8_t *ram;
	unsigned long size;
	enum state state;
	uint64_t turns, dropped;
	const char *fault;
};

static struct domain domains[DOMAINS];
static uint8_t disconnected[PAGE_SIZE] __attribute__((aligned(PAGE_SIZE)));
static const struct hype_backend *backend;
static uintptr_t pool, limit;
static char message[768];

/* The device tree is a view. Never read a property to resolve a peer
 * or determine a domain's privileges. Storage outlives slot reuse. */
static const char *const names[] = { "free", "stopped", "running", "faulted" };
static struct snapshot {
	char state[8], role[8];
	uint32_t memory, cpus, disk, network, peer, pending, sent, owner, budget;
} views[DOMAINS];

static void publish(void)
{
	unsigned int i, j;

	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];
		struct snapshot *v = &views[i];

		memset(v, 0, sizeof(*v));
		/* Fixed-width, NUL-terminated properties stay valid across reuse. */
		strcpy(v->state, d->state ? names[d->state] : "unbound");
		strcpy(v->role, !d->state ? "unbound" : d->service ? "service" :
		       d->budget ? "control" : "general");
		if (!d->state)
			continue;
		v->memory = __cpu_to_be32(d->size / MIB);
		v->cpus = __cpu_to_be32(1);
		v->budget = __cpu_to_be32(d->budget / MIB);
		if (d->owner)
			v->owner = __cpu_to_be32(d->owner - domains + 1);
		v->pending = __cpu_to_be32(d->pending);
		v->sent = __cpu_to_be32((uint32_t)d->sent);
		for (j = 0; j < DOMAINS; j++) {
			if (d->disk.server == &domains[j])
				v->disk = __cpu_to_be32(j + 1);
			if (d->cpu.net_peer == &domains[j].cpu)
				v->network = __cpu_to_be32(j + 1);
			if (d->peer == &domains[j])
				v->peer = __cpu_to_be32(j + 1);
		}
	}
}

/* Like ofmem, bind property buffers once instead of consuming dictionary
 * space on every update. Only these copies are visible to the tree. */
static void field(const char *name, void *address, unsigned int size)
{
	PUSH(pointer2cell(address));
	PUSH(size);
	push_str(name);
	PUSH_ph(get_cur_dev());
	fword("encode-property");
}

static void child(const char *name)
{
	fword("new-device");
	push_str(name);
	fword("device-name");
}

static void init_tree(void)
{
	unsigned int i;
	char name[16];

	push_str("/hypervisor");
	fword("find-device");
	child("domains");
	for (i = 0; i < DOMAINS; i++) {
		struct snapshot *v = &views[i];

		snprintf(name, sizeof(name), "dom%u", i + 1);
		child(name);
		set_int_property(get_cur_dev(), "domain-id", i + 1);
		field("state", v->state, sizeof(v->state));
		field("role", v->role, sizeof(v->role));
		field("memory-mib", &v->memory, sizeof(v->memory));
		field("vcpus", &v->cpus, sizeof(v->cpus));
		field("managed-by", &v->owner, sizeof(v->owner));
		field("control-budget-mib", &v->budget, sizeof(v->budget));
		field("disk-server", &v->disk, sizeof(v->disk));
		field("network-peer", &v->network, sizeof(v->network));
		fword("finish-device");
	}
	fword("finish-device");
	child("channels");
	for (i = 0; i < DOMAINS; i++) {
		struct snapshot *v = &views[i];

		snprintf(name, sizeof(name), "ch%u", i + 1);
		child(name);
		set_int_property(get_cur_dev(), "domain-id", i + 1);
		field("peer-id", &v->peer, sizeof(v->peer));
		field("pending-bytes", &v->pending, sizeof(v->pending));
		field("messages-sent", &v->sent, sizeof(v->sent));
		fword("finish-device");
	}
	fword("finish-device");
	device_end();
	publish();
}

/* Keep boot images, firmware and the low part of RAM out of the pool.
 * Reserve once in the physical map before Open Firmware publishes it. */
static void reserve_pool(void)
{
	int i;

	if (sys_info.n_memranges > MEMMAP_MAX - 2)
		return;
	for (i = sys_info.n_memranges - 1; i >= 0; i--) {
		const struct memrange *r = &sys_info.memrange[i];
		uint64_t end = r->base + r->size;
		uint64_t start = r->base;
		uint64_t cap = end <= 256 * MIB ? 128 * MIB : 512 * MIB;

		if (r->type != MEMRANGE_RAM || start >= (1UL << 32))
			continue;
		if (end > (1UL << 32))
			end = 1UL << 32;
		end &= ~(MIB - 1);
		if (start < 64 * MIB)
			start = 64 * MIB;
		start = (start + MIB - 1) & ~(MIB - 1);
		if (end < start + 32 * MIB)
			continue;
		if (end - start > cap)
			start = end - cap;
		memmap_add(&sys_info, start, end - start, MEMRANGE_FIRMWARE);
		pool = start;
		limit = end;
		return;
	}
}

static uint8_t *allocate(unsigned long size)
{
	uintptr_t base = pool;
	unsigned int i;

	while (size <= limit - base) {
		for (i = 0; i < DOMAINS; i++) {
			const struct domain *d = &domains[i];
			uintptr_t other = (uintptr_t)d->ram;

			if (d->state == FREE)
				continue;
			if (base < other + d->size &&
			    base + size > other) {
				base = other + d->size;
				break;
			}
			other = (uintptr_t)d->disk.image;
			if (other && base < other + d->disk.sectors * 512 &&
			    base + size > other) {
				base = other + d->disk.sectors * 512;
				break;
			}
		}
		if (i == DOMAINS)
			return (uint8_t *)base;
	}
	return NULL;
}

static void clear_range(uint8_t *ram, unsigned long bytes)
{
	unsigned long count = bytes / 8;

	asm volatile("rep stosq" : "+D"(ram), "+c"(count) : "a"(0UL) : "memory");
}

/* Calibrate the virtual board clock against the host firmware timer.
 * Some virtual CPUs lack a TSC frequency leaf. */
static uint32_t ticks_per_ms(void)
{
	static uint32_t khz;
	uint64_t before;

	if (!khz) {
		before = hype_ticks();
		PUSH(20);
		fword("ms");
		khz = (hype_ticks() - before) / 20;
	}
	return khz ? khz : 1;
}

/* Three guest tables identity-map RAM with 2 MiB pages. The monitor
 * uses 4 KiB leaves to confine the guest to its exact allocation. */
static void prepare(struct domain *d)
{
	struct hype_pages *p = &d->cpu;
	uint64_t *guest = (uint64_t *)(d->ram + GUEST_CR3_PA);
	uint64_t flags = backend == &hype_vmx ? 0x37 : 7;
	unsigned int i;

	clear_range(d->ram, d->size);
	p->root[0] = (uintptr_t)p->pdpt | 7;
	p->pdpt[0] = (uintptr_t)p->pd | 7;
	guest[0] = 0x2003;
	guest[512] = 0x3003;
	for (i = 0; i < d->size / PAGE_SIZE; i++) {
		if (!(i % 512)) {
			p->pd[i / 512] = (uintptr_t)d->leaves[i / 512] | 7;
			guest[1024 + i / 512] = (i * PAGE_SIZE) | 0x83;
		}
		d->leaves[i / 512][i % 512] = (uintptr_t)(d->ram + i * PAGE_SIZE) | flags;
	}
	p->ram = d->ram;
	p->size = d->size;
	if (d->service) {
		p->khz = ticks_per_ms();
		p->entry = GUEST_CODE;
		memcpy(d->ram + p->entry, hype_service, hype_service_end - hype_service);
		return;
	}
	p->entry = d->size - 2 * MIB;
	memcpy(d->ram + p->entry, guest_image, guest_image_len);
	/* Keep the optional boot module below the 16 MiB load-base. */
	if (d->size >= 64 * MIB && sys_info.module_size &&
	    sys_info.module_size <= 8 * MIB) {
		memcpy(d->ram + GUEST_IMAGE, (void *)sys_info.module_base,
		       sys_info.module_size);
		p->regs.rcx = sys_info.module_size;
		p->legacy = 1;
	}
	/* A private guest page table covers just the device window.
	 * Leave MMIO absent in the second stage to intercept accesses. */
	if (d->disk.sectors || d->peer || p->ethernet || p->use_hvc)
		guest[1024 + (HYPE_DISK_BASE >> 21)] = 0x4003;
	if (d->peer) {
		guest[1537] = HYPE_RX | 1;
		guest[1538] = HYPE_TX | 3;
		p->pd[HYPE_RX >> 21] = (uintptr_t)p->pt | 7;
		/* NPT needs user permission. EPT uses WB and no execute. */
		p->pt[1] = (uintptr_t)d->peer->tx | (backend == &hype_vmx ? 0x31 : 5);
		p->pt[2] = (uintptr_t)d->tx | (backend == &hype_vmx ? 0x33 : 7);
	}
	if (p->use_hvc) {
		guest[1540] = HYPE_HVC_BASE | 0x1b;
		p->regs.r10 = HYPE_HVC_BASE;
	}
	if (p->ethernet) {
		guest[1539] = HYPE_NET_BASE | 0x1b;
		p->regs.r9 = HYPE_NET_BASE;
	}
	if (d->disk.sectors) {
		guest[1536] = HYPE_DISK_BASE | 0x1b;
		p->disk = &d->disk;
		p->legacy = 1;
		p->regs.r8 = HYPE_DISK_BASE;
	}
	p->regs.rdi = d->size;
	p->regs.rsi = d - domains + 1;
	p->regs.rdx = p->khz = ticks_per_ms();
}

/* Expose a single processor without another virtualization layer. */
void hype_cpuid(struct hype_pages *p)
{
	struct hype_regs *r = &p->regs;
	uint32_t a = r->rax, b, c = r->rcx, d;

	asm volatile("cpuid" : "+a"(a), "=b"(b), "+c"(c), "=d"(d));
	switch ((uint32_t)r->rax) {
	case 1:
		/* Only advertise extensions that fit the x87/SSE save area.
		 * Hide VMX, local APIC, MTRRs, PAT and multithreading. */
		c &= 0x40d82203;
		b = (b & 0xffff) | (1U << 16);
		d &= ~((1U << 28) | (1U << 9) | (1U << 12) | (1U << 16));
		break;
	case 7:
		b &= r->rcx ? 0 : 1U << 18; /* RDSEED */
		a = c = d = 0;
		break;
	case 0x15:
		/* Use the measured TSC, not the emulator CPU model's clock. */
		a = b = 1;
		c = p->khz * 1000;
		d = 0;
		break;
	case 0x16:
		a = b = p->khz / 1000;
		c = d = 0;
		break;
	case 0xa: /* no performance counters */
	case 0xb:
	case 0xd:
	case 0x1f:
		a = b = c = d = 0;
		break;
	case 0x80000001:
		c &= 1;
		d &= ~((1U << 27) | (1U << 9) | (1U << 12) | (1U << 16));
		break;
	case 0x8000000a:
		a = b = c = d = 0;
		break;
	}
	r->rax = a;
	r->rbx = b;
	r->rcx = c;
	r->rdx = d;
}

static struct domain *lookup(ucell id)
{
	if (!id || id > DOMAINS || domains[id - 1].state == FREE)
		return NULL;
	return &domains[id - 1];
}

static const char *do_link_domains(struct domain *a, struct domain *b)
{
	if (!a || !b || a == b)
		return "Need two distinct domains";
	if (a->peer || b->peer)
		return "Channel already connected";
	if (a->service || b->service || a->state != STOPPED || b->state != STOPPED ||
	    a->cpu.initialized || b->cpu.initialized)
		return "Link before first start or after reset";
	a->peer = b;
	b->peer = a;
	return NULL;
}

static void link_domains(void)
{
	struct domain *second = lookup(POP());
	const char *error = do_link_domains(lookup(POP()), second);

	push_str(error ?: "Channel connected");
}

static void wake(struct domain *d)
{
	if (d->cpu.waiting) {
		d->cpu.regs.rcx = d->pending;
		d->cpu.waiting = 0;
	}
}

/* No vCPU is running here. Each backend invalidates its second-stage
 * translations on reentry. A surviving peer sees zeros, even if it
 * was interrupted in the middle of reading a message. */
static void disconnect(struct domain *d)
{
	struct domain *peer = d->peer;

	if (!peer)
		return;
	d->peer = NULL;
	d->pending = 0;
	if (d->cpu.initialized)
		d->cpu.pt[1] = (uintptr_t)disconnected | (backend == &hype_vmx ? 0x31 : 5);
	memset(d->tx, 0, sizeof(d->tx));
	wake(d);
	disconnect(peer);
}

static void unlink_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d || !d->peer)
		return push_str("No channel");
	disconnect(d);
	push_str("Channel disconnected");
}

static void show_channels(void)
{
	int n = snprintf(message, sizeof(message), "ID  PEER  SENT  PENDING\n");
	unsigned int i;

	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];

		if (d->peer)
			n += snprintf(message + n, sizeof(message) - n,
				      "%u   %lu     %lu     %u\n", i + 1,
				      (unsigned long)(d->peer - domains + 1),
				      d->sent, d->pending);
	}
	push_str(message);
}

/* The sender writes its own page. Only the length and doorbell pass
 * through the monitor. A peer cannot choose a destination or an HPA. */
static void channel_call(struct domain *d)
{
	struct hype_pages *p = &d->cpu;
	struct domain *peer = d->peer;
	uint64_t len = p->regs.rcx;

	p->channel_call = 0;
	p->preempted = 1;
	p->regs.rcx = 0;
	if (!peer)
		return;
	switch (p->regs.rdx) {
	case HYPE_PEER:
		p->regs.rcx = peer - domains + 1;
		break;
	case HYPE_CAN_SEND:
		p->regs.rcx = !peer->pending;
		break;
	case HYPE_POST:
		if (len && len <= PAGE_SIZE && !peer->pending) {
			peer->pending = len;
			d->sent++;
			wake(peer);
			p->regs.rcx = 1;
		}
		break;
	case HYPE_POLL:
	case HYPE_WAIT:
		p->regs.rcx = d->pending;
		p->waiting = !d->pending && p->regs.rdx == HYPE_WAIT;
		break;
	case HYPE_ACK:
		d->pending = 0;
		p->regs.rcx = 1;
		break;
	}
}

/* A cable has exactly two endpoints and no host or external port. */
static const char *do_link_network(struct domain *a, struct domain *b)
{
	if (!a || !b || a == b)
		return "Need two distinct domains";
	if (a->cpu.net_peer || b->cpu.net_peer)
		return "Network already connected";
	if (a->service || b->service || a->state != STOPPED || b->state != STOPPED ||
	    a->cpu.initialized || b->cpu.initialized)
		return "Link before first start or after reset";
	a->cpu.ethernet = b->cpu.ethernet = 1;
	a->cpu.net_peer = &b->cpu;
	b->cpu.net_peer = &a->cpu;
	return NULL;
}

static void link_network(void)
{
	struct domain *second = lookup(POP());
	const char *error = do_link_network(lookup(POP()), second);

	push_str(error ?: "Network connected");
}

static void unplug(struct domain *d)
{
	struct hype_pages *peer = d->cpu.net_peer;

	if (peer) {
		peer->net_peer = NULL;
		d->cpu.net_peer = NULL;
	}
}

static void unlink_network(void)
{
	struct domain *d = lookup(POP());

	if (!d || !d->cpu.net_peer)
		return push_str("No network");
	unplug(d);
	push_str("Network disconnected");
}

/* Wire a single client to a dedicated, initially blank block server.
 * The disk belongs to the service guest and disappears with it. */
static const char *do_serve_disk(struct domain *server, struct domain *client)
{
	if (!server || !client || server == client)
		return "Need two distinct domains";
	if (server->state != STOPPED || client->state != STOPPED ||
	    server->cpu.initialized || client->cpu.initialized)
		return "Link before first start or after reset";
	if (server->service || server->budget || server->disk.sectors || server->peer ||
	    server->cpu.ethernet || server->cpu.use_hvc ||
	    client->service || client->disk.sectors)
		return "Need an unused server and a diskless client";
	server->service = 1;
	client->disk.remote = 1;
	client->disk.server = server;
	client->disk.sectors = SERVICE_BYTES / 512;
	return NULL;
}

static void serve_disk(void)
{
	struct domain *second = lookup(POP());
	const char *error = do_serve_disk(lookup(POP()), second);

	push_str(error ?: "Disk service connected");
}

static void pin_service(void)
{
	struct domain *d = lookup(POP());
	const char *error;

	if (!d || !d->service || d->state != STOPPED || d->cpu.initialized)
		return push_str("Need a cold disk server");
	error = hype_ap_startup();
	if (!error)
		d->pinned = 1;
	push_str(error ?: "Disk service pinned to APIC 1");
}

static void revoke_service(struct domain *server)
{
	unsigned int i;

	/* Preserve a live client's capacity. All subsequent requests
	 * fail with IOERR until a cold reset removes the device. */
	for (i = 0; i < DOMAINS; i++)
		if (domains[i].disk.server == server)
			domains[i].disk.server = NULL;
}

/* Enter the service only after the client VM has exited. There is one
 * synchronous request and no guest pointer is live across a host prompt.
 * Neither a stopped service nor a failed entry can stall a client. */
int hype_disk_request(struct hype_disk *disk, uint64_t sector, void *buf,
		      uint32_t length, int write)
{
	struct domain *d = disk->server;
	struct hype_pages *p;
	const char *error = NULL;
	unsigned int i;

	if (!d || d->state != RUNNING || !d->service ||
	    sector >= SERVICE_BYTES / 512 || length > SERVICE_BYTES - sector * 512 ||
	    !length || length > 65536)
		return 0;
	p = &d->cpu;
	if (write)
		memcpy(d->ram + SERVICE_BUFFER, buf, length);
	p->regs.rsi = sector * 512;
	p->regs.rcx = length;
	p->regs.rdi = write;
	p->channel_call = 0;
	for (i = 0; i < 16; i++) {
		error = d->pinned ? hype_ap_run(p) : hype_run(backend, p);
		if (error || !p->preempted)
			break;
	}
	if (error || !p->channel_call || p->regs.rdx != HYPE_DISK_DONE ||
	    p->regs.rcx || p->rip != GUEST_CODE + (hype_service_hlt - hype_service)) {
		revoke_service(d);
		d->fault = error ?: "Disk service failed to complete";
		d->state = FAULTED;
		p->online = 0;
		publish();
		return 0;
	}
	if (!write)
		memcpy(buf, d->ram + SERVICE_BUFFER, length);
	d->requests++;
	return 1;
}

/* Revoke authority before an ID can be reused. Surviving children stay
 * available to the host, even if their controller has faulted. */
static void revoke_control(struct domain *d)
{
	unsigned int i;

	d->budget = 0;
	for (i = 0; i < DOMAINS; i++)
		if (domains[i].owner == d)
			domains[i].owner = NULL;
}

static void grant_control(void)
{
	ucell size = POP();
	struct domain *d = lookup(POP());

	if (!d || d->state != STOPPED || d->cpu.initialized ||
	    d->owner || d->budget || d->service)
		return push_str("Need a fresh host-owned domain");
	if (size < 32 * MIB || size > limit - pool || size % MIB)
		return push_str("Invalid control budget");
	d->budget = size;
	push_str("Control granted");
}

static ucell manage(struct domain *caller);
static int in_run;

static const char *run(struct domain *d)
{
	const char *error;

	/* Resume a partial console write before letting the guest mutate
	 * its queue. Deliver input before deciding whether HLT can end. */
	if (d->cpu.kick) {
		hype_virtio_service(&d->cpu);
		return NULL;
	}
	if (d->cpu.use_hvc)
		hype_console_input(&d->cpu);
	if (d->cpu.waiting || (d->cpu.halted && !hype_pending_irq(&d->cpu)))
		return NULL;
	in_run = 1;
	error = backend->probe();
	if (!error)
		error = hype_run(backend, &d->cpu);
	/* Run firmware drivers only after restoring the host CPU state. */
	if (!error && d->cpu.kick)
		hype_virtio_service(&d->cpu);
	if (!error && d->cpu.channel_call) {
		if (d->cpu.regs.rdx == HYPE_CONTROL) {
			d->cpu.channel_call = 0;
			d->cpu.preempted = 1;
			d->cpu.regs.rcx = manage(d);
		} else {
			channel_call(d);
		}
		publish();
	}
	if (error) {
		disconnect(d);
		unplug(d);
		d->cpu.online = 0;
		d->state = FAULTED;
		d->fault = error;
		revoke_control(d);
		publish();
	}
	in_run = 0;
	return error;
}

/* The interpreter calls this between foreground slices or while
 * waiting for keyboard input. Never run a domain recursively from a
 * firmware disk method. Only one vCPU is live at any instant. */
static void background(struct domain *foreground)
{
	static unsigned int next;
	unsigned int i;

	if (in_run)
		return;
	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[next];
		struct hype_pages *p = &d->cpu;
		struct hype_uart *u = &p->uart;

		next = (next + 1) % DOMAINS;
		if (d == foreground || d->service || d->state != RUNNING || p->waiting ||
		    (!p->preempted && !u->full) ||
		    (p->halted && !hype_pending_irq(p)))
			continue;
		if (u->full) {
			/* A detached writer must never block on the host console. */
			unsigned int half = sizeof(u->output) / 2;

			memcpy(u->output, u->output + half, half);
			u->count = half;
			u->full = 0;
			d->dropped += half;
		}
		d->turns++;
		run(d);
		break;
	}
}

static void idle(void)
{
	background(NULL);
}

static const char *create(ucell size, struct domain **result)
{
	unsigned int i;

	if (!backend)
		return "Virtualization unavailable";
	if (size < 32 * MIB || size > MAX_MB * MIB || size % MIB)
		return "Use 32 to 256 whole MiB";
	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];

		if (d->state != FREE)
			continue;
		d->ram = allocate(size);
		if (!d->ram)
			return "Not enough domain RAM";
		d->size = size;
		d->state = STOPPED;
		*result = d;
		return NULL;
	}
	return "Domain table full";
}

static void create_domain(void)
{
	struct domain *d;
	const char *error = create(POP(), &d);

	if (error)
		return push_str(error);
	snprintf(message, sizeof(message), "Created domain %u", (unsigned)(d - domains + 1));
	push_str(message);
}

static int disk_property(ihandle_t ih, const char *name, ucell *value)
{
	push_str(name);
	PUSH_ih(ih);
	if (eword("$call-method", 3))
		return 0;
	*value = POP();
	return 1;
}

static void use_hvc(void)
{
	struct domain *d = lookup(POP());

	if (!d)
		return push_str("No such domain");
	if (d->service || d->state != STOPPED || d->cpu.initialized)
		return push_str("Reset the domain first");
	if ((!sys_info.module_size && !d->disk.sectors) ||
	    sys_info.module_size > 8 * MIB || d->size < 64 * MIB)
		return push_str("Need a kernel or disk and at least 64 MiB");
	d->cpu.use_hvc = 1;
	push_str("Linux console set to hvc0");
}

/* Allocate outside guest RAM. The image survives reset but never
 * becomes part of the guest physical map. */
static void attach_ramdisk(void)
{
	ucell size = POP();
	struct domain *d = lookup(POP());

	if (!d)
		return push_str("No such domain");
	if (d->service || d->state != STOPPED || d->cpu.initialized)
		return push_str("Reset the domain first");
	if (d->disk.sectors)
		return push_str("Disk already assigned");
	if (!size || size > MAX_MB * MIB || size % MIB)
		return push_str("Use 1 to 256 whole MiB");
	d->disk.image = allocate(size);
	if (!d->disk.image)
		return push_str("Not enough domain RAM");
	clear_range(d->disk.image, size);
	d->disk.sectors = size / 512;
	push_str("Attached RAM disk");
}

/* Keep a single open disk so aliases cannot assign it to two domains. */
static void attach_disk(void)
{
	ucell len = POP(), path = POP(), bytes, sectors;
	struct domain *d = lookup(POP());
	ihandle_t ih;
	unsigned int i;

	if (!d)
		return push_str("No such domain");
	if (d->service || d->state != STOPPED || d->cpu.initialized)
		return push_str("Reset the domain first");
	if (d->disk.sectors)
		return push_str("Disk already assigned");
	if (d->owner)
		return push_str("Host disks require host-owned domains");
	if (!len || d->size < 64 * MIB)
		return push_str("Need a disk path and at least 64 MiB");
	for (i = 0; i < DOMAINS; i++)
		if (domains[i].disk.handle)
			return push_str("Disk already assigned");
	PUSH(path);
	PUSH(len);
	if (eword("open-dev", 2) || !(ih = POP_ih()))
		return push_str("Cannot open disk");
	if (!disk_property(ih, "block-size", &bytes) || bytes != 512 ||
	    !disk_property(ih, "#blocks", &sectors) || !sectors ||
	    sectors == (ucell)-1 || sectors > (~0UL >> 9)) {
		close_dev(ih);
		return push_str("Need a disk with 512-byte sectors");
	}
	d->disk.handle = ih;
	d->disk.sectors = sectors;
	snprintf(message, sizeof(message), "Attached disk (%lu sectors)", sectors);
	push_str(message);
}

static void show_domains(void)
{
	unsigned int i;
	int n = snprintf(message, sizeof(message), "ID  STATE      MEMORY  VCPUS  DISK\n");

	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];

		if (d->state != FREE)
			n += snprintf(message + n, sizeof(message) - n,
				      "%u   %-9s  %3lu MB  1      %s\n",
				      i + 1, names[d->state], d->size / MIB,
				      d->service ? "server" : d->disk.remote ?
				      (d->disk.server ? "vda (peer)" : "vda (offline)") :
				      d->disk.image ? "vda (RAM)" : d->disk.handle ? "vda" : "-");
	}
	push_str(message);
}

static void start(struct domain *d)
{
	if (!d->cpu.initialized)
		prepare(d);
	d->state = RUNNING;
	d->cpu.online = 1;
}

static void start_domain(void)
{
	struct domain *d = lookup(POP());
	const char *error;

	if (!d)
		return push_str("No such domain");
	if (d->state != STOPPED)
		return push_str("Domain is not stopped");
	start(d);
	error = d->service || d->cpu.initialized ? NULL : run(d);
	push_str(error ? error : "Domain started");
}

static void stop(struct domain *d)
{
	d->state = STOPPED;
	d->cpu.online = 0;
}

static void stop_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d || d->state != RUNNING)
		return push_str(d ? "Domain is not running" : "No such domain");
	stop(d);
	push_str("Domain stopped");
}

static void cold_reset(struct domain *d)
{
	revoke_control(d);
	disconnect(d);
	unplug(d);
	revoke_service(d);
	if (d->disk.remote)
		memset(&d->disk, 0, sizeof(d->disk));
	d->service = d->pinned = 0;
	d->requests = 0;
	d->sent = 0;
	clear_range(d->ram, d->size);
	memset(&d->cpu, 0, sizeof(d->cpu));
	d->turns = d->dropped = 0;
	d->fault = NULL;
	d->state = STOPPED;
}

static void reset_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d)
		return push_str("No such domain");
	cold_reset(d);
	push_str("Domain reset");
}

static void show_registers(void)
{
	struct domain *d = lookup(POP());
	struct hype_pages *p;
	struct hype_regs *r;

	if (!d || !d->cpu.exits)
		return push_str(d ? "No VM exits" : "No such domain");
	p = &d->cpu;
	r = &p->regs;
	snprintf(message, sizeof(message),
		 "%s exit=%lx info=%lx exits=%lu preemptions=%lu\n"
		 "background=%lu dropped=%lu %s\n"
		 "packets=%lu drops=%lu requests=%lu cpu=%u\n"
		 "rip=%016lx rsp=%016lx flags=%lx cr3=%lx\n"
		 "rax=%016lx rbx=%016lx rcx=%016lx rdx=%016lx\n"
		 "rsi=%016lx rdi=%016lx rbp=%016lx\n"
		 "r8 =%016lx r9 =%016lx r10=%016lx r11=%016lx\n"
		 "r12=%016lx r13=%016lx r14=%016lx r15=%016lx\n",
		 backend->name, p->reason, p->info, p->exits, p->slices,
		 d->turns, d->dropped, d->fault ?: "",
		 p->packets, p->drops, d->requests, d->pinned,
		 p->rip, p->rsp, p->flags, p->cr3,
		 r->rax, r->rbx, r->rcx, r->rdx, r->rsi, r->rdi, r->rbp,
		 r->r8, r->r9, r->r10, r->r11, r->r12, r->r13, r->r14, r->r15);
	push_str(message);
}

static void destroy(struct domain *d)
{
	revoke_control(d);
	disconnect(d);
	unplug(d);
	revoke_service(d);
	if (d->disk.handle)
		close_dev(d->disk.handle);
	if (d->disk.image)
		clear_range(d->disk.image, d->disk.sectors * 512);
	clear_range(d->ram, d->size);
	memset(d, 0, sizeof(*d));
}

static void destroy_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d || d->state == RUNNING)
		return push_str(d ? "Stop the domain first" : "No such domain");
	destroy(d);
	push_str("Domain destroyed");
}

/* Called after leaving the requesting VM. Never enter another VM here.
 * Only a host grant creates authority. Neither guest IDs nor properties
 * confer access, and no operation grants a host device. */
static ucell manage(struct domain *caller)
{
	struct hype_regs *r = &caller->cpu.regs;
	struct domain *d, *peer;
	unsigned int i;
	ucell left = caller->budget;

	if (!left)
		return 0;
	if (r->rsi == CTL_CREATE) {
		for (i = 0; i < DOMAINS; i++)
			if (domains[i].owner == caller)
				left -= domains[i].size;
		if (r->rcx > left / MIB || create(r->rcx * MIB, &d))
			return 0;
		d->owner = caller;
		return d - domains + 1;
	}
	d = lookup(r->rcx);
	if (!d || d->owner != caller)
		return 0;
	switch (r->rsi) {
	case CTL_STATE:
		return d->state;
	case CTL_BOOT:
		if (d->service || d->cpu.initialized || d->size < 64 * MIB ||
		    !sys_info.module_size || sys_info.module_size > 8 * MIB)
			return 0;
		/* fall through */
	case CTL_START:
		if (d->state != STOPPED)
			return 0;
		start(d);
		if (r->rsi == CTL_BOOT)
			d->cpu.regs.r11 = 1;
		if (!d->cpu.initialized)
			d->cpu.preempted = 1;
		break;
	case CTL_STOP:
		if (d->state != RUNNING)
			return 0;
		stop(d);
		break;
	case CTL_RESET:
		cold_reset(d);
		break;
	case CTL_DESTROY:
		if (d->state == RUNNING)
			return 0;
		destroy(d);
		break;
	case CTL_CHANNEL:
	case CTL_NETWORK:
	case CTL_DISK:
		peer = lookup(r->rdi);
		if (!peer || peer->owner != caller)
			return 0;
		if (r->rsi == CTL_CHANNEL)
			return !do_link_domains(d, peer);
		if (r->rsi == CTL_NETWORK)
			return !do_link_network(d, peer);
		return !do_serve_disk(d, peer);
	default:
		return 0;
	}
	return 1;
}

/* ( id ch|-1|-2 -- action addr len )
 * -1 attaches, -2 drains more output without consuming another key.
 * Return 0 on error, 1 for input, 2 to poll and resume or 3 for guest detach. */
static void console(void)
{
	cell ch = POP();
	struct domain *d = lookup(POP());
	struct hype_uart *u;
	const char *error = NULL;

	if (d && d->service) {
		PUSH(0);
		return push_str("Disk service has no console");
	}
	if (!d || d->state != RUNNING) {
		PUSH(0);
		return push_str(d ? "Domain is not running" : "No such domain");
	}
	u = &d->cpu.uart;
	/* Redraw a waiting prompt on reattach. An idle kernel still
	 * needs polling for timer interrupts. A preempted computation
	 * or the guest detach word must resume without waiting for input. */
	if (ch == -1 && !u->count) {
		if (d->cpu.halted || (!d->cpu.preempted && !u->full &&
				      d->cpu.regs.rdx != HYPE_DETACH)) {
			PUSH(d->cpu.halted ? 2 : 1);
			PUSH(pointer2cell(u->line));
			PUSH(u->column);
			return;
		}
		ch = -2;
	}
	if (ch == -2)
		background(d);
	/* A background controller may have stopped the attached child. */
	if (d->state != RUNNING) {
		PUSH(0);
		return push_str("Domain is no longer running");
	}
	if (ch != -1) {
		if (ch >= 0 && (uint8_t)(u->tail + 1) != u->head)
			u->input[u->tail++] = ch;
		u->full = 0;
		error = run(d);
	}
	if (error) {
		PUSH(0);
		return push_str(error);
	}
	if (u->full || d->cpu.preempted)
		PUSH(2);
	else if (d->cpu.regs.rdx == HYPE_DETACH)
		PUSH(3);
	else
		PUSH(u->head != u->tail ? 2 : 1);
	PUSH(pointer2cell(u->output));
	PUSH(u->count);
	u->count = 0;
}

void hype_domains_init(const struct hype_backend *b)
{
	backend = b;
	if (backend) {
		phandle_t ph = find_dev("/hypervisor");

		if (backend == &hype_svm)
			hype_ap_reserve();
		reserve_pool();
		if (ph) {
			set_int_property(ph, "domain-memory-mib", (limit - pool) / MIB);
			set_int_property(ph, "max-domains", DOMAINS);
			init_tree();
		}
	}
	bind_func("(hype-idle)", idle);
	bind_func("(hype-publish)", publish);
	bind_func("(create-domain)", create_domain);
	bind_func("(link-network)", link_network);
	bind_func("(unlink-network)", unlink_network);
	bind_func("(link-domains)", link_domains);
	bind_func("(unlink-domain)", unlink_domain);
	bind_func("(show-channels)", show_channels);
	bind_func("(use-hvc)", use_hvc);
	bind_func("(grant-control)", grant_control);
	bind_func("(pin-service)", pin_service);
	bind_func("(serve-disk)", serve_disk);
	bind_func("(attach-ramdisk)", attach_ramdisk);
	bind_func("(attach-disk)", attach_disk);
	bind_func("(show-domains)", show_domains);
	bind_func("(start-domain)", start_domain);
	bind_func("(stop-domain)", stop_domain);
	bind_func("(reset-domain)", reset_domain);
	bind_func("(show-registers)", show_registers);
	bind_func("(destroy-domain)", destroy_domain);
	bind_func("(domain-console)", console);
}
