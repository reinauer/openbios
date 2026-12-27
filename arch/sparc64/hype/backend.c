/* Hyperprivileged T1, guest instruction and data translations. See COPYING. */
#include "../../../hypervisor/hype.h"
const char native_name[] = "sun4v";
extern int sun4v_enter(struct hype_arch *);

const char *native_probe(void)
{
	unsigned long state;
	asm volatile("rdhpr %%hpstate, %0" : "=r"(state));
	return state & 4 ? NULL : "Need hyperprivileged mode";
}

/* QEMU Niagara does not emulate real TTEs. Install VA translations in
 * both TLBs by index. A write of zero invalidates a previous mapping. */
static void map(unsigned long slot, unsigned long va, unsigned long itte,
		unsigned long dtte)
{
	asm volatile("stxa %0,[%1] 0x50; stxa %2,[%3] 0x55;"
		     "stxa %0,[%1] 0x58; stxa %4,[%3] 0x5d; membar #Sync"
		     :: "r"(va), "r"(0x30UL), "r"(itte), "r"(0x400UL + slot * 8),
			"r"(dtte) : "memory");
}

int native_enter(struct hype_arch *s, unsigned long ram, unsigned long bytes)
{
	unsigned long count = bytes ? bytes >> 22 : 2;
	unsigned long valid = (1UL << 63) | 0x100;
	int result;

	if (bytes) {
		for (unsigned long i = 0; i < count; i++) {
			unsigned long tte = valid | (ram + (i << 22)) | 3;

			map(i, i << 22, tte, tte | 0x40);
		}
	} else {
		map(0, TEST_PC, valid | ram, 0);
		map(1, TEST_DATA, 0, valid | (ram + 8192) | 0x40);
	}
	if (s->timed) {
		unsigned long ticks;
		asm volatile("rd %%tick, %0" : "=r"(ticks));
		ticks = (ticks & (~0UL >> 1)) + 1000000;
		asm volatile("wr %0, 0, %%tick_cmpr" :: "r"(ticks));
	}
	result = sun4v_enter(s);
	if (s->timed) {
		asm volatile("wr %0, 0, %%tick_cmpr; wr %%g0, 1, %%clear_softint"
			     :: "r"(1UL << 63));
		if (result == TIMER_EXIT)
			s->pc += 4; /* Resume the interrupt return stub. */
	}
	for (unsigned long i = 0; i < count; i++)
		map(i, 0, 0, 0);
	return result;
}
