/*
 * Functions shared by the files of the ARM64 port
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_ARM64_ARCH
#define _H_ARM64_ARCH

struct sys_info;

static inline unsigned long arm64_current_el(void)
{
	unsigned long el;

	__asm__("mrs %0, CurrentEL" : "=r"(el));
	return (el >> 2) & 3;
}

/* Is PSCI called with smc or with hvc? Provided by the board. */
int arm64_psci_smc(void);

/* mmu.c */
#define ARM64_MAPPED_END	(1UL << 40)
void arm64_flush_dcache(const struct sys_info *info);
void arm64_sync_icache(char *start, char *stop);

/* mmu_switch.S */
void arm64_start_program(unsigned long arg, unsigned long entry);

#endif /* _H_ARM64_ARCH */
