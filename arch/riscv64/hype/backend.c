/* RV64 HS -> VS with an Sv39x4 guest physical address space. See COPYING. */
#include "../../../hypervisor/hype.h"
#include "../arch.h"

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

int native_enter(struct hype_arch *s, unsigned long ram, unsigned long bytes)
{
	root[0] = ((uintptr_t)middle >> 2) | 1;
	/* U is mandatory for G-stage accesses. */
	for (unsigned long i = 0; i < 128; i++)
		middle[i] = (i << 21) < bytes ? ((ram + (i << 21)) >> 2) | 0xdf : 0;
	if (!bytes) {
		middle[0] = ((uintptr_t)leaf >> 2) | 1;
		leaf[TEST_PC >> 12] = (ram >> 2) | 0x5b;
		leaf[TEST_DATA >> 12] = ((ram + 8192) >> 2) | 0xd7;
	}
	hs_enter(s, (8UL << 60) | ((uintptr_t)root >> 12));
	return s->cause == 10 ? TEST_CALL : s->cause == 21 ? TEST_FAULT : 0;
}
