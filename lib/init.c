/*
 *   Creation Date: <2010/04/02 12:00:00 mcayland>
 *   Time-stamp: <2010/04/02 12:00:00 mcayland>
 *
 *	<init.c>
 *
 *	OpenBIOS intialization
 *
 *   Copyright (C) 2010 Mark Cave-Ayland (mark.cave-ayland@siriusit.co.uk)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "libc/byteorder.h"
#include "libopenbios/openbios.h"
#include "libopenbios/bindings.h"
#include "libopenbios/fcode_modules.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/of.h"
#include "libopenbios/sys_info.h"
#ifdef CONFIG_LOADER_ELF
#include "arch/common/elf.h"
#include "asm/elf.h"
#endif
#if defined(CONFIG_OFMEM) && !defined(CONFIG_SPARC32) && !defined(CONFIG_X86)
#include "libopenbios/ofmem.h"
#endif
#ifdef CONFIG_PPC
#include "drivers/drivers.h"
extern void flush_icache_range(char *start, char *stop);
#endif

struct sys_info sys_info;
void *elf_boot_notes = NULL;


static inline void io_barrier(void)
{
#if defined(__powerpc__)
	__asm__ __volatile__("eieio" ::: "memory");
#elif defined(__sparc__) && defined(__arch64__)
	__asm__ __volatile__("membar #Sync" ::: "memory");
#elif defined(__sparc__)
	__asm__ __volatile__("stbar" ::: "memory");
#elif defined(__riscv)
	__asm__ __volatile__("fence iorw, iorw" ::: "memory");
#elif defined(__aarch64__)
	__asm__ __volatile__("dsb sy" ::: "memory");
#elif defined(__arm__)
	__asm__ __volatile__("dsb" ::: "memory");
#else
	__asm__ __volatile__("" ::: "memory");
#endif
}

/*
 *  IEEE 1275-1994 5.3.7.2 Device-register access primitives
 */

static void rbfetch(void)
{
	volatile u8 *addr = (volatile u8 *)cell2pointer(POP());
	u8 val = *addr;
	io_barrier();
	PUSH(val);
}

static void rbstore(void)
{
	volatile u8 *addr = (volatile u8 *)cell2pointer(POP());
	u8 val = (u8)POP();
	*addr = val;
	io_barrier();
}

static void rwfetch(void)
{
	volatile u16 *addr = (volatile u16 *)cell2pointer(POP());
	u16 val = *addr;
	io_barrier();
	PUSH(val);
}

static void rwstore(void)
{
	volatile u16 *addr = (volatile u16 *)cell2pointer(POP());
	u16 val = (u16)POP();
	*addr = val;
	io_barrier();
}

static void rlfetch(void)
{
	volatile u32 *addr = (volatile u32 *)cell2pointer(POP());
	u32 val = *addr;
	io_barrier();
	PUSH(val);
}

static void rlstore(void)
{
	volatile u32 *addr = (volatile u32 *)cell2pointer(POP());
	u32 val = (u32)POP();
	*addr = val;
	io_barrier();
}

#if BITS == 64
static void rxfetch(void)
{
	volatile u64 *addr = (volatile u64 *)cell2pointer(POP());
	u64 val = *addr;
	io_barrier();
	PUSH(val);
}

static void rxstore(void)
{
	volatile u64 *addr = (volatile u64 *)cell2pointer(POP());
	u64 val = (u64)POP();
	*addr = val;
	io_barrier();
}
#endif

/*
 *  le-w!          ( w waddr -- )
 */

static void lewstore(void)
{
	u16 *aaddr = (u16 *)cell2pointer(POP());
	const u16 word = POP();
	*aaddr = __cpu_to_le16(word);
}

/*
 *  le-l!          ( quad qaddr -- )
 */

static void lelstore(void)
{
	u32 *aaddr = (u32 *)cell2pointer(POP());
	const u32 longval = POP();
	*aaddr = __cpu_to_le32(longval);
}

/*
 *  le-w@          ( waddr -- w )
 */

static void lewfetch(void)
{
	const u16 *aaddr = (u16 *)cell2pointer(POP());
	PUSH(__le16_to_cpu(*aaddr));
}

/*
 *  le-l@          ( qaddr -- quad )
 */

static void lelfetch(void)
{
	const u32 *aaddr = (u32 *)cell2pointer(POP());
	PUSH(__le32_to_cpu(*aaddr));
}

/* ( -- ) */
static void
forth_go(void)
{
	start_elf();
}

/* ( -- ) */
static void
forth_arch_init_program(void)
{
	arch_init_program();
}

/* ( addr len -- ) */
static void
forth_flush_icache_range(void)
{
	ucell len = POP();
	ucell addr = POP();
#ifdef CONFIG_PPC
	flush_icache_range((char *)cell2pointer(addr),
			   (char *)cell2pointer(addr + len));
#elif defined(__riscv)
	(void)addr;
	(void)len;
	__asm__ __volatile__("fence.i" ::: "memory");
#elif defined(__aarch64__) && !defined(CONFIG_HOST_UNIX)
	(void)addr;
	(void)len;
	__asm__ __volatile__("dsb sy\n\tic iallu\n\tdsb sy\n\tisb" ::: "memory");
#elif defined(__arm__) && !defined(CONFIG_HOST_UNIX)
	(void)addr;
	(void)len;
	__asm__ __volatile__("dsb\n\tmcr p15, 0, %0, c7, c5, 0\n\tdsb\n\tisb"
			     :: "r"(0) : "memory");
#else
	(void)addr;
	(void)len;
#endif
}

/* ( -- flag ) */
static void
forth_is_apple(void)
{
#ifdef CONFIG_PPC
	PUSH(is_apple() ? -1 : 0);
#else
	PUSH(0);
#endif
}

/* ( class data machine -- flag ) */
static void
forth_arch_elf_ok(void)
{
	ucell machine = POP();
	ucell data = POP();
	ucell cls = POP();
#ifdef CONFIG_LOADER_ELF
	int ok = (cls == ARCH_ELF_CLASS &&
		  data == ARCH_ELF_DATA &&
		  ARCH_ELF_MACHINE_OK(machine));
	PUSH(ok ? -1 : 0);
#else
	(void)cls;
	(void)data;
	(void)machine;
	PUSH(0);
#endif
}

/* ( va size -- ) */
static void
forth_elf_claim(void)
{
	ucell size = POP();
	ucell va = POP();
#if defined(CONFIG_OFMEM) && !defined(CONFIG_SPARC32) && !defined(CONFIG_X86)
	if (ofmem_claim(va, size, 0) == (ucell)-1) {
		printk("Ignoring failed claim for va " FMT_ucellx
		       " memsz " FMT_ucellx "!\n", va, size);
	}
#else
	(void)va;
	(void)size;
#endif
}

void
openbios_init( void )
{
	// Bind the saved program state context into Forth
	PUSH(pointer2cell((void *)&__context));
	feval("__context !");
	
	// Bind the C implementation of (go) into Forth
	bind_func("(go)", forth_go);

	// Bind client callback dispatcher into Forth
	PUSH_xt(bind_noname_func(forth_client_callback));
	feval("to ($callback)");

	// Bind thin architecture hooks for FCode program loaders
	bind_func("(arch-init-program)", forth_arch_init_program);
	bind_func("(flush-icache-range)", forth_flush_icache_range);
	bind_func("(is-apple?)", forth_is_apple);
	bind_func("(arch-elf-ok?)", forth_arch_elf_ok);
	bind_func("(elf-claim)", forth_elf_claim);
	
#ifndef CONFIG_HOST_UNIX
	memmap_bind_forth();
#endif

	// Bind IEEE 1275-1994 5.3.7.2 device-register access words
	PUSH_xt(bind_noname_func(rbfetch));
	feval("to rb@");
	PUSH_xt(bind_noname_func(rbstore));
	feval("to rb!");
	PUSH_xt(bind_noname_func(rwfetch));
	feval("to rw@");
	PUSH_xt(bind_noname_func(rwstore));
	feval("to rw!");
	PUSH_xt(bind_noname_func(rlfetch));
	feval("to rl@");
	PUSH_xt(bind_noname_func(rlstore));
	feval("to rl!");
#if BITS == 64
	PUSH_xt(bind_noname_func(rxfetch));
	feval("to (rx@)");
	PUSH_xt(bind_noname_func(rxstore));
	feval("to (rx!)");
#endif

	// Bind the LE access words
	bind_func("le-w!", lewstore);
	bind_func("le-l!", lelstore);
	bind_func("le-w@", lewfetch);
	bind_func("le-l@", lelfetch);

	// Bind ROM FCode module registry (.rodata)
	fcode_modules_init();
}
