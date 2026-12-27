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
/* The first four words form the common exit record. Entry assembly
 * defines the register layout after it. */
struct hype_arch {
	unsigned long pc, value, cause, address;
	unsigned long saved[128];
	unsigned long timed, deadline;
};
extern const unsigned char native_guest[], native_call[], native_fault[], native_end[];
extern const char native_name[];
const char *native_probe(void);
int native_enter(struct hype_arch *state, unsigned long ram, unsigned long bytes);
#endif
#endif
