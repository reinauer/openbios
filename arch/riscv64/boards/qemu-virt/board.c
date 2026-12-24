/*
 * QEMU RISC-V virt board support (and coreboot payload handoff)
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "asm/io.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define QEMU_VIRT_RAM_BASE     0x80000000UL
#define QEMU_VIRT_UART_BASE    0x10000000UL
#define QEMU_VIRT_CLINT_MTIME  0x0200bff8UL
#define QEMU_VIRT_TEST_BASE    0x00100000UL
#define QEMU_VIRT_TIMEBASE_HZ  10000000ULL
#define UART_THR               0x00
#define UART_LSR               0x05
#define UART_LSR_THRE          0x20

#define SIFIVE_TEST_FINISHER_PASS  0x5555U
#define SIFIVE_TEST_FINISHER_RESET 0x7777U

static int early_uart_putchar(int c)
{
	volatile u8 *uart = (volatile u8 *)QEMU_VIRT_UART_BASE;

	if (c == '\n')
		early_uart_putchar('\r');
	while (!(uart[UART_LSR] & UART_LSR_THRE))
		;
	uart[UART_THR] = (u8)c;
	return c;
}

static struct _console_ops early_console_ops = {
	.putchar = early_uart_putchar,
};

void board_early_console_init(void)
{
#ifdef CONFIG_DEBUG_CONSOLE
	init_console(early_console_ops);
#endif
}

/* The DTB address is always passed in a1 */
unsigned long board_find_dtb(void)
{
	return 0;
}

void board_memmap_init(struct sys_info *info)
{
	memmap_add(info, QEMU_VIRT_RAM_BASE, 128 * 1024 * 1024, MEMRANGE_RAM);
}

void board_power_off(void)
{
	*(volatile u32 *)QEMU_VIRT_TEST_BASE = SIFIVE_TEST_FINISHER_PASS;
	for (;;)
		__asm__ __volatile__("wfi");
}

void board_reset_all(void)
{
	*(volatile u32 *)QEMU_VIRT_TEST_BASE = SIFIVE_TEST_FINISHER_RESET;
	for (;;)
		__asm__ __volatile__("wfi");
}

const unsigned long board_timebase = QEMU_VIRT_TIMEBASE_HZ;

unsigned long long board_get_msecs(void)
{
	unsigned long long ticks = *(volatile u64 *)QEMU_VIRT_CLINT_MTIME;

	return ticks / (QEMU_VIRT_TIMEBASE_HZ / 1000ULL);
}

/* ( virt devaddr size -- ) Order memory and device accesses */
static void dma_sync(void)
{
	POP();
	POP();
	POP();
	__asm__ __volatile__("fence iorw, iorw" ::: "memory");
}

void board_init(struct sys_info *info)
{
	PUSH_xt(bind_noname_func(dma_sync));
	feval("to (dma-sync)");

#ifdef CONFIG_COREBOOT
	coreboot_dt_init(info);
#else
	(void)info;
#endif
	fword("qemu-virt-probe-devices");
	riscv64_identify_cpu();
}
