/*
 * Exception vectors for ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * All exceptions but interrupts are fatal, except in a probe. The registers go to a fixed
 * place, as the stack may be the reason for the exception.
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

/* There is no driver for interrupts. The one of wakeup.c stays pending, so a
 * program that lets interrupts in goes on without them. */
	.macro	masked_irq
	.balign	128
	str	x0, [sp, #-16]!
	mrs	x0, CurrentEL
	cmp	x0, #8
	b.eq	1f
	mrs	x0, spsr_el1
	orr	x0, x0, #0x80
	msr	spsr_el1, x0
	b	2f
1:	mrs	x0, spsr_el2
	orr	x0, x0, #0x80
	msr	spsr_el2, x0
2:	ldr	x0, [sp], #16
	eret
	.endm

	.section .text.vectors, "ax"
	.balign	2048
	.globl	exception_vectors
exception_vectors:
	vector	0
	masked_irq
	.irp	n, 2,3,4
	vector	\n
	.endr
	masked_irq
	.irp	n, 6,7,8,9,10,11,12,13,14,15
	vector	\n
	.endr

save_regs:
	stp	x2, x3, [x0, #16]

	/* A probe has failed: return to arch_probe_fail */
	mrs	x2, CurrentEL
	cmp	x2, #8
	b.eq	1f
	mrs	x3, elr_el1
	b	2f
1:	mrs	x3, elr_el2
2:	adrp	x2, arch_probe_start
	add	x2, x2, :lo12:arch_probe_start
	cmp	x3, x2
	b.lo	4f
	adrp	x2, arch_probe_end
	add	x2, x2, :lo12:arch_probe_end
	cmp	x3, x2
	b.hs	4f
	adrp	x3, arch_probe_fail
	add	x3, x3, :lo12:arch_probe_fail
	mrs	x2, CurrentEL
	cmp	x2, #8
	b.eq	3f
	msr	elr_el1, x3
	eret
3:	msr	elr_el2, x3
	eret
4:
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
	b	arch_halt

	.globl	arch_probe_read
	.globl	arch_probe_write
arch_probe_start:
arch_probe_read:
	cmp	w1, #2
	b.lo	1f
	b.eq	2f
	cmp	w1, #4
	b.eq	4f
	ldr	x3, [x0]
	b	9f
1:	ldrb	w3, [x0]
	b	9f
2:	ldrh	w3, [x0]
	b	9f
4:	ldr	w3, [x0]
9:	dsb	sy
	isb
	str	x3, [x2]
	mov	w0, #0
	ret

arch_probe_write:
	cmp	w1, #2
	b.lo	1f
	b.eq	2f
	cmp	w1, #4
	b.eq	4f
	str	x2, [x0]
	b	9f
1:	strb	w2, [x0]
	b	9f
2:	strh	w2, [x0]
	b	9f
4:	str	w2, [x0]
9:	dsb	sy
	isb
	mov	w0, #0
	ret
arch_probe_end:

arch_probe_fail:
	mov	w0, #-1
	ret

	.section .bss
	.balign	16
	.globl	exception_regs
exception_regs:
	.space	32 * 8
	.space	8192
exception_stack_top:
