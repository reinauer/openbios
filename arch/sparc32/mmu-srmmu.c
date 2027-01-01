/*
 * The reference MMU of the sun4m machines
 *
 * Copyright (C) 1999-2004 Samuel Rydh (samuel@ibrium.se)
 * Copyright (C) 2003, 2004 Stefan Reinauer
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * as published by the Free Software Foundation
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libc/vsprintf.h"
#include "arch/sparc32/ofmem_sparc32.h"
#include "asm/asi.h"
#include "arch/sparc32/pgtsrmmu.h"
#include "libopenbios/sys_info.h"
#include "drivers/drivers.h"
#include "boot.h"
#include "romvec.h"
#include "sun4d.h"

#define NCTX_SWIFT  0x100
#define LOWMEMSZ 32 * 1024 * 1024
#define OFMEM_PHYS_RESERVED	0x1000000

#ifdef CONFIG_DEBUG_MEM
#define DPRINTF(fmt, args...)                   \
    do { printk(fmt , ##args); } while (0)
#else
#define DPRINTF(fmt, args...)
#endif

static unsigned long *l1;
static unsigned long *context_table;

static unsigned long find_pte(unsigned long va, int alloc);

ucell ofmem_arch_get_iomem_base(void)
{
	return pointer2cell(&_end);
}

ucell ofmem_arch_get_iomem_top(void)
{
	return pointer2cell(&_iomem);
}

int ofmem_arch_get_large_io(ucell *base, ucell *top)
{
	*base = LARGE_IO_BASE;
	*top = LARGE_IO_TOP;
	return 1;
}

#ifdef CONFIG_SUN4M_ROM
void ofmem_claim_reserved(void)
{
	uint32_t base, size, end = 0;
	unsigned int i;

	/* The addresses between the banks */
	for (i = 0; memory_bank(i, &base, &size); i++) {
		if (base > end)
			ofmem_claim_phys(end, base - end, 0);
		end = base + size;
	}
	/* The image and its first page tables */
	base = va2pa((unsigned long)&_start);
	ofmem_claim_phys(base, end - base, 0);
}
#else
void ofmem_claim_reserved(void)
{
	/* Claim reserved physical addresses at top of RAM */
	ofmem_claim_phys(qemu_mem_size - OFMEM_PHYS_RESERVED,
			 OFMEM_PHYS_RESERVED, 0);
}
#endif

/* Unmap a set of pages */
void ofmem_arch_unmap_pages(ucell virt, ucell size)
{
	unsigned long pa;
	ucell i;

	for (i = 0; i < size; i += PAGE_SIZE) {
		pa = find_pte(virt, 0);
		*(uint32_t *)pa = 0;
		virt += PAGE_SIZE;
	}

	srmmu_flush_whole_tlb(); 
}

/* Map a set of pages */
void ofmem_arch_map_pages(phys_addr_t phys, ucell virt, ucell size, ucell mode)
{
	unsigned long npages, off;
	uint32_t pte;
	unsigned long pa;

	off = phys & (PAGE_SIZE - 1);
	npages = (off + (size - 1) + (PAGE_SIZE - 1)) / PAGE_SIZE;
	phys &= ~(uint64_t)(PAGE_SIZE - 1);

	while (npages-- != 0) {
		pa = find_pte(virt, 1);

		pte = SRMMU_ET_PTE | ((phys & PAGE_MASK) >> 4);
		pte |= mode;

		*(uint32_t *)pa = pte;

		virt += PAGE_SIZE;
		phys += PAGE_SIZE;
	}
}

/* Architecture-specific OFMEM helpers */
static unsigned long
find_pte(unsigned long va, int alloc)
{
    uint32_t pte;
    void *p;
    unsigned long pa;
    int ret;

    pte = l1[(va >> SRMMU_PGDIR_SHIFT) & (SRMMU_PTRS_PER_PGD - 1)];
    if ((pte & SRMMU_ET_MASK) == SRMMU_ET_INVALID) {
        if (alloc) {
            ret = ofmem_posix_memalign(&p, SRMMU_PTRS_PER_PMD * sizeof(int),
                                 SRMMU_PTRS_PER_PMD * sizeof(int));
            if (ret != 0)
                return ret;
            pte = SRMMU_ET_PTD | ((va2pa((unsigned long)p)) >> 4);
            l1[(va >> SRMMU_PGDIR_SHIFT) & (SRMMU_PTRS_PER_PGD - 1)] = pte;
            /* barrier() */
        } else {
            return -1;
        }
    }

    pa = (pte & 0xFFFFFFF0) << 4;
    pa += ((va >> SRMMU_PMD_SHIFT) & (SRMMU_PTRS_PER_PMD - 1)) << 2;
    pte = *(uint32_t *)pa2va(pa);
    if ((pte & SRMMU_ET_MASK) == SRMMU_ET_INVALID) {
        if (alloc) {
            ret = ofmem_posix_memalign(&p, SRMMU_PTRS_PER_PTE * sizeof(void *),
                                 SRMMU_PTRS_PER_PTE * sizeof(void *));
            if (ret != 0)
                return ret;
            pte = SRMMU_ET_PTD | ((va2pa((unsigned int)p)) >> 4);
            *(uint32_t *)pa2va(pa) = pte;
        } else {
            return -2;
        }
    }

    pa = (pte & 0xFFFFFFF0) << 4;
    pa += ((va >> PAGE_SHIFT) & (SRMMU_PTRS_PER_PTE - 1)) << 2;

    return pa2va(pa);
}

ucell ofmem_arch_default_translation_mode( phys_addr_t phys )
{
	return SRMMU_REF | SRMMU_CACHE | SRMMU_PRIV;
}

ucell ofmem_arch_io_translation_mode( phys_addr_t phys )
{
	return SRMMU_REF | SRMMU_PRIV;
}

/*
 * D5.3 pgmap@ ( va -- pte )
 */
static void
pgmap_fetch(void)
{
    uint32_t pte;
    unsigned long va, pa;

    va = POP();

    pa = find_pte(va, 0);
    if (pa == 1 || pa == 2)
        goto error;
    pte = *(uint32_t *)pa;
    DPRINTF("pgmap@: va 0x%lx pa 0x%lx pte 0x%x\n", va, pa, pte);

    PUSH(pte);
    return;
 error:
    PUSH(0);
}

/*
 * D5.3 pgmap! ( pte va -- )
 */
static void
pgmap_store(void)
{
    uint32_t pte;
    unsigned long va, pa;

    va = POP();
    pte = POP();

    pa = find_pte(va, 1);
    *(uint32_t *)pa = pte;
    DPRINTF("pgmap!: va 0x%lx pa 0x%lx pte 0x%x\n", va, pa, pte);
}

/* ( -- reg ) */
static void srmmu_get_sfsr(void)
{
    PUSH(srmmu_get_fstatus());
}

void
mmu_bind_words(void)
{
    bind_func("pgmap@", pgmap_fetch);
    bind_func("pgmap!", pgmap_store);
    PUSH_xt(bind_noname_func(srmmu_get_sfsr));
    feval("to sfsr@");
}

/*
 * Switch page tables.
 */
void
init_mmu(void)
{
    unsigned int addr, i;
    unsigned long pa, va;
    int size;

    ofmem_posix_memalign((void *)&context_table, NCTX_SWIFT * sizeof(int),
                   NCTX_SWIFT * sizeof(int));
    ofmem_posix_memalign((void *)&l1, 256 * sizeof(int), 256 * sizeof(int));

    context_table[0] = (((unsigned long)va2pa((unsigned long)l1)) >> 4) |
        SRMMU_ET_PTD;

    // The same mappings in all contexts, for client_enter()
    for (i = 1; i < NCTX_SWIFT; i++) {
        context_table[i] = context_table[0];
    }
    for (i = 0; i < 256; i++) {
        l1[i] = SRMMU_ET_INVALID;
    }

    // text, rodata, data, and bss mapped to end of RAM
    va = (unsigned long)&_start;
    size = (unsigned long)&_end - (unsigned long)&_start;
    pa = va2pa(va);
    ofmem_arch_map_pages(pa, va, size, ofmem_arch_default_translation_mode(pa));
    ofmem_map_page_range(pa, va, size, ofmem_arch_default_translation_mode(pa));

    // 1:1 mapping for RAM (don't map page 0 to allow catching of NULL dereferences)
    ofmem_arch_map_pages(PAGE_SIZE, PAGE_SIZE, LOWMEMSZ - PAGE_SIZE, ofmem_arch_default_translation_mode(0));
    ofmem_map_page_range(PAGE_SIZE, PAGE_SIZE, LOWMEMSZ - PAGE_SIZE, ofmem_arch_default_translation_mode(0));

    /*
     * Flush cache
     */
    for (addr = 0; addr < 0x2000; addr += 0x10) {
        __asm__ __volatile__ ("sta %%g0, [%0] %1\n\t" : :
                              "r" (addr), "i" (ASI_M_DATAC_TAG));
        __asm__ __volatile__ ("sta %%g0, [%0] %1\n\t" : :
                              "r" (addr<<1), "i" (ASI_M_TXTC_TAG));
    }
    srmmu_set_context(0);
    srmmu_set_ctable_ptr(va2pa((unsigned long)context_table));
    srmmu_flush_whole_tlb();
}

/*
 * An operating system calls us with its own page tables. They only have those
 * of our mappings that it has decided to keep: Linux leaves out the addresses
 * from fef00000 to ffbfffff, and the Forth system is there. All of them keep
 * the image from ffd00000 on, with this code.
 *
 * So use our page tables during the call. The last 16 MB and those with the
 * heap and large devices are ours, and the other addresses are what the caller
 * has there.
 */
#define CLIENT_PGDS (SRMMU_PTRS_PER_PGD - 1)
#define HEAP_PGD    (HEAP_VIRT(0) >> SRMMU_PGDIR_SHIFT)
#define HEAP_PGDS   ((LARGE_IO_TOP - HEAP_VIRT(0)) >> SRMMU_PGDIR_SHIFT)

static unsigned long client_table;
static int client_context;

static inline uint32_t
phys_read(unsigned long pa)
{
    uint32_t val;

    __asm__ __volatile__ ("lda [%1] %2, %0\n\t" : "=r" (val) :
                          "r" (pa), "i" (ASI_M_BYPASS));
    return val;
}

/*
 * A kernel stops the timer of a sun4d machine, but it does not expect that the
 * cache controller still holds one of our interrupts: Linux for more than one
 * CPU crashes. So the first call of a kernel ends our time. Boot loaders use
 * our page tables, they keep it.
 */
static void
sun4d_stop_ticks(void)
{
    static int stopped;
    volatile uint32_t *limit = (volatile uint32_t *)counter_regs;

    if (stopped || qemu_machine_type != SUN4D_MACHINE_ID || !limit)
        return;
    stopped = 1;
    limit[0] = 0;
    (void)limit[0];
    __asm__ __volatile__ ("stha %0, [%1] %2\n\t" : :
                          "r" (1 << 14), "r" (SUN4D_CC_ICLR),
                          "i" (ASI_CONTROL) : "memory");
}

static int client_switched;

/* Returns what client_leave() needs to know: were there other page tables? */
int
client_enter(void)
{
    unsigned long table = srmmu_get_ctable_ptr();
    unsigned long pgd;
    uint32_t ptd;
    int context, i;

    client_switched = 0;
    if (table == va2pa((unsigned long)context_table))
        return 0;

    context = srmmu_get_context();
    ptd = phys_read(table + context * sizeof(uint32_t));
    if ((ptd & SRMMU_ET_MASK) != SRMMU_ET_PTD)
        return 0;
    pgd = (ptd & 0xfffffff0) << 4;
    for (i = 0; i < CLIENT_PGDS; i++) {
        if (i < HEAP_PGD || i >= HEAP_PGD + HEAP_PGDS)
            l1[i] = phys_read(pgd + i * sizeof(uint32_t));
    }

    client_table = table;
    client_context = context;

    /* The code has to be mapped all the time. Context 0 is the one of the
     * kernel. */
    if (context >= NCTX_SWIFT)
        srmmu_set_context(0);
    srmmu_set_ctable_ptr(va2pa((unsigned long)context_table));
    srmmu_flush_whole_tlb();
    sun4d_stop_ticks();
    client_switched = 1;
    return 1;
}

void
client_leave(int switched)
{
    romvec_update();
    if (!switched)
        return;

    srmmu_set_ctable_ptr(client_table);
    if (client_context >= NCTX_SWIFT)
        srmmu_set_context(client_context);
    srmmu_flush_whole_tlb();
}

/* Call a function of the program that waits for the prompt to end */
void
client_call(void (*func)(char *arg), char *arg)
{
    client_leave(client_switched);
    func(arg);
    client_enter();
}
