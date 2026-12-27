/* RV64 HS -> VS with an Sv39x4 guest physical address space. See COPYING. */
#include "../../../hypervisor/hype.h"
#include "../arch.h"
#include "../sbi.h"

const char native_name[] = "riscv-h";
static uint64_t root[2048] __attribute__((aligned(16384)));
static uint64_t middle[512] __attribute__((aligned(4096)));
static uint64_t leaf[512] __attribute__((aligned(4096)));
extern int hs_probe(void);
extern void hs_enter(struct hype_arch *, unsigned long);

const char *native_probe(void)
{
	if (!riscv64_smode)
		return "Need an S-mode launch via OpenSBI";
	return hs_probe() ? NULL : "Need the H extension and unused hgatp";
}

/* One level-triggered virtio source on a single S-mode context. */
static int block_pending(const struct hype_arch *s)
{
	return s->linux_guest && s->linux_guest->block.interrupt &&
	       (s->enable & 2) && !s->claimed && s->priority > s->threshold;
}

int native_enter(struct hype_arch *s, unsigned long ram, unsigned long bytes)
{
	unsigned long old_sie, now, next, deleg, ideleg, counter;

	root[0] = ((uintptr_t)middle >> 2) | 1;
	/* U is mandatory for G-stage accesses. */
	for (unsigned long i = 0; i < 128; i++)
		middle[i] = (i << 21) < bytes ? ((ram + (i << 21)) >> 2) | 0xdf : 0;
	if (!bytes) {
		middle[0] = ((uintptr_t)leaf >> 2) | 1;
		leaf[TEST_PC >> 12] = (ram >> 2) | 0x5b;
		leaf[TEST_DATA >> 12] = ((ram + 8192) >> 2) | 0xd7;
	}
	if (!s->saved[41])
		s->saved[41] = 0x100; /* Start in VS mode. */
	asm volatile("csrrw %0, sie, zero; rdtime %1" : "=r"(old_sie), "=r"(now));
	next = now + board_timebase / 100;
	if (s->saved[42]) {
		if (block_pending(s))
			s->saved[40] |= 1UL << 10;
		else
			s->saved[40] &= ~(1UL << 10);
		asm volatile(".option push; .option arch,+h;"
			     "csrrw %0, hedeleg, %3; csrrw %1, hideleg, %4;"
			     "csrrw %2, hcounteren, %5; .option pop"
			     : "=&r"(deleg), "=&r"(ideleg), "=&r"(counter)
			     : "r"(0xb1ffUL), "r"(0x444UL), "r"(7UL));
		if (now >= s->deadline)
			s->saved[40] |= 64;
		else if (s->deadline < next)
			next = s->deadline;
	}
	if (s->timed) {
		sbi_call(0x54494d45, 0, next, 0, NULL);
		asm volatile("csrs sie, %0" :: "r"(32UL));
	}
	hs_enter(s, (8UL << 60) | ((uintptr_t)root >> 12));
	if (s->timed)
		sbi_call(0x54494d45, 0, ~0UL, 0, NULL);
	if (s->saved[42])
		asm volatile(".option push; .option arch,+h;"
			     "csrw hedeleg, %0; csrw hideleg, %1;"
			     "csrw hcounteren, %2; .option pop"
			     :: "r"(deleg), "r"(ideleg), "r"(counter));
	asm volatile("csrw sie, %0" :: "r"(old_sie));
	if (s->cause == ((1UL << 63) | 5))
		return TIMER_EXIT;
	return s->cause == 10 ? TEST_CALL : s->cause == 21 ? TEST_FAULT : 0;
}

void native_linux_init(struct hype_pages *p, unsigned long dtb)
{
	p->arch.linux_guest = p;
	p->arch.saved[11] = dtb;
	p->arch.saved[42] = 1;
}

static const char *mmio(struct hype_pages *p)
{
	struct hype_arch *s = &p->arch;
	unsigned long *x = s->saved;
	uint32_t insn = x[45], funct = (insn >> 12) & 7;
	int write = s->cause == 23;
	unsigned int rd = (insn >> 7) & 31;
	uint32_t val = x[(insn >> 20) & 31];
	unsigned long addr = s->address | (x[44] & 3);

	/* htinst expands C.LW and C.SW. Bit one records original length. */
	if ((addr & 3) || ((insn | 2) & 127) != (write ? 0x23 : 3) ||
	    (funct != 2 && (write || funct != 6)))
		return "Unsupported MMIO instruction";
	if (addr >= 0xa000000 && addr < 0xa001000) {
		val = p->disk ? hype_virtio_reg(p, &p->block, addr & 4095, write, val) : 0;
	} else if (addr >= 0xc000000 && addr < 0xc400000) {
		switch (addr - 0xc000000) {
		case 4:
			if (write)
				s->priority = val & 7;
			val = s->priority;
			break;
		case 0x2000:
			if (write)
				s->enable = val & 2;
			val = s->enable;
			break;
		case 0x200000:
			if (write)
				s->threshold = val & 7;
			val = s->threshold;
			break;
		case 0x200004:
			if (write && val == 1)
				s->claimed = 0;
			if (!write) {
				val = block_pending(s);
				if (val)
					s->claimed = 1;
			}
			break;
		default:
			val = 0;
		}
	} else {
		return "Unexpected guest physical address";
	}
	if (!write && rd)
		x[rd] = funct == 2 ? (unsigned long)(long)(int32_t)val : val;
	s->pc += (insn & 2) ? 4 : 2;
	return NULL;
}

/* Single-hart SBI v0.1. Never forward a guest call to machine mode. */
const char *native_linux_exit(struct hype_pages *p, int exit)
{
	struct hype_arch *s = &p->arch;
	struct hype_uart *u = &p->uart;
	unsigned long *x = s->saved;
	long result = 0;

	if (s->cause == 21 || s->cause == 23)
		return mmio(p);
	if (exit != TEST_CALL)
		return "Unexpected Linux trap";
	switch (x[17]) {
	case 0:
		s->deadline = x[10];
		x[40] &= ~64UL;
		break;
	case 1:
		if (!hype_putc(u, x[10] & 255))
			return NULL;
		break;
	case 2:
		result = u->head == u->tail ? -1 : u->input[u->head++];
		break;
	case 8:
		return "Guest shutdown";
	default:
		result = -2;
	}
	x[10] = result;
	s->pc += 4;
	return NULL;
}
