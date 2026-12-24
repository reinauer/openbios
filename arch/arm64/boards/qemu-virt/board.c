/*
 * QEMU ARM64 virt board support (and coreboot payload handoff)
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "asm/io.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/fdt.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"

#define QEMU_VIRT_RAM_BASE     0x40000000UL
#define QEMU_VIRT_PL011_BASE   0x09000000UL
#define PL011_DR               0x00
#define PL011_FR               0x18
#define PL011_FR_TXFF          (1U << 5)

#define PSCI_SYSTEM_OFF        0x84000008UL
#define PSCI_SYSTEM_RESET      0x84000009UL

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

/*
 * QEMU passes the DTB address in a register only to Linux-style images. For
 * an ELF like this one the registers are 0 and the DTB is at the start of RAM.
 */
unsigned long board_find_dtb(void)
{
	return fdt_valid((const void *)QEMU_VIRT_RAM_BASE) ? QEMU_VIRT_RAM_BASE : 0;
}

void board_memmap_init(struct sys_info *info)
{
	memmap_add(info, QEMU_VIRT_RAM_BASE, 128 * 1024 * 1024, MEMRANGE_RAM);
}

/*
 * The secure firmware or the hypervisor implements PSCI, and the instruction
 * that calls it depends on that. The device tree tells which one. Without a
 * device tree, code at EL2 has only secure firmware above it.
 */
static void psci_call(unsigned long fn)
{
	register unsigned long x0 __asm__("x0");
	const void *dtb = (const void *)(uintptr_t)sys_info.boot_arg;
	const char *method;
	unsigned long el;
	u32 len;
	int smc;

	__asm__ __volatile__("mrs %0, CurrentEL" : "=r"(el));
	smc = (el >> 2) == 2;
	method = fdt_get_prop(dtb, "arm,psci-1.0", "method", &len);
	if (!method)
		method = fdt_get_prop(dtb, "arm,psci-0.2", "method", &len);
	if (method && len == 4)
		smc = !memcmp(method, "smc", 4);

	x0 = fn;
	if (smc)
		__asm__ __volatile__("smc #0" : "+r"(x0) ::
				     "x1", "x2", "x3", "memory");
	else
		__asm__ __volatile__("hvc #0" : "+r"(x0) ::
				     "x1", "x2", "x3", "memory");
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

/* ( virt devaddr size -- ) Order memory and device accesses */
static void dma_sync(void)
{
	POP();
	POP();
	POP();
	__asm__ __volatile__("dsb sy" ::: "memory");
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
}
