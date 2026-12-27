/*
 * OF Hype. Backend selection and second-stage mapping test.
 * See COPYING for license details.
 */

#include "hype.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/string.h"

static struct hype_pages pages __attribute__((aligned(PAGE_SIZE)));
static const struct hype_backend *backend;

static const char *probe(void)
{
	return backend ? backend->probe() : "No VMX or SVM support";
}

/*
 * The firmware image is identity mapped. The guest maps its first 2 MiB
 * internally, but only five private pages are present in the second stage.
 * EPT and NPT both use 7 for non-leaf entries. EPT leaves specify WB.
 */
static void prepare_guest(int intel)
{
	uint64_t rw = intel ? 0x33 : 7;
	uint64_t rx = intel ? 0x35 : 5;
	uint64_t ro = intel ? 0x31 : 5;

	memset(&pages, 0, sizeof(pages));
	pages.arch.root[0] = (uintptr_t)pages.arch.pdpt | 7;
	pages.arch.pdpt[0] = (uintptr_t)pages.arch.pd | 7;
	pages.arch.pd[0] = (uintptr_t)pages.arch.pt | 7;
	pages.arch.pt[1] = (uintptr_t)pages.arch.guest_root | rw;
	pages.arch.pt[2] = (uintptr_t)pages.arch.guest_pdpt | rw;
	pages.arch.pt[3] = (uintptr_t)pages.arch.guest_pd | rw;
	pages.arch.pt[GUEST_CODE >> 12] = (uintptr_t)pages.arch.code | rx;
	pages.arch.pt[GUEST_DATA >> 12] = (uintptr_t)pages.arch.data | ro;

	pages.arch.guest_root[0] = 0x2007;
	pages.arch.guest_pdpt[0] = 0x3007;
	pages.arch.guest_pd[0] = 0x87;
	pages.arch.data[0] = GUEST_MAGIC;
	memcpy(pages.arch.code, backend->code, backend->end - backend->code);
}

/* The firmware is built with -mgeneral-regs-only. Preserve the x87 and
 * SSE state around the complete run, including the exit handlers. */
const char *hype_run(const struct hype_backend *b, struct hype_pages *p)
{
	uint8_t host[512] __attribute__((aligned(16)));
	const char *error;

	if (!p->initialized) {
		/* Architectural reset values for the x87 control word and MXCSR. */
		p->arch.fx[0] = 0x7f;
		p->arch.fx[1] = 3;
		p->arch.fx[24] = 0x80;
		p->arch.fx[25] = 0x1f;
	}
	asm volatile("fxsave64 %0; fxrstor64 %1" : "=m"(host) : "m"(p->arch.fx) : "memory");
	p->preempted = 0;
	if (p->boot) {
		p->arch.regs.r11 = 1;
		p->boot = 0;
	}
	if (p->reply)
		p->arch.regs.rcx = p->arg;
	p->reply = 0;
	error = b->run(p);
	p->op = p->arch.regs.rdx;
	p->arg = p->arch.regs.rcx;
	p->command = p->arch.regs.rsi;
	p->peer_id = p->arch.regs.rdi;
	if (p->preempted && !p->halted)
		p->slices++;
	asm volatile("fxsave64 %0; fxrstor64 %1" : "=m"(p->arch.fx) : "m"(host) : "memory");
	return error;
}

/* ( -- error? message$ backend$ ) */
static const char *selftest(void)
{
	const char *error = probe();

	if (!error) {
		prepare_guest(backend == &hype_vmx);
		error = hype_run(backend, &pages);
		memset(&pages, 0, sizeof(pages));
	}
	return error;
}

void hype_init(void)
{
	uint32_t a, b, c, d;

	x86_cpuid(1, &a, &b, &c, &d);
	if (c & (1 << 5)) {
		backend = &hype_vmx;
	} else {
		x86_cpuid(0x80000000, &a, &b, &c, &d);
		if (a >= 0x8000000a) {
			x86_cpuid(0x80000001, &a, &b, &c, &d);
			if (c & (1 << 2))
				backend = &hype_svm;
		}
	}
	hype_probe_init();
	if (backend == &hype_svm && !probe())
		hype_ap_reserve();
	hype_register(backend, selftest);
}
