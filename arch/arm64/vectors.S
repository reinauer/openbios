/*
 * Exception vectors for ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * All exceptions are fatal. The registers go to a fixed place, as the stack
 * may be the reason for the exception.
 */

	.macro	vector number
	.balign	128
	msr	tpidr_el0, x0
	adrp	x0, exception_regs
	add	x0, x0, :lo12:exception_regs
	str	x1, [x0, #8]
	mov	x1, #\number
	b	save_regs
	.endm

	.section .text.vectors, "ax"
	.balign	2048
	.globl	exception_vectors
exception_vectors:
	.irp	n, 0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15
	vector	\n
	.endr

save_regs:
	stp	x2, x3, [x0, #16]
	stp	x4, x5, [x0, #32]
	stp	x6, x7, [x0, #48]
	stp	x8, x9, [x0, #64]
	stp	x10, x11, [x0, #80]
	stp	x12, x13, [x0, #96]
	stp	x14, x15, [x0, #112]
	stp	x16, x17, [x0, #128]
	stp	x18, x19, [x0, #144]
	stp	x20, x21, [x0, #160]
	stp	x22, x23, [x0, #176]
	stp	x24, x25, [x0, #192]
	stp	x26, x27, [x0, #208]
	stp	x28, x29, [x0, #224]
	mov	x3, sp
	stp	x30, x3, [x0, #240]
	mrs	x3, tpidr_el0
	str	x3, [x0]

	msr	spsel, #1
	adrp	x3, exception_stack_top
	add	x3, x3, :lo12:exception_stack_top
	mov	sp, x3
	bl	arm64_exception
1:	wfe
	b	1b

	.section .bss
	.balign	16
	.globl	exception_regs
exception_regs:
	.space	32 * 8
	.space	8192
exception_stack_top:
