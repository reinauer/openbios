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

int native_enter(struct hype_arch *s, unsigned long ram, unsigned long bytes)
{
	unsigned long old_sie, now;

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
	if (s->timed) {
		sbi_call(0x54494d45, 0, now + board_timebase / 100, 0, NULL);
		asm volatile("csrs sie, %0" :: "r"(32UL));
	}
	hs_enter(s, (8UL << 60) | ((uintptr_t)root >> 12));
	if (s->timed)
		sbi_call(0x54494d45, 0, ~0UL, 0, NULL);
	asm volatile("csrw sie, %0" :: "r"(old_sie));
	if (s->cause == ((1UL << 63) | 5))
		return TIMER_EXIT;
	return s->cause == 10 ? TEST_CALL : s->cause == 21 ? TEST_FAULT : 0;
}
