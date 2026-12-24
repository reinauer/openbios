/*
 * ARM64 (AArch64) bare-metal entry point
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

	.section .text.entry, "ax"
	.globl _start
	.type _start, %function
_start:
	/* Park secondary CPUs */
	mrs	x1, mpidr_el1
	and	x1, x1, #0xff
	cbnz	x1, .Lpark

	/* Preserve boot argument (DTB or coreboot table pointer in x0) */
	mov	x19, x0

	/* Set up 16-byte-aligned firmware stack */
	adrp	x1, _stack_top
	add	x1, x1, :lo12:_stack_top
	mov	sp, x1

	/* Exceptions, and no traps for floating point and vector instructions,
	 * which the firmware does not use but loaded programs do */
	adrp	x1, exception_vectors
	add	x1, x1, :lo12:exception_vectors
	mrs	x2, CurrentEL
	cmp	x2, #(2 << 2)
	b.eq	3f
	msr	vbar_el1, x1
	mov	x2, #(3 << 20)
	msr	cpacr_el1, x2
	b	4f
3:	msr	vbar_el2, x1
	mov	x2, #0x33ff
	msr	cptr_el2, x2
4:	isb

	/* Zero .bss */
	adrp	x1, _bss
	add	x1, x1, :lo12:_bss
	adrp	x2, _ebss
	add	x2, x2, :lo12:_ebss
1:
	cmp	x1, x2
	b.hs	2f
	str	xzr, [x1], #8
	b	1b
2:
	adrp	x1, boot_arg
	add	x1, x1, :lo12:boot_arg
	str	x19, [x1]

	bl	openbios

.Lpark:
	wfe
	b	.Lpark

	.section .bss
	.balign 16
_stack_bottom:
	.space	32768
	.globl _stack_top
_stack_top:
