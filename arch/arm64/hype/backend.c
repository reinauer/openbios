/* AArch64 EL2, 32-bit IPA and three levels of 4 KiB tables. See COPYING. */
#include "../../../hypervisor/hype.h"
#include "../arch.h"

const char native_name[] = "arm-el2";
static uint64_t l1[512] __attribute__((aligned(4096)));
static uint64_t l2[512] __attribute__((aligned(4096)));
static uint64_t l3[512] __attribute__((aligned(4096)));
extern void el2_enter(struct hype_arch *, unsigned long);

const char *native_probe(void)
{
	unsigned long hcr;

	if (arm64_current_el() != 2)
		return "Need EL2 (virt,virtualization=on)";
	asm volatile("mrs %0,hcr_el2" : "=r"(hcr));
	if (hcr & ((1UL << 34) | 1))
		return "EL2 already in use";
	return NULL;
}

/* QEMU virt GICv2, EL2 physical timer PPI 26. */
static volatile uint32_t *const dist = (void *)0x08000000;
static volatile uint32_t *const cpu = (void *)0x08010000;

static void timer_on(void)
{
	unsigned long hz;

	dist[0] = 1;
	cpu[0] = 1;
	cpu[1] = 255;
	dist[0x100 / 4] = 1U << 26;
	asm volatile("mrs %0, cntfrq_el0" : "=r"(hz));
	asm volatile("msr cnthp_tval_el2, %0; msr cnthp_ctl_el2, %1; isb"
		     :: "r"(hz / 100), "r"(1UL));
}

static unsigned int pending(struct hype_arch *s);

int native_enter(struct hype_arch *s, unsigned long ram, unsigned long bytes)
{
	l1[0] = (uintptr_t)l2 | 3;
	for (unsigned long i = 0; i < 128; i++)
		l2[i] = (i << 21) < bytes ? (ram + (i << 21)) | 0x7fd : 0;
	if (!bytes) {
		l2[0] = (uintptr_t)l3 | 3;
		l3[TEST_PC >> 12] = ram | 0x77f;
		l3[TEST_DATA >> 12] = (ram + 8192) | 0x7ff | (1UL << 54);
	}
	if (!s->saved[33]) {
		s->saved[32] = 0x3c5; /* EL1h, DAIF masked */
		s->saved[33] = 0x30d00800;
	}
	if (s->timed)
		timer_on();
	if (s->linux_guest)
		s->saved[53] = pending(s) == 1023 ? 0 : 1UL << 7; /* HCR.VI */
	el2_enter(s, (uintptr_t)l1);
	if (s->timed) {
		uint32_t irq = s->saved[51] == 9 ? cpu[3] : 1023;

		asm volatile("msr cnthp_ctl_el2, xzr; isb");
		if (s->saved[51] == 9) {
			if (irq < 1020)
				cpu[4] = irq;
			s->cause = irq;
			return TIMER_EXIT;
		}
	}
	if (s->saved[51] != 8)
		return 0;
	if (s->cause >> 26 == 0x16) {
		s->pc -= 4; /* HVC saves the following PC. */
		return TEST_CALL;
	}
	return s->cause >> 26 == 0x24 && (s->cause & 0x7f) == 7 ? TEST_FAULT : 0;
}

#define GICD 0x08000000
#define GICC 0x08010000
#define PL011 0x09000000
#define SPURIOUS 1023

void native_linux_init(struct hype_pages *p, unsigned long dtb)
{
	p->arch.linux_guest = p;
	p->arch.saved[0] = dtb;
	p->arch.active = SPURIOUS;
	p->arch.uart[12] = 0x301;
}

static unsigned int pending(struct hype_arch *s)
{
	struct hype_pages *p = s->linux_guest;
	unsigned long ticks;

	if (!s->dist || !s->cpu || s->active != SPURIOUS)
		return SPURIOUS;
	asm volatile("mrs %0, cntvct_el0" : "=r"(ticks));
	if ((s->enabled[0] & (1U << 27)) && (s->saved[49] & 3) == 1 &&
	    ticks >= s->saved[50])
		return 27;
	if ((s->enabled[1] & 2) && (s->uart[14] & 0x10) &&
	    p->uart.head != p->uart.tail)
		return 33;
	if ((s->enabled[1] & 4) && p->block.interrupt)
		return 34;
	return SPURIOUS;
}

/* One CPU and 64 interrupt IDs. Only level interrupts are wired. */
static uint32_t gic(struct hype_arch *s, unsigned int reg, int wr, uint32_t val)
{
	unsigned int n = (reg >> 2) & 1;

	switch (reg) {
	case GICD:
		if (wr)
			s->dist = val & 1;
		return s->dist;
	case GICD + 4: return 1;
	case GICD + 0x100: case GICD + 0x104:
		if (wr)
			s->enabled[n] |= val;
		return s->enabled[n];
	case GICD + 0x180: case GICD + 0x184:
		if (wr)
			s->enabled[n] &= ~val;
		return s->enabled[n];
	case GICD + 0x800 ... GICD + 0x83f: return 0x01010101;
	case GICC:
		if (wr)
			s->cpu = val & 1;
		return s->cpu;
	case GICC + 0xc:
		if (!wr) {
			unsigned int id = pending(s);

			if (id != SPURIOUS)
				s->active = id;
			return id;
		}
		break;
	case GICC + 0x10:
		if (wr && s->active == val)
			s->active = SPURIOUS;
		break;
	}
	return 0;
}

static uint32_t uart_reg(struct hype_pages *p, unsigned int reg, int wr, uint32_t val)
{
	static const uint8_t id[] = { 0x11, 0x10, 0x14, 0, 0x0d, 0xf0, 5, 0xb1 };
	struct hype_uart *u = &p->uart;
	int empty = u->head == u->tail;
	uint32_t *r = p->arch.uart;

	if (reg >= 0xfe0)
		return id[(reg - 0xfe0) >> 2];
	switch (reg) {
	case 0:
		if (wr)
			hype_putc(u, val & 255);
		else if (!empty)
			return u->input[u->head++];
		break;
	case 0x18: return 0x80 | (empty ? 0x10 : 0);
	case 0x3c: return empty ? 0 : 0x10;
	case 0x40: return empty ? 0 : r[14] & 0x10;
	default:
		if (reg < 0x3c) {
			if (wr)
				r[reg >> 2] = val;
			return r[reg >> 2];
		}
	}
	return 0;
}

const char *native_linux_exit(struct hype_pages *p, int exit)
{
	struct hype_arch *s = &p->arch;
	uint32_t esr = s->cause, reg = (esr >> 16) & 31;
	uint32_t val = reg == 31 ? 0 : s->saved[reg];
	unsigned long addr = s->address | (s->saved[52] & 4095);
	int wr = esr & 64;

	if (exit == TEST_CALL) {
		s->saved[0] = ~0UL;
	} else if ((esr >> 26) == 0x24 && (esr & (1U << 24))) {
		switch (addr & ~4095UL) {
		case GICD: case GICC:
			val = gic(s, addr, wr, val);
			break;
		case PL011:
			if (addr == PL011 && wr && p->uart.count == sizeof(p->uart.output)) {
				p->uart.full = 1;
				return NULL;
			}
			val = uart_reg(p, addr - PL011, wr, val);
			break;
		case 0x0a000000:
			if (!p->disk && !wr) {
				val = 0;
				break;
			}
			if (!p->disk || (addr & 3) || ((esr >> 22) & 3) != 2)
				return "Invalid virtio access";
			val = hype_virtio_reg(p, &p->block, addr & 4095, wr, val);
			break;
		default:
			return "Unexpected Linux MMIO";
		}
		if (!wr && reg != 31)
			s->saved[reg] = val;
	} else {
		return "Unexpected Linux trap";
	}
	s->pc += 4;
	return NULL;
}
