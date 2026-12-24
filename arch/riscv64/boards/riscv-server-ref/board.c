/*
 * QEMU RISC-V Server Platform Reference Board (riscv-server-ref) support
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
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/heap.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define RVSP_UART_BASE       0x10000000UL
#define RVSP_ACLINT_MTIME    0x02007ff8UL
#define RVSP_SYSCON_BASE     0x00100000UL
#define RVSP_IOMMU_DDTP      0x00102010UL
#define RVSP_IOMMU_DDTP_BARE 1ULL
#define RVSP_TIMEBASE_HZ     1000000000ULL
#define UART_THR             0x00
#define UART_LSR             0x05
#define UART_LSR_THRE        0x20

#define RVSP_SYSCON_REBOOT   0x01U
#define RVSP_SYSCON_POWEROFF 0x02U

#define FIRMWARE_HEAP_SIZE   (12 * 1024 * 1024)

static int early_uart_putchar(int c)
{
	volatile u8 *uart = (volatile u8 *)RVSP_UART_BASE;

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
	*(volatile u32 *)RVSP_SYSCON_BASE = RVSP_SYSCON_POWEROFF;
	for (;;)
		__asm__ __volatile__("wfi");
}

void board_reset_all(void)
{
	*(volatile u32 *)RVSP_SYSCON_BASE = RVSP_SYSCON_REBOOT;
	for (;;)
		__asm__ __volatile__("wfi");
}

unsigned long long board_get_msecs(void)
{
	unsigned long long ticks = *(volatile u64 *)RVSP_ACLINT_MTIME;

	return ticks / (RVSP_TIMEBASE_HZ / 1000ULL);
}

void board_init(struct sys_info *info)
{
	/* Put RISC-V IOMMU into Bare (identity passthrough) mode for PCIe DMA */
	*(volatile u64 *)RVSP_IOMMU_DDTP = RVSP_IOMMU_DDTP_BARE;

	(void)info;
	fword("riscv-server-ref-probe-devices");
}
