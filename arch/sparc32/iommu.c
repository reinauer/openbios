/**
 ** Proll (PROM replacement)
 ** iommu.c: Functions for DVMA management.
 ** Copyright 1999 Pete Zaitcev
 ** This code is licensed under GNU General Public License.
 **/
#include "config.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "libopenbios/ofmem.h"
#include "drivers/drivers.h"
#include "iommu.h"
#include "arch/sparc32/ofmem_sparc32.h"
#include "arch/sparc32/asi.h"
#include "arch/sparc32/pgtsrmmu.h"

#ifdef CONFIG_DEBUG_IOMMU
#define DPRINTF(fmt, args...)                   \
    do { printk(fmt , ##args); } while (0)
#else
#define DPRINTF(fmt, args...)
#endif

/*
 * IOMMU parameters
 */
struct iommu {
    struct iommu_regs *regs;
    volatile unsigned int *page_table;
    unsigned long plow;     /* Base bus address */
    unsigned long pphys;    /* Base phys address */
};

static struct iommu ciommu;

static void
iommu_invalidate(struct iommu_regs *iregs)
{
    iregs->tlbflush = 0;
}

/*
 * XXX This is a problematic interface. We alloc _memory_ which is uncached.
 * So if we ever reuse allocations somebody is going to get uncached pages.
 * Returned address is always aligned by page.
 * BTW, we were not going to give away anonymous storage, were we not?
 */
void *
dvma_alloc(int size)
{
    void *va;
    unsigned int pa, iova;
    unsigned int npages;
    unsigned int mva, mpa;
    unsigned int i;
    volatile unsigned int *iopte;
    struct iommu *t = &ciommu;

    npages = (size + (PAGE_SIZE-1)) / PAGE_SIZE;
    iova = (unsigned int)mem_alloc(&cdvmem, npages * PAGE_SIZE, PAGE_SIZE);
    if (iova == 0)
        return NULL;

    pa = t->pphys + (iova - t->plow);
    va = (void *)pa2va((unsigned long)pa);

    /*
     * Change page attributes in MMU to uncached.
     */
    mva = (unsigned int) va;
    mpa = (unsigned int) pa;
    ofmem_arch_map_pages(mpa, mva, npages * PAGE_SIZE, ofmem_arch_io_translation_mode(mpa));

    /*
     * Map into IOMMU page table.
     */
    mpa = (unsigned int) pa;
    iopte = &t->page_table[(iova - t->plow) / PAGE_SIZE];
    for (i = 0; i < npages; i++) {
        *iopte++ = MKIOPTE(mpa);
        mpa += PAGE_SIZE;
    }

    return va;
}

void
dvma_sync(unsigned char *va, int size)
{
    /* Synchronise the VA address region after DMA */
    unsigned long virt = pointer2cell(va);
    unsigned long page;

    for (page = (unsigned long)virt; page < virt + size; page += PAGE_SIZE) {
        srmmu_flush_tlb_page(page);
    }
}

unsigned int
dvma_map_in(unsigned char *va)
{
    /* Convert from VA to IOVA */
    unsigned int pa, iova;
    struct iommu *t = &ciommu;

    pa = va2pa((unsigned int)va);
    iova = t->plow + (pa - t->pphys);

    return iova;
}

#define DVMA_SIZE 0x10000

/* Memory for DMA, at the start of the range that the IOMMU maps */
static void
dvma_init(struct iommu *t)
{
    unsigned int pva;
    int ret;

    mem_init(&cdvmem, (char*)t->plow, (char *)(t->plow + DVMA_SIZE));
    ret = ofmem_posix_memalign((void *)&pva, PAGE_SIZE, DVMA_SIZE);
    if (ret != 0) {
        DPRINTF("Cannot allocate IOMMU phys size [0x%x]\n", DVMA_SIZE);
        arch_halt();
    }
    t->pphys = va2pa(pva);
}

/* Give the page table of the firmware to the IOMMU, at the start and when a
 * kernel has ended that had its own */
void
iommu_restart(void)
{
    struct iommu_regs *regs = ciommu.regs;

    if (regs == NULL)
        return;
    regs->control = (regs->control & ~IOMMU_CTRL_RNGE) |
                    IOMMU_RNGE_32MB | IOMMU_CTRL_ENAB;
    regs->base = va2pa((unsigned long)ciommu.page_table) >> 4;
    iommu_invalidate(regs);
}

/*
 * Initialize IOMMU
 * This looks like initialization of CPU MMU but
 * the routine is higher in food chain.
 */
static struct iommu_regs *
iommu_init(struct iommu *t, uint64_t base)
{
    unsigned int *ptab;
    int ptsize;
#ifdef CONFIG_DEBUG_IOMMU
    unsigned int impl, vers;
#endif
    struct iommu_regs *regs;
    int ret;
    unsigned long vasize;

    regs = (struct iommu_regs *)ofmem_map_io(base, IOMMU_REGS);
    if (regs == NULL) {
        DPRINTF("Cannot map IOMMU\n");
        arch_halt();
    }
    t->regs = regs;
#ifdef CONFIG_DEBUG_IOMMU
    impl = (regs->control & IOMMU_CTRL_IMPL) >> 28;
    vers = (regs->control & IOMMU_CTRL_VERS) >> 24;
#endif

    t->plow = 0xfe000000;		/* End - 32 MB */
    /* Size of VA region that we manage */
    vasize = 0x2000000; /* 32 MB */

    /* Allocate IOMMU page table */
    /* Tremendous alignment causes great waste... */
    ptsize = (vasize / PAGE_SIZE) * sizeof(int);
    ret = ofmem_posix_memalign((void *)&ptab, ptsize, ptsize);
    if (ret != 0) {
        DPRINTF("Cannot allocate IOMMU table [0x%x]\n", ptsize);
        arch_halt();
    }
    t->page_table = ptab;

    iommu_restart();

    DPRINTF("IOMMU: impl %d vers %d page table at 0x%p (pa 0x%lx) of size %d bytes\n",
            impl, vers, t->page_table, va2pa((unsigned long)ptab), ptsize);

    dvma_init(t);
    return regs;
}

/* The io-unit of a sun4d machine: the page table for the last 64 MB is in
 * memory of its own, and there is nothing to invalidate. */
#define IOUNIT_DVMA     0xfc000000
#define IOUNIT_XPT_SIZE 0x10000

void
ob_init_iounit(uint64_t base)
{
    unsigned int i;

    ciommu.page_table = (unsigned int *)ofmem_map_io(base, IOUNIT_XPT_SIZE);
    if (ciommu.page_table == NULL) {
        DPRINTF("Cannot map the page table of the io-unit\n");
        arch_halt();
    }
    for (i = 0; i < IOUNIT_XPT_SIZE / sizeof(int); i++)
        ciommu.page_table[i] = 0;

    ciommu.plow = IOUNIT_DVMA;
    dvma_init(&ciommu);
}

void
ob_init_iommu(uint64_t base)
{
    struct iommu_regs *regs;

    regs = iommu_init(&ciommu, base);

    PUSH(base & 0xffffffff);
    PUSH(base >> 32);
    PUSH(IOMMU_REGS);
    PUSH(pointer2cell(regs));
    fword("sparc32-set-iommu");
}
