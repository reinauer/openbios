/*
 * RISC-V 64-bit core OpenBIOS runtime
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
#include "../../kernel/vtf_image.h"

unsigned long virt_offset;
unsigned long riscv64_boot_hartid;
unsigned long riscv64_boot_arg;

void riscv64_trap_handler(unsigned long mcause, unsigned long mepc,
			  unsigned long mtval, unsigned long ra);
void riscv64_trap_handler(unsigned long mcause, unsigned long mepc,
			  unsigned long mtval, unsigned long ra)
{
	printk("\nRISC-V trap: mcause=0x%lx mepc=0x%lx mtval=0x%lx ra=0x%lx\n",
	       mcause, mepc, mtval, ra);
	vtf_dump_state(mtval, mepc, ra);
	board_power_off();
}

struct context * volatile __context;

void collect_multiboot_info(struct sys_info *info);
void __divide_error(void);

void __divide_error(void)
{
	printk("panic: division by zero\n");
	for (;;)
		__asm__ __volatile__("wfi");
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

static void riscv64_get_msecs(void)
{
	PUSH((ucell)board_get_msecs());
}

int arch_init_program(void)
{
	return 0;
}

unsigned int start_elf(void)
{
	ucell entry;
	void (*fn)(unsigned long, unsigned long);

	feval("saved-program-state >sps.entry @");
	entry = POP();
	if (!entry)
		return 0;

	__asm__ __volatile__("fence.i" ::: "memory");
	fn = (void (*)(unsigned long, unsigned long))(uintptr_t)entry;
	fn(riscv64_boot_hartid, riscv64_boot_arg);
	return 0;
}

static void arch_boot(void)
{
}

static void arch_init(void)
{
	openbios_init();
	modules_init();
	bind_func("(riscv-msecs)", riscv64_get_msecs);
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
	sys_info.boot_arg = riscv64_boot_arg;

	collect_multiboot_info(&sys_info);
#ifdef CONFIG_COREBOOT
	collect_coreboot_info(&sys_info);
#endif

	PC = load_dictionary((const char *)sys_info.dict_start,
			     (ucell)((uintptr_t)sys_info.dict_end -
				     (uintptr_t)sys_info.dict_start));
	if (!PC) {
		printk("panic: no dictionary entry point.\n");
		return -1;
	}

	forth_init();
	heap_bind_forth();

	PUSH_xt(bind_noname_func(arch_init));
	fword("PREPOST-initializer");

	enterforth((xt_t)PC);
	return 0;
}
