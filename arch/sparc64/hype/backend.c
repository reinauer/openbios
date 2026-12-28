/* Hyperprivileged T1, guest instruction and data translations. See COPYING. */
#include "../../../hypervisor/hype.h"
#include "state.h"

_Static_assert(__builtin_offsetof(struct hype_pages, arch) == 0,
	       "native_enter needs the enclosing domain");
_Static_assert(__builtin_offsetof(struct hype_arch, saved) == 32,
	       "SPARC64 trap frame layout changed");

const char native_name[] = "sun4v";
extern int sun4v_enter(struct hype_arch *);

static int hstick = -1;
static int real_tlb;

/* T1 Tag Read bit 60 distinguishes real and virtual translations.
 * Use a scratch slot before installing the first guest mappings. */
static int probe_real_tlb(void)
{
	unsigned long tag, slot = 62 * 8;

	asm volatile("stxa %%g0,[%1] 0x58; stxa %2,[%3] 0x5d; membar #Sync;"
		     "ldxa [%4] 0x5e,%0; stxa %%g0,[%4] 0x5d; membar #Sync"
		     : "=&r"(tag) : "r"(0x30UL), "r"((1UL << 63) | 0x100),
		       "r"(slot | 0x600), "r"(slot) : "memory");
	return (tag >> 60) & 1;
}

int sun4v_real_tlb(void)
{
	return real_tlb;
}

static unsigned long stick(void)
{
	unsigned long value;

	asm volatile("rd %%asr24, %0" : "=r"(value));
	return value & (~0UL >> 1);
}

static void disarm_hstick(void)
{
	asm volatile("wrhpr %0, 0, %%hstick_cmpr; wrhpr %%g0, 0, %%hintp"
		     :: "r"(1UL << 63));
}

/* Probe with hyperprivileged interrupts masked. Older QEMU sends
 * HSTICK to the guest STICK softint instead of setting HINTP.HSP. */
static int probe_hstick(void)
{
	unsigned long start = stick(), pending, soft;

	asm volatile("wrhpr %0, 0, %%hstick_cmpr" :: "r"(start + 10000));
	do {
		asm volatile("rdhpr %%hintp, %0; rd %%softint, %1"
			     : "=r"(pending), "=r"(soft));
	} while (!(pending & 1) && !(soft & (1UL << 16)) &&
		 stick() - start < 1000000);
	disarm_hstick();
	asm volatile("wr %%g0, %0, %%clear_softint" :: "r"(1UL << 16));
	return pending & 1;
}

int sun4v_preemptible(void)
{
	return hstick > 0;
}

const char *native_probe(void)
{
	unsigned long state;
	asm volatile("rdhpr %%hpstate, %0" : "=r"(state));
	if (!(state & 4))
		return "Need hyperprivileged mode";
	if (hstick < 0) {
		hstick = probe_hstick();
		real_tlb = probe_real_tlb();
	}
	return NULL;
}

/* A zero TTE invalidates the indexed slot, including real mappings. */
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
	struct hype_pages *p = (struct hype_pages *)s;
	struct hype_uart *u = &p->uart;
	unsigned long count = bytes ? bytes >> 22 : 2;
	unsigned long valid = (1UL << 63) | 0x100;
	int independent = sun4v_preemptible() && (s->timed || p->boot);
	int result;

	if (bytes) {
		for (unsigned long i = 0; i < count; i++) {
			unsigned long tte = valid | (ram + (i << 22)) | 3;

			map(i, i << 22, tte, tte | 0x40);
			/* Direct map for the 64 MiB sun4v kernel fixture. */
			if (count == 16)
				map(i + count, 0xffff800000000000UL + (i << 22),
				    0, tte | 0x40);
		}
	} else {
		map(0, TEST_PC, valid | ram, 0);
		map(1, TEST_DATA, 0, valid | (ram + 8192) | 0x40);
	}
	/* A kernel entered from the firmware prompt can replace the
	 * cooperative tick handler. Stop arming TICK after TSB setup. */
	if (independent) {
		asm volatile("wrhpr %0, 0, %%hstick_cmpr" :: "r"(stick() + 1000000));
	} else if (s->timed && !s->saved[HV_TSB_8K]) {
		unsigned long ticks;
		asm volatile("rd %%tick, %0" : "=r"(ticks));
		ticks = (ticks & (~0UL >> 1)) + 1000000;
		asm volatile("wr %0, 0, %%tick_cmpr" :: "r"(ticks));
	}
	/* Fast console calls append to this domain's output buffer.
	 * Replay the bytes through the common line tracker on exit. */
	s->saved[HV_FULL] = independent;
	s->saved[HV_INPUT] = (uintptr_t)u->input;
	s->saved[HV_HEAD] = u->head;
	s->saved[HV_TAIL] = u->tail;
	s->saved[HV_OUT] = (uintptr_t)(u->output + u->count);
	s->saved[HV_OUT_END] = (uintptr_t)(u->output + sizeof(u->output));
	s->saved[HV_SIZE] = bytes;
	s->saved[HV_RAM] = ram;
	result = sun4v_enter(s);
	u->head = s->saved[HV_HEAD];
	if (independent)
		disarm_hstick();
	for (unsigned int i = u->count; i < sizeof(u->output) &&
	     (uintptr_t)&u->output[i] < s->saved[HV_OUT]; i++)
		hype_putc(u, u->output[i]);
	if (s->timed && !independent) {
		asm volatile("wr %0, 0, %%tick_cmpr; wr %%g0, 1, %%clear_softint"
			     :: "r"(1UL << 63));
		if (result == TIMER_EXIT)
			s->pc += 4; /* Resume the interrupt return stub. */
	}
	for (unsigned long i = 0; i < (count == 16 ? 48 : count); i++)
		map(i, 0, 0, 0);
	if (count != 16 && count <= 62)
		map(62, 0, 0, 0);
	if (count == 16)
		map(63, 0, 0, 0);
	return result;
}
