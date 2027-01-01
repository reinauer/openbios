/*
 * The MMU of the sun4c machines and the Sun 4/300, and memory for DMA
 *
 * A segment map for each context points to groups of page map entries.
 * There are only 128 or 256 groups for all contexts, and the contexts of the
 * firmware share them.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "arch/sparc32/ofmem_sparc32.h"
#include "arch/sparc32/rominfo.h"
#include "arch/sparc32/sun4c.h"
#include "boot.h"
#include "romvec.h"
#include "iommu.h"

/* What the kernels know as the memory of the firmware ends here. They leave
 * its mappings alone, so the registers of the console have to be in it. */
#define IOMEM_BASE	0xffed0000
#define IOMEM_TOP	0xfff00000

/* The DMA controllers go through the MMU, but reach only the last megabyte */
#define DVMA_BASE	0xfff00000
#define DVMA_SIZE	0x20000

/* Memory with the same virtual address. A 4/60 has groups for 32 MB. */
#define LOWMEM_SIZE	0x1000000

/* Nothing is mapped here */
#define TEST_VA		0xe0000000

#define NUM_PMEGS	256

static uint8_t pmeg_used[NUM_PMEGS];
static unsigned int pmeg_mask, no_pmeg;

ucell ofmem_arch_get_iomem_base(void)
{
	return IOMEM_BASE;
}

ucell ofmem_arch_get_iomem_top(void)
{
	return IOMEM_TOP;
}

ucell ofmem_arch_default_translation_mode(phys_addr_t phys)
{
	return S4C_PTE_KERNEL;
}

ucell ofmem_arch_io_translation_mode(phys_addr_t phys)
{
	return S4C_PTE_KERNEL;
}

static unsigned int segment(unsigned long va)
{
	return s4c_segment(va) & pmeg_mask;
}

unsigned int mmu_pmegs(void)
{
	return pmeg_mask + 1;
}

/* Is context 8 another one than context 0? */
unsigned int mmu_contexts(void)
{
	unsigned int context = s4c_control_byte(S4C_CONTEXT), other;

	s4c_set_control_byte(S4C_CONTEXT, 0);
	s4c_set_segment(TEST_VA, 0);
	s4c_set_control_byte(S4C_CONTEXT, 8);
	other = segment(TEST_VA);
	s4c_set_control_byte(S4C_CONTEXT, 0);
	s4c_set_segment(TEST_VA, no_pmeg);
	s4c_set_control_byte(S4C_CONTEXT, context);
	return other ? 16 : 8;
}

/* The firmware is there in all contexts */
static void set_segment(unsigned long va, unsigned int pmeg)
{
	unsigned int context = s4c_control_byte(S4C_CONTEXT), i;

	for (i = 0; i < S4C_CONTEXTS; i++) {
		s4c_set_control_byte(S4C_CONTEXT, i);
		s4c_set_segment(va, pmeg);
	}
	s4c_set_control_byte(S4C_CONTEXT, context);
}

/*
 * A kernel takes the groups below the lowest one of the firmware, and wants
 * the groups of its own memory in order. So the firmware begins at the end.
 */
static unsigned int find_pmeg(unsigned long va)
{
	unsigned int i;

	if (va >= OF_CODE_START) {
		for (i = no_pmeg; i-- > 0; ) {
			if (!pmeg_used[i])
				return i;
		}
	} else {
		for (i = 0; i < no_pmeg; i++) {
			if (!pmeg_used[i])
				return i;
		}
	}
	return no_pmeg;
}

static int alloc_pmeg(unsigned long va)
{
	unsigned int i = find_pmeg(va);

	if (i == no_pmeg) {
		printk("No page map entries are left for %lx\n", va);
		return -1;
	}
	pmeg_used[i] = 1;
	va &= -S4C_SEG_SIZE;
	set_segment(va, i);
	for (i = 0; i < S4C_SEG_SIZE; i += PAGE_SIZE)
		s4c_set_pte(va + i, 0);
	return 0;
}

static int valid_va(unsigned long va)
{
	return va < 0x20000000 || va >= 0xe0000000;
}

/* The upper half of a physical address is 0 for memory and 1 for devices */
void ofmem_arch_map_pages(phys_addr_t phys, ucell virt, ucell size, ucell mode)
{
	unsigned int off = phys & (PAGE_SIZE - 1);
	uint32_t pte = mode | ((uint32_t)phys >> PAGE_SHIFT & S4C_PTE_FRAME);

	if (phys >> 32)
		pte |= S4C_PTE_IO | S4C_PTE_NC;
	for (size += off, virt &= PAGE_MASK; size; virt += PAGE_SIZE, pte++) {
		if (!valid_va(virt))
			return;
		if (segment(virt) == no_pmeg && alloc_pmeg(virt))
			return;
		s4c_set_pte(virt, pte);
		size -= size > PAGE_SIZE ? PAGE_SIZE : size;
	}
}

void ofmem_arch_unmap_pages(ucell virt, ucell size)
{
	unsigned int pmeg, i;
	unsigned long seg;

	while (size) {
		if (!valid_va(virt))
			return;
		pmeg = segment(virt);
		if (pmeg != no_pmeg) {
			s4c_set_pte(virt, 0);
			seg = virt & -S4C_SEG_SIZE;
			for (i = 0; i < S4C_SEG_SIZE; i += PAGE_SIZE) {
				if (s4c_pte(seg + i) & S4C_PTE_V)
					break;
			}
			if (i == S4C_SEG_SIZE) {
				set_segment(seg, no_pmeg);
				pmeg_used[pmeg] = 0;
			}
		}
		virt += PAGE_SIZE;
		size -= size > PAGE_SIZE ? PAGE_SIZE : size;
	}
}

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
	ofmem_claim_phys(end - ROM_IMAGE_SPAN, ROM_IMAGE_SPAN, 0);
	/* The MMU has no entries for these */
	ofmem_claim_virt(0x20000000, 0xc0000000, 0);
}

void init_mmu(void)
{
	unsigned long va, end = (unsigned long)&_end;
	unsigned long start = (unsigned long)&_start;
	uint32_t base, size;

	/* The machines have 128 or 256 groups. With 128, the upper bit of the
	 * number does not count. The last group has to be empty at the end. */
	s4c_set_segment(0, S4C_NO_PMEG);
	s4c_set_pte(0, 1);
	s4c_set_segment(0, S4C_NO_PMEG >> 1);
	pmeg_mask = s4c_pte(0) & 1 ? 0x7f : 0xff;
	s4c_set_segment(0, S4C_NO_PMEG);
	s4c_set_pte(0, 0);
	no_pmeg = pmeg_mask;

	/* Copy the pages of the firmware to a group at the end */
	for (va = start; va < end; va += S4C_SEG_SIZE) {
		unsigned int pmeg = find_pmeg(va), i;

		pmeg_used[pmeg] = 1;
		s4c_set_segment(TEST_VA, pmeg);
		for (i = 0; i < S4C_SEG_SIZE; i += PAGE_SIZE)
			s4c_set_pte(TEST_VA + i, s4c_pte(va + i));
		set_segment(va, pmeg);
	}
	/* Remove what else the starter has used */
	for (va = 0; va != 0x20000000; va += S4C_SEG_SIZE)
		set_segment(va, no_pmeg);
	for (va = 0xe0000000; va; va += S4C_SEG_SIZE) {
		if (va < start || va >= end)
			set_segment(va, no_pmeg);
	}

	va = start;
	size = (end - va + PAGE_SIZE - 1) & PAGE_MASK;
	ofmem_arch_map_pages(va2pa(va), va, size, S4C_PTE_KERNEL);
	ofmem_map_page_range(va2pa(va), va, size, S4C_PTE_KERNEL);

	/* Leave out the first page to find null pointers */
	memory_bank(0, &base, &size);
	if (size > LOWMEM_SIZE)
		size = LOWMEM_SIZE;
	size -= PAGE_SIZE;
	ofmem_arch_map_pages(PAGE_SIZE, PAGE_SIZE, size, S4C_PTE_KERNEL);
	ofmem_map_page_range(PAGE_SIZE, PAGE_SIZE, size, S4C_PTE_KERNEL);

	s4c_set_control_byte(S4C_ENABLE,
			     s4c_control_byte(S4C_ENABLE) | S4C_ENABLE_DVMA);
}

/* ( va -- pte ) */
static void pgmap_fetch(void)
{
	PUSH(s4c_pte(POP()));
}

/* ( pte va -- ) */
static void pgmap_store(void)
{
	ucell va = POP();
	ucell pte = POP();

	if (segment(va) != no_pmeg || !alloc_pmeg(va))
		s4c_set_pte(va, pte);
}

/* ( va -- pmeg ) */
static void segmap_fetch(void)
{
	PUSH(segment(POP()));
}

/* Reading the error registers clears them. ( -- error ) */
static void fault_status(void)
{
	uint32_t value = s4c_control(S4C_SYNC_ERROR);

	s4c_control(S4C_SYNC_ERROR + 4);
	value |= s4c_control(S4C_ASYNC_ERROR);
	s4c_control(S4C_ASYNC_ERROR + 4);
	PUSH(value);
}

void mmu_bind_words(void)
{
	bind_func("pgmap@", pgmap_fetch);
	bind_func("pgmap!", pgmap_store);
	bind_func("segmap@", segmap_fetch);
	PUSH_xt(bind_noname_func(fault_status));
	feval("to sfsr@");
}

/* DMA uses virtual addresses */

void init_dvma(void)
{
	phys_addr_t phys = ofmem_claim_phys(-1, DVMA_SIZE, PAGE_SIZE);

	ofmem_claim_virt(DVMA_BASE, DVMA_SIZE, 0);
	ofmem_map(phys, DVMA_BASE, DVMA_SIZE,
		  ofmem_arch_io_translation_mode(phys));
	mem_init(&cdvmem, (char *)DVMA_BASE, (char *)DVMA_BASE + DVMA_SIZE);
}

void *dvma_alloc(int size)
{
	return mem_alloc(&cdvmem, (size + PAGE_SIZE - 1) & PAGE_MASK, PAGE_SIZE);
}

void dvma_sync(unsigned char *va, int size)
{
}

unsigned int dvma_map_in(unsigned char *va)
{
	return (unsigned long)va;
}

#ifdef CONFIG_SUN4
/*
 * The programs for sun4 have their own segment map for the addresses that DMA
 * can reach. Our buffers need them while a driver runs, so the segments of the
 * program move to other addresses that long.
 */
#define DVMA_SEGMENTS	((-DVMA_BASE) / S4C_SEG_SIZE)

static uint16_t our_dvma[DVMA_SEGMENTS];
static uint16_t program_dvma[DVMA_SEGMENTS], program_test[DVMA_SEGMENTS];

/* All of our memory is behind this address. Programs get what is below. */
uint32_t firmware_memory(void)
{
	uint32_t pte, frame, lowest = S4C_PTE_FRAME;
	unsigned long va;

	for (va = OF_CODE_START; va; va += PAGE_SIZE) {
		if (segment(va) == no_pmeg)
			continue;
		pte = s4c_pte(va);
		frame = pte & S4C_PTE_FRAME;
		if ((pte & S4C_PTE_V) && !(pte & S4C_PTE_IO) && frame < lowest)
			lowest = frame;
	}
	return lowest << PAGE_SHIFT;
}

/* Before a program starts */
void dvma_keep(void)
{
	unsigned int i;

	for (i = 0; i < DVMA_SEGMENTS; i++)
		our_dvma[i] = s4c_segment(DVMA_BASE + i * S4C_SEG_SIZE);
}

/* Returns where the program's buffer is now */
void *dvma_enter(void *buffer)
{
	unsigned long va = (unsigned long)buffer;
	unsigned int i;

	for (i = 0; i < DVMA_SEGMENTS; i++) {
		program_dvma[i] = s4c_segment(DVMA_BASE + i * S4C_SEG_SIZE);
		program_test[i] = s4c_segment(TEST_VA + i * S4C_SEG_SIZE);
		s4c_set_segment(TEST_VA + i * S4C_SEG_SIZE, program_dvma[i]);
		s4c_set_segment(DVMA_BASE + i * S4C_SEG_SIZE, our_dvma[i]);
	}
	if (va >= DVMA_BASE)
		va = va - DVMA_BASE + TEST_VA;
	return (void *)va;
}

void dvma_leave(void)
{
	unsigned int i;

	for (i = 0; i < DVMA_SEGMENTS; i++) {
		s4c_set_segment(DVMA_BASE + i * S4C_SEG_SIZE, program_dvma[i]);
		s4c_set_segment(TEST_VA + i * S4C_SEG_SIZE, program_test[i]);
	}
}
#endif

/* Kernels copy the segments of the firmware into each context */
int client_enter(void)
{
	return 0;
}

void client_leave(int switched)
{
	romvec_update();
}

void client_call(void (*func)(char *arg), char *arg)
{
	client_leave(0);
	func(arg);
}
