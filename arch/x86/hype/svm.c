/* AMD SVM and nested paging. See COPYING for license details. */
#include "hype.h"
#include "libc/string.h"
#include "kernel/kernel.h"

extern void hype_svm_enter(uint64_t *vmcb, struct hype_regs *regs);

/* All port and MSR accesses exit to the monitor. */
static uint8_t intercept[5 * PAGE_SIZE] __attribute__((aligned(PAGE_SIZE)));

#define MSR_VM_CR	0xc0010114
#define MSR_VM_HSAVE	0xc0010117
#define EFER_SVME	(1UL << 12)

#define EXIT_CPUID	0x72
#define EXIT_HLT	0x78
#define EXIT_IOIO	0x7b
#define EXIT_VMMCALL	0x81
#define EXIT_NPF	0x400

/* Offsets in the AMD virtual machine control block. */
enum {
	EXCEPTIONS = 0x008, INSTRUCTIONS = 0x010, IOPM = 0x040, MSRPM = 0x048,
	ASID = 0x058, TLB_CONTROL = 0x05c,
	EXIT_CODE = 0x070, EXIT_INFO_1 = 0x078, EXIT_INFO_2 = 0x080, NPT_ENABLE = 0x090,
	NESTED_CR3 = 0x0b0, CS = 0x410, SS = 0x420, EFER = 0x4d0,
	CR4 = 0x548, CR3 = 0x550, CR0 = 0x558, DR7 = 0x560,
	RFLAGS = 0x570, RIP = 0x578, RAX = 0x5f8,
};

static const char *probe(void)
{
	uint32_t a, b, c, d;

	x86_cpuid(0x8000000a, &a, &b, &c, &d);
	if (!(d & 1) || b < 2)
		return "SVM needs nested paging and a guest ASID";
	if (read_msr(MSR_VM_CR) & (1 << 4))
		return "SVM disabled by firmware";
	if (read_msr(MSR_EFER) & EFER_SVME)
		return "SVM already active";
	return NULL;
}

static void enter(struct hype_pages *p)
{
	uint64_t *v = p->control;

	v[RAX / 8] = p->regs.rax;
	hype_svm_enter(v, &p->regs);
	p->regs.rax = v[RAX / 8];
}

static const char *execute(struct hype_pages *p)
{
	uint64_t *v = p->control;
	uint64_t info;
	unsigned int i;

	for (i = 0; i < 65536; i++) {
		enter(p);
		switch (v[EXIT_CODE / 8]) {
		case EXIT_CPUID:
			hype_cpuid(&p->regs);
			v[RIP / 8] += 2;
			break;
		case EXIT_HLT:
			if (p->regs.rax != GUEST_MAGIC)
				return "Guest halted";
			v[RIP / 8]++;
			return NULL;
		case EXIT_IOIO:
			info = v[EXIT_INFO_1 / 8];
			/* Scalar byte I/O only. EXITINFO2 holds the next RIP. */
			if ((info & 0x7c) != 0x10)
				return "Unsupported SVM port operation";
			switch (hype_io(p, info >> 16, info & 1)) {
			case IO_WAIT: return NULL;
			case IO_ERROR: return "Unsupported port";
			case IO_DONE: break;
			}
			v[RIP / 8] = v[EXIT_INFO_2 / 8];
			break;
		default:
			printk("SVM exit %lx rip %lx info %lx %lx\n",
			       v[EXIT_CODE / 8], v[RIP / 8],
			       v[EXIT_INFO_1 / 8], v[EXIT_INFO_2 / 8]);
			return "Unexpected SVM exit";
		}
	}
	return "SVM exit limit";
}

static void setup(struct hype_pages *pages)
{
	uint64_t *v = pages->control;

	/* All exceptions, HLT (bit 24 of the next dword), VMRUN and VMMCALL. */
	v[EXCEPTIONS / 8] = 0xffffffffUL | (1UL << (32 + 24));
	v[INSTRUCTIONS / 8] = 0x7f; /* SVM instructions */
	memset(intercept, 0xff, sizeof(intercept));
	v[IOPM / 8] = (uintptr_t)intercept;
	v[MSRPM / 8] = (uintptr_t)intercept + 3 * PAGE_SIZE;
	/* CPUID, IOIO and MSR intercepts */
	v[EXCEPTIONS / 8] |= (1UL << 50) | (1UL << 59) | (1UL << 60);
	v[ASID / 8] = 1;
	v[NPT_ENABLE / 8] = 1;
	v[NESTED_CR3 / 8] = (uintptr_t)pages->root;
	v[CS / 8] = 0xffffffff0a9b0008UL;
	v[SS / 8] = 0xffffffff0c930010UL;
	v[EFER / 8] = EFER_SVME | 0x500;
	v[CR4 / 8] = CR4_PAE;
	v[CR3 / 8] = GUEST_CR3_PA;
	v[CR0 / 8] = 0x80000031;
	v[DR7 / 8] = 0x400;
	v[RFLAGS / 8] = 2;
	v[RIP / 8] = pages->entry ? pages->entry : GUEST_CODE;
	pages->initialized = 1;
}

static const char *run(struct hype_pages *pages)
{
	uint64_t *v = pages->control;
	uint64_t efer = read_msr(MSR_EFER);
	uint64_t hsave = read_msr(MSR_VM_HSAVE);
	const char *error = NULL;

	if (!pages->initialized)
		setup(pages);
	/* All domains use ASID 1. Flush when switching address spaces. */
	((uint8_t *)v)[TLB_CONTROL] = 1;

	write_msr(MSR_EFER, efer | EFER_SVME);
	write_msr(MSR_VM_HSAVE, (uintptr_t)pages->host);
	if (pages->entry) {
		error = execute(pages);
		goto out;
	}
	enter(pages);
	if (v[EXIT_CODE / 8] != EXIT_VMMCALL || v[RAX / 8] != GUEST_MAGIC ||
	    v[RIP / 8] != GUEST_CODE + (hype_amd_call - hype_amd)) {
		error = "SVM guest did not return HYPE";
	} else {
		v[RIP / 8] += 3; /* VMMCALL */
		enter(pages);
		if (v[EXIT_CODE / 8] != EXIT_NPF ||
		    (v[EXIT_INFO_1 / 8] & 0x13) ||
		    v[EXIT_INFO_2 / 8] != GUEST_HOLE)
			error = "NPT did not trap the unmapped read";
	}
out:
	write_msr(MSR_VM_HSAVE, hsave);
	write_msr(MSR_EFER, efer);
	return error;
}

const struct hype_backend hype_svm = {
	.name = "amd-svm", .probe = probe, .run = run,
	.code = hype_amd, .end = hype_amd_end,
};
