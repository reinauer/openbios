/* Small cooperative guests for the non-PC backends. See COPYING. */
#ifndef HYPE_NATIVE_H
#define HYPE_NATIVE_H
#define TEST_PC 0x10000
#define TEST_DATA 0x12000
#define TEST_HOLE 0x20000
#define TEST_CALL 1
#define TEST_FAULT 2
#ifndef __ASSEMBLER__
/* Offsets 0..31 hold the exit record. The remainder saves the guest
 * ABI at a cooperative call boundary. No asynchronous guest exits. */
struct hype_arch {
	unsigned long pc, value, cause, address;
	unsigned long saved[32];
};
extern const unsigned char native_guest[], native_call[], native_fault[], native_end[];
extern const char native_name[];
const char *native_probe(void);
int native_enter(struct hype_arch *state, unsigned long ram, unsigned long bytes);
#endif
#endif
