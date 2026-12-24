/*
 * What the UEFI services need to know about a PC
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/efi.h"
#include "openbios.h"

/* Real mode interrupt vector of the video BIOS */
#define VIDEO_VECTOR	(0x10 * 4)

void arch_efi_platform(struct efi_platform *p)
{
	/* Windows changes modes with the video BIOS if there is one, and then
	 * does not draw to the framebuffer of the graphics output protocol.
	 * UEFI systems have none, so hide the one a PC BIOS has left. This is
	 * assembly as compilers take a pointer to page 0 for a mistake. */
	__asm__ __volatile__("movl $0, %c0" : : "i"(VIDEO_VECTOR) : "memory");

	p->acpi = x86_find_rsdp();
	x86_find_smbios(&p->smbios, &p->smbios3);
	x86_acpi_s5(&p->pm1a_cnt, &p->s5_typ_a, &p->pm1b_cnt, &p->s5_typ_b);
}

#define PTE_TABLE	0x003		/* present, writable */
#define PTE_LARGE	0x083		/* the same, for a large page */

#define GIB		(1ULL << 30)

/* entry64.S: the PML4, the first page directory pointer table, and the page
 * directories for 4 GiB */
extern uint64_t pgtables[6][512];

uint64_t arch_efi_map_memory(uint64_t end, void *(*alloc_page)(void))
{
	uint32_t eax = 0x80000001, ebx, ecx, edx;
	uint64_t addr, *dir;
	int i;

	__asm__("cpuid" : "+a"(eax), "=b"(ebx), "=c"(ecx), "=d"(edx));

	/* One page directory pointer table covers 512 GiB */
	for (addr = 4 * GIB; addr < end && addr < 512 * GIB; addr += GIB) {
		if (edx & (1 << 26)) {		/* 1 GiB pages */
			pgtables[1][addr / GIB] = addr | PTE_LARGE;
			continue;
		}
		dir = alloc_page();
		if (!dir)
			break;
		for (i = 0; i < 512; i++)
			dir[i] = (addr + i * (GIB / 512)) | PTE_LARGE;
		pgtables[1][addr / GIB] = (unsigned long)dir | PTE_TABLE;
	}
	return addr;
}
