/*
 * PowerPC QEMU core runtime glue: early serial, printk/panic, timebase,
 * preloaded kernel boot, and client-services quiesce/RTAS registration.
 *
 * Copyright (C) 2002-2005 Samuel Rydh, Greg Watson
 * Copyright (C) 2004-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/io.h"
#include "kernel/kernel.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/console.h"
#include "libopenbios/ofmem.h"
#include "libopenbios/initprogram.h"
#include "drivers/drivers.h"
#include "libc/vsprintf.h"
#include "libc/string.h"
#include "libc/byteorder.h"
#include "arch/ppc/processor.h"
#include "kernel.h"
#include "context.h"
#define NO_QEMU_PROTOS
#include "arch/common/fw_cfg.h"
#include <stdarg.h>

unsigned long virt_offset = 0;

/* Does HID0 select the nap mode? With AltiVec, data streams must be stopped */
static int
can_nap(int *altivec)
{
	*altivec = 0;
	switch (mfpvr() >> 16) {
	case 0x0008: /* 750 */
	case 0x7000: /* 750FX */
	case 0x7002: /* 750GX */
		return 1;
	case 0x000c: /* 7400 */
	case 0x800c: /* 7410 */
	case 0x8000: /* 7450 */
	case 0x8001: /* 7455 */
	case 0x8002: /* 7457 */
	case 0x8003: /* 7447A */
	case 0x8004: /* 7448 */
		*altivec = 1;
		return 1;
	}
	return 0;
}

/*
 * Early UniNorth bridges cannot wake the CPU from nap. That does not matter
 * here, because it is not supposed to wake up.
 */
void
arch_halt(void)
{
	unsigned long msr = mfmsr() & ~MSR_EE;
	int altivec;

	mtmsr(msr);
	if (can_nap(&altivec)) {
		unsigned long hid0;

		asm volatile("mfspr %0,1008" : "=r" (hid0));
		hid0 &= ~(HID0_DOZE | HID0_SLEEP);
		hid0 |= HID0_NAP | HID0_DPM;
		asm volatile("sync; isync; mtspr 1008,%0; sync; isync" :: "r" (hid0));
		if (altivec)
			asm volatile(".long 0x7e00066c"); /* dssall */
		for (;;) {
			asm volatile("sync");
			mtmsr(msr | MSR_POW);
			asm volatile("isync");
		}
	}
	for (;;)
		;
}

void
exit(int status __attribute__((unused)))
{
	arch_halt();
}

void
fatal_error(const char *err)
{
	printk("Fatal error: %s\n", err);
	exit(0);
}

void
panic(const char *err)
{
	printk("Panic: %s\n", err);
	exit(0);
}

static int do_indent;

int
printk(const char *fmt, ...)
{
	char *p, buf[1024];
	va_list args;
	int i;

	va_start(args, fmt);
	i = vsnprintf(buf, sizeof(buf), fmt, args);
	va_end(args);

	for (p = buf; *p; p++) {
		if (*p == '\n')
			do_indent = 0;
		if (do_indent++ == 1) {
			putchar('>');
			putchar('>');
			putchar(' ');
		}
		putchar(*p);
	}
	return i;
}

/************************************************************************/
/* Minimal pre-Forth early serial output stubs                          */
/************************************************************************/

#ifdef CONFIG_DEBUG_CONSOLE
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
static volatile unsigned char *escc_serial_dev;

void escc_set_early_base(uintptr_t addr)
{
	escc_serial_dev = (volatile unsigned char *)addr;
}

static void escc_early_putchar(unsigned char c)
{
	if (!escc_serial_dev)
		return;
	if (c == '\n')
		escc_early_putchar('\r');
	while (!(escc_serial_dev[0] & 0x04))
		;
	escc_serial_dev[16] = c;
}

static uint16_t uart_port_base(int port)
{
	return (port == 2) ? 0x2f8 : 0x3f8;
}

static void prep_uart_putchar(int port, unsigned char c)
{
	uint16_t base = uart_port_base(port);
	if (c == '\n')
		prep_uart_putchar(port, '\r');
	while (!(inb(base + 5) & 0x20))
		;
	outb(c, base);
}
#endif

static int mac_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	escc_early_putchar((unsigned char)(c & 0xff));
#endif
	return c;
}

struct _console_ops mac_console_ops = {
	.putchar = mac_putchar,
};

static int prep_putchar(int c)
{
#ifdef CONFIG_DEBUG_CONSOLE_SERIAL
	prep_uart_putchar(CONFIG_SERIAL_PORT, (unsigned char)(c & 0xff));
#endif
	return c;
}

struct _console_ops prep_console_ops = {
	.putchar = prep_putchar,
};
#endif /* CONFIG_DEBUG_CONSOLE */

/************************************************************************/
/* RTAS & client-services quiesce + PPC timebase                        */
/************************************************************************/

#ifdef CONFIG_RTAS
DECLARE_NODE(rtas, INSTALL_OPEN, 0, "+/rtas");

static void
rtas_instantiate(void)
{
	ucell base = POP();
	int physbase = ofmem_translate(base, NULL);

	printk("RTAS instantiated at %08x\n", physbase);
	memcpy(cell2pointer(base), of_rtas_start,
	       pointer2cell(of_rtas_end) - pointer2cell(of_rtas_start));
	flush_icache_range(cell2pointer(base),
			   cell2pointer(base + pointer2cell(of_rtas_end) -
					pointer2cell(of_rtas_start)));
	PUSH(base);
}

NODE_METHODS(rtas) = {
	{ "instantiate-rtas",	rtas_instantiate	},
};
#endif

DECLARE_NODE(ciface, 0, 0, "+/openprom/client-services");

static void
ciface_quiesce(unsigned long args[], unsigned long ret[])
{
	(void)args;
	(void)ret;
	fword("quiesce");
}

NODE_METHODS(ciface) = {
	{ "quiesce",		ciface_quiesce		},
};

extern unsigned long timer_freq;

unsigned long long
ppc_get_msecs(void)
{
	unsigned long tbu, tbl, temp;
	unsigned long long ticks;

	if (!timer_freq)
		return 0;

	asm volatile(
		"1:\n"
		"mftbu  %2\n"
		"mftb   %0\n"
		"mftbu  %1\n"
		"cmpw   %2,%1\n"
		"bne    1b\n"
		: "=r"(tbl), "=r"(tbu), "=r"(temp)
		:
		: "cc");

	ticks = (((unsigned long long)(uint32_t)tbu) << 32) |
		(unsigned long long)(uint32_t)tbl;
	return (1000ULL * ticks) / timer_freq;
}

void
node_methods_init(const char *cpuname)
{
#ifdef CONFIG_RTAS
	if (is_newworld())
		REGISTER_NODE(rtas);
#endif
	REGISTER_NODE(ciface);

	push_str(cpuname);
	fword("ppc-set-chosen-cpu");
}

/************************************************************************/
/* Preloaded kernel boot hook                                           */
/************************************************************************/

static void check_preloaded_kernel(void)
{
	unsigned long kernel_image, kernel_size;
	unsigned long initrd_image, initrd_size;
	const char *kernel_cmdline;
	volatile struct context *ctx = __context;

	kernel_size = fw_cfg_read_i32(FW_CFG_KERNEL_SIZE);
	if (kernel_size) {
		kernel_image = fw_cfg_read_i32(FW_CFG_KERNEL_ADDR);
		kernel_cmdline = (const char *)(uintptr_t)fw_cfg_read_i32(FW_CFG_KERNEL_CMDLINE);
		initrd_image = fw_cfg_read_i32(FW_CFG_INITRD_ADDR);
		initrd_size = fw_cfg_read_i32(FW_CFG_INITRD_SIZE);
		printk("[ppc] Kernel already loaded (0x%8.8lx + 0x%8.8lx) "
		       "(initrd 0x%8.8lx + 0x%8.8lx)\n",
		       kernel_image, kernel_size, initrd_image, initrd_size);
		if (kernel_cmdline) {
			phandle_t ph;
			printk("[ppc] Kernel command line: %s\n", kernel_cmdline);
			ph = find_dev("/chosen");
			set_property(ph, "bootargs", strdup(kernel_cmdline),
				     strlen(kernel_cmdline) + 1);
		}

		arch_init_program();
		ctx->regs[REG_R3] = initrd_image;
		ctx->regs[REG_R4] = initrd_size;
		ctx->pc = kernel_image;

		start_elf();
	}
}

void
boot(void)
{
	uint16_t boot_device = fw_cfg_read_i16(FW_CFG_BOOT_DEVICE);

	fword("update-chosen");
	if (boot_device == 'm')
		check_preloaded_kernel();

	if (is_apple())
		fword("(update-nvram)");
}
