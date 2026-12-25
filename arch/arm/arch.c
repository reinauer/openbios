/*
 * ARM 32-bit (ARMv7-A) support for the shared startup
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
#include "../../kernel/vtf_image.h"

static unsigned long long arm_msecs(void)
{
	u32 lo, hi, freq;

	__asm__ __volatile__("mrrc p15, 0, %0, %1, c14" : "=r"(lo), "=r"(hi));
	__asm__ __volatile__("mrc p15, 0, %0, c14, c0, 0" : "=r"(freq));
	if (freq < 1000)
		return 0;
	return (((u64)hi << 32) | lo) / (freq / 1000);
}

static void arm_sync_icache(char *start, char *stop)
{
	(void)start;
	(void)stop;
	__asm__ __volatile__("dsb\n\tmcr p15, 0, %0, c7, c5, 0\n\tdsb\n\tisb"
			     :: "r"(0) : "memory");
}

void arm_exception(int vector, unsigned long pc);
void arm_exception(int vector, unsigned long pc)
{
	unsigned long far, fsr;

	if (vector == 3) {
		__asm__("mrc p15, 0, %0, c6, c0, 2" : "=r"(far));
		__asm__("mrc p15, 0, %0, c5, c0, 1" : "=r"(fsr));
	} else {
		__asm__("mrc p15, 0, %0, c6, c0, 0" : "=r"(far));
		__asm__("mrc p15, 0, %0, c5, c0, 0" : "=r"(fsr));
	}
	printk("\nUnexpected %s @ %08lx - Halting\n",
	       vector == 1 ? "undefined instruction" :
	       vector == 3 ? "prefetch abort" : "data abort", pc);
	if (vector == 1)
		far = 0;
	else
		printk("far: %08lx fsr: %08lx\n", far, fsr);
	vtf_dump_state(far, pc, 0);
}

void arch_memory_init(struct sys_info *info, void *used_end)
{
}

/* Linux boot protocol: r0 = 0, r1 = machine type (none), r2 = DTB */
void arch_start_program(uintptr_t entry)
{
	((void (*)(unsigned long, unsigned long, unsigned long))entry)
		(0, ~0UL, boot_arg);
}

void arch_halt(void)
{
	__asm__ __volatile__("cpsid if");
	for (;;)
		__asm__ __volatile__("wfi");
}

const struct arch_hooks arch_hooks = {
	.msecs = arm_msecs,
	.power_off = board_power_off,
	.reset = board_reset_all,
	.sync_icache = arm_sync_icache,
};
