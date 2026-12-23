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
#define DEFAULT_RAM_SIZE     (128ULL * 1024 * 1024)

/* Minimal big-endian FDT parser to read /memory reg size passed in a1 */
#define FDT_MAGIC            0xd00dfeedU
#define FDT_BEGIN_NODE       1U
#define FDT_END_NODE         2U
#define FDT_PROP             3U
#define FDT_NOP              4U
#define FDT_END              9U

static u32 be32_load(const u8 *p)
{
	return ((u32)p[0] << 24) | ((u32)p[1] << 16) |
	       ((u32)p[2] << 8)  | (u32)p[3];
}

static u64 fdt_find_ram_size(const void *dtb)
{
	const u8 *base = (const u8 *)dtb;
	u32 totalsize, off_struct, off_strings, pos;
	int depth = 0, in_memory = 0;

	if (!base || be32_load(base) != FDT_MAGIC)
		return DEFAULT_RAM_SIZE;

	totalsize   = be32_load(base + 4);
	off_struct  = be32_load(base + 8);
	off_strings = be32_load(base + 12);
	if (totalsize < 40 || off_struct >= totalsize || off_strings >= totalsize)
		return DEFAULT_RAM_SIZE;

	pos = off_struct;
	while (pos + 4 <= totalsize) {
		u32 tok = be32_load(base + pos);
		pos += 4;
		if (tok == FDT_BEGIN_NODE) {
			const char *name = (const char *)(base + pos);
			size_t nlen = strlen(name);
			depth++;
			if (depth == 2 && strncmp(name, "memory", 6) == 0 &&
			    (name[6] == '\0' || name[6] == '@'))
				in_memory = 1;
			pos = (pos + (u32)nlen + 1 + 3) & ~3U;
		} else if (tok == FDT_END_NODE) {
			if (depth == 2)
				in_memory = 0;
			depth--;
		} else if (tok == FDT_PROP) {
			u32 len, nameoff;
			const char *pname;
			if (pos + 8 > totalsize)
				break;
			len     = be32_load(base + pos);
			nameoff = be32_load(base + pos + 4);
			pos += 8;
			if (pos + len > totalsize)
				break;
			pname = (const char *)(base + off_strings + nameoff);
			if (in_memory && strcmp(pname, "reg") == 0 && len >= 16) {
				u64 sz_hi = be32_load(base + pos + 8);
				u64 sz_lo = be32_load(base + pos + 12);
				u64 sz = (sz_hi << 32) | sz_lo;
				if (sz)
					return sz;
			}
			pos = (pos + len + 3) & ~3U;
		} else if (tok == FDT_NOP) {
			continue;
		} else if (tok == FDT_END) {
			break;
		} else {
			break;
		}
	}
	return DEFAULT_RAM_SIZE;
}

static u64 rvsp_ram_size = DEFAULT_RAM_SIZE;

static void rvsp_get_ram_size(void)
{
	PUSH((ucell)(rvsp_ram_size & 0xffffffffULL));
	PUSH((ucell)(rvsp_ram_size >> 32));
}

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

	if (info && info->boot_arg)
		rvsp_ram_size = fdt_find_ram_size((const void *)(uintptr_t)info->boot_arg);

	bind_func("(rvsp-ram-size)", rvsp_get_ram_size);
	fword("riscv-server-ref-probe-devices");
}
