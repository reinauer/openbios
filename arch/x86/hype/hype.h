/* OF Hype x86-64 guest support. See COPYING for license details. */
#ifndef X86_HYPE_H
#define X86_HYPE_H

#define AP_PAGE		0x70000
#define AP_ARGS		0x70800
#define GUEST_CR3_PA	0x1000
#define GUEST_CODE	0x5000
#define GUEST_DATA	0x6000
#define GUEST_HOLE	0x9000
#define HYPE_DISK_BASE	0x10000000
#define HYPE_DISK_IRQ	5
#define HYPE_NET_BASE	0x10003000
#define HYPE_NET_IRQ	3
#define HYPE_HVC_BASE	0x10004000
#define HYPE_HVC_IRQ	6
#define GUEST_IMAGE	0x800000
#include "../../../hypervisor/calls.h"
/* Private GPAs of the flat block service guest. */
#ifdef __ASSEMBLER__
#define SERVICE_BUFFER	0x100000
#endif
#define SERVICE_STORE	0x800000
#define SERVICE_BYTES	0x1000000
#define HYPE_RX		(HYPE_DISK_BASE + 0x1000)
#define HYPE_TX		(HYPE_DISK_BASE + 0x2000)

#ifndef __ASSEMBLER__
#include "config.h"
#include "../openbios.h"
#include "../../../hypervisor/hype.h"

extern const struct hype_backend hype_svm, hype_vmx;
extern const uint8_t hype_service[], hype_service_hlt[], hype_service_end[];
const char *hype_pin_service(void);
const char *hype_service_run(struct domain *d, uint64_t offset, uint32_t length,
			     int write);
void hype_revoke_page(struct hype_pages *p, uint8_t *empty);
void hype_ap_reserve(void);
const char *hype_ap_startup(void);
const char *hype_ap_run(struct hype_pages *p);
void hype_probe_init(void);
int hype_mmio(struct hype_pages *p, uint64_t gpa, int write);
void hype_cpuid(struct hype_pages *p);
enum hype_io { IO_DONE, IO_WAIT, IO_ERROR };
int hype_irq(struct hype_pages *p);
enum hype_io hype_io(struct hype_pages *p, uint16_t port, int read);
extern const uint8_t hype_amd[], hype_amd_call[], hype_amd_end[];
extern const uint8_t hype_intel[], hype_intel_call[], hype_intel_end[];

static inline uint64_t hype_ticks(void)
{
	uint32_t lo, hi;

	asm volatile("rdtsc" : "=a"(lo), "=d"(hi));
	return ((uint64_t)hi << 32) | lo;
}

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
