/*
 * Intel VMX with four-level EPT for OF Hype.
 * See COPYING for license details.
 */
#include "hype.h"
#include "../segment.h"
#include "kernel/kernel.h"

#define BIT(n) (1UL << (n))
#define CR4_VMXE BIT(13)
#define EPT_WALK4 BIT(6)
#define EPT_WB BIT(14)
#define INVEPT BIT(20)
#define INVEPT_SINGLE BIT(25)

enum {
	FEATURE_CONTROL = 0x3a, VMX_BASIC = 0x480,
	VMX_MISC = 0x485, CR0_FIXED0, CR0_FIXED1, CR4_FIXED0, CR4_FIXED1,
	SECONDARY = 0x48b, EPT_CAP, TRUE_PIN, TRUE_CPU, TRUE_EXIT, TRUE_ENTRY,
	FS_BASE = 0xc0000100, GS_BASE,
};

enum {
	GUEST_ES = 0x800, GUEST_CS = 0x802,
	GUEST_LDTR = 0x80c, GUEST_TR = 0x80e,
	HOST_ES = 0xc00, HOST_CS = 0xc02, HOST_SS = 0xc04, HOST_DS = 0xc06,
	HOST_FS = 0xc08, HOST_GS = 0xc0a, HOST_TR = 0xc0c,
	EXIT_STORE = 0x2006, EXIT_LOAD = 0x2008, ENTRY_LOAD = 0x200a,
	GUEST_EFER = 0x2806, HOST_EFER = 0x2c02,
	EPT_POINTER = 0x201a, GUEST_PHYS = 0x2400, LINK_POINTER = 0x2800,
	PIN_CTLS = 0x4000, CPU_CTLS = 0x4002, EXCEPTIONS = 0x4004,
	PF_MASK = 0x4006, PF_MATCH = 0x4008, CR3_TARGET_COUNT = 0x400a,
	EXIT_STORE_COUNT = 0x400e, EXIT_LOAD_COUNT = 0x4010,
	ENTRY_LOAD_COUNT = 0x4014, ENTRY_EVENT = 0x4016,
	EXIT_CTLS = 0x400c, ENTRY_CTLS = 0x4012, CPU_CTLS2 = 0x401e,
	EXIT_REASON = 0x4402, INSN_LENGTH = 0x440c,
	GUEST_ES_LIMIT = 0x4800, GDTR_LIMIT = 0x4810, IDTR_LIMIT = 0x4812,
	GUEST_ES_ACCESS = 0x4814, INTERRUPTIBILITY = 0x4824, ACTIVITY = 0x4826,
	GUEST_SYSENTER_CS = 0x482a, PREEMPT_TIMER = 0x482e,
	CR0_MASK = 0x6000, CR4_MASK = 0x6002, CR0_SHADOW = 0x6004, CR4_SHADOW = 0x6006,
	HOST_SYSENTER_CS = 0x4c00, EXIT_QUAL = 0x6400,
	GUEST_CR0 = 0x6800, GUEST_CR3 = 0x6802, GUEST_CR4 = 0x6804,
	GUEST_ES_BASE = 0x6806, GUEST_GDTR = 0x6816, GUEST_IDTR = 0x6818,
	GUEST_RSP = 0x681c, PENDING_DEBUG = 0x6822,
	GUEST_SYSENTER_ESP = 0x6824, GUEST_SYSENTER_EIP = 0x6826,
	GUEST_DR7 = 0x681a, GUEST_RIP = 0x681e, GUEST_RFLAGS = 0x6820,
	HOST_CR0 = 0x6c00, HOST_CR3 = 0x6c02, HOST_CR4 = 0x6c04,
	HOST_FS_BASE = 0x6c06, HOST_GS_BASE = 0x6c08, HOST_TR_BASE = 0x6c0a,
	HOST_GDTR = 0x6c0c, HOST_IDTR = 0x6c0e,
	HOST_SYSENTER_ESP = 0x6c10, HOST_SYSENTER_EIP = 0x6c12,
};

#define EXIT_VMCALL 18
#define EXIT_EPT_VIOLATION 48

struct dt_ptr {
	uint16_t limit;
	uint64_t base;
} __attribute__((packed));

extern uint64_t hype_tss_desc[2];
extern int hype_vmx_enter(int resume, struct hype_regs *regs);
static uint8_t tss[104] __attribute__((aligned(16)));

static uint64_t cr4(void)
{
	uint64_t val;

	asm volatile("mov %%cr4,%0" : "=r"(val));
	return val;
}

static const char *probe(void)
{
	uint64_t cap;

	/* Leave firmware-owned feature controls and any existing VMM alone. */
	if ((read_msr(FEATURE_CONTROL) & 5) != 5)
		return "VMX outside SMX must be enabled and locked by firmware";
	if (cr4() & CR4_VMXE)
		return "VMX already active";
	cap = read_msr(VMX_BASIC);
	if (!(cap & BIT(55)) || ((cap >> 50) & 15) != 6 ||
	    ((cap >> 32) & 0x1fff) > PAGE_SIZE)
		return "VMX needs true controls and WB regions";
	if (!(read_msr(TRUE_CPU) & BIT(63)) || !(read_msr(SECONDARY) & BIT(33)))
		return "No EPT support";
	cap = read_msr(EPT_CAP);
	if (!(cap & EPT_WALK4) || !(cap & EPT_WB) || !(cap & INVEPT) ||
	    !(cap & (INVEPT_SINGLE | BIT(26))))
		return "EPT needs four levels, WB and INVEPT";
	return NULL;
}

static int vmwrite(uint64_t field, uint64_t value)
{
	uint8_t failed;

	asm volatile("vmwrite %1,%2; setna %0"
		     : "=qm"(failed) : "r"(value), "r"(field) : "cc", "memory");
	return failed;
}

static uint64_t vmread(uint64_t field)
{
	uint64_t value;
	uint8_t failed;

	asm volatile("vmread %2,%0; setna %1"
		     : "=&r"(value), "=qm"(failed) : "r"(field) : "cc", "memory");
	return failed ? ~0UL : value;
}

static int control(uint64_t field, uint32_t msr, uint32_t wanted)
{
	uint64_t mask = read_msr(msr);

	if (wanted & ~(mask >> 32))
		return 1;
	return vmwrite(field, wanted | (uint32_t)mask);
}

static int setup_vmcs(uint64_t ept, uint64_t host_cr0, uint64_t host_cr4,
		      const struct dt_ptr *gdtr, const struct dt_ptr *idtr)
{
	static const uint16_t zero[] = {
		PF_MASK, PF_MATCH, CR3_TARGET_COUNT, EXIT_STORE_COUNT,
		EXIT_LOAD_COUNT, ENTRY_LOAD_COUNT, ENTRY_EVENT,
		CR0_MASK, CR4_MASK, CR0_SHADOW, CR4_SHADOW,
		GUEST_GDTR, GUEST_IDTR, GDTR_LIMIT, IDTR_LIMIT, GUEST_RSP,
		GUEST_SYSENTER_CS, GUEST_SYSENTER_ESP, GUEST_SYSENTER_EIP,
		INTERRUPTIBILITY, ACTIVITY, PENDING_DEBUG,
	};
	uint64_t host_cr3;
	unsigned int i;

	asm volatile("mov %%cr3,%0" : "=r"(host_cr3));
	/* VMCLEAR does not initialize the fields of the VMCS. */
	for (i = 0; i < sizeof(zero) / sizeof(zero[0]); i++)
		if (vmwrite(zero[i], 0))
			return 1;

	if (control(PIN_CTLS, TRUE_PIN, BIT(0) | BIT(3)) ||
	    control(CPU_CTLS, TRUE_CPU, BIT(31) | BIT(24) | BIT(7)) ||
	    control(CPU_CTLS2, SECONDARY, BIT(1)) ||
	    control(EXIT_CTLS, TRUE_EXIT, BIT(9)) ||
	    control(ENTRY_CTLS, TRUE_ENTRY, BIT(9)) ||
	    vmwrite(EXCEPTIONS, 0xffffffff) ||
	    vmwrite(LINK_POINTER, ~0UL) || vmwrite(EPT_POINTER, ept))
		return 1;

	/* VM exits reload the host state from the VMCS, including TR. */
	if (vmwrite(HOST_CS, FLAT_CS64) || vmwrite(HOST_TR, 0x20) ||
	    vmwrite(HOST_ES, FLAT_DS64) || vmwrite(HOST_SS, FLAT_DS64) ||
	    vmwrite(HOST_DS, FLAT_DS64) || vmwrite(HOST_FS, FLAT_DS64) ||
	    vmwrite(HOST_GS, FLAT_DS64) ||
	    vmwrite(HOST_CR0, host_cr0) || vmwrite(HOST_CR3, host_cr3) ||
	    vmwrite(HOST_CR4, host_cr4) ||
	    vmwrite(HOST_FS_BASE, read_msr(FS_BASE)) ||
	    vmwrite(HOST_GS_BASE, read_msr(GS_BASE)) ||
	    vmwrite(HOST_TR_BASE, (uintptr_t)tss) ||
	    vmwrite(HOST_GDTR, gdtr->base) || vmwrite(HOST_IDTR, idtr->base) ||
	    vmwrite(HOST_SYSENTER_CS, read_msr(0x174)) ||
	    vmwrite(HOST_SYSENTER_ESP, read_msr(0x175)) ||
	    vmwrite(HOST_SYSENTER_EIP, read_msr(0x176)))
		return 1;

	/* Flat long mode. No guest descriptors are fetched by the test. */
	for (i = GUEST_ES; i <= GUEST_TR; i += 2) {
		uint64_t selector = FLAT_DS64, access = 0xc093, limit = 0xffffffff;

		if (i == GUEST_CS) {
			selector = FLAT_CS64;
			access = 0xa09b;
		} else if (i == GUEST_LDTR) {
			selector = limit = 0;
			access = BIT(16);
		} else if (i == GUEST_TR) {
			selector = 0x20;
			access = 0x8b;
			limit = sizeof(tss) - 1;
		}
		if (vmwrite(i, selector) ||
		    vmwrite(GUEST_ES_BASE + i - GUEST_ES, 0) ||
		    vmwrite(GUEST_ES_LIMIT + i - GUEST_ES, limit) ||
		    vmwrite(GUEST_ES_ACCESS + i - GUEST_ES, access))
			return 1;
	}

	return vmwrite(GUEST_CR0, 0x80000031UL | read_msr(CR0_FIXED0)) ||
	       vmwrite(GUEST_CR3, GUEST_CR3_PA) ||
	       vmwrite(GUEST_CR4, CR4_PAE | read_msr(CR4_FIXED0)) ||
	       vmwrite(GUEST_DR7, 0x400) || vmwrite(GUEST_RFLAGS, 2) ||
	       vmwrite(GUEST_RIP, GUEST_CODE);
}

static const char *selftest(struct hype_pages *p)
{
	uint64_t rip;

	if (hype_vmx_enter(0, &p->arch.regs))
		return "VMLAUNCH failed";
	if (vmread(EXIT_REASON) != EXIT_VMCALL || p->arch.regs.rax != GUEST_MAGIC)
		return "VMX guest did not return HYPE";
	rip = vmread(GUEST_RIP);
	if (rip != GUEST_CODE + (hype_intel_call - hype_intel) ||
	    vmread(INSN_LENGTH) != 3 || vmwrite(GUEST_RIP, rip + 3))
		return "Unexpected VMCALL location";
	if (hype_vmx_enter(1, &p->arch.regs))
		return "VMRESUME failed";
	if (vmread(EXIT_REASON) != EXIT_EPT_VIOLATION ||
	    vmread(GUEST_PHYS) != GUEST_HOLE || (vmread(EXIT_QUAL) & 7) != 1)
		return "EPT did not trap the unmapped read";
	return NULL;
}

/* VMX switches the SYSENTER MSRs and FS/GS bases directly. Include
 * the SYSCALL and SWAPGS registers in the entry and exit MSR lists. */
static int setup_msrs(struct hype_pages *p)
{
	static const uint32_t msrs[HYPE_MSR_COUNT] = {
		0xc0000081, 0xc0000082, 0xc0000083, 0xc0000084, 0xc0000102,
	};
	unsigned int i, count = sizeof(msrs) / sizeof(msrs[0]);

	for (i = 0; i < count; i++) {
		p->arch.guest_msr[i].index = p->arch.host_msr[i].index = msrs[i];
		p->arch.host_msr[i].value = read_msr(msrs[i]);
	}
	return (p->arch.legacy && vmwrite(EXCEPTIONS, 0)) ||
	       vmwrite(ENTRY_LOAD, (uintptr_t)p->arch.guest_msr) ||
	       vmwrite(EXIT_STORE, (uintptr_t)p->arch.guest_msr) ||
	       vmwrite(EXIT_LOAD, (uintptr_t)p->arch.host_msr) ||
	       vmwrite(ENTRY_LOAD_COUNT, count) || vmwrite(EXIT_STORE_COUNT, count) ||
	       vmwrite(EXIT_LOAD_COUNT, count) ||
	       vmwrite(HOST_EFER, read_msr(MSR_EFER)) || vmwrite(GUEST_EFER, 0x500) ||
	       control(EXIT_CTLS, TRUE_EXIT, BIT(9) | BIT(20) | BIT(21)) ||
	       control(ENTRY_CTLS, TRUE_ENTRY, BIT(9) | BIT(15)) ||
	       vmwrite(CR4_MASK, CR4_VMXE);
}

static int access_msr(struct hype_pages *p, int write)
{
	uint32_t msr = p->arch.regs.rcx;
	uint64_t value = (p->arch.regs.rdx << 32) | (uint32_t)p->arch.regs.rax;
	uint32_t field = 0;
	unsigned int i;

	switch (msr) {
	case MSR_EFER:
		field = GUEST_EFER;
		value = 0x500 | (value & 0x801);
		break;
	case 0xc0000100: field = GUEST_ES_BASE + 8; break;
	case 0xc0000101: field = GUEST_ES_BASE + 10; break;
	case 0x174: field = GUEST_SYSENTER_CS; break;
	case 0x175: field = GUEST_SYSENTER_ESP; break;
	case 0x176: field = GUEST_SYSENTER_EIP; break;
	}
	if (field) {
		if (write)
			return vmwrite(field, value);
		value = vmread(field);
	} else {
		for (i = 0; i < HYPE_MSR_COUNT && p->arch.guest_msr[i].index != msr; i++)
			;
		if (write) {
			if (i < HYPE_MSR_COUNT)
				p->arch.guest_msr[i].value = value;
			return 0;
		}
		/* Unknown MSRs read as zero and writes are discarded. */
		value = msr == 0x10 ? hype_ticks() : 0;
		if (i < HYPE_MSR_COUNT)
			value = p->arch.guest_msr[i].value;
	}
	p->arch.regs.rax = (uint32_t)value;
	p->arch.regs.rdx = value >> 32;
	return 0;
}

static const char *execute(struct hype_pages *p)
{
	unsigned int i;
	uint64_t reason, rip, len, info;
	unsigned int shift = read_msr(VMX_MISC) & 31;
	uint64_t deadline = hype_ticks() + 20UL * p->arch.khz;

	if (control(PIN_CTLS, TRUE_PIN, BIT(0) | BIT(3) | BIT(6)))
		return "VMX preemption timer unavailable";
	/* VMCLEAR preserves the guest state and resets the launch state. */
	for (i = 0; i < 65536; i++) {
		uint64_t now = hype_ticks();

		if (now >= deadline)
			break;
		if (vmwrite(PREEMPT_TIMER, ((deadline - now) >> shift) | 1))
			return "VMX timer setup failed";
		if (p->arch.legacy) {
			int vector = -1;

			if ((vmread(GUEST_RFLAGS) & 512) && !(vmread(INTERRUPTIBILITY) & 3))
				vector = hype_irq(p);
			if (vmwrite(ENTRY_EVENT, vector < 0 ? 0 : BIT(31) | vector))
				return "VMX interrupt setup failed";
			if (vector >= 0)
				p->halted = 0;
			if (p->halted)
				break;
		}
		if (hype_vmx_enter(i != 0, &p->arch.regs))
			return "VM entry failed";
		reason = vmread(EXIT_REASON);
		rip = vmread(GUEST_RIP);
		len = vmread(INSN_LENGTH);
		info = vmread(EXIT_QUAL);
		p->arch.rip = rip;
		p->arch.rsp = vmread(GUEST_RSP);
		p->arch.flags = vmread(GUEST_RFLAGS);
		p->arch.cr3 = vmread(GUEST_CR3);
		p->reason = reason;
		p->info = reason == EXIT_EPT_VIOLATION ? vmread(GUEST_PHYS) : info;
		p->exits++;
		switch (reason) {
		case 52: /* preemption timer */
			p->preempted = 1;
			return NULL;
		case EXIT_EPT_VIOLATION:
			if ((info & 4) || !(len = hype_mmio(p, p->info, info & 2)))
				return "Unhandled VMX memory access";
			break;
		case 10: /* CPUID */
			hype_cpuid(p);
			break;
		case 31: /* RDMSR */
		case 32: /* WRMSR */
			if (access_msr(p, reason == 32))
				return "VMX MSR write failed";
			break;
		case 12: /* HLT */
			if (p->arch.legacy && (p->arch.flags & 512)) {
				if (vmwrite(INTERRUPTIBILITY, 0))
					return "VMX interrupt shadow failed";
				p->halted = 1;
				break;
			}
			if (p->arch.regs.rax != GUEST_MAGIC)
				return "Guest halted";
			p->channel_call = p->arch.regs.rdx >= HYPE_PEER;
			if (len != 1 || vmwrite(GUEST_RIP, rip + 1))
				return "Invalid guest HLT";
			return NULL;
		case 30: /* I/O instruction */
			if (p->arch.legacy && (info >> 16) == 0x3d4 && (info & 0x3f) == 1)
				break;
			if (info & 0x37) /* size, string or REP */
				return "Unsupported VMX port operation";
			switch (hype_io(p, info >> 16, info & 8)) {
			case IO_WAIT: return NULL;
			case IO_ERROR: return "Unsupported port";
			case IO_DONE: break;
			}
			break;
		default:
			printk("VMX exit %lx rip %lx info %lx\n", reason, rip, info);
			return "Unexpected VMX exit";
		}
		if (!len || len > 15 || vmwrite(GUEST_RIP, rip + len))
			return "Invalid VMX instruction length";
		if (p->kick)
			return NULL;
	}
	p->preempted = 1;
	return NULL;
}

static int invalidate(uint64_t ept)
{
	int single = !!(read_msr(EPT_CAP) & INVEPT_SINGLE);
	uint64_t desc[2] = { single ? ept : 0, 0 };
	uint64_t type = single ? 1 : 2;
	uint8_t failed;

	asm volatile("invept %1,%2; setna %0"
		     : "=qm"(failed) : "m"(desc), "r"(type) : "memory", "cc");
	return failed;
}

static const char *run(struct hype_pages *p)
{
	uint64_t vmxon = (uintptr_t)p->arch.host, vmcs = (uintptr_t)p->arch.control;
	uint64_t ept = (uintptr_t)p->arch.root | (3 << 3) | 6;
	uint64_t old0, old4 = cr4(), new0, new4;
	uint64_t base = (uintptr_t)tss;
	struct dt_ptr gdtr, idtr;
	const char *error;
	uint8_t failed;

	asm volatile("sgdt %0; sidt %1; mov %%cr0,%2"
		     : "=m"(gdtr), "=m"(idtr), "=r"(old0));
	new0 = old0 | read_msr(CR0_FIXED0);
	new4 = old4 | CR4_VMXE | read_msr(CR4_FIXED0);
	if ((new0 & ~read_msr(CR0_FIXED1)) || (new4 & ~read_msr(CR4_FIXED1)))
		return "Incompatible VMX control registers";
	if (gdtr.base + 0x20 != (uintptr_t)hype_tss_desc)
		return "Unexpected firmware GDT";

	/* VM exit installs a busy 64-bit TSS. Keep its descriptor valid. */
	hype_tss_desc[0] = (sizeof(tss) - 1) | ((base & 0xffffff) << 16) |
		(0x8bUL << 40) | ((base & 0xff000000) << 32);
	hype_tss_desc[1] = base >> 32;
	p->arch.host[0] = read_msr(VMX_BASIC) & 0x7fffffff;
	if (!p->initialized)
		p->arch.control[0] = p->arch.host[0];

	asm volatile("mov %0,%%cr0; mov %1,%%cr4"
		     :: "r"(new0), "r"(new4) : "memory");
	asm volatile("vmxon %1; setna %0" : "=qm"(failed) : "m"(vmxon) : "memory", "cc");
	error = "VMXON failed";
	if (failed)
		goto restore;
	asm volatile("vmclear %1; setna %0" : "=qm"(failed) : "m"(vmcs) : "memory", "cc");
	error = "VMCLEAR failed";
	if (failed)
		goto off;
	asm volatile("vmptrld %1; setna %0" : "=qm"(failed) : "m"(vmcs) : "memory", "cc");
	error = "VMPTRLD failed";
	if (failed)
		goto off;
	if (!p->initialized &&
	    (setup_vmcs(ept, new0, new4, &gdtr, &idtr) ||
	     (p->arch.entry && (setup_msrs(p) || vmwrite(GUEST_RIP, p->arch.entry)))))
		error = "VMCS setup failed";
	else if (invalidate(ept))
		error = "INVEPT failed";
	else {
		p->initialized = 1;
		error = p->arch.entry ? execute(p) : selftest(p);
	}
	if (invalidate(ept))
		error = "INVEPT failed";
	asm volatile("vmclear %1; setna %0" : "=qm"(failed) : "m"(vmcs) : "memory", "cc");
	if (failed)
		error = "VMCLEAR failed";
off:
	asm volatile("vmxoff" ::: "memory", "cc");
restore:
	/* VM exits set both descriptor table limits to 0xffff. */
	asm volatile("lgdt %0; lidt %1; mov %2,%%cr4; mov %3,%%cr0"
		     :: "m"(gdtr), "m"(idtr), "r"(old4), "r"(old0) : "memory");
	return error;
}

const struct hype_backend hype_vmx = {
	.name = "intel-vmx", .probe = probe, .run = run,
	.pending_irq = hype_pending_irq, .pin_service = hype_pin_service,
	.service_run = hype_service_run, .revoke_page = hype_revoke_page,
	.code = hype_intel, .end = hype_intel_end,
};
