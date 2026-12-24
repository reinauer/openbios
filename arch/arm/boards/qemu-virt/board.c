/*
 * QEMU ARM 32-bit virt board support (and coreboot payload handoff)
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
#include "libopenbios/fdt.h"
#include "libopenbios/heap.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define QEMU_VIRT_RAM_BASE     0x40000000UL
#define QEMU_VIRT_PL011_BASE   0x09000000UL
#define PL011_DR               0x00
#define PL011_FR               0x18
#define PL011_FR_TXFF          (1U << 5)

#define PSCI_SYSTEM_OFF        0x84000008UL
#define PSCI_SYSTEM_RESET      0x84000009UL

#define FIRMWARE_HEAP_SIZE     (12 * 1024 * 1024)

static int early_pl011_putchar(int c)
{
	volatile u32 *dr = (volatile u32 *)(QEMU_VIRT_PL011_BASE + PL011_DR);
	volatile u32 *fr = (volatile u32 *)(QEMU_VIRT_PL011_BASE + PL011_FR);

	if (c == '\n')
		early_pl011_putchar('\r');
	while (*fr & PL011_FR_TXFF)
		;
	*dr = (u32)(c & 0xff);
	return c;
}

static struct _console_ops early_console_ops = {
	.putchar = early_pl011_putchar,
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

/*
 * QEMU passes the DTB address in a register only to Linux-style images. For
 * an ELF like this one the registers are 0 and the DTB is at the start of RAM.
 */
unsigned long board_find_dtb(void)
{
	return fdt_valid((const void *)QEMU_VIRT_RAM_BASE) ? QEMU_VIRT_RAM_BASE : 0;
}

static void psci_call(unsigned long fn)
{
	register unsigned long r0 __asm__("r0") = fn;

	__asm__ __volatile__(".arch_extension virt\n\thvc #0"
			     : "+r"(r0) :: "memory");
}

void board_power_off(void)
{
	psci_call(PSCI_SYSTEM_OFF);
	for (;;)
		__asm__ __volatile__("wfe");
}

void board_reset_all(void)
{
	psci_call(PSCI_SYSTEM_RESET);
	for (;;)
		__asm__ __volatile__("wfe");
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
