/*
 *   Creation Date: <2003/10/25 14:07:17 samuel>
 *   Time-stamp: <2004/08/28 17:48:19 stepan>
 *
 *	<kernel.c>
 *
 *   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
 *   Copyright (C) 2003-2026 Stefan Reinauer
 *
 *   Based upon unix.c (from OpenBIOS):
 *
 *   Copyright (C) 2003 Patrick Mauritz, Stefan Reinauer
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/heap.h"
#include "kernel/stack.h"
#include "kernel/kernel.h"
#include "libc/string.h"
#include "kernel.h"
#include "../../kernel/vtf_image.h"
#include "qemu-dict.h"

/************************************************************************/
/*	F U N C T I O N S						*/
/************************************************************************/

int
forth_segv_handler( char *segv_addr )
{
	printk("panic: segmentation violation at 0x%p\n", segv_addr);
	vtf_dump_state((uintptr_t)segv_addr, (uintptr_t)PC, 0);
	printk("dstackcnt=%d rstackcnt=%d\n", dstackcnt, rstackcnt);

#ifdef DEBUG_DSTACK
	printdstack();
#endif
#ifdef DEBUG_RSTACK
	printrstack();
#endif
	return -1;
}

static void
init_memory( void )
{
	heap_bind_forth();
}

int
initialize_forth( void )
{
	PC = load_dictionary((const char *)openbios_dict_data,
			     (ucell)openbios_dict_data_len);
	if (!PC) {
		printk("panic: no dictionary entry point.\n");
		return -1;
	}

	forth_init();

	PUSH_xt( bind_noname_func(arch_of_init) );
	fword("PREPOST-initializer");

	init_memory();
	enterforth((xt_t)PC);
	return 0;
}
