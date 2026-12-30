/*
 * The first instructions of a sun4m machine with a microSPARC-II
 *
 * After a reset the CPU is in boot mode: it fetches instructions from the
 * ROM, whatever the upper address bits are. The MMU is off, so data has its
 * physical address. The memory works, but nobody knows how much there is.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#define __ASSEMBLY
#include "autoconf.h"
#include "../psr.h"
#include "asm/asi.h"
#include "sun4m.h"

#define PCR_PAUSE	nop; nop; nop; nop; nop; nop; nop; nop; nop; nop
#define PSR_PAUSE	nop; nop; nop

#define TEST_WORD	0x5aa53cc3
#define LED_ON		0xf1

	.section ".rom.start", "ax"
	.globl	rom_start
rom_start:
	wr	%g0, PSR_S | PSR_PS | PSR_PIL, %psr
	PSR_PAUSE
	set	cold, %g1
	jmp	%g1
	 nop

cold:
	wr	%g0, 2, %wim
	PSR_PAUSE

	/* The reason for the reset. Reading it makes room for the next one. */
	set	RESET_STATUS, %g1
	ld	[%g1], %g0

	/* No interrupts */
	set	INTR_MASK_SET, %g1
	set	INTR_MASK_ALL, %g2
	st	%g2, [%g1]

	/* Out of boot mode, everything else off, too */
	lda	[%g0] ASI_M_MMUREGS, %g2
	set	PCR_CLEAR, %g3
	andn	%g2, %g3, %g2
	set	PCR_PC, %g3
	or	%g2, %g3, %g2
	sta	%g2, [%g0] ASI_M_MMUREGS
	PCR_PAUSE

	/* The TLB and the caches have random contents */
	set	FLUSH_ALL, %g1
	sta	%g0, [%g1] ASI_M_FLUSH_PROBE
	PSR_PAUSE
	set	ICACHE_SIZE, %g1
1:	subcc	%g1, ICACHE_LINE, %g1
	bne	1b
	 sta	%g0, [%g1] ASI_M_TXTC_TAG
	set	DCACHE_SIZE, %g1
2:	subcc	%g1, DCACHE_LINE, %g1
	bne	2b
	 sta	%g0, [%g1] ASI_M_DATAC_TAG

	/* This program needs the first bank of memory. Without it only the LED
	 * can tell. */
	set	RAM_START, %g1
	set	TEST_WORD, %g2
	st	%g2, [%g1]
	xnor	%g2, %g0, %g3
	st	%g3, [%g1 + 4]
	ld	[%g1], %g4
	cmp	%g4, %g2
	be	3f
	 mov	LED_ON, %g2
	set	AUXIO, %g1
no_memory:
	stb	%g2, [%g1]
	set	0x100000, %g3
1:	subcc	%g3, 1, %g3
	bne	1b
	 nop
	ba	no_memory
	 xor	%g2, 1, %g2

	/* Go there */
3:	set	_ram_load, %g2
	set	_bss, %g3
4:	ld	[%g2], %g4
	add	%g2, 4, %g2
	st	%g4, [%g1]
	add	%g1, 4, %g1
	cmp	%g1, %g3
	blu	4b
	 nop
	set	_ram_end, %g3
5:	st	%g0, [%g1]
	add	%g1, 4, %g1
	cmp	%g1, %g3
	blu	5b
	 nop

	set	_stack_top - 96, %sp
	mov	%g0, %fp
	set	ram_traps, %g1
	wr	%g1, 0, %tbr
	PSR_PAUSE
	set	ram_start, %g1
	jmp	%g1
	 nop

	/* From here on in memory */
	.section ".text.start", "ax"
	.align	4096
ram_traps:
trap = 0
	.rept	256
	ba	bad_trap
	 mov	trap, %o0
	nop
	nop
trap = trap + 1
	.endr

bad_trap:
	mov	%l1, %o1
	call	rom_trap
	 nop

ram_start:
	wr	%g0, PSR_S | PSR_PS | PSR_PIL | PSR_ET, %psr
	PSR_PAUSE
	/* The state of the FPU is random */
	set	PSR_S | PSR_PS | PSR_PIL | PSR_ET | PSR_EF, %g1
	wr	%g1, 0, %psr
	PSR_PAUSE
	st	%g0, [%sp + 64]
	ld	[%sp + 64], %fsr
	PSR_PAUSE
	wr	%g0, PSR_S | PSR_PS | PSR_PIL | PSR_ET, %psr
	PSR_PAUSE
	call	rom_main
	 nop

/* void set_pcr(uint32_t value) */
	.globl	set_pcr
set_pcr:
	sta	%o0, [%g0] ASI_M_MMUREGS
	PCR_PAUSE
	retl
	 nop

/*
 * void spin(unsigned int blocks)
 *
 * SPIN_CYCLES for each block. The CPU folds branches, so there is only one for
 * many instructions that take one cycle each.
 */
	.globl	spin
	.align	32
spin:
	.rept	SPIN_CYCLES - 2
	nop
	.endr
	subcc	%o0, 1, %o0
	bne	spin
	 nop
	retl
	 nop

/* void rom_enter(uint32_t entry, struct rom_info *info, uint32_t contexts,
 *		  uint32_t pcr)
 * This code has the same address with the MMU on. */
	.globl	rom_enter
rom_enter:
	wr	%g0, PSR_S | PSR_PS | PSR_PIL, %psr
	PSR_PAUSE
	srl	%o2, 4, %o2
	set	MMU_CONTEXTS, %g1
	sta	%o2, [%g1] ASI_M_MMUREGS
	set	MMU_CONTEXT, %g1
	sta	%g0, [%g1] ASI_M_MMUREGS
	set	FLUSH_ALL, %g1
	sta	%g0, [%g1] ASI_M_FLUSH_PROBE
	PSR_PAUSE
	sta	%o3, [%g0] ASI_M_MMUREGS
	PCR_PAUSE
	jmp	%o0
	 mov	%o1, %g1
