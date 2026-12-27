/*
 * StarFive VisionFive 2 after SPL and OpenSBI
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "kernel/stack.h"
#include "libc/string.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/fdt.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define JH7110_UART0	0x10000000UL
#define JH7110_DRAM	0x40000000UL

/* Memory for the picture. All boards have memory at this address, and the
 * display controller can reach it. */
#define FRAME_BASE	0xb0000000UL
#define FRAME_SIZE	0x01000000UL

const unsigned long board_timebase = 4000000;

#ifdef CONFIG_DEBUG_CONSOLE
/* SPL has already set the baud rate. UART0 requires 32-bit transfers. */
static int early_putchar(int c)
{
	volatile u32 *uart = (volatile u32 *)JH7110_UART0;

	if (c == '\n')
		early_putchar('\r');
	while (!(uart[5] & 0x20))	/* LSR: transmit holding register empty */
		;
	uart[0] = (u8)c;
	return c;
}

static struct _console_ops early_console = {
	.putchar = early_putchar,
};
#endif

void board_early_console_init(void)
{
#ifdef CONFIG_DEBUG_CONSOLE
	init_console(early_console);
#endif
}

unsigned long board_find_dtb(void)
{
	/* OpenSBI must supply the DTB in a1. */
	return 0;
}

void board_memmap_init(struct sys_info *info)
{
	printk("VisionFive 2 requires a device tree with a memory node\n");
	arch_halt();
}

static void setup_cpus(const void *dtb)
{
	unsigned int id;
	u32 len;
	const char *status, *isa;

	/* The S7 monitor (hart 0) cannot execute supervisor code. */
	for (id = 1; id <= 4; id++) {
		status = fdt_get_cpu_prop(dtb, id, "status", &len);
		if (status && !((len == 5 && !memcmp(status, "okay", 5)) ||
				(len == 3 && !memcmp(status, "ok", 3))))
			continue;
		if (!fdt_get_cpu_prop(dtb, id, "reg", &len))
			continue;
		isa = fdt_get_cpu_prop(dtb, id, "riscv,isa", &len);
		PUSH(pointer2cell(isa));
		PUSH(isa ? len : 0);
		PUSH(id);
		fword("make-u74");
	}
	set_int_property(find_dev("/chosen"), "boot-hartid", riscv64_boot_hartid);
}

void board_init(struct sys_info *info)
{
	const void *dtb = (const void *)(uintptr_t)info->boot_arg;
	const char *compat;
	unsigned long frame_size = 0;
	u32 len;

	/* Keep the entire OpenSBI slot out of client allocations. */
	memmap_add(info, JH7110_DRAM, 0x200000, MEMRANGE_RESERVED);
	compat = fdt_get_prop(dtb, "starfive,jh7110", "compatible", &len);
	if (compat)
		set_property(find_dev("/"), "compatible", compat, len);
	setup_cpus(dtb);
	riscv64_identify_cpu();
	riscv64_init_dma();
#ifdef CONFIG_DRIVER_JH7110_DISPLAY
	/* The device tree of an emulator without the display has no power
	 * controller, and accesses to it would be fatal. */
	if (fdt_get_prop(dtb, "starfive,jh7110-pmu", "compatible", &len)) {
		frame_size = FRAME_SIZE;
		memmap_add(info, FRAME_BASE, FRAME_SIZE, MEMRANGE_RESERVED);
	}
#endif
	PUSH(FRAME_BASE);
	PUSH(frame_size);
	fword("visionfive2-probe-devices");
}
