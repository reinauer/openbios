/*
 * Address translation and caches for ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Virtual addresses equal physical ones. RAM is mapped as cacheable memory,
 * everything else as device memory. UEFI programs expect this (UEFI
 * specification 2.10, section 2.3.6), and without it every access to memory
 * goes past the caches and has to be aligned.
 *
 * The firmware runs at EL1 or at EL2.
 */

#include "config.h"
#include "asm/types.h"
#include "asm/io.h"
#include "libopenbios/memmap.h"
#include "libopenbios/startup.h"
#include "libopenbios/sys_info.h"
#include "arch.h"

#define ENTRIES		512
#define SIZE_4K		(1UL << 12)
#define SIZE_2M		(1UL << 21)
#define SIZE_1G		(1UL << 30)

/* Descriptors, Arm Architecture Reference Manual, section D8.3 */
#define DESC_BLOCK	0x001UL
#define DESC_TABLE	0x003UL
#define DESC_PAGE	0x003UL		/* in the last level */
#define DESC_ATTR(n)	((unsigned long)(n) << 2)
#define DESC_AP_EL1	(1UL << 6)	/* set in the EL2 tables */
#define DESC_INNER	(3UL << 8)	/* shareable between the CPUs */
#define DESC_AF		(1UL << 10)
#define DESC_PXN	(1UL << 53)
#define DESC_XN		(1UL << 54)

/* Indexes in the MAIR register */
#define ATTR_DEVICE	0		/* nGnRE */
#define ATTR_NORMAL	1		/* write-back, read and write allocate */
#define ATTR_WC		2		/* not cacheable */
#define MAIR_VALUE	(0x04UL | 0xffUL << 8 | 0x44UL << 16)

#define TCR_T0SZ	(64 - 48)
#define TCR_WBWA	(1UL << 8 | 1UL << 10 | 3UL << 12)	/* table walks */
#define TCR_EL1_EPD1	(1UL << 23)	/* no upper address range */
#define TCR_EL1_IPS(n)	((n) << 32)
#define TCR_EL2_RES1	(1UL << 31 | 1UL << 23)
#define TCR_EL2_PS(n)	((n) << 16)

/* The first 1 TiB. QEMU has a window for PCI in the upper half of that. */
#define LEVEL1_TABLES	(ARM64_MAPPED_END / (ENTRIES * SIZE_1G))
static uint64_t level0[ENTRIES] __attribute__((aligned(4096)));
static uint64_t level1[LEVEL1_TABLES * ENTRIES] __attribute__((aligned(4096)));
/* For blocks of 1 GiB that are not RAM from start to end */
#define NUM_LEVEL2	8
static uint64_t level2[NUM_LEVEL2][ENTRIES] __attribute__((aligned(4096)));
/* And the same for blocks of 2 MiB. Previous firmware keeps tables in there. */
#define NUM_LEVEL3	8
static uint64_t level3[NUM_LEVEL3][ENTRIES] __attribute__((aligned(4096)));

/* mmu_switch.S */
void arm64_mmu_on(void *tables, unsigned long mair, unsigned long tcr,
		  void *start, void *end);

static int is_memory(const struct sys_info *info, uint64_t start, uint64_t end)
{
	int i;

	/* The map is sorted */
	for (i = 0; i < info->n_memranges && start < end; i++) {
		const struct memrange *r = &info->memrange[i];

		if (r->type <= MEMRANGE_ACPI_NVS && r->base <= start &&
		    r->base + r->size > start)
			start = r->base + r->size;
	}
	return start >= end;
}

static int has_memory(const struct sys_info *info, uint64_t start, uint64_t end)
{
	int i;

	for (i = 0; i < info->n_memranges; i++) {
		const struct memrange *r = &info->memrange[i];

		if (r->type <= MEMRANGE_ACPI_NVS && r->base < end &&
		    r->base + r->size > start)
			return 1;
	}
	return 0;
}

/* Fill a table for the blocks of the given size from addr on */
static void fill_table(const struct sys_info *info, uint64_t *table,
		       uint64_t addr, uint64_t size, uint64_t memory,
		       uint64_t device)
{
	static unsigned int n2, n3;
	uint64_t *next, end;
	int i;

	for (i = 0; i < ENTRIES; i++, addr = end) {
		end = addr + size;
		next = NULL;
		if (is_memory(info, addr, end)) {
			table[i] = addr | memory;
			continue;
		}
		table[i] = addr | device;
		if (size == SIZE_4K || !has_memory(info, addr, end))
			continue;
		if (size == SIZE_1G && n2 < NUM_LEVEL2)
			next = level2[n2++];
		else if (size == SIZE_2M && n3 < NUM_LEVEL3)
			next = level3[n3++];
		if (!next)
			continue;
		size /= ENTRIES;
		fill_table(info, next, addr, size,
			   size == SIZE_4K ? memory | DESC_PAGE : memory,
			   size == SIZE_4K ? device | DESC_PAGE : device);
		size *= ENTRIES;
		table[i] = (uintptr_t)next | DESC_TABLE;
	}
}

void arch_memory_init(struct sys_info *info, void *used_end)
{
	unsigned long el = arm64_current_el(), pa_size, tcr;
	uint64_t memory, device;
	unsigned int i;

	memory = DESC_BLOCK | DESC_AF | DESC_INNER | DESC_ATTR(ATTR_NORMAL);
	device = DESC_BLOCK | DESC_AF | DESC_ATTR(ATTR_DEVICE) | DESC_XN;
	if (el == 2) {
		memory |= DESC_AP_EL1;
		device |= DESC_AP_EL1;
	} else {
		device |= DESC_PXN;
	}

	for (i = 0; i < LEVEL1_TABLES; i++) {
		level0[i] = (uintptr_t)&level1[i * ENTRIES] | DESC_TABLE;
		fill_table(info, &level1[i * ENTRIES], i * ENTRIES * SIZE_1G,
			   SIZE_1G, memory, device);
	}

	/* The encoding of the size is the same as in TCR. More than 48 bits
	 * need another format of the tables. */
	__asm__("mrs %0, id_aa64mmfr0_el1" : "=r"(pa_size));
	pa_size &= 15;
	if (pa_size > 5)
		pa_size = 5;
	tcr = TCR_T0SZ | TCR_WBWA;
	if (el == 2)
		tcr |= TCR_EL2_RES1 | TCR_EL2_PS(pa_size);
	else
		tcr |= TCR_EL1_EPD1 | TCR_EL1_IPS(pa_size);

	arm64_mmu_on(level0, MAIR_VALUE, tcr, &_start, used_end);
}

/* Write everything back to memory. The size of the lines is the smallest one
 * of all caches. */
void arm64_flush_dcache(const struct sys_info *info)
{
	unsigned long ctr, line, addr, end;
	int i;

	__asm__("mrs %0, ctr_el0" : "=r"(ctr));
	line = 4UL << ((ctr >> 16) & 15);
	for (i = 0; i < info->n_memranges; i++) {
		const struct memrange *r = &info->memrange[i];

		if (r->type > MEMRANGE_ACPI_NVS)
			continue;
		end = r->base + r->size;
		for (addr = r->base & ~(line - 1); addr < end; addr += line)
			__asm__ __volatile__("dc civac, %0" : : "r"(addr));
	}
	__asm__ __volatile__("dsb sy" ::: "memory");
}

/* Make instructions visible that were written as data */
void arm64_sync_icache(char *start, char *stop)
{
	unsigned long ctr, line, addr;

	__asm__("mrs %0, ctr_el0" : "=r"(ctr));
	line = 4UL << ((ctr >> 16) & 15);
	for (addr = (uintptr_t)start & ~(line - 1); addr < (uintptr_t)stop;
	     addr += line)
		__asm__ __volatile__("dc cvau, %0" : : "r"(addr));
	__asm__ __volatile__("dsb ish\n\tic ialluis\n\tdsb ish\n\tisb"
			     ::: "memory");
}
