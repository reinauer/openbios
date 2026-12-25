/*
 * ARM 32-bit (ARMv7-A) bare-metal entry point and EABI 64-bit div helper
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

	.syntax unified
	.arm
	.section .text.entry, "ax"
	.globl _start
	.type _start, %function
_start:
	/* Park secondary CPUs */
	mrc	p15, 0, r4, c0, c0, 5
	tst	r4, #3
	bne	.Lpark

	/* Preserve boot argument (DTB or coreboot table pointer in r2) */
	mov	r5, r2

	/* Set up 8-byte-aligned firmware stack */
	ldr	sp, =_stack_top

	/* Exceptions share one stack, as the first one is the last, except
	 * in a probe. In HYP mode these modes can not be reached. */
	mrs	r0, cpsr
	and	r0, r0, #0x1f
	cmp	r0, #0x1a
	beq	1f
	ldr	r0, =exception_stack_top
	cps	#0x17			/* abort */
	mov	sp, r0
	cps	#0x1b			/* undefined instruction */
	mov	sp, r0
	cps	#0x13			/* supervisor */
	ldr	r0, =exception_vectors
	mcr	p15, 0, r0, c12, c0, 0	/* VBAR */
	mrc	p15, 0, r0, c1, c0, 0
	bic	r0, r0, #0x2000		/* no high vectors */
	mcr	p15, 0, r0, c1, c0, 0
	isb
1:

	/* Zero .bss */
	ldr	r0, =_bss
	ldr	r1, =_ebss
	mov	r3, #0
1:
	cmp	r0, r1
	bhs	2f
	str	r3, [r0], #4
	b	1b
2:
	ldr	r0, =boot_arg
	str	r5, [r0]

	bl	openbios

.Lpark:
	wfe
	b	.Lpark

	.balign	32
exception_vectors:
	b	.
	b	undefined
	b	.
	b	prefetch_abort
	b	data_abort
	b	.
	b	.
	b	.

undefined:
	push	{r0-r3, r12, lr}
	sub	r1, lr, #4
	mov	r0, #1
	b	report
prefetch_abort:
	push	{r0-r3, r12, lr}
	sub	r1, lr, #4
	mov	r0, #3
	b	report
data_abort:
	sub	lr, lr, #8
	push	{r0-r3, r12, lr}
	ldr	r0, =arch_probe_start
	cmp	lr, r0
	blo	1f
	ldr	r0, =arch_probe_end
	cmp	lr, r0
	bhs	1f
	add	sp, sp, #24
	ldr	lr, =arch_probe_fail
	movs	pc, lr
1:	mov	r1, lr
	mov	r0, #4
report:
	bl	arm_exception
	b	.Lpark

	.globl	arch_probe_read
	.globl	arch_probe_write
arch_probe_start:
arch_probe_read:
	cmp	r1, #2
	ldrblo	r3, [r0]
	ldrheq	r3, [r0]
	ldrhi	r3, [r0]
	dsb
	isb
	str	r3, [r2]
	mov	r0, #0
	bx	lr

arch_probe_write:
	cmp	r1, #2
	strblo	r2, [r0]
	strheq	r2, [r0]
	strhi	r2, [r0]
	dsb
	isb
	mov	r0, #0
	bx	lr
arch_probe_end:

arch_probe_fail:
	mvn	r0, #0
	bx	lr
	.ltorg

/*
 * ARM EABI 64-bit unsigned division: {q, r} = __aeabi_uldivmod(num, den)
 * Arguments: r0:r1 = num, r2:r3 = den
 * Returns:   r0:r1 = quot, r2:r3 = rem
 */
	.section .text
	.globl __aeabi_uldivmod
	.type __aeabi_uldivmod, %function
__aeabi_uldivmod:
	push	{r4, lr}
	sub	sp, sp, #8
	mov	r4, sp
	push	{r4}			/* 5th arg: &rem on stack */
	bl	__udivmoddi4
	add	sp, sp, #4
	ldrd	r2, r3, [sp]
	add	sp, sp, #8
	pop	{r4, pc}

/*
 * ARM EABI 64-bit signed division: {q, r} = __aeabi_ldivmod(num, den)
 */
	.globl __aeabi_ldivmod
	.type __aeabi_ldivmod, %function
__aeabi_ldivmod:
	push	{r4, r5, lr}
	mov	r4, r1, asr #31		/* sign of num */
	mov	r5, r3, asr #31		/* sign of den */
	cmp	r4, #0
	bge	1f
	rsbs	r0, r0, #0
	rsc	r1, r1, #0
1:
	cmp	r5, #0
	bge	2f
	rsbs	r2, r2, #0
	rsc	r3, r3, #0
2:
	bl	__aeabi_uldivmod
	eor	r5, r4, r5		/* sign of quot */
	cmp	r5, #0
	bge	3f
	rsbs	r0, r0, #0
	rsc	r1, r1, #0
3:
	cmp	r4, #0			/* sign of rem = sign of num */
	bge	4f
	rsbs	r2, r2, #0
	rsc	r3, r3, #0
4:
	pop	{r4, r5, pc}

	.section .bss
	.balign 8
_stack_bottom:
	.space	32768
	.globl _stack_top
_stack_top:
	.space	4096
exception_stack_top:
