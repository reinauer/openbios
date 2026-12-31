/*
 *	<ofmem_sparc32.h>
 *
 *	OF Memory manager
 *
 *   Copyright (C) 1999, 2002 Samuel Rydh (samuel@ibrium.se)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   as published by the Free Software Foundation
 *
 */

#ifndef _H_OFMEM_SPARC32
#define _H_OFMEM_SPARC32

#include "libopenbios/ofmem.h"

#define OF_CODE_START 0xffd00000
#define OFMEM_VIRT_TOP 0xffff0000

/* The heap of C and Forth. With the reference MMU there are 32 MB of addresses
 * for it and for large devices, below all kernels: Solaris 2.6 uses those under
 * the image for its own mappings, and it panics if it finds one of ours there. */
#ifdef CONFIG_SUN4C
#define HEAP_VIRT(size) (OF_CODE_START - (size))
#else
#define HEAP_VIRT(size) 0xd0000000
#define LARGE_IO_BASE   0xd0800000
#define LARGE_IO_TOP    0xd2000000
#endif

/* In mmu-srmmu.c or mmu-sun4c.c: memory that nobody else can have */
void ofmem_claim_reserved(void);

struct mem;
extern struct mem cdvmem;

void mem_init(struct mem *t, char *begin, char *limit);
void *mem_alloc(struct mem *t, int size, int align);

#endif   /* _H_OFMEM_SPARC32 */
