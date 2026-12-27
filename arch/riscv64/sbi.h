/*
 * Calls to the Supervisor Binary Interface (RISC-V SBI specification 2.0)
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_RISCV64_SBI
#define _H_RISCV64_SBI

#define SBI_EXT_BASE		0x10
#define SBI_GET_MVENDORID	4
#define SBI_GET_MARCHID		5
#define SBI_GET_MIMPID		6

#define SBI_EXT_TIME		0x54494d45	/* "TIME" */
#define SBI_SET_TIMER		0

#define SBI_EXT_SRST		0x53525354	/* "SRST" */
#define SBI_SYSTEM_RESET	0
#define SBI_SHUTDOWN		0
#define SBI_COLD_REBOOT		1

#define SBI_LEGACY_SHUTDOWN	8

/* Returns the error code */
static inline long sbi_call(long ext, long fn, unsigned long arg0,
			    unsigned long arg1, unsigned long *value)
{
	register unsigned long a0 __asm__("a0") = arg0;
	register unsigned long a1 __asm__("a1") = arg1;
	register long a6 __asm__("a6") = fn;
	register long a7 __asm__("a7") = ext;

	__asm__ __volatile__("ecall" : "+r"(a0), "+r"(a1) :
			     "r"(a6), "r"(a7) : "memory");
	if (value)
		*value = a1;
	return a0;
}

/* Returns only if it failed */
static inline void sbi_reset(unsigned long type)
{
	sbi_call(SBI_EXT_SRST, SBI_SYSTEM_RESET, type, 0, 0);
	if (type == SBI_SHUTDOWN)	/* firmware without that extension */
		sbi_call(SBI_LEGACY_SHUTDOWN, 0, 0, 0, 0);
}

#endif /* _H_RISCV64_SBI */
