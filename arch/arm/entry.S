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
	ldr	r0, =arm_boot_arg
	str	r5, [r0]

	bl	openbios

.Lpark:
	wfe
	b	.Lpark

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
