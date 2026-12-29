/*
 * The first instructions of a sun4c machine
 *
 * After a reset the CPU fetches instructions from the ROM, whatever the
 * address is. Everything else goes through an MMU with random contents.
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
#include "arch/sparc32/sun4c.h"

#ifdef CONFIG_SUN4
#define STSEG	stha
#else
#define STSEG	stba
#endif

	.section ".text.start", "ax"
	.globl	rom_start
rom_start:
	sethi	%hi(cold), %g1
	jmp	%g1 + %lo(cold)
	 wr	%g0, PSR_S | PSR_PS | PSR_PIL, %psr
	nop
trap = 1
	.rept	31
	.if trap == 9
	ba	data_fault
	 nop
	nop
	nop
	.else
	ba	bad_trap
	 mov	trap, %o0
	nop
	nop
	.endif
trap = trap + 1
	.endr

/* Something does not answer. Remember that, and go on behind it. */
data_fault:
	set	S4C_SYNC_ERROR, %l3
	lda	[%l3] ASI_CONTROL, %l4
	set	rom_fault, %l3
	mov	1, %l4
	st	%l4, [%l3]
	jmp	%l2
	 rett	%l2 + 4

bad_trap:
	mov	%l1, %o1
	call	rom_trap
	 nop

cold:
	nop
	nop
	mov	2, %g1
	wr	%g1, 0, %wim			! 6 windows, or 5 on a 4/60
	set	rom_start, %g1
	wr	%g1, 0, %tbr
	nop
	nop
	nop

	set	S4C_ENABLE, %g1
	stba	%g0, [%g1] ASI_CONTROL

	/* No segment has pages, in any context */
	mov	S4C_CONTEXTS - 1, %g1
	set	S4C_CONTEXT, %g2
	set	S4C_SEG_SIZE, %g4
	mov	S4C_NO_PMEG, %g6
1:	stba	%g1, [%g2] ASI_CONTROL
	nop
	nop
	set	0xe0000000, %g3
2:	STSEG	%g6, [%g3] ASI_SEGMAP
	add	%g3, %g4, %g3
	set	0x20000000, %g5
	cmp	%g3, %g5
	bne	2b
	 nop
	/* Except for this program, in groups 0 to 3, and the firmware */
	mov	0, %g5
	set	S4C_START_ROM, %g3
3:	STSEG	%g5, [%g3] ASI_SEGMAP
	inc	%g5
	cmp	%g5, 4
	bne	3b
	 add	%g3, %g4, %g3
	set	S4C_IMAGE_VA, %g3
4:	STSEG	%g5, [%g3] ASI_SEGMAP
	inc	%g5
	cmp	%g5, S4C_START_PMEGS
	bne	4b
	 add	%g3, %g4, %g3
	subcc	%g1, 1, %g1
	bpos	1b
	 nop

	/* This is context 0. Empty the last page group, at address 0. */
	mov	%g0, %g3
	set	S4C_PAGE_SIZE, %g5
3:	sta	%g0, [%g3] ASI_PTE
	add	%g3, %g5, %g3
	cmp	%g3, %g4
	bne	3b
	 nop

	/* Pages for the ROM */
	set	S4C_START_ROM, %g3
	set	S4C_PTE_V | S4C_PTE_S | S4C_PTE_NC | S4C_PTE_IO \
		| (S4C_ROM_PHYS >> S4C_PAGE_SHIFT), %g1
	set	S4C_START_RAM, %g2
4:	sta	%g1, [%g3] ASI_PTE
	add	%g3, %g5, %g3
	cmp	%g3, %g2
	bne	4b
	 add	%g1, 1, %g1

	/* and for the start of the memory */
	set	S4C_PTE_KERNEL, %g1
	add	%g3, %g4, %g2
5:	sta	%g1, [%g3] ASI_PTE
	add	%g3, %g5, %g3
	cmp	%g3, %g2
	bne	5b
	 add	%g1, 1, %g1

	/* Fetch through the MMU, too */
	set	S4C_ENABLE, %g1
	mov	S4C_ENABLE_RUN, %g2
	stba	%g2, [%g1] ASI_CONTROL
	nop
	nop

	set	_stack_top - 96, %sp
	mov	%g0, %fp
	wr	%g0, PSR_S | PSR_PS | PSR_PIL | PSR_ET, %psr
	nop
	nop
	nop

	/* The state of the FPU is random. Without an FPU, EF stays 0. */
	set	PSR_S | PSR_PS | PSR_PIL | PSR_ET | PSR_EF, %g1
	wr	%g1, 0, %psr
	nop
	nop
	nop
	rd	%psr, %g1
	set	PSR_EF, %g2
	andcc	%g1, %g2, %g0
	be	no_fpu
	 st	%g0, [%sp + 64]
	ld	[%sp + 64], %fsr
	nop
	nop
	nop
no_fpu:
	wr	%g0, PSR_S | PSR_PS | PSR_PIL | PSR_ET, %psr
	nop
	nop
	nop
	call	rom_main
	 nop

/* void rom_enter(uint32_t entry, struct rom_info *info) */
	.globl	rom_enter
rom_enter:
	wr	%g0, PSR_S | PSR_PS | PSR_PIL, %psr
	nop
	nop
	nop
	jmp	%o0
	 mov	%o1, %g1
