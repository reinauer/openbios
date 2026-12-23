/* lib.c
 * tag: simple function library
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include <stdarg.h>
#include "libc/stdlib.h"
#include "libc/vsprintf.h"
#include "kernel/kernel.h"
#include "libopenbios/heap.h"

/* Format a string and print it on the screen, just like the libc
 * function printf.
 */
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

#define EARLY_HEAP_SIZE (32 * 1024)
static char early_heap[EARLY_HEAP_SIZE];
static int early_heap_init;

static void amd64_ensure_heap(void)
{
	if (!early_heap_init) {
		early_heap_init = 1;
		heap_add_region(early_heap, sizeof(early_heap));
	}
}

void *malloc(size_t size)
{
	amd64_ensure_heap();
	return heap_alloc(size);
}

void *realloc(void *ptr, size_t size)
{
	amd64_ensure_heap();
	return heap_realloc(ptr, size);
}

void free(void *ptr)
{
	heap_free(ptr);
}
