/*
 * Calls to the Power State Coordination Interface (Arm DEN 0022)
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_ARM64_PSCI
#define _H_ARM64_PSCI

#define PSCI_SYSTEM_OFF		0x84000008UL
#define PSCI_SYSTEM_RESET	0x84000009UL

/* The secure firmware implements it, or with hvc the hypervisor */
static inline void psci_call(int smc, unsigned long fn)
{
	register unsigned long x0 __asm__("x0") = fn;

	if (smc)
		__asm__ __volatile__("smc #0" : "+r"(x0) ::
				     "x1", "x2", "x3", "memory");
	else
		__asm__ __volatile__("hvc #0" : "+r"(x0) ::
				     "x1", "x2", "x3", "memory");
}

#endif /* _H_ARM64_PSCI */
