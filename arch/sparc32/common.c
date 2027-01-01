/* tag: what the sun4m and sun4c machines have in common
 *
 * Copyright (C) 2003 Patrick Mauritz, Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/openbios.h"
#include "libopenbios/bindings.h"
#include "libopenbios/heap.h"
#include "libopenbios/sys_info.h"
#include "kernel/kernel.h"
#include "drivers/drivers.h"
#include "drivers/timer.h"
#include "arch/sparc32/ofmem_sparc32.h"
#include "openbios.h"
#include "boot.h"
#include "romvec.h"
#include "psr.h"
#include "iommu.h"
#include "sun4d.h"

void setup_timers(void)
{
}

void udelay(unsigned int usecs)
{
}

void mdelay(unsigned int msecs)
{
}

/* Claim a 64K-aligned slab from OFMEM for the heap of C and Forth */
void init_memory(ucell virt, ucell size)
{
    phys_addr_t phys;

    phys = ofmem_claim_phys(-1, size, 64 * 1024);
    if (!phys)
        printk("panic: not enough physical memory on host system.\n");

    /* It may be in the range that ofmem_init() has reserved for us */
    ofmem_claim_virt(virt, size, 0);

    ofmem_map(phys, virt, size, ofmem_arch_default_translation_mode(phys));

    sparc32_register_heap_slab(virt, phys, size);
    heap_add_region(cell2pointer(virt), size);
}

/* Milliseconds, counted by the timer. A kernel may keep our interrupt handler
 * for a while with its own page tables, so this is not in Forth memory. */
volatile uint32_t obp_ticks;

unsigned long long get_ticks(void)
{
    return obp_ticks;
}

/* Let the timer, which has level 14, count the time. Drivers need that. */
void start_ticks(void)
{
    put_psr((get_psr() & ~PSR_PIL) | (13 << 8));
}

volatile struct sun4m_timer_regs *counter_regs;

/* A kernel that has ended has stopped the timer, and its interrupts would go
 * to the trap table of that kernel */
void restart_ticks(void)
{
    volatile uint32_t *timer = (volatile uint32_t *)counter_regs;

    __asm__ __volatile__ ("wr %0, 0, %%tbr\n\tnop\n\tnop\n\tnop\n\t" : :
                          "r" (trap_table));
    if (timer) {
#ifdef CONFIG_SUN4C
        timer[3] = 10000 << 10;
#else
        if (qemu_machine_type != SUN4D_MACHINE_ID)
            timer[0x10010 / 4] = 0xfffffffe;    /* no free running timer */
        timer[0] = 10000 << 10;
        timer[3] = 1;
#endif
    }
    start_ticks();
}

/* ( size -- virt ) */
static void
dma_alloc(void)
{
    ucell size = POP();
    unsigned long *va;

    va = dvma_alloc(size);

    PUSH(pointer2cell(va));
}

/* ( virt devaddr size -- ) */
static void
dma_sync(void)
{
    ucell size = POP();
    POP();
    ucell virt = POP();

    dvma_sync(cell2pointer(virt), size);
}

/* ( virt size cacheable? -- devaddr ) */
static void
dma_map_in(void)
{
    unsigned int iova;

    POP();
    POP();
    ucell virt = POP();

    iova = dvma_map_in(cell2pointer(virt));
    PUSH((ucell)iova);
}

/* ( lo hi size -- virt ) */
static void forth_ofmem_map_io(void)
{
    ucell size = POP();
    uint64_t hi = POP();
    uint64_t lo = (uint32_t)POP();
    phys_addr_t pa = (hi << 32) | lo;

    PUSH(ofmem_map_io(pa, size));
}

/* ( virt size -- ) */
static void forth_ofmem_release_io(void)
{
    ucell size = POP();
    ucell virt = POP();

    ofmem_release_io(virt, size);
}

static void forth_set_counter_regs(void)
{
    counter_regs = cell2pointer(POP());
}

/* ( -- done? ) */
static void forth_obp_sync(void)
{
    PUSH(obp_sync() ? -1 : 0);
}

void sparc32_bind_words(void)
{
    bind_func("(sparc32-dma-alloc)", dma_alloc);
    feval("['] (sparc32-dma-alloc) to sparc32-dma-new");
    bind_func("(sparc32-dma-sync)", dma_sync);
    feval("['] (sparc32-dma-sync) to (dma-sync)");
    bind_func("(sparc32-dma-map-in)", dma_map_in);
    feval("['] (sparc32-dma-map-in) to (dma-map-in)");

    bind_func("(ofmem-map-io)", forth_ofmem_map_io);
    bind_func("ofmem-release-io", forth_ofmem_release_io);
    bind_func("(set-counter-regs)", forth_set_counter_regs);
    bind_func("(obp-sync)", forth_obp_sync);
    feval(":noname client-waits? if (obp-sync) else false then ; to (sync)");
}

int start_forth(void (*init)(void))
{
	PC = load_dictionary((const char *)sys_info.dict_start,
			     (ucell)((uintptr_t)sys_info.dict_end -
				     (uintptr_t)sys_info.dict_start));
	if (!PC) {
		printk("panic: no dictionary entry point.\n");
		return -1;
	}

	forth_init();
	heap_bind_forth();

#ifdef CONFIG_DEBUG_BOOT
	printk("forth started.\n");
#endif

	PUSH_xt(bind_noname_func(init));
	fword("PREPOST-initializer");

#ifdef CONFIG_DEBUG_DICTIONARY
	printk("Jumping to dictionary...\n");
#endif

	enterforth((xt_t)PC);

	return 0;
}
