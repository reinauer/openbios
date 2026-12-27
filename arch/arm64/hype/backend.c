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
	if (s->pc == TEST_PC)
		arm64_sync_icache((char *)ram, (char *)ram + (bytes ?: 4096));
	el2_enter(s, (uintptr_t)l1);
	if (s->cause >> 26 == 0x16) {
		s->pc -= 4; /* HVC saves the following PC. */
		return TEST_CALL;
	}
	return s->cause >> 26 == 0x24 && (s->cause & 0x7f) == 7 ? TEST_FAULT : 0;
}
