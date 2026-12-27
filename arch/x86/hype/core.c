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
	pages.root[0] = (uintptr_t)pages.pdpt | 7;
	pages.pdpt[0] = (uintptr_t)pages.pd | 7;
	pages.pd[0] = (uintptr_t)pages.pt | 7;
	pages.pt[1] = (uintptr_t)pages.guest_root | rw;
	pages.pt[2] = (uintptr_t)pages.guest_pdpt | rw;
	pages.pt[3] = (uintptr_t)pages.guest_pd | rw;
	pages.pt[GUEST_CODE >> 12] = (uintptr_t)pages.code | rx;
	pages.pt[GUEST_DATA >> 12] = (uintptr_t)pages.data | ro;

	pages.guest_root[0] = 0x2007;
	pages.guest_pdpt[0] = 0x3007;
	pages.guest_pd[0] = 0x87;
	pages.data[0] = GUEST_MAGIC;
	memcpy(pages.code, backend->code, backend->end - backend->code);
}

/* The firmware is built with -mgeneral-regs-only. Preserve the x87 and
 * SSE state around the complete run, including the exit handlers. */
const char *hype_run(const struct hype_backend *b, struct hype_pages *p)
{
	uint8_t host[512] __attribute__((aligned(16)));
	const char *error;

	if (!p->initialized) {
		/* Architectural reset values for the x87 control word and MXCSR. */
		p->fx[0] = 0x7f;
		p->fx[1] = 3;
		p->fx[24] = 0x80;
		p->fx[25] = 0x1f;
	}
	asm volatile("fxsave64 %0; fxrstor64 %1" : "=m"(host) : "m"(p->fx) : "memory");
	p->preempted = 0;
	error = b->run(p);
	if (p->preempted && !p->halted)
		p->slices++;
	asm volatile("fxsave64 %0; fxrstor64 %1" : "=m"(p->fx) : "m"(host) : "memory");
	return error;
}

/* ( -- error? message$ backend$ ) */
static void selftest(void)
{
	const char *error = probe();

	if (!error) {
		prepare_guest(backend == &hype_vmx);
		error = hype_run(backend, &pages);
		memset(&pages, 0, sizeof(pages));
	}
	PUSH(error ? -1 : 0);
	push_str(error ? error : "HYPE hypercall, unmapped read trapped");
	push_str(backend ? backend->name : "none");
}

void hype_init(void)
{
	uint32_t a, b, c, d;
	const char *name, *error, *status;
	phandle_t ph = find_dev("/hypervisor");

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
	name = backend ? backend->name : "none";
	error = probe();
	status = error ? "disabled" : "okay";
	if (ph) {
		set_property(ph, "backend", name, strlen(name) + 1);
		set_property(ph, "status", status, strlen(status) + 1);
		if (error)
			set_property(ph, "reason", error, strlen(error) + 1);
	}
	bind_func("(hype-test)", selftest);
	hype_probe_init();
	hype_domains_init(error ? NULL : backend);
}
