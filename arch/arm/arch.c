/*
 * ARM 32-bit (ARMv7-A) core OpenBIOS runtime
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <stdarg.h>
#include "config.h"
#include "asm/types.h"
#include "asm/io.h"
#include "dict.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "libc/stdlib.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/heap.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/openbios.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

unsigned long virt_offset;
unsigned long arm_boot_arg;

struct context * volatile __context;

void collect_multiboot_info(struct sys_info *info);
void __divide_error(void);

void __divide_error(void)
{
	printk("panic: division by zero\n");
	for (;;)
		__asm__ __volatile__("wfe");
}

int printk(const char *fmt, ...)
{
	char *p, buf[512];
	va_list args;
	int i;

	va_start(args, fmt);
	i = vsnprintf(buf, sizeof(buf), fmt, args);
	va_end(args);

	for (p = buf; *p; p++)
		putchar(*p);
	return i;
}

void *malloc(size_t size)
{
	return heap_alloc(size);
}

void *realloc(void *ptr, size_t size)
{
	return heap_realloc(ptr, size);
}

void free(void *ptr)
{
	heap_free(ptr);
}

void exception(cell no)
{
	printk("Forth exception: " FMT_cell "\n", no);
}

static void arm_get_msecs(void)
{
	u32 lo, hi, freq;
	u64 ticks;

	__asm__ __volatile__("mrrc p15, 0, %0, %1, c14" : "=r"(lo), "=r"(hi));
	__asm__ __volatile__("mrc p15, 0, %0, c14, c0, 0" : "=r"(freq));
	ticks = ((u64)hi << 32) | lo;
	if (freq >= 1000)
		PUSH((ucell)(ticks / (freq / 1000)));
	else
		PUSH(0);
}

int arch_init_program(void)
{
	return 0;
}

unsigned int start_elf(void)
{
	ucell entry;
	void (*fn)(unsigned long, unsigned long, unsigned long);

	feval("saved-program-state >sps.entry @");
	entry = POP();
	if (!entry)
		return 0;

	__asm__ __volatile__("dsb\n\tmcr p15, 0, %0, c7, c5, 0\n\tdsb\n\tisb"
			     :: "r"(0) : "memory");
	fn = (void (*)(unsigned long, unsigned long, unsigned long))(uintptr_t)entry;
	fn(0, ~0UL, arm_boot_arg);
	return 0;
}

static void arch_boot(void)
{
}

static void arch_init(void)
{
	openbios_init();
	modules_init();
	bind_func("(arm-msecs)", arm_get_msecs);
	bind_func("(arch-power-off)", board_power_off);
	bind_func("(arch-reset-all)", board_reset_all);
	feval("['] (arch-power-off) to power-off");
	feval("['] (arch-reset-all) to reset-all");
	bind_func("platform-boot", arch_boot);
	board_init(&sys_info);
	device_end();
}

int openbios(void)
{
	board_early_console_init();
	board_heap_init();

	memset(&sys_info, 0, sizeof(sys_info));
	sys_info.boot_arg = arm_boot_arg;

	collect_multiboot_info(&sys_info);
#ifdef CONFIG_COREBOOT
	collect_coreboot_info(&sys_info);
#endif

	dict = (unsigned char *)sys_info.dict_start;
	dicthead = (cell)sys_info.dict_end;
	last = sys_info.dict_last;
	dictlimit = sys_info.dict_limit;

	forth_init();
	heap_bind_forth();

	PUSH_xt(bind_noname_func(arch_init));
	fword("PREPOST-initializer");

	PC = (ucell)findword("initialize-of");
	if (!PC) {
		printk("panic: no dictionary entry point.\n");
		return -1;
	}

	enterforth((xt_t)PC);
	return 0;
}
