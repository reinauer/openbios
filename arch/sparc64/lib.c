/* lib.c
 * tag: simple function library
 *
 * Copyright (C) 2003 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/vsprintf.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "spitfire.h"
#include "libopenbios/sys_info.h"
#include "boot.h"
#include "cpustate.h"
#include "asm/asi.h"

#include "arch/sparc64/ofmem_sparc64.h"

static unsigned long heap_slab_va;
static phys_addr_t heap_slab_pa;
static unsigned long heap_slab_size;

void
sparc64_register_heap_slab(unsigned long va, phys_addr_t pa, unsigned long size)
{
    heap_slab_va = va;
    heap_slab_pa = pa;
    heap_slab_size = size;
}

/* Private functions for mapping between physical/virtual addresses */
phys_addr_t
va2pa(unsigned long va)
{
    if ((va >= (unsigned long)&_start) &&
        (va < (unsigned long)&_end))
        return va - va_shift;
    if (heap_slab_size && va >= heap_slab_va && va < heap_slab_va + heap_slab_size)
        return heap_slab_pa + (va - heap_slab_va);
    return va;
}

unsigned long
pa2va(phys_addr_t pa)
{
    if ((pa + va_shift >= (unsigned long)&_start) &&
        (pa + va_shift < (unsigned long)&_end))
        return pa + va_shift;
    if (heap_slab_size && pa >= heap_slab_pa && pa < heap_slab_pa + heap_slab_size)
        return heap_slab_va + (unsigned long)(pa - heap_slab_pa);
    return pa;
}

void ofmem_walk_boot_map(translation_entry_cb cb)
{
    unsigned long phys, virt, size, mode, data, mask;
    unsigned int i;

    for (i = 0; i < 64; i++) {
        data = spitfire_get_dtlb_data(i);
        if (data & SPITFIRE_TTE_VALID) {
            switch ((data >> 61) & 3) {
            default:
            case 0x0: /* 8k */
                mask = 0xffffffffffffe000ULL;
                size = PAGE_SIZE_8K;
                break;
            case 0x1: /* 64k */
                mask = 0xffffffffffff0000ULL;
                size = PAGE_SIZE_64K;
                break;
            case 0x2: /* 512k */
                mask = 0xfffffffffff80000ULL;
                size = PAGE_SIZE_512K;
                break;
            case 0x3: /* 4M */
                mask = 0xffffffffffc00000ULL;
                size = PAGE_SIZE_4M;
                break;
            }

            virt = spitfire_get_dtlb_tag(i);
            virt &= mask;

            /* extract 41bit physical address */
            phys = data & 0x000001fffffff000ULL;
			phys &= mask;

			mode = data & 0xfff;

			cb(phys, virt, size, mode);
        }
    }
}

/*
 * D5.3 pgmap@ ( va -- tte )
 */
static void
pgmap_fetch(void)
{
    unsigned long va, tte_data;

    va = POP();

    tte_data = find_tte(va);
    if (tte_data == -1)
        goto error;

    /* return tte_data */
    PUSH(tte_data);
    return;

error:
    /* If we get here, there was no entry */
    PUSH(0);
}

/*
  ( index tte_data vaddr -- ? )
*/
static void
dtlb_load(void)
{
    unsigned long vaddr, tte_data, idx;

    vaddr = POP();
    tte_data = POP();
    idx = POP();
    dtlb_load3(vaddr, tte_data, idx);
}

/* The registers that bug() shows do not tell the address */
static void
no_translation(unsigned long va)
{
	printk("\nNo translation for 0x%lx\n", va);
	bug();
}

extern volatile int sparc64_peek_active;
extern volatile int sparc64_peek_fault;
extern int sparc64_probe_read(unsigned long addr, int size, uint64_t *val);
extern int sparc64_probe_write(unsigned long addr, int size, uint64_t val);
void sparc64_arch_peek(void);
void sparc64_arch_poke(void);

void
firmware_lock(void)
{
	unsigned long me, old;

	asm volatile("ldxa [%%g0] %1, %0" : "=r" (me) : "i" (ASI_UPA_CONFIG));
	me = ((me >> 17) & (MAX_CPUS - 1)) + 1;
	do {
		old = me;
		asm volatile("casx [%1], %%g0, %0"
			     : "+r" (old) : "r" (&firmware_owner) : "memory");
	} while (old != 0 && old != me);
	asm volatile("membar #LoadLoad | #LoadStore" : : : "memory");
	firmware_depth++;
}

void
firmware_unlock(void)
{
	unsigned long depth = firmware_depth - 1;

	firmware_depth = depth;
	asm volatile("membar #StoreStore | #LoadStore" : : : "memory");
	if (depth == 0)
		firmware_owner = 0;
}

/* The operating system can set va>tte-data to a word of its own. It finds the
   translations then: ( addr cnum -- false | tte-data true ) */
static unsigned long
client_tte(unsigned long va)
{
	ucell args[2] = { va, 0 };
	ucell results[2] = { 0, 0 };

	enterforth_trap(*va2ttedata, args, 2, results, 2);
	return results[0] ? results[1] : 0;
}

/* The translation of a page, or 0 */
static unsigned long
miss_tte(unsigned long va)
{
	unsigned long tte_data;

	/* Another processor can be changing the translations */
	firmware_lock();
	if (va2ttedata && *va2ttedata != 0) {
		tte_data = client_tte(va);
	} else {
		/* Search the ofmem linked list for this virtual address */
		tte_data = find_tte(va);
		if (tte_data == -1UL)
			tte_data = 0;
	}
	firmware_unlock();
	return tte_data;
}

/* MMU D-TLB miss handler */
void
dtlb_miss_handler(void)
{
	unsigned long faultva, tte_data;

	/* Grab fault address from MMU and round to nearest 8k page */
	faultva = dtlb_faultva();
	faultva >>= 13;
	faultva <<= 13;

	tte_data = miss_tte(faultva);

	if (tte_data) {
		/* Update MMU */
		dtlb_load2(faultva, tte_data);
	} else {
		if (sparc64_peek_active) {
			sparc64_peek_fault = 1;
			return;
		}
		/* If we got here, there was no translation so fail */
		no_translation(faultva);
	}

}

void
sparc64_arch_peek(void)
{
	ucell size = POP();
	unsigned long addr = (unsigned long)POP();
	uint64_t val = 0;
	int err;

	sparc64_peek_fault = 0;
	sparc64_peek_active = 1;
	asm volatile("membar #Sync" ::: "memory");
	err = sparc64_probe_read(addr, size, &val);
	sparc64_peek_active = 0;

	if (err || sparc64_peek_fault) {
		PUSH(0);
	} else {
		PUSH((ucell)val);
		PUSH(-1);
	}
}

void
sparc64_arch_poke(void)
{
	ucell size = POP();
	unsigned long addr = (unsigned long)POP();
	uint64_t val = (uint64_t)POP();
	int err;

	sparc64_peek_fault = 0;
	sparc64_peek_active = 1;
	asm volatile("membar #Sync" ::: "memory");
	err = sparc64_probe_write(addr, size, val);
	sparc64_peek_active = 0;

	if (err || sparc64_peek_fault) {
		PUSH(0);
	} else {
		PUSH(-1);
	}
}

/*
  ( index tte_data vaddr -- ? )
*/
static void
itlb_load(void)
{
    unsigned long vaddr, tte_data, idx;

    vaddr = POP();
    tte_data = POP();
    idx = POP();
    itlb_load3(vaddr, tte_data, idx);
}

/* MMU I-TLB miss handler */
void
itlb_miss_handler(void)
{
	unsigned long faultva, tte_data;

	/* Grab fault address from MMU and round to nearest 8k page */
	faultva = itlb_faultva();
	faultva >>= 13;
	faultva <<= 13;

	tte_data = miss_tte(faultva);

	if (tte_data) {
		/* Update MMU */
		itlb_load2(faultva, tte_data);
	} else {
		/* If we got here, there was no translation so fail */
		no_translation(faultva);
	}
}

void
prom_debug_handler(void)
{
	/* Execute the current debugger-hook */
	feval("debugger-hook");
}

void ob_mmu_init(void)
{
    /* Install shared Forth IEEE 1275 section 3.6.5 /memory and /virtual-memory
     * methods plus CIF claim/release via ofmem_register(). */
    ofmem_register(find_dev("/memory"), find_dev("/virtual-memory"));

    /* Bind SPARC64 Spitfire-specific hardware TLB load methods */
    push_str("/virtual-memory");
    fword("find-device");
    bind_func("SUNW,dtlb-load", dtlb_load);
    bind_func("SUNW,itlb-load", itlb_load);

    fword("sparc64-init-memory-reg");

    /* Other MMU functions */
    PUSH(0);
    fword("active-package!");
    bind_func("pgmap@", pgmap_fetch);

    /* Find address of va2ttedata defer word contents for MMU miss handlers */
    feval("['] va>tte-data >body");
    va2ttedata = (ucell *)cell2pointer(POP());
}

void arch_halt(void)
{
    __asm__ __volatile__("wrpr %g0, 15, %pil");
    for (;;)
        ;
}
