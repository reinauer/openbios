/*
 * Unified coalescing/splitting firmware heap allocator
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_HEAP
#define _H_LIBOPENBIOS_HEAP

#include "config.h"
#include "asm/types.h"

void heap_reset(void);
void heap_add_region(void *base, size_t size);
int  heap_memalign(void **memptr, size_t alignment, size_t size);
void *heap_alloc(size_t size);
void heap_free(void *ptr);
void *heap_realloc(void *ptr, size_t size);
void heap_bind_forth(void);

#endif /* _H_LIBOPENBIOS_HEAP */
