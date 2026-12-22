/*
 *   Creation Date: <2004/08/28 18:38:22 greg>
 *   Time-stamp: <2004/08/28 18:38:22 greg>
 *
 *	<qemu.c>
 *
 *   Copyright (C) 2004, Greg Watson
 *
 *   derived from mol.c
 *
 *   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "kernel/kernel.h"
#include "arch/common/nvram.h"
#include "libopenbios/bindings.h"
#include "drivers/drivers.h"
#include "libc/vsprintf.h"
#include "libc/string.h"
#include "libc/byteorder.h"
#include "qemu/qemu.h"
#define NO_QEMU_PROTOS
#include "arch/common/fw_cfg.h"
#include <stdarg.h>

//#define DUMP_NVRAM

unsigned long virt_offset = 0;

void
exit( int status __attribute__ ((unused)))
{
	for (;;);
}

void
fatal_error( const char *err )
{
	printk("Fatal error: %s\n", err );
	exit(0);
}

void
panic( const char *err )
{
	printk("Panic: %s\n", err );
	exit(0);
}

static int do_indent;

int
printk( const char *fmt, ... )
{
        char *p, buf[1024];
	va_list args;
	int i;

	va_start(args, fmt);
        i = vsnprintf(buf, sizeof(buf), fmt, args);
	va_end(args);

	for( p=buf; *p; p++ ) {
		if( *p == '\n' )
			do_indent = 0;
		if( do_indent++ == 1 ) {
			putchar( '>' );
			putchar( '>' );
			putchar( ' ' );
		}
		putchar( *p );
	}
	return i;
}

static int macio_nvram_shift(void)
{
    if (is_oldworld()) {
        return 4;
    }
    return fw_cfg_read_i32(FW_CFG_PPC_NVRAM_FLAT) ? 0 : 1;
}

static volatile char *macio_nvram_base(void)
{
    unsigned long r = fw_cfg_read_i32(FW_CFG_PPC_NVRAM_ADDR);
    if (is_oldworld()) {
        phys_addr_t macio = 0x80800000;
        phandle_t ph = find_dev("mac-io");
        if (ph) {
            int len;
            u32 *aa = (u32 *)get_property(ph, "assigned-addresses", &len);
            if (aa && len >= 12) {
                macio = aa[2] & ~0x0000000f;
            }
        }
        return (volatile char *)(uintptr_t)(macio + (r ? r : 0x60000));
    }
    return (volatile char *)(uintptr_t)(r ? r : 0xfff04000);
}

int arch_nvram_size(void)
{
    if (is_apple()) {
        int shift = macio_nvram_shift();
        return (is_oldworld() ? 0x20000 : 0x4000) >> shift;
    } else {
        // not implemented
    }
    return 0;
}

void arch_nvram_put(char *buf)
{
    if (is_apple()) {
        int i, size = arch_nvram_size();
        unsigned int shift = macio_nvram_shift();
        volatile char *nvram = macio_nvram_base();
        for (i = 0; i < size; i++) {
            nvram[i << shift] = buf[i];
        }
    } else {
        // not implemented
    }
}

void arch_nvram_get(char *buf)
{
    if (is_apple()) {
        int i, size = arch_nvram_size();
        unsigned int shift = macio_nvram_shift();
        volatile char *nvram = macio_nvram_base();
        for (i = 0; i < size; i++) {
            buf[i] = nvram[i << shift];
        }
    } else {
        // not implemented
    }
}
