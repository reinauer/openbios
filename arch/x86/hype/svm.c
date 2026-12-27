/* AMD SVM and nested paging. See COPYING for license details. */
#include "hype.h"
#include "../segment.h"
#include "libc/string.h"
#include "kernel/kernel.h"

extern void hype_svm_enter(uint64_t *vmcb, struct hype_regs *regs, uint64_t *extra);

/* Intercept all I/O and all MSRs except those switched by VMLOAD. */
static uint8_t intercept[5 * PAGE_SIZE] __attribute__((aligned(PAGE_SIZE)));

#define MSR_VM_CR	0xc0010114
#define MSR_VM_HSAVE	0xc0010117
#define EFER_SVME	(1UL << 12)

#define EXIT_INTR	0x60
#define EXIT_CPUID	0x72
#define EXIT_HLT	0x78
#define EXIT_IOIO	0x7b
#define EXIT_MSR	0x7c
#define EXIT_VMMCALL	0x81
#define EXIT_NPF	0x400

/* Offsets in the AMD virtual machine control block. */
enum {
	EXCEPTIONS = 0x008, INSTRUCTIONS = 0x010, IOPM = 0x040, MSRPM = 0x048,
	ASID = 0x058, TLB_CONTROL = 0x05c, INT_CTL = 0x060, SHADOW = 0x068, EVENT = 0x0a8,
	EXIT_CODE = 0x070, EXIT_INFO_1 = 0x078, EXIT_INFO_2 = 0x080, NPT_ENABLE = 0x090,
	NESTED_CR3 = 0x0b0, CS = 0x410, SS = 0x420, EFER = 0x4d0,
	CR4 = 0x548, CR3 = 0x550, CR0 = 0x558, DR7 = 0x560,
	RFLAGS = 0x570, RIP = 0x578, RSP = 0x5d8, RAX = 0x5f8,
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
	uint64_t *v = p->arch.control;

	v[RAX / 8] = p->arch.regs.rax;
	hype_svm_enter(v, &p->arch.regs, p->arch.extra);
	p->arch.regs.rax = v[RAX / 8];
}

static const char *execute(struct hype_pages *p)
{
	uint64_t *v = p->arch.control;
	uint64_t info;
	unsigned int i;

	for (i = 0; i < 65536; i++) {
		if (p->arch.legacy && (v[RFLAGS / 8] & 512) && !(v[SHADOW / 8] & 1)) {
			int vector = hype_irq(p);

			if (vector >= 0) {
				v[EVENT / 8] = (1U << 31) | vector;
				p->halted = 0;
			}
		}
		if (p->halted)
			break;
		enter(p);
		p->arch.rip = v[RIP / 8];
		p->arch.rsp = v[RSP / 8];
		p->arch.flags = v[RFLAGS / 8];
		p->arch.cr3 = v[CR3 / 8];
		p->reason = v[EXIT_CODE / 8];
		p->info = v[(p->reason == EXIT_NPF ? EXIT_INFO_2 : EXIT_INFO_1) / 8];
		p->exits++;
		switch (p->reason) {
		case EXIT_INTR:
			p->preempted = 1;
			return NULL;
		case EXIT_NPF: {
			int len;

			info = v[EXIT_INFO_1 / 8];
			if ((info & 16) || !(len = hype_mmio(p, p->info, info & 2)))
				return "Unhandled SVM memory access";
			v[RIP / 8] += len;
			if (p->kick)
				return NULL;
			break;
		}
		case EXIT_CPUID:
			hype_cpuid(p);
			v[RIP / 8] += 2;
			break;
		case EXIT_MSR: {
			uint32_t index = p->arch.regs.rcx;
			uint64_t val = 0;

			if (p->info & 1) {
				val = (p->arch.regs.rdx << 32) | (uint32_t)p->arch.regs.rax;
				if (index == MSR_EFER)
					v[EFER / 8] = EFER_SVME | 0x500 | (val & 0x801);
			} else {
				if (index == MSR_EFER)
					val = v[EFER / 8] & ~EFER_SVME;
				else if (index == 0x10)
					val = hype_ticks();
				p->arch.regs.rax = (uint32_t)val;
				p->arch.regs.rdx = val >> 32;
			}
			v[RIP / 8] += 2;
			break;
		}
		case EXIT_HLT:
			if (p->arch.legacy && (p->arch.flags & 512)) {
				p->halted = 1;
				v[SHADOW / 8] = 0; /* STI shadow ends at HLT */
				v[RIP / 8]++;
				break;
			}
			if (p->arch.regs.rax != GUEST_MAGIC)
				return "Guest halted";
			p->channel_call = p->arch.regs.rdx >= HYPE_PEER;
			v[RIP / 8]++;
			return NULL;
		case EXIT_IOIO:
			info = v[EXIT_INFO_1 / 8];
			/* Ignore VGA cursor OUTW. All other I/O is byte-wide.
			 * EXITINFO2 holds the next RIP. */
			if (p->arch.legacy && (info >> 16) == 0x3d4 && (info & 0x7d) == 0x20) {
				v[RIP / 8] = v[EXIT_INFO_2 / 8];
				break;
			}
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
	p->preempted = 1;
	return NULL;
}

static void setup(struct hype_pages *pages)
{
	uint64_t *v = pages->arch.control;

	/* All exceptions, HLT (bit 24 of the next dword), VMRUN and VMMCALL. */
	v[EXCEPTIONS / 8] = 0xffffffffUL | (1UL << (32 + 24));
	if (pages->arch.legacy)
		v[EXCEPTIONS / 8] &= ~0xffffffffUL; /* guest owns its IDT */
	v[INSTRUCTIONS / 8] = 0x7f; /* SVM instructions */
	memset(intercept, 0xff, sizeof(intercept));
	v[IOPM / 8] = (uintptr_t)intercept;
	v[MSRPM / 8] = (uintptr_t)intercept + 3 * PAGE_SIZE;
	/* VMLOAD/VMSAVE switch SYSENTER, SYSCALL and FS/GS MSRs. */
	intercept[3 * PAGE_SIZE + 0x174 / 4] = 0xc0;
	intercept[3 * PAGE_SIZE + 2048 + 0x80 / 4] = 3;
	intercept[3 * PAGE_SIZE + 2048 + 0x84 / 4] = 0xfc;
	intercept[3 * PAGE_SIZE + 2048 + 0x100 / 4] = 0xc0;
	/* CPUID, IOIO and MSR intercepts */
	v[EXCEPTIONS / 8] |= (1UL << 50) | (1UL << 59) | (1UL << 60);
	v[ASID / 8] = 1;
	v[EXCEPTIONS / 8] |= 1UL << 32; /* intercept physical INTR */
	v[INT_CTL / 8] = 1UL << 24; /* V_INTR_MASKING */
	v[NPT_ENABLE / 8] = 1;
	v[NESTED_CR3 / 8] = (uintptr_t)pages->arch.root;
	v[CS / 8] = 0xffffffff0a9b0010UL;
	v[SS / 8] = 0xffffffff0c930018UL;
	v[EFER / 8] = EFER_SVME | 0x500;
	v[CR4 / 8] = CR4_PAE;
	v[CR3 / 8] = GUEST_CR3_PA;
	v[CR0 / 8] = 0x80000031;
	v[DR7 / 8] = 0x400;
	v[RFLAGS / 8] = 2;
	v[RIP / 8] = pages->arch.entry ? pages->arch.entry : GUEST_CODE;
	pages->initialized = 1;
}

/* Borrow the idle local APIC timer while the firmware polls with IF=0.
 * A physical interrupt exits SVM even while the guest has IF clear.
 * The interrupt is still pending on exit. Acknowledge it with a private
 * gate before returning to the normal exception-only firmware IDT. */
extern void hype_timer_irq(void);

static const char *run_timed(struct hype_pages *p)
{
	enum { TPR = 0x80/4, EOI = 0xb0/4, SVR = 0xf0/4,
	       ISR = 0x170/4, IRR = 0x270/4, LVT = 0x320/4,
	       INITIAL = 0x380/4, DIVIDE = 0x3e0/4, VECTOR = 0xf1 };
	static uint64_t idt[256][2] __attribute__((aligned(16)));
	struct {
		uint16_t limit;
		uint64_t base;
	} __attribute__((packed)) old, tmp = { sizeof(idt) - 1, (uintptr_t)idt };
	uint64_t base = read_msr(0x1b);
	volatile uint32_t *apic = (void *)(base & ~0xfffUL);
	uintptr_t handler = (uintptr_t)hype_timer_irq;
	uint32_t svr, tpr, lvt, divide, bit = 1U << (VECTOR & 31);
	const char *error;

	if ((base & 0xc00) != 0x800 || base >> 32)
		return "SVM needs xAPIC";
	if (apic[INITIAL] || apic[IRR] || apic[ISR])
		return "Local APIC timer busy";
	svr = apic[SVR];
	tpr = apic[TPR];
	lvt = apic[LVT];
	divide = apic[DIVIDE];
	asm volatile("sidt %0" : "=m"(old));
	if (old.limit > tmp.limit)
		return "Unexpected firmware IDT";
	memcpy(idt, (void *)old.base, old.limit + 1);
	idt[VECTOR][0] = (handler & 0xffff) | (FLAT_CS64 << 16) |
		(0x8eUL << 40) | ((handler & 0xffff0000) << 32);
	idt[VECTOR][1] = handler >> 32;
	apic[TPR] = 0xe0;
	apic[SVR] = 0x1ff;
	apic[DIVIDE] = 0xb;
	apic[LVT] = VECTOR;
	apic[INITIAL] = 10000000;
	error = execute(p);
	apic[LVT] = 1 << 16;
	apic[INITIAL] = 0;
	if (apic[IRR] & bit) {
		asm volatile("lidt %0; sti; nop; cli; lidt %1"
			     :: "m"(tmp), "m"(old) : "memory");
		if (apic[ISR] & bit)
			apic[EOI] = 0;
	}
	apic[DIVIDE] = divide;
	apic[LVT] = lvt;
	apic[SVR] = svr;
	apic[TPR] = tpr;
	return error;
}

static const char *run(struct hype_pages *pages)
{
	uint64_t *v = pages->arch.control;
	uint64_t efer = read_msr(MSR_EFER);
	uint64_t hsave = read_msr(MSR_VM_HSAVE);
	const char *error = NULL;

	if (!pages->initialized)
		setup(pages);
	/* All domains use ASID 1. Flush when switching address spaces. */
	((uint8_t *)v)[TLB_CONTROL] = 1;

	write_msr(MSR_EFER, efer | EFER_SVME);
	write_msr(MSR_VM_HSAVE, (uintptr_t)pages->arch.host);
	if (pages->arch.entry) {
		error = run_timed(pages);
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
	.pending_irq = hype_pending_irq, .pin_service = hype_pin_service,
	.service_run = hype_service_run, .revoke_page = hype_revoke_page,
	.code = hype_amd, .end = hype_amd_end,
};
