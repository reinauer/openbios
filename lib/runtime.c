/*
 * C runtime shared by all bare-metal targets: printk() and the allocator
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <stdarg.h>
#include "config.h"
#include "kernel/kernel.h"
#include "libc/stdlib.h"
#include "libc/vsprintf.h"
#include "libopenbios/heap.h"
#ifdef CONFIG_OFMEM
#include "libopenbios/ofmem.h"
#endif

/* ppc has its own printk() that marks firmware output with ">>" */
#if !defined(CONFIG_PPC) || defined(CONFIG_HYPE_SERIAL)
int printk(const char *fmt, ...)
{
	char *p, buf[512];
	va_list args;
	int i;

	va_start(args, fmt);
	i = vsnprintf(buf, sizeof(buf), fmt, args);
	va_end(args);

	for (p = buf; *p; p++)
		putchar(*p);
	return i;
}
#endif

void *malloc(size_t size)
{
#ifdef CONFIG_OFMEM
	return ofmem_malloc(size);
#else
	return heap_alloc(size);
#endif
}

void *realloc(void *ptr, size_t size)
{
#ifdef CONFIG_OFMEM
	return ofmem_realloc(ptr, size);
#else
	return heap_realloc(ptr, size);
#endif
}

void free(void *ptr)
{
	heap_free(ptr);
}
