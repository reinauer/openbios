/*
 * ARM64 (AArch64) support for the shared startup
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "libopenbios/arch.h"
#include "libopenbios/startup.h"

static unsigned long long arm64_msecs(void)
{
	unsigned long ticks, freq;

	__asm__ __volatile__("mrs %0, cntpct_el0" : "=r"(ticks));
	__asm__ __volatile__("mrs %0, cntfrq_el0" : "=r"(freq));
	if (freq < 1000)
		return 0;
	return ticks / (freq / 1000);
}

static void arm64_sync_icache(char *start, char *stop)
{
	(void)start;
	(void)stop;
	__asm__ __volatile__("dsb sy\n\tic iallu\n\tdsb sy\n\tisb"
			     ::: "memory");
}

/* Linux boot protocol: x0 = DTB, x1 to x3 = 0 */
void arch_start_program(uintptr_t entry)
{
	((void (*)(unsigned long, unsigned long, unsigned long,
		   unsigned long))entry)(boot_arg, 0, 0, 0);
}

const struct arch_hooks arch_hooks = {
	.msecs = arm64_msecs,
	.power_off = board_power_off,
	.reset = board_reset_all,
	.sync_icache = arm64_sync_icache,
};
