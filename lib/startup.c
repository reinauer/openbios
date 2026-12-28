/*
 * Startup shared by the arm, arm64 and riscv64 ports
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#ifdef CONFIG_OF_HYPE
#include "../hypervisor/hype.h"
#endif
#include "asm/types.h"
#include "asm/io.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "libc/stdlib.h"
#include "libc/string.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/efi.h"
#include "libopenbios/fdt.h"
#include "libopenbios/heap.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/openbios.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"

#define FIRMWARE_HEAP_SIZE (12 * 1024 * 1024)

unsigned long virt_offset;
unsigned long boot_arg;

struct context * volatile __context;

void collect_multiboot_info(struct sys_info *info);
void __divide_error(void);

void __divide_error(void)
{
	printk("panic: division by zero\n");
	arch_halt();
}

int arch_init_program(void)
{
	return 0;
}

unsigned int start_elf(void)
{
	ucell entry;

#ifdef CONFIG_EFI
	feval("load-state >ls.file-type @");
	if (POP() == LS_PE)
		return efi_go();
#endif
	feval("load-state >ls.entry @");
	entry = POP();
	if (!entry)
		return 0;

	arch_hooks.sync_icache(NULL, NULL);
	arch_start_program((uintptr_t)entry);
	return 0;
}

static void platform_boot(void)
{
}

/* ( compat-str compat-len prop-str prop-len -- addr len true | false )
 * Get a property from the device tree that the previous stage has passed */
static void fdt_prop(void)
{
	char *prop = pop_fstr_copy(), *compat = pop_fstr_copy();
	const void *val = NULL;
	u32 len;

	if (prop && compat)
		val = fdt_get_prop((const void *)(uintptr_t)sys_info.boot_arg,
				   compat, prop, &len);
	free(prop);
	free(compat);
	if (val) {
		PUSH(pointer2cell(val));
		PUSH(len);
	}
	PUSH(val ? (ucell)-1 : 0);
}

/* ( phandle prop-str prop-len -- addr len true | false ) */
static void fdt_phandle_prop(void)
{
	char *prop = pop_fstr_copy();
	u32 phandle = (u32)POP(), len;
	const void *val = NULL;

	if (prop)
		val = fdt_get_phandle_prop((const void *)(uintptr_t)sys_info.boot_arg,
					   phandle, prop, &len);
	free(prop);
	if (val) {
		PUSH(pointer2cell(val));
		PUSH(len);
	}
	PUSH(val ? (ucell)-1 : 0);
}

/* ( addr size -- false | val true ) */
static void arch_peek(void)
{
	int size = POP();
	uintptr_t addr = POP();
	ucell val;

	if (arch_probe_read(addr, size, &val)) {
		PUSH(0);
		return;
	}
	PUSH(val);
	PUSH(-1);
}

/* ( val addr size -- okay? ) */
static void arch_poke(void)
{
	int size = POP();
	uintptr_t addr = POP();
	ucell val = POP();

	PUSH(arch_probe_write(addr, size, val) ? 0 : -1);
}

static void bind_probe(void)
{
	bind_func("(probe-read)", arch_peek);
	bind_func("(probe-write)", arch_poke);
	feval("['] (probe-read) to (arch-peek) ['] (probe-write) to (arch-poke)");
	feval("['] (arch-peek-dispatch) to (peek) ['] (arch-poke-dispatch) to (poke)");
}

static void arch_init(void)
{
	openbios_init();
	modules_init();
	arch_bind_hooks();
	bind_probe();
	bind_func("platform-boot", platform_boot);
	bind_func("fdt-prop", fdt_prop);
	bind_func("fdt-phandle-prop", fdt_phandle_prop);
#ifdef CONFIG_EFI
	efi_bind_forth();
#endif
#ifdef CONFIG_OF_HYPE
	hype_init();
#endif
	board_init(&sys_info);
	device_end();
}

static uintptr_t firmware_end(void)
{
	return ((uintptr_t)&_end + 0xfffUL) & ~0xfffUL;
}

static void init_memmap(struct sys_info *info)
{
	const void *dtb = (const void *)(uintptr_t)info->boot_arg;

	/* A coreboot table has already filled the map */
	if (!info->n_memranges)
		fdt_collect_memmap(dtb, info);
	if (!info->n_memranges)
		board_memmap_init(info);

	memmap_add(info, (uintptr_t)&_start,
		   firmware_end() + FIRMWARE_HEAP_SIZE - (uintptr_t)&_start,
		   MEMRANGE_FIRMWARE);
	if (fdt_valid(dtb))
		memmap_add(info, (uintptr_t)dtb, fdt_size(dtb),
			   MEMRANGE_FIRMWARE);
}

int openbios(void)
{
	board_early_console_init();
	heap_add_region((void *)firmware_end(), FIRMWARE_HEAP_SIZE);

	if (!boot_arg)
		boot_arg = board_find_dtb();
	sys_info.boot_arg = boot_arg;

	collect_multiboot_info(&sys_info);
#ifdef CONFIG_COREBOOT
	collect_coreboot_info(&sys_info);
	/* coreboot passes its own table in place of a DTB */
	if (sys_info.cb.present && board_find_dtb())
		sys_info.boot_arg = boot_arg = board_find_dtb();
#endif
	init_memmap(&sys_info);
	arch_memory_init(&sys_info, (void *)(firmware_end() + FIRMWARE_HEAP_SIZE));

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
