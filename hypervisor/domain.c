/* OpenBIOS domains with serialized VM entry. See COPYING for license details. */
#include "internal.h"

struct domain domains[DOMAINS];
const struct hype_backend *backend;
uintptr_t pool, limit;
static char message[96];

struct domain *hype_lookup(ucell id)
{
	if (!id || id > DOMAINS || domains[id - 1].state == FREE)
		return NULL;
	return &domains[id - 1];
}

/* A cable has exactly two endpoints and no host or external port. */
const char *do_link_network(struct domain *a, struct domain *b)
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
	struct domain *second = hype_lookup(POP());
	const char *error = do_link_network(hype_lookup(POP()), second);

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
	struct domain *d = hype_lookup(POP());

	if (!d || !d->cpu.net_peer)
		return push_str("No network");
	unplug(d);
	push_str("Network disconnected");
}

/* Wire a single client to a dedicated, initially blank block server.
 * The disk belongs to the service guest and disappears with it. */
const char *do_serve_disk(struct domain *server, struct domain *client)
{
	if (!backend || !backend->service_run)
		return "Service unavailable";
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
	client->disk.sectors = HYPE_SERVICE_SIZE / 512;
	return NULL;
}

static void serve_disk(void)
{
	struct domain *second = hype_lookup(POP());
	const char *error = do_serve_disk(hype_lookup(POP()), second);

	push_str(error ?: "Disk service connected");
}

static void pin_service(void)
{
	struct domain *d = hype_lookup(POP());
	const char *error;

	if (!d || !d->service || d->state != STOPPED || d->cpu.initialized)
		return push_str("Need a cold disk server");
	if (!backend->pin_service)
		return push_str("Service pinning unavailable");
	error = backend->pin_service();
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
	const char *error;

	if (!d || d->state != RUNNING || !d->service ||
	    sector >= HYPE_SERVICE_SIZE / 512 || length > HYPE_SERVICE_SIZE - sector * 512 ||
	    !length || length > 65536)
		return 0;
	if (write)
		memcpy(d->ram + SERVICE_BUFFER, buf, length);
	if (!backend->service_run)
		return 0;
	error = backend->service_run(d, sector * 512, length, write);
	if (error) {
		revoke_service(d);
		d->fault = error;
		d->state = FAULTED;
		d->cpu.online = 0;
		hype_publish();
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
	struct domain *d = hype_lookup(POP());

	if (!d || d->state != STOPPED || d->cpu.initialized ||
	    d->owner || d->budget || d->service)
		return push_str("Need a fresh host-owned domain");
	if (size < 32 * MIB || size > limit - pool || size % MIB)
		return push_str("Invalid control budget");
	d->budget = size;
	push_str("Control granted");
}

int in_run;

const char *hype_step(struct domain *d)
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
	if (d->cpu.waiting || (d->cpu.halted && !irq_pending(&d->cpu)))
		return NULL;
	in_run = 1;
	error = backend->probe();
	if (!error)
		error = hype_run(backend, &d->cpu);
	/* Run firmware drivers only after restoring the host CPU state. */
	if (!error && d->cpu.kick)
		hype_virtio_service(&d->cpu);
	if (!error && d->cpu.channel_call) {
		d->cpu.reply = 1;
		if (d->cpu.op == HYPE_CONTROL) {
			d->cpu.channel_call = 0;
			d->cpu.preempted = 1;
			d->cpu.arg = hype_manage(d);
		} else {
			channel_call(d);
		}
		hype_publish();
	}
	if (error) {
		hype_disconnect(d);
		unplug(d);
		d->cpu.online = 0;
		d->state = FAULTED;
		d->fault = error;
		revoke_control(d);
		hype_publish();
	}
	in_run = 0;
	return error;
}

const char *hype_create(ucell size, struct domain **result)
{
	unsigned int i;

	if (!backend)
		return "Virtualization unavailable";
	if (size < 32 * MIB || size > MAX_MB * MIB || size % MIB)
		return "Use 32 to 256 whole MiB";
#ifndef CONFIG_AMD64
	if (size % (4 * MIB))
		return "Use multiples of 4 MiB";
#endif
	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];

		if (d->state != FREE)
			continue;
		d->ram = hype_allocate(size);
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
	const char *error = hype_create(POP(), &d);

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
	struct domain *d = hype_lookup(POP());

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
	struct domain *d = hype_lookup(POP());

	if (!d)
		return push_str("No such domain");
	if (d->service || d->state != STOPPED || d->cpu.initialized)
		return push_str("Reset the domain first");
	if (d->disk.sectors)
		return push_str("Disk already assigned");
	if (!size || size > MAX_MB * MIB || size % MIB)
		return push_str("Use 1 to 256 whole MiB");
	d->disk.image = hype_allocate(size);
	if (!d->disk.image)
		return push_str("Not enough domain RAM");
	hype_clear_range(d->disk.image, size);
	d->disk.sectors = size / 512;
	push_str("Attached RAM disk");
}

/* Only distinct fixture packages may be assigned concurrently. */
static void attach_disk(void)
{
	ucell len = POP(), path = POP(), bytes, sectors;
	struct domain *d = hype_lookup(POP());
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
#ifdef CONFIG_AMD64
	for (i = 0; i < DOMAINS; i++)
		if (domains[i].disk.handle)
			return push_str("Disk already assigned");
#endif
	PUSH(path);
	PUSH(len);
	if (eword("open-dev", 2) || !(ih = POP_ih()))
		return push_str("Cannot open disk");
#ifndef CONFIG_AMD64
	for (i = 0; i < DOMAINS; i++) {
		if (domains[i].disk.handle &&
		    !hype_disjoint_disks(ih, domains[i].disk.handle)) {
			close_dev(ih);
			return push_str("Disk already assigned");
		}
	}
#endif
	if (!disk_property(ih, "block-size", &bytes) || bytes != 512 ||
	    !disk_property(ih, "#blocks", &sectors) || !sectors ||
	    sectors == (ucell)-1 || sectors > (~0UL >> 9)) {
		close_dev(ih);
		return push_str("Need a disk with 512-byte sectors");
	}
	d->disk.handle = ih;
	d->disk.sectors = sectors;
	snprintf(message, sizeof(message), "Attached disk (%lu sectors)", (unsigned long)sectors);
	push_str(message);
}

void hype_start(struct domain *d)
{
	if (!d->cpu.initialized)
		hype_prepare(d, d - domains + 1);
	d->state = RUNNING;
	d->cpu.online = 1;
}

static void start_domain(void)
{
	struct domain *d = hype_lookup(POP());
	const char *error;

	if (!d)
		return push_str("No such domain");
	if (d->state != STOPPED)
		return push_str("Domain is not stopped");
	hype_start(d);
	error = d->service || d->cpu.initialized ? NULL : hype_step(d);
	push_str(error ? error : "Domain started");
}

void hype_stop(struct domain *d)
{
	d->state = STOPPED;
	d->cpu.online = 0;
}

static void stop_domain(void)
{
	struct domain *d = hype_lookup(POP());

	if (!d || d->state != RUNNING)
		return push_str(d ? "Domain is not running" : "No such domain");
	hype_stop(d);
	push_str("Domain stopped");
}

void hype_cold_reset(struct domain *d)
{
	revoke_control(d);
	hype_disconnect(d);
	unplug(d);
	revoke_service(d);
	if (d->disk.remote)
		memset(&d->disk, 0, sizeof(d->disk));
	d->service = d->pinned = 0;
	d->requests = 0;
	d->sent = 0;
	hype_clear_range(d->ram, d->size);
	memset(&d->cpu, 0, sizeof(d->cpu));
	d->turns = d->dropped = 0;
	d->fault = NULL;
	d->state = STOPPED;
}

static void reset_domain(void)
{
	struct domain *d = hype_lookup(POP());

	if (!d)
		return push_str("No such domain");
	hype_cold_reset(d);
	push_str("Domain reset");
}

void hype_destroy(struct domain *d)
{
	revoke_control(d);
	hype_disconnect(d);
	unplug(d);
	revoke_service(d);
	if (d->disk.handle)
		close_dev(d->disk.handle);
	if (d->disk.image)
		hype_clear_range(d->disk.image, d->disk.sectors * 512);
	hype_clear_range(d->ram, d->size);
	memset(d, 0, sizeof(*d));
}

static void destroy_domain(void)
{
	struct domain *d = hype_lookup(POP());

	if (!d || d->state == RUNNING)
		return push_str(d ? "Stop the domain first" : "No such domain");
	hype_destroy(d);
	push_str("Domain destroyed");
}

/* ( id ch|-1|-2 -- action addr len )
 * -1 attaches, -2 drains more output without consuming another key.
 * Return 0 on error, 1 for input, 2 to poll and resume or 3 for guest detach. */
static void console(void)
{
	cell ch = POP();
	struct domain *d = hype_lookup(POP());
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
				      d->cpu.op != HYPE_DETACH)) {
			PUSH(d->cpu.halted ? 2 : 1);
			PUSH(pointer2cell(u->line));
			PUSH(u->column);
			return;
		}
		ch = -2;
	}
	if (ch == -2)
		hype_background(d);
	/* A background controller may have stopped the attached child. */
	if (d->state != RUNNING) {
		PUSH(0);
		return push_str("Domain is no longer running");
	}
	if (ch != -1) {
		if (ch >= 0 && (uint8_t)(u->tail + 1) != u->head)
			u->input[u->tail++] = ch;
		u->full = 0;
		error = hype_step(d);
	}
	if (error) {
		PUSH(0);
		return push_str(error);
	}
	if (u->full || d->cpu.preempted)
		PUSH(2);
	else if (d->cpu.op == HYPE_DETACH)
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

		reserve_pool();
		if (ph) {
			set_int_property(ph, "domain-memory-mib", (limit - pool) / MIB);
			set_int_property(ph, "max-domains", DOMAINS);
		}
	}
	hype_view_init(domains, backend ? backend->name : NULL);
	bind_func("(hype-idle)", hype_idle);
	bind_func("(create-domain)", create_domain);
	bind_func("(link-network)", link_network);
	bind_func("(unlink-network)", unlink_network);
	bind_func("(link-domains)", link_domains);
	bind_func("(unlink-domain)", unlink_domain);
	bind_func("(use-hvc)", use_hvc);
	bind_func("(grant-control)", grant_control);
	bind_func("(pin-service)", pin_service);
	bind_func("(serve-disk)", serve_disk);
	bind_func("(attach-ramdisk)", attach_ramdisk);
	bind_func("(attach-disk)", attach_disk);
	bind_func("(start-domain)", start_domain);
	bind_func("(stop-domain)", stop_domain);
	bind_func("(reset-domain)", reset_domain);
	bind_func("(destroy-domain)", destroy_domain);
	bind_func("(domain-console)", console);
}
