/*
 * Typed physical memory map
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_MEMMAP
#define _H_LIBOPENBIOS_MEMMAP

#include "asm/types.h"

struct sys_info;

/* Ordered by priority: where two ranges overlap, the higher type wins */
enum memrange_type {
	MEMRANGE_RAM = 1,	/* free RAM */
	MEMRANGE_FIRMWARE,	/* RAM holding OpenBIOS, its heap or the DTB */
	MEMRANGE_ACPI,		/* ACPI tables, reclaimable by the OS */
	MEMRANGE_ACPI_NVS,	/* ACPI non-volatile storage */
	MEMRANGE_RESERVED,	/* not usable by the OS */
	MEMRANGE_MMIO,		/* device registers */
	MEMRANGE_UNUSABLE,	/* defective RAM */
};

#define MEMMAP_MAX 128

struct memrange {
	unsigned long long base;
	unsigned long long size;
	enum memrange_type type;
};

/* Add a range. The map stays sorted, free of overlaps and merged. */
void memmap_add(struct sys_info *info, unsigned long long base,
		unsigned long long size, enum memrange_type type);

/* Type for an e820 entry as used by the PC BIOS, multiboot and coreboot */
enum memrange_type memmap_e820_type(unsigned int e820);

void memmap_bind_forth(void);

#endif /* _H_LIBOPENBIOS_MEMMAP */
