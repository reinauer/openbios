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
#include "arch.h"
#include "psci.h"

#define QEMU_VIRT_RAM_BASE     0x40000000UL
#define QEMU_VIRT_PL011_BASE   0x09000000UL
#define PL011_DR               0x00
#define PL011_FR               0x18
#define PL011_FR_TXFF          (1U << 5)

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
 *
 * With secure firmware, QEMU leaves PSCI to that and does not describe it in
 * the DTB. coreboot adds it only for FIT images.
 */
unsigned long board_find_dtb(void)
{
	static const void *dtb;
	void *copy;
	u32 len;

	if (dtb)
		return (unsigned long)dtb;
	dtb = (const void *)QEMU_VIRT_RAM_BASE;
	if (!fdt_valid(dtb)) {
		dtb = NULL;
	} else if (arm64_below_el3() &&
		   !fdt_get_prop(dtb, "arm,psci-1.0", "method", &len) &&
		   !fdt_get_prop(dtb, "arm,psci-0.2", "method", &len)) {
		copy = fdt_add_psci(dtb, "smc");
		if (copy)
			dtb = copy;
	}
	return (unsigned long)dtb;
}

void board_memmap_init(struct sys_info *info)
{
	memmap_add(info, QEMU_VIRT_RAM_BASE, 128 * 1024 * 1024, MEMRANGE_RAM);
}

/*
 * The device tree tells how to call PSCI. Without one, code at EL2 has only
 * secure firmware above it.
 */
int arm64_psci_smc(void)
{
	const void *dtb = (const void *)(uintptr_t)sys_info.boot_arg;
	const char *method;
	u32 len;

	method = fdt_get_prop(dtb, "arm,psci-1.0", "method", &len);
	if (!method)
		method = fdt_get_prop(dtb, "arm,psci-0.2", "method", &len);
	if (method && len == 4)
		return !memcmp(method, "smc", 4);
	return arm64_current_el() == 2;
}

void board_power_off(void)
{
	psci_call(arm64_psci_smc(), PSCI_SYSTEM_OFF);
	for (;;)
		__asm__ __volatile__("wfe");
}

void board_reset_all(void)
{
	psci_call(arm64_psci_smc(), PSCI_SYSTEM_RESET);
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
