/* OF Hype x86-64 guest self-test. See COPYING for license details. */
#ifndef X86_HYPE_H
#define X86_HYPE_H

#define GUEST_CR3_PA	0x1000
#define GUEST_CODE	0x5000
#define GUEST_DATA	0x6000
#define GUEST_HOLE	0x9000
#define GUEST_MAGIC	0x48595045

#ifndef __ASSEMBLER__
#include "config.h"
#include "../openbios.h"

#define PAGE_SIZE	4096
#define MSR_EFER	0xc0000080
#define CR4_PAE		(1UL << 5)

struct hype_pages {
	uint64_t root[512], pdpt[512], pd[512], pt[512];
	uint64_t guest_root[512], guest_pdpt[512], guest_pd[512];
	uint8_t code[PAGE_SIZE];
	uint64_t data[512];
	uint64_t control[512], host[512];
};

struct hype_backend {
	const char *name;
	const uint8_t *code, *end;
	const char *(*probe)(void);
	const char *(*run)(struct hype_pages *pages);
};

extern const struct hype_backend hype_svm, hype_vmx;
extern const uint8_t hype_amd[], hype_amd_call[], hype_amd_end[];
extern const uint8_t hype_intel[], hype_intel_call[], hype_intel_end[];

static inline uint64_t read_msr(uint32_t msr)
{
	uint32_t lo, hi;

	asm volatile("rdmsr" : "=a"(lo), "=d"(hi) : "c"(msr));
	return ((uint64_t)hi << 32) | lo;
}

static inline void write_msr(uint32_t msr, uint64_t value)
{
	asm volatile("wrmsr" :: "c"(msr), "a"((uint32_t)value),
		     "d"((uint32_t)(value >> 32)) : "memory");
}
#endif
#endif
