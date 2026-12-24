/*
 * Typed physical memory map
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "kernel/kernel.h"
#include "kernel/stack.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/memmap.h"
#include "libopenbios/sys_info.h"

/* Splitting one range can add two entries, so leave room for them */
static struct memrange scratch[MEMMAP_MAX + 2];
static int n_scratch;

static void emit(unsigned long long base, unsigned long long end,
		 enum memrange_type type)
{
	struct memrange *last = n_scratch ? &scratch[n_scratch - 1] : NULL;

	if (base >= end)
		return;
	if (last && last->type == type && last->base + last->size == base) {
		last->size += end - base;
		return;
	}
	if (n_scratch < MEMMAP_MAX + 2) {
		scratch[n_scratch].base = base;
		scratch[n_scratch].size = end - base;
		scratch[n_scratch].type = type;
	}
	n_scratch++;
}

void memmap_add(struct sys_info *info, unsigned long long base,
		unsigned long long size, enum memrange_type type)
{
	unsigned long long end = base + size;
	int i;

	if (!size)
		return;
	if (end < base)
		end = ~0ULL;

	n_scratch = 0;
	for (i = 0; i < info->n_memranges; i++) {
		const struct memrange *r = &info->memrange[i];
		unsigned long long r_end = r->base + r->size;
		unsigned long long lo, hi;

		/* The part of the new range in the gap before this entry */
		hi = end < r->base ? end : r->base;
		if (base < hi) {
			emit(base, hi, type);
			base = hi;
		}

		/* The part that overlaps this entry */
		lo = base > r->base ? base : r->base;
		hi = end < r_end ? end : r_end;
		if (lo < hi) {
			emit(r->base, lo, r->type);
			emit(lo, hi, type > r->type ? type : r->type);
			emit(hi, r_end, r->type);
			base = hi;
		} else {
			emit(r->base, r_end, r->type);
		}
	}
	emit(base, end, type);

	if (n_scratch > MEMMAP_MAX) {
		printk("memory map full, ignoring %#llx-%#llx type %d\n",
		       end - size, end, type);
		return;
	}
	memcpy(info->memrange, scratch, n_scratch * sizeof(scratch[0]));
	info->n_memranges = n_scratch;
}

enum memrange_type memmap_e820_type(unsigned int e820)
{
	switch (e820) {
	case 1:
		return MEMRANGE_RAM;
	case 3:
		return MEMRANGE_ACPI;
	case 4:
		return MEMRANGE_ACPI_NVS;
	case 5:
		return MEMRANGE_UNUSABLE;
	default:
		return MEMRANGE_RESERVED;
	}
}

static void push_u64(unsigned long long v)
{
	PUSH((ucell)(v & 0xffffffffULL));
	PUSH((ucell)(v >> 32));
}

/* ( index -- base-lo base-hi size-lo size-hi type true | false ) */
static void forth_memmap_fetch(void)
{
	ucell i = POP();

	if (i >= (ucell)sys_info.n_memranges) {
		PUSH(0);
		return;
	}
	push_u64(sys_info.memrange[i].base);
	push_u64(sys_info.memrange[i].size);
	PUSH(sys_info.memrange[i].type);
	PUSH(-1);
}

/* ( index -- base-lo base-hi size-lo size-hi true | false )
 * Installed RAM, with the parts used by the firmware included */
static void forth_ram_range(void)
{
	ucell want = POP(), n = 0;
	unsigned long long base = 0, end = 0;
	int i;

	for (i = 0; i < sys_info.n_memranges; i++) {
		const struct memrange *r = &sys_info.memrange[i];

		if (r->type != MEMRANGE_RAM && r->type != MEMRANGE_FIRMWARE)
			continue;
		if (n && r->base == end) {
			end += r->size;
			continue;
		}
		if (n == want + 1)
			break;
		base = r->base;
		end = base + r->size;
		n++;
	}
	if (n != want + 1) {
		PUSH(0);
		return;
	}
	push_u64(base);
	push_u64(end - base);
	PUSH(-1);
}

void memmap_bind_forth(void)
{
	bind_func("(ram-range@)", forth_ram_range);
	bind_func("(memmap@)", forth_memmap_fetch);
}
