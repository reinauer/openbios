/* Single-CPU OpenBIOS domains. See COPYING for license details. */
#include "hype.h"
#include "kernel/stack.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "hype-image.h"

#define MIB (1UL << 20)
#define MAX_MB 128
#define DOMAINS 4

enum state { FREE, STOPPED, RUNNING, FAULTED };

struct domain {
	struct hype_pages cpu;
	uint64_t leaves[MAX_MB / 2][512] __attribute__((aligned(PAGE_SIZE)));
	uint8_t *ram;
	unsigned long size;
	enum state state;
};

static struct domain domains[DOMAINS];
static const struct hype_backend *backend;
static uintptr_t pool, limit;
static char message[768];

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
		if (end - start > MAX_MB * MIB)
			start = end - MAX_MB * MIB;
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

			if (d->state != FREE && base < other + d->size &&
			    base + size > other) {
				base = other + d->size;
				break;
			}
		}
		if (i == DOMAINS)
			return (uint8_t *)base;
	}
	return NULL;
}

static void clear_ram(struct domain *d)
{
	uint8_t *ram = d->ram;
	unsigned long count = d->size / 8;

	asm volatile("rep stosq" : "+D"(ram), "+c"(count) : "a"(0UL) : "memory");
}

/* Calibrate the virtual board clock against the host firmware timer.
 * Some virtual CPUs lack a TSC frequency leaf, and the guest has no PIT. */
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

	clear_ram(d);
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
	p->entry = d->size - 2 * MIB;
	memcpy(d->ram + p->entry, guest_image, guest_image_len);
	p->regs.rdi = d->size;
	p->regs.rsi = d - domains + 1;
	p->regs.rdx = p->khz = ticks_per_ms();
}

/* Expose a single processor without another virtualization layer. */
void hype_cpuid(struct hype_regs *r)
{
	uint32_t a = r->rax, b, c = r->rcx, d;

	asm volatile("cpuid" : "+a"(a), "=b"(b), "+c"(c), "=d"(d));
	switch ((uint32_t)r->rax) {
	case 1:
		c &= ~(1U << 5);
		b = (b & 0xffff) | (1U << 16);
		d &= ~(1U << 28);
		break;
	case 0x80000001:
		c &= ~(1U << 2);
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

/* Polled COM1, with no port pass-through. A full transmit buffer leaves
 * the OUT pending until the host has drained the output. */
enum hype_io hype_io(struct hype_pages *p, uint16_t port, int read)
{
	struct hype_uart *u = &p->uart;
	uint8_t ch = p->regs.rax;

	if (!read && (port == 0x21 || port == 0xa1) && ch == 0xff)
		return IO_DONE; /* mask the PIC during init_exceptions */
	if (port < 0x3f8 || port > 0x3ff)
		return IO_ERROR;
	if (read) {
		ch = 0;
		if (port == 0x3fd)
			ch = 0x60 | (u->head != u->tail);
		if (port == 0x3f8 && u->head != u->tail) {
			ch = u->input[u->head++];
		}
		p->regs.rax = (p->regs.rax & ~0xffUL) | ch;
	} else if (port == 0x3fb) {
		u->lcr = ch;
	} else if (port == 0x3f8 && !(u->lcr & 0x80)) {
		if (u->count == sizeof(u->output)) {
			u->full = 1;
			return IO_WAIT;
		}
		if (ch != '\r') {
			u->output[u->count++] = ch;
			if (ch == '\n')
				u->column = 0;
			else if (u->column < sizeof(u->line))
				u->line[u->column++] = ch;
		}
	}
	return IO_DONE;
}

static struct domain *lookup(ucell id)
{
	if (!id || id > DOMAINS || domains[id - 1].state == FREE)
		return NULL;
	return &domains[id - 1];
}

static const char *run(struct domain *d)
{
	const char *error = backend->probe();

	if (!error)
		error = hype_run(backend, &d->cpu);
	if (error)
		d->state = FAULTED;
	return error;
}

static void create_domain(void)
{
	ucell size = POP();
	unsigned int i;

	if (!backend)
		return push_str("Virtualization unavailable");
	if (size < 32 * MIB || size > MAX_MB * MIB || size % MIB)
		return push_str("Use 32 to 128 whole MiB");
	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];

		if (d->state != FREE)
			continue;
		d->ram = allocate(size);
		if (!d->ram)
			return push_str("Not enough domain RAM");
		d->size = size;
		d->state = STOPPED;
		snprintf(message, sizeof(message), "Created domain %u", i + 1);
		return push_str(message);
	}
	push_str("Domain table full");
}

static void show_domains(void)
{
	static const char *const names[] = { "free", "stopped", "running", "faulted" };
	unsigned int i;
	int n = snprintf(message, sizeof(message), "ID  STATE      MEMORY  VCPUS\n");

	for (i = 0; i < DOMAINS; i++) {
		struct domain *d = &domains[i];

		if (d->state != FREE)
			n += snprintf(message + n, sizeof(message) - n,
				      "%u   %-9s  %3lu MB  1\n",
				      i + 1, names[d->state], d->size / MIB);
	}
	push_str(message);
}

static void start_domain(void)
{
	struct domain *d = lookup(POP());
	const char *error;

	if (!d)
		return push_str("No such domain");
	if (d->state != STOPPED)
		return push_str("Domain is not stopped");
	if (!d->cpu.initialized)
		prepare(d);
	d->state = RUNNING;
	error = d->cpu.initialized ? NULL : run(d);
	push_str(error ? error : "Domain started");
}

static void stop_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d || d->state != RUNNING)
		return push_str(d ? "Domain is not running" : "No such domain");
	d->state = STOPPED;
	push_str("Domain stopped");
}

static void reset_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d)
		return push_str("No such domain");
	clear_ram(d);
	memset(&d->cpu, 0, sizeof(d->cpu));
	d->state = STOPPED;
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
		 "rip=%016lx rsp=%016lx flags=%lx cr3=%lx\n"
		 "rax=%016lx rbx=%016lx rcx=%016lx rdx=%016lx\n"
		 "rsi=%016lx rdi=%016lx rbp=%016lx\n"
		 "r8 =%016lx r9 =%016lx r10=%016lx r11=%016lx\n"
		 "r12=%016lx r13=%016lx r14=%016lx r15=%016lx\n",
		 backend->name, p->reason, p->info, p->exits, p->slices,
		 p->rip, p->rsp, p->flags, p->cr3,
		 r->rax, r->rbx, r->rcx, r->rdx, r->rsi, r->rdi, r->rbp,
		 r->r8, r->r9, r->r10, r->r11, r->r12, r->r13, r->r14, r->r15);
	push_str(message);
}

static void destroy_domain(void)
{
	struct domain *d = lookup(POP());

	if (!d || d->state == RUNNING)
		return push_str(d ? "Stop the domain first" : "No such domain");
	clear_ram(d);
	memset(d, 0, sizeof(*d));
	push_str("Domain destroyed");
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

	if (!d || d->state != RUNNING) {
		PUSH(0);
		return push_str(d ? "Domain is not running" : "No such domain");
	}
	u = &d->cpu.uart;
	/* Ctrl-] leaves a pending read. The detach word instead needs
	 * CPU time to finish and display the next prompt on reattach. */
	if (ch == -1 && !u->count &&
	    (d->cpu.preempted || u->full || d->cpu.regs.rdx == HYPE_DETACH))
		ch = -2;
	if (ch == -1 && !u->count) {
		PUSH(1);
		PUSH(pointer2cell(u->line));
		PUSH(u->column);
		return;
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

		reserve_pool();
		if (ph) {
			set_int_property(ph, "domain-memory-mib", (limit - pool) / MIB);
			set_int_property(ph, "max-domains", DOMAINS);
		}
	}
	bind_func("(create-domain)", create_domain);
	bind_func("(show-domains)", show_domains);
	bind_func("(start-domain)", start_domain);
	bind_func("(stop-domain)", stop_domain);
	bind_func("(reset-domain)", reset_domain);
	bind_func("(show-registers)", show_registers);
	bind_func("(destroy-domain)", destroy_domain);
	bind_func("(domain-console)", console);
}
