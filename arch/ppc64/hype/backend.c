/* POWER9 radix partitions for firmware and pSeries Linux. See COPYING. */
#include "../../../hypervisor/hype.h"
const char native_name[] = "power9-hv";
static uint64_t partition[8192] __attribute__((aligned(65536)));
static uint64_t root[8192] __attribute__((aligned(65536)));
static uint64_t pud[512] __attribute__((aligned(4096)));
static uint64_t pmd[512] __attribute__((aligned(4096)));
static uint64_t pte[512] __attribute__((aligned(4096)));
extern int power_enter(struct hype_arch *);

const char *native_probe(void)
{
	unsigned long msr, pvr;
	asm volatile("mfmsr %0; mfspr %1,287" : "=r"(msr), "=r"(pvr));
	if (!(msr & (1UL << 60)))
		return "Need hypervisor state";
	return pvr >> 16 == 0x4e ? NULL : "Need POWER9";
}

int native_enter(struct hype_arch *state, unsigned long ram, unsigned long bytes)
{
	unsigned long lpcr, ptcr, lpid, flags = 0x500000;
	int result;

	/* LPID 1, 52-bit radix tree, 13+9+9+9 index bits. */
	partition[2] = (uintptr_t)root | 0xc0000000000000adUL;
	if (!state->saved[37])
		state->saved[37] = 1UL << 63;
	if (state->linux_guest)
		flags |= state->saved[38] | 0x400;
	partition[3] = (1UL << 63) | state->saved[39];
	root[0] = (uintptr_t)pud | 0x8000000000000009UL;
	pud[0] = (uintptr_t)pmd | 0x8000000000000009UL;
	for (unsigned long i = 0; i < 128; i++)
		pmd[i] = (i << 21) < bytes ?
			(ram + (i << 21)) | 0xc000000000000187UL : 0;
	if (!bytes) {
		pmd[0] = (uintptr_t)pte | 0x8000000000000009UL;
		pte[TEST_PC >> 12] = ram | 0xc000000000000185UL;
		pte[TEST_DATA >> 12] = (ram + 8192) | 0xc000000000000186UL;
	}
	asm volatile("mfspr %0,318; mfspr %1,464; mfspr %2,319"
		     : "=r"(lpcr), "=r"(ptcr), "=r"(lpid));
	asm volatile("sync; mtspr 464,%0; mtspr 318,%1; mtspr 319,%2; isync"
		     :: "r"((uintptr_t)partition | 4), "r"(lpcr | flags),
			"r"(1UL) : "memory");
	if (state->timed)
		asm volatile("mtspr 310,%0; mtspr 318,%1; isync"
			     :: "r"(5120000UL), "r"(lpcr | flags | 1) : "memory");
	if (state->linux_guest && state->linux_guest->block.interrupt &&
	    state->saved[43] && !state->saved[44] && (state->saved[37] & 0x8000)) {
		state->saved[41] = state->pc;
		state->saved[42] = state->saved[37];
		state->saved[37] = (1UL << 63) | 1;
		state->pc = 0x500;
	}
	result = power_enter(state);
	if (state->timed)
		asm volatile("mtspr 310,%0" :: "r"(0x7fffffffUL));
	asm volatile("mtspr 319,%0; mtspr 318,%1; mtspr 464,%2; isync"
		     :: "r"(lpid), "r"(lpcr), "r"(ptcr) : "memory");
	return result;
}

void native_linux_init(struct hype_pages *p, unsigned long dtb)
{
	/* Big-endian RTAS entry. Pass the argument block in r4 and use
	 * a private hypercall for the four XICS routing operations. */
	static const uint32_t rtas[] = { 0x7c641b78, 0x38601000, 0x44000022, 0x4e800020 };

	__builtin_memcpy(p->ram + 0x7000000, rtas, sizeof(rtas));
	p->arch.linux_guest = p;
	p->arch.saved[25] = dtb; /* r3 */
	p->arch.saved[38] = 1UL << 25; /* LPCR.ILE */
}

static long route(struct hype_pages *p, unsigned long addr)
{
	uint32_t *args = hype_ram(p, addr, 8 * sizeof(uint32_t));
	unsigned long *x = p->arch.saved;

	if (!args || (addr & 3) || args[1] > 3 || args[2] > 3)
		return -4;
	switch (args[0]) {
	case 0x101:
		args[5] = 0;
		args[6] = x[43] ? 5 : 255;
		break;
	case 0x102:
		x[43] = args[5] < 255;
		break;
	case 0x103: case 0x104:
		x[43] = args[0] == 0x103;
		break;
	default:
		return -4;
	}
	args[3 + args[1]] = args[3] == 16 ? 0 : ~0U;
	return 0;
}

static const char *block_mmio(struct hype_pages *p)
{
	static const uint8_t slot[] = {
		24, 22, 0, 25, 26, 27, 28, 29, 30, 31, 32, 34, 33,
		1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19
	};
	struct hype_arch *s = &p->arch;
	unsigned long ip = s->pc - 0xc000000000000000UL;
	unsigned long addr = s->saved[40] | (s->address & 4095);
	uint32_t insn, op, reg, val;
	int wr;

	if (ip >= p->size || ((ip | addr) & 3) || (addr & ~4095UL) != 0xa000000)
		return "Unexpected Linux MMIO";
	insn = __builtin_bswap32(*(uint32_t *)(p->ram + ip));
	reg = slot[(insn >> 21) & 31];
	op = insn >> 26;
	wr = op == 36 || (op == 31 && (insn & 2047) == 302);
	if (!wr && op != 32 && !(op == 31 && (insn & 2047) == 46))
		return "Unsupported MMIO instruction";
	val = p->disk ? hype_virtio_reg(p, &p->block, addr & 4095, wr, s->saved[reg]) : 0;
	if (!wr)
		s->saved[reg] = val;
	s->pc += 4;
	return NULL;
}

const char *native_linux_exit(struct hype_pages *p, int exit)
{
	struct hype_uart *u = &p->uart;
	unsigned long *r = p->arch.saved + 22;
	long result = 0;

	if (exit == TEST_FAULT)
		return block_mmio(p);
	if (exit != TEST_CALL)
		return "Unexpected Linux trap";
	switch (r[3]) {
	case 0x54: /* H_GET_TERM_CHAR */
		r[4] = 0;
		r[5] = r[6] = 0;
		while (u->head != u->tail && r[4] < 16)
			((uint8_t *)&r[5])[r[4]++] = u->input[u->head++];
		break;
	case 0x58: /* H_PUT_TERM_CHAR */
		if (r[5] > 16) {
			result = -4;
			break;
		}
		if (u->count + r[5] > sizeof(u->output)) {
			u->full = 1;
			return NULL;
		}
		for (unsigned long i = 0; i < r[5]; i++)
			hype_putc(u, ((uint8_t *)&r[6])[i]);
		break;
	case 0x1000:
		result = route(p, r[4]);
		break;
	case 0xe0: /* H_CEDE */
		p->arch.saved[37] |= 0x8000;
		break;
	case 0x64: /* H_EOI */
		p->arch.saved[44] = 0;
		break;
	case 0x68: /* H_CPPR */
	case 0x448: /* H_RPT_INVALIDATE */
		break;
	case 0x74: /* H_XIRR */
		r[4] = 0;
		if (p->block.interrupt && !p->arch.saved[44]) {
			r[4] = 0xff000010;
			p->arch.saved[44] = 1;
		}
		break;
	case 0x31c: /* H_SET_MODE */
		if (r[5] == 4 && r[4] <= 1)
			p->arch.saved[38] = r[4] << 25;
		else
			result = -2;
		break;
	case 0x37c: /* H_REGISTER_PROC_TBL */
		if (r[7] > 15 || r[6] || (r[5] & 4095) ||
		    !hype_ram(p, r[5], 4096UL << r[7]))
			result = -4;
		else
			p->arch.saved[39] = r[5] | r[7];
		break;
	default:
		result = -2;
	}
	r[3] = result;
	p->arch.pc += 4;
	return NULL;
}
