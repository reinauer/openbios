/* x86 private CPU state. See COPYING. */
#define MSR_EFER	0xc0000080
#define CR4_PAE		(1UL << 5)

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

struct hype_arch {
	uint64_t root[512], pdpt[512], pd[512], pt[512];
	uint64_t guest_root[512], guest_pdpt[512], guest_pd[512];
	uint8_t code[PAGE_SIZE];
	uint64_t data[512];
	uint64_t control[512], host[512], extra[512];
	struct hype_regs regs;
	struct hype_msr guest_msr[HYPE_MSR_COUNT], host_msr[HYPE_MSR_COUNT];
	uint64_t entry;
	uint64_t rip, rsp, flags, cr3;
	uint32_t khz;
	int legacy;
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
	uint8_t fx[512] __attribute__((aligned(16)));
};
