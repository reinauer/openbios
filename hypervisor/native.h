/* Native guests for the non-PC backends. See COPYING. */
#ifndef HYPE_NATIVE_H
#define HYPE_NATIVE_H
#define TEST_PC 0x10000
#define TEST_DATA 0x12000
#define TEST_HOLE 0x20000
#define TEST_CALL 1
#define TEST_FAULT 2
#define TIMER_EXIT 3
#ifndef __ASSEMBLER__
struct hype_pages;
/* The first four words form the common exit record. Entry assembly
 * defines the register layout after it. */
struct hype_arch {
	unsigned long pc, value, cause, address;
#ifdef CONFIG_SPARC64
	/* Asynchronous exits include all eight live register windows. */
	unsigned long saved[256];
#else
	unsigned long saved[128];
#endif
	unsigned long timed, deadline;
	struct hype_pages *linux_guest;
#ifdef CONFIG_RISCV64
	uint32_t priority, threshold, enable, claimed;
#elif defined(CONFIG_ARM64)
	uint32_t enabled[2], active, dist, cpu, uart[16];
#endif
};
#ifdef CONFIG_SPARC64
int sun4v_preemptible(void);
int sun4v_real_tlb(void);
#endif
void native_linux_init(struct hype_pages *p, unsigned long dtb);
const char *native_linux_exit(struct hype_pages *p, int exit);
void hype_linux_load(struct hype_pages *p);
extern const unsigned char native_guest[], native_call[], native_fault[], native_end[];
extern const char native_name[];
const char *native_probe(void);
int native_enter(struct hype_arch *state, unsigned long ram, unsigned long bytes);
#endif
#endif
