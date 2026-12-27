/* Open Firmware view of OF Hype slots and endpoints. See COPYING. */
#include "domain.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/byteorder.h"
#include "libc/string.h"
#include "libc/vsprintf.h"

static const struct domain *domains;
static const char *backend;
static char message[768];

/* The device tree is a view. Never read a property to resolve a peer
 * or determine a domain's privileges. Storage outlives slot reuse. */
static const char *const names[] = { "free", "stopped", "running", "faulted" };
static struct snapshot {
	char state[8], role[8];
	uint32_t memory, cpus, disk, network, peer, pending, sent, owner, budget;
} views[DOMAINS];

void hype_publish(void)
{
	unsigned int i, j;

	for (i = 0; i < DOMAINS; i++) {
		const struct domain *d = &domains[i];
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
	hype_publish();
}

static void show_channels(void)
{
	int n = snprintf(message, sizeof(message), "ID  PEER  SENT  PENDING\n");
	unsigned int i;

	for (i = 0; i < DOMAINS; i++) {
		const struct domain *d = &domains[i];

		if (d->peer)
			n += snprintf(message + n, sizeof(message) - n,
				      "%u   %lu     %lu     %u\n", i + 1,
				      (unsigned long)(d->peer - domains + 1),
				      d->sent, d->pending);
	}
	push_str(message);
}

static void show_domains(void)
{
	unsigned int i;
	int n = snprintf(message, sizeof(message), "ID  STATE      MEMORY  VCPUS  DISK\n");

	for (i = 0; i < DOMAINS; i++) {
		const struct domain *d = &domains[i];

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

static void show_registers(void)
{
	ucell id = POP();
	const struct domain *d = id && id <= DOMAINS ? &domains[id - 1] : NULL;
	const struct hype_pages *p;
	const struct hype_regs *r;

	if (!d || !d->state || !d->cpu.exits)
		return push_str(d && d->state ? "No VM exits" : "No such domain");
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
		 backend, p->reason, p->info, p->exits, p->slices,
		 d->turns, d->dropped, d->fault ?: "",
		 p->packets, p->drops, d->requests, d->pinned,
		 p->rip, p->rsp, p->flags, p->cr3,
		 r->rax, r->rbx, r->rcx, r->rdx, r->rsi, r->rdi, r->rbp,
		 r->r8, r->r9, r->r10, r->r11, r->r12, r->r13, r->r14, r->r15);
	push_str(message);
}

void hype_view_init(const struct domain *slots, const char *backend_name)
{
	domains = slots;
	backend = backend_name;
	if (backend && find_dev("/hypervisor"))
		init_tree();
	bind_func("(hype-publish)", hype_publish);
	bind_func("(show-channels)", show_channels);
	bind_func("(show-domains)", show_domains);
	bind_func("(show-registers)", show_registers);
}
