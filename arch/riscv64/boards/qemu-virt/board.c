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
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/heap.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define QEMU_VIRT_UART_BASE    0x10000000UL
#define QEMU_VIRT_CLINT_MTIME  0x0200bff8UL
#define QEMU_VIRT_TEST_BASE    0x00100000UL
#define QEMU_VIRT_TIMEBASE_HZ  10000000ULL
#define UART_THR               0x00
#define UART_LSR               0x05
#define UART_LSR_THRE          0x20

#define SIFIVE_TEST_FINISHER_PASS  0x5555U
#define SIFIVE_TEST_FINISHER_RESET 0x7777U

#define FIRMWARE_HEAP_SIZE     (12 * 1024 * 1024)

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

void board_heap_init(void)
{
	uintptr_t heap_start = ((uintptr_t)&_end + 0xfffUL) & ~0xfffUL;

	heap_add_region((void *)heap_start, FIRMWARE_HEAP_SIZE);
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

unsigned long long board_get_msecs(void)
{
	unsigned long long ticks = *(volatile u64 *)QEMU_VIRT_CLINT_MTIME;

	return ticks / (QEMU_VIRT_TIMEBASE_HZ / 1000ULL);
}

void board_init(struct sys_info *info)
{
#ifdef CONFIG_COREBOOT
	coreboot_dt_init(info);
#else
	(void)info;
#endif
	fword("qemu-virt-probe-devices");
}
