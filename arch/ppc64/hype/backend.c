/* POWER9 radix partition translation with a real-mode guest. See COPYING. */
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
	unsigned long lpcr, ptcr, lpid;
	int result;

	/* LPID 1, 52-bit radix tree, 13+9+9+9 index bits. */
	partition[2] = (uintptr_t)root | 0xc0000000000000adUL;
	partition[3] = 1UL << 63;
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
		     :: "r"((uintptr_t)partition | 4), "r"(lpcr | 0x500000),
			"r"(1UL) : "memory");
	if (state->timed)
		asm volatile("mtspr 310,%0; mtspr 318,%1; isync"
			     :: "r"(5120000UL), "r"(lpcr | 0x500001) : "memory");
	result = power_enter(state);
	if (state->timed)
		asm volatile("mtspr 310,%0" :: "r"(0x7fffffffUL));
	asm volatile("mtspr 319,%0; mtspr 318,%1; mtspr 464,%2; isync"
		     :: "r"(lpid), "r"(lpcr), "r"(ptcr) : "memory");
	return result;
}
