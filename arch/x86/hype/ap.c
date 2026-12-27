/* QEMU TCG experiment: dispatch a synchronous block service to APIC 1.
 * Never enter the Open Firmware interpreter on the AP. See COPYING. */
#include "hype.h"
#include "../segment.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "libc/string.h"

extern const uint8_t hype_ap_start[], hype_ap_end[];
extern void hype_timer_irq(void);

enum {
	ID = 0x20/4, TPR = 0x80/4, EOI = 0xb0/4, SVR = 0xf0/4,
	ICR = 0x300/4, DEST = 0x310/4, VECTOR = 0xe1
};
enum { OFF, IDLE, POSTED, ACTIVE, DONE, FAILED };
static volatile uint32_t *apic;
static uint8_t stack[32768] __attribute__((aligned(16)));
static uint64_t idt[256][2] __attribute__((aligned(16)));
static struct hype_pages *request;
static const char *result;
static unsigned int state;
static int attempted;

static unsigned int status(void)
{
	return __atomic_load_n(&state, __ATOMIC_ACQUIRE);
}

static void signal(unsigned int next)
{
	__atomic_store_n(&state, next, __ATOMIC_RELEASE);
}

/* The bootstrap page is reserved only for a two-processor TCG machine
 * with two enabled xAPIC entries and a conventional low memory map. */
static int two_cpus(void)
{
	const uint8_t *p = x86_find_acpi_table("APIC"), *end;
	unsigned int ids = 0;
	uint32_t size;

	if (!p)
		return 0;
	memcpy(&size, p + 4, sizeof(size));
	if (size < 44)
		return 0;
	end = p + size;
	for (p += 44; p < end; p += p[1]) {
		if (end - p < 2 || p[1] < 2 || p[1] > end - p)
			return 0;
		if (p[0] == 0 && p[1] >= 8 && (p[4] & 1)) {
			if (p[3] > 1)
				return 0;
			ids |= 1 << p[3];
		}
	}
	return ids == 3;
}

void hype_ap_reserve(void)
{
	uint32_t a, b, c, d, signature[3];
	uint64_t base;
	int i;

	if (sys_info.boot_type != 0x2badb002 || sys_info.n_memranges > MEMMAP_MAX - 2)
		return;
	x86_cpuid(0x40000000, &a, &signature[0], &signature[1], &signature[2]);
	if (memcmp(signature, "TCGTCGTCGTCG", 12))
		return;
	x86_cpuid(1, &a, &b, &c, &d);
	if (!(d & (1 << 9)) || b >> 24 || ((b >> 16) & 255) != 2 || !two_cpus())
		return;
	base = read_msr(0x1b);
	if ((base & 0xd00) != 0x900 || base >> 32)
		return;
	for (i = 0; i < sys_info.n_memranges; i++) {
		const struct memrange *r = &sys_info.memrange[i];

		if (r->type != MEMRANGE_RAM || r->base > AP_PAGE ||
		    r->base + r->size < AP_PAGE + PAGE_SIZE)
			continue;
		memmap_add(&sys_info, AP_PAGE, PAGE_SIZE, MEMRANGE_FIRMWARE);
		apic = (void *)(base & ~0xfffUL);
		break;
	}
}

static void worker(void)
{
	struct {
		uint16_t limit;
		uint64_t base;
	} __attribute__((packed)) desc = { sizeof(idt) - 1, (uintptr_t)idt };

	asm volatile("lidt %0" :: "m"(desc) : "memory");
	if ((apic[ID] >> 24) != 1 || hype_svm.probe()) {
		signal(FAILED);
		return;
	}
	apic[TPR] = 0xd0;
	apic[SVR] = 0x1ff;
	signal(IDLE);
	for (;;) {
		unsigned int pending = POSTED;

		/* STI's interrupt shadow closes the check-to-halt window.
		 * Each accepted job has one dedicated wakeup interrupt. */
		asm volatile("sti; hlt; cli" ::: "memory");
		apic[EOI] = 0;

		if (!__atomic_compare_exchange_n(&state, &pending, ACTIVE, 0,
						 __ATOMIC_ACQUIRE, __ATOMIC_RELAXED))
			continue;
		result = hype_run(&hype_svm, request);
		signal(DONE);
	}
}

static int send_ipi(uint32_t command)
{
	unsigned int i;

	for (i = 0; i < 100000; i++) {
		if (!(apic[ICR] & 0x1000)) {
			apic[DEST] = 1 << 24;
			apic[ICR] = command;
			return 1;
		}
		asm volatile("pause");
	}
	return 0;
}

const char *hype_ap_startup(void)
{
	uint64_t *args = (void *)AP_ARGS;
	uintptr_t handler = (uintptr_t)hype_timer_irq;
	unsigned int i;

	if (!apic)
		return "Need QEMU TCG with SVM and two xAPIC CPUs";
	if (status() == IDLE)
		return NULL;
	if (attempted || hype_ap_end - hype_ap_start > AP_ARGS - AP_PAGE)
		return "Service CPU unavailable";
	attempted = 1;
	memcpy((void *)AP_PAGE, hype_ap_start, hype_ap_end - hype_ap_start);
	asm volatile("mov %%cr3,%0" : "=r"(args[0]));
	args[1] = (uintptr_t)(stack + sizeof(stack));
	args[2] = (uintptr_t)worker;
	idt[VECTOR][0] = (handler & 0xffff) | (FLAT_CS64 << 16) |
		(0x8eUL << 40) | ((handler & 0xffff0000) << 32);
	idt[VECTOR][1] = handler >> 32;
	if (!send_ipi(0xc500))
		return "Cannot send INIT";
	PUSH(10);
	fword("ms");
	if (!send_ipi(0x8500) || !send_ipi(0x4600 | (AP_PAGE >> 12)))
		return "Cannot send SIPI";
	for (i = 0; i < 1000 && status() == OFF; i++) {
		PUSH(1);
		fword("ms");
	}
	return status() == IDLE ? NULL : "Service CPU startup failed";
}

/* The boot CPU waits for VM exit before touching the service again.
 * No two VMs execute concurrently or share a live SVM transition. */
const char *hype_ap_run(struct hype_pages *p)
{
	uint64_t deadline = hype_ticks() + 1000UL * p->arch.khz;

	if (status() != IDLE)
		return "Service CPU not ready";
	request = p;
	signal(POSTED);
	if (!send_ipi(VECTOR)) {
		signal(IDLE);
		return "Cannot dispatch service";
	}
	/* Cancel a lost doorbell only if the AP has not taken ownership.
	 * Once accepted, the AP runs one timer-bounded SVM turn. The BSP
	 * must not recycle any of its pages until that turn returns. */
	while (status() != DONE) {
		unsigned int pending = POSTED;

		if (hype_ticks() > deadline &&
		    __atomic_compare_exchange_n(&state, &pending, FAILED, 0,
						__ATOMIC_ACQ_REL, __ATOMIC_RELAXED)) {
			request = NULL;
			return "Service CPU did not acknowledge IPI";
		}
		asm volatile("pause");
	}
	request = NULL;
	signal(IDLE);
	return result;
}
