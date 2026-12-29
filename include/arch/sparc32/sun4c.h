/*
 * The MMU and the control registers of the sun4c machines and the Sun 4/300
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _SPARC32_SUN4C_H
#define _SPARC32_SUN4C_H

/* Addresses in ASI_CONTROL */
#define S4C_CONTEXT	0x30000000	/* byte */
#define S4C_ENABLE	0x40000000	/* byte */
#define S4C_SYNC_ERROR	0x60000000
#define S4C_ASYNC_ERROR	0x60000008
#define S4C_CACHE_TAGS	0x80000000
#define S4C_UART	0xf0000000	/* the serial ports, without the MMU */

#define S4C_ENABLE_RUN	0x80		/* fetch through the MMU */
#define S4C_ENABLE_DVMA	0x20
#define S4C_ENABLE_CACHE 0x10
#define S4C_ENABLE_RESET 0x04

/* The segment map tells which group of page map entries a segment uses. It
 * has 64 pages of 4 KB, or 32 pages of 8 KB on sun4. The last group stays
 * empty. Virtual addresses begin with 000 or 111. */
#ifdef CONFIG_SUN4
#define S4C_PAGE_SHIFT	13
#define S4C_PTE_FRAME	0x7ffff
#else
#define S4C_PAGE_SHIFT	12
#define S4C_PTE_FRAME	0xffff
#endif
#define S4C_PAGE_SIZE	(1 << S4C_PAGE_SHIFT)
#define S4C_SEG_SHIFT	18
#define S4C_SEG_SIZE	(1 << S4C_SEG_SHIFT)
#define S4C_NO_PMEG	0xff
#define S4C_CONTEXTS	16

#define S4C_PTE_V	0x80000000
#define S4C_PTE_W	0x40000000
#define S4C_PTE_S	0x20000000
#define S4C_PTE_NC	0x10000000
#define S4C_PTE_IO	0x04000000
#define S4C_PTE_KERNEL	(S4C_PTE_V | S4C_PTE_W | S4C_PTE_S | S4C_PTE_NC)

/* Device registers */
#ifdef CONFIG_SUN4
#define S4C_TIMER	0xef000000
#define S4C_ROM_PHYS	0xf8000000
#else
#define S4C_TIMER	0xf3000000
#define S4C_ROM_PHYS	0x06000000
#endif
#define S4C_INT_ENABLE	0xf5000000	/* byte */

#define S4C_ROM_SIZE	0x80000

/* Virtual addresses while the ROM starts, in this order */
#define S4C_START_ROM	0xfe000000
#define S4C_START_RAM	0xfe080000	/* the first segment of memory */
#define S4C_START_TEST	0xfe0c0000	/* to look for memory */
/* ROM_IMAGE_SPAN for the firmware. A sun4 has its vector in the second page. */
#ifdef CONFIG_SUN4
#define S4C_IMAGE_VA	0xffe80000
#else
#define S4C_IMAGE_VA	0xffd00000
#endif
#define S4C_START_PMEGS	8

#ifndef __ASSEMBLY
static inline unsigned int s4c_control_byte(unsigned long addr)
{
	unsigned int value;

	__asm__ __volatile__("lduba [%1] 0x02, %0" : "=r" (value) : "r" (addr));
	return value;
}

static inline void s4c_set_control_byte(unsigned long addr, unsigned int value)
{
	__asm__ __volatile__("stba %0, [%1] 0x02\n\tnop\n\tnop"
			     : : "r" (value), "r" (addr) : "memory");
}

static inline uint32_t s4c_control(unsigned long addr)
{
	uint32_t value;

	__asm__ __volatile__("lda [%1] 0x02, %0" : "=r" (value) : "r" (addr));
	return value;
}

/* An entry of the segment map has 16 bits on sun4 */
#ifdef CONFIG_SUN4
#define S4C_LDSEG	"lduha"
#define S4C_STSEG	"stha"
#else
#define S4C_LDSEG	"lduba"
#define S4C_STSEG	"stba"
#endif

static inline unsigned int s4c_segment(unsigned long va)
{
	unsigned int value;

	__asm__ __volatile__(S4C_LDSEG " [%1] 0x03, %0" : "=r" (value) : "r" (va));
	return value;
}

static inline void s4c_set_segment(unsigned long va, unsigned int pmeg)
{
	__asm__ __volatile__(S4C_STSEG " %0, [%1] 0x03\n\tnop\n\tnop"
			     : : "r" (pmeg), "r" (va) : "memory");
}

static inline uint32_t s4c_pte(unsigned long va)
{
	uint32_t value;

	__asm__ __volatile__("lda [%1] 0x04, %0" : "=r" (value) : "r" (va));
	return value;
}

static inline void s4c_set_pte(unsigned long va, uint32_t pte)
{
	__asm__ __volatile__("sta %0, [%1] 0x04\n\tnop\n\tnop"
			     : : "r" (pte), "r" (va) : "memory");
}
#endif

#endif
