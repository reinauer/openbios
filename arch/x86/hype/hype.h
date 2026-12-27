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
#define GUEST_MAGIC	0x48595045
/* RDX distinguishes cooperative yields tagged with GUEST_MAGIC in RAX. */
#define HYPE_WAIT_KEY	0
#define HYPE_DETACH	1
#define HYPE_PEER	2
#define HYPE_CAN_SEND	3
#define HYPE_POST	4
#define HYPE_POLL	5
#define HYPE_WAIT	6
#define HYPE_ACK	7
#define HYPE_DISK_DONE	8
#define HYPE_CONTROL	9
/* Private GPAs of the flat block service guest. */
#define SERVICE_BUFFER	0x100000
#define SERVICE_STORE	0x800000
#define SERVICE_BYTES	0x1000000
#define HYPE_RX		(HYPE_DISK_BASE + 0x1000)
#define HYPE_TX		(HYPE_DISK_BASE + 0x2000)

#ifndef __ASSEMBLER__
#include "config.h"
#include "../openbios.h"

#define PAGE_SIZE	4096
#define MSR_EFER	0xc0000080
#define CR4_PAE		(1UL << 5)

enum hype_command {
	CTL_CREATE = 1, CTL_STATE, CTL_START, CTL_STOP, CTL_RESET,
	CTL_DESTROY, CTL_BOOT, CTL_CHANNEL, CTL_NETWORK, CTL_DISK
};

/* Stack pointer, instruction pointer and flags live in the VMCB/VMCS.
 * Keep the remaining register order in sync with entry.S. */
struct hype_regs {
	uint64_t rax, rbx, rcx, rdx, rsi, rdi, rbp;
	uint64_t r8, r9, r10, r11, r12, r13, r14, r15;
};

#define HYPE_MSR_COUNT 5
struct hype_msr {
	uint64_t index, value;
} __attribute__((aligned(16)));

/* The backing handle survives a cold reset. The transport does not. */
struct hype_disk {
	struct domain *server;
	int remote;
	uint8_t *image;
	unsigned long handle;
	uint64_t sectors;
};

struct hype_queue {
	uint64_t desc, avail, used;
	uint32_t size, ready;
	uint16_t last, done;
};

struct hype_device {
	struct hype_queue q[2];
	uint32_t select, status, interrupt;
	uint32_t device_sel, driver_sel, features[2];
};

struct hype_pages {
	uint64_t root[512], pdpt[512], pd[512], pt[512];
	uint64_t guest_root[512], guest_pdpt[512], guest_pd[512];
	uint8_t code[PAGE_SIZE];
	uint64_t data[512];
	uint64_t control[512], host[512], extra[512];
	struct hype_regs regs;
	uint8_t *ram;
	uint64_t size;
	struct hype_disk *disk;
	struct hype_device block, net, hvc, *kick;
	struct hype_pages *net_peer;
	uint64_t packets, drops;
	int online, ethernet, use_hvc;
	unsigned int tx_offset;
	struct hype_msr guest_msr[HYPE_MSR_COUNT], host_msr[HYPE_MSR_COUNT];
	uint64_t entry;
	uint64_t rip, rsp, flags, cr3, reason, info, exits, slices;
	uint32_t khz;
	int preempted, channel_call, waiting;
	int legacy, halted;
	uint8_t cmos;
	struct {
		uint8_t base, mask, step, isr;
	} pic[2];
	struct {
		uint64_t start;
		uint16_t reload, latch;
		uint8_t writing, reading, mode;
	} pit[3];
	uint8_t speaker;
	int initialized;
	uint8_t fx[512] __attribute__((aligned(16)));
	struct hype_uart {
		uint8_t lcr, ier, mcr, scratch, tx_pending;
		uint8_t input[256], head, tail;
		unsigned int count, column, full;
		char line[128];
		char output[4096];
	} uart;
};

struct hype_backend {
	const char *name;
	const uint8_t *code, *end;
	const char *(*probe)(void);
	const char *(*run)(struct hype_pages *pages);
};

extern const struct hype_backend hype_svm, hype_vmx;
extern const uint8_t hype_service[], hype_service_hlt[], hype_service_end[];
int hype_disk_request(struct hype_disk *disk, uint64_t sector, void *buf,
		      uint32_t length, int write);
void hype_ap_reserve(void);
const char *hype_ap_startup(void);
const char *hype_ap_run(struct hype_pages *p);
void hype_probe_init(void);
void hype_domains_init(const struct hype_backend *backend);
void *hype_ram(struct hype_pages *p, uint64_t addr, uint64_t length);
int hype_mmio(struct hype_pages *p, uint64_t gpa, int write);
uint32_t hype_virtio_reg(struct hype_pages *p, struct hype_device *dev,
			   unsigned int offset, int write, uint32_t value);
int hype_putc(struct hype_uart *u, uint8_t ch);
void hype_console_input(struct hype_pages *p);
void hype_virtio_service(struct hype_pages *p);
void hype_cpuid(struct hype_pages *p);
enum hype_io { IO_DONE, IO_WAIT, IO_ERROR };
int hype_pending_irq(struct hype_pages *p);
int hype_irq(struct hype_pages *p);
enum hype_io hype_io(struct hype_pages *p, uint16_t port, int read);
const char *hype_run(const struct hype_backend *backend, struct hype_pages *p);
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
