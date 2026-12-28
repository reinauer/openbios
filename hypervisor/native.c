/* Serialized entry into trusted native guests. See COPYING. */
#include "internal.h"
#include "libopenbios/arch.h"
#include "guest.h"
#include "hype-image.h"

/* Niagara has 8 KiB pages. Each mapping is at least that well aligned. */
static unsigned char test_ram[16384] __attribute__((aligned(8192)));

/* Publish just the code copied into the guest, independent of RAM size. */
static void load_image(void *addr, const void *image, unsigned long length)
{
	memcpy(addr, image, length);
	if (arch_hooks.sync_icache)
		arch_hooks.sync_icache(addr, (char *)addr + length);
}

static void prepare(struct hype_pages *p, unsigned char *ram)
{
	p->ram = ram;
	load_image(ram, native_guest, native_end - native_guest);
	*(uint32_t *)(ram + 8192) = GUEST_MAGIC;
	p->arch.pc = TEST_PC;
}

static int enter(struct hype_pages *p)
{
	int exit;

	p->arch.address = p->arch.cause = 0;
	exit = native_enter(&p->arch, (uintptr_t)p->ram, p->size);

	p->exits++;
	p->reason = p->arch.cause;
	p->info = exit == TEST_FAULT ? p->arch.address : 0;
	return exit;
}

static const char *selftest(void)
{
	static struct hype_pages p;
	const char *error = native_probe();

	if (error)
		return error;
	memset(&p, 0, sizeof(p));
	memset(test_ram, 0, sizeof(test_ram));
	prepare(&p, test_ram);
	if (enter(&p) != TEST_CALL || p.arch.value != GUEST_MAGIC ||
	    p.arch.pc != TEST_PC + (native_call - native_guest))
		return "Unexpected guest call";
	p.arch.pc = TEST_PC + (native_fault - native_guest);
	if (enter(&p) != TEST_FAULT || p.arch.address != TEST_HOLE ||
	    p.arch.pc != TEST_PC + (native_fault - native_guest) + 4)
		return "Missing guest translation fault";
	return NULL;
}

static const char *step(struct hype_pages *p)
{
	struct mailbox *box = (void *)(p->ram + MAILBOX);
	struct hype_uart *u = &p->uart;
	unsigned int i;
	int exit;

#ifndef CONFIG_SPARC64
	if (p->boot) {
		p->initialized = p->preempted = 1;
		exit = enter(p);
		if (exit == TIMER_EXIT) {
			p->slices++;
			return NULL;
		}
		return native_linux_exit(p, exit);
	}
#endif
	p->preempted = 0;
	if (p->reply) {
		box->arg = p->arg;
		p->reply = 0;
	}
	if (p->initialized && p->op == HYPE_WAIT_KEY) {
		if (u->head == u->tail)
			return NULL;
		box->arg = u->input[u->head++];
	}
	exit = enter(p);
	if (exit == TIMER_EXIT) {
		/* A timer may interrupt the construction of a mailbox call.
		 * Resume at the interrupted PC without consuming any buffers. */
		p->op = HYPE_FLUSH;
		p->initialized = p->preempted = 1;
		p->slices++;
		return NULL;
	}
	if (exit != TEST_CALL || p->arch.pc >= p->size - 4)
		return "Unexpected guest exit";
	p->initialized = 1;
	p->arch.pc += 4;
	if (box->count > sizeof(box->output))
		return "Bad guest output length";
	for (i = 0; i < box->count; i++)
		if (!hype_putc(u, box->output[i]))
			return "Guest console overflow";
	box->count = 0;
	p->op = box->op;
	switch (p->op) {
	case HYPE_PEER ... HYPE_ACK:
	case HYPE_CONTROL:
		p->arg = box->arg;
		p->command = box->command;
		p->peer_id = box->peer;
		p->channel_call = 1;
		break;
	case HYPE_REG_READ:
	case HYPE_REG_WRITE:
		if (box->peer > 1 || (box->peer ? !p->ethernet : !p->disk) ||
		    box->command >= PAGE_SIZE || (box->command & 3))
			return "Invalid virtio register";
		box->arg = hype_virtio_reg(p, box->peer ? &p->net : &p->block,
					   box->command,
					   p->op == HYPE_REG_WRITE, box->arg);
		p->preempted = 1;
		break;
	case HYPE_POLL_KEY:
		box->arg = u->head == u->tail ? ~0UL : u->input[u->head++];
		p->preempted = 1;
		break;
	case HYPE_FLUSH:
		p->preempted = 1;
		if (sizeof(u->output) - u->count < sizeof(box->output))
			u->full = 1;
		break;
	case HYPE_WAIT_KEY:
	case HYPE_DETACH:
		break;
	default:
		return "Guest stopped";
	}
	return NULL;
}

/* The cooperative guests use private staging pages. Keep the last
 * committed packet even if its destination has not booted yet. */
static void revoke_page(struct hype_pages *p, uint8_t *empty)
{
	memset(p->ram + HYPE_RX, 0, PAGE_SIZE);
}

static void copy_message(struct domain *from, struct domain *to, unsigned int len)
{
	memcpy(from->tx, from->ram + HYPE_TX, len);
	if (to->cpu.initialized)
		memcpy(to->ram + HYPE_RX, from->tx, len);
}

/* The service has its own address space. Its private 16 MiB store
 * never appears in a client mapping. The caller validated the range. */
static const char *service_run(struct domain *d, uint64_t offset,
			       uint32_t length, int write)
{
	struct hype_pages *p = &d->cpu;
	struct mailbox *box = (void *)(d->ram + MAILBOX);

	box->command = offset;
	box->arg = length;
	box->op = write;
	if (enter(p) != TEST_CALL || p->arch.pc >= p->size - 4 ||
	    box->op != HYPE_DISK_DONE || box->arg)
		return "Disk service failed to complete";
	p->initialized = 1;
	p->arch.pc += 4;
	return NULL;
}

static const struct hype_backend native = {
	.name = native_name, .probe = native_probe, .run = step,
	.service_run = service_run,
	.revoke_page = revoke_page, .copy_message = copy_message,
};

void hype_init(void)
{
	hype_host_init();
	hype_register(&native, selftest);
}

void hype_clear_range(uint8_t *ram, unsigned long bytes)
{
	memset(ram, 0, bytes);
}

void hype_prepare(struct domain *d, unsigned int id)
{
	struct mailbox *box = (void *)(d->ram + MAILBOX);

	hype_clear_range(d->ram, d->size);
	d->cpu.ram = d->ram;
	d->cpu.size = d->size;
#ifndef CONFIG_SPARC64
	if (d->cpu.boot) {
		if (d->disk.sectors)
			d->cpu.disk = &d->disk;
		hype_linux_load(&d->cpu);
		return;
	}
#endif
	load_image(d->ram + TEST_PC, guest_image, guest_image_len);
	d->cpu.arch.pc = TEST_PC;
	d->cpu.arch.timed = !d->service && !d->cpu.boot;
#ifdef CONFIG_SPARC64
	if (d->cpu.boot)
		hype_linux_load(&d->cpu);
#endif
	if (d->peer && d->pending)
		memcpy(d->ram + HYPE_RX, d->peer->tx, d->pending);
	box->id = id;
	box->size = d->size;
	box->service = d->service;
	box->net = d->cpu.ethernet;
	if (d->disk.sectors) {
		d->cpu.disk = &d->disk;
		box->disk = 1;
	}
}

const char *hype_run(const struct hype_backend *b, struct hype_pages *p)
{
	return b->run(p);
}

void hype_dump(const struct domain *d, char *message, unsigned int length)
{
#ifdef CONFIG_SPARC64
	const char *timer = d->service ? "none" :
			    sun4v_preemptible() ? "hstick" : "guest-tick";

	snprintf(message, length, "pc=%lx value=%lx timer=%s real-tlb=%s\n",
		 d->cpu.arch.pc, d->cpu.arch.value, timer,
		 sun4v_real_tlb() ? "yes" : "no");
#else
	snprintf(message, length, "pc=%lx value=%lx\n",
		 d->cpu.arch.pc, d->cpu.arch.value);
#endif
}
