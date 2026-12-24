/*
 * Switch address translation and caches on and off
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

/* SCTLR_EL1 and SCTLR_EL2 */
#define SCTLR_M		(1 << 0)	/* address translation */
#define SCTLR_A		(1 << 1)	/* alignment check */
#define SCTLR_C		(1 << 2)	/* data cache */
#define SCTLR_I		(1 << 12)	/* instruction cache */
#define SCTLR_WXN	(1 << 19)	/* writable memory is not executable */

	.text

/*
 * void arm64_mmu_on(void *tables, unsigned long mair, unsigned long tcr,
 *		     void *start, void *end)
 *
 * start to end is the memory that was written while the caches were off.
 * Old data in the caches must not hide it. This needs no memory itself.
 */
	.globl	arm64_mmu_on
	.type	arm64_mmu_on, %function
arm64_mmu_on:
	mrs	x5, ctr_el0
	ubfx	x5, x5, #16, #4
	mov	x6, #4
	lsl	x5, x6, x5		/* line size */
	dsb	sy
1:	dc	ivac, x3
	add	x3, x3, x5
	cmp	x3, x4
	b.lo	1b
	dsb	sy

	mov	x6, #(SCTLR_M | SCTLR_C)
	orr	x6, x6, #SCTLR_I
	mov	x7, #SCTLR_A
	orr	x7, x7, #SCTLR_WXN
	mrs	x5, CurrentEL
	cmp	x5, #(2 << 2)
	b.eq	2f

	msr	mair_el1, x1
	msr	tcr_el1, x2
	msr	ttbr0_el1, x0
	isb
	tlbi	vmalle1
	ic	iallu
	dsb	sy
	isb
	mrs	x5, sctlr_el1
	bic	x5, x5, x7
	orr	x5, x5, x6
	msr	sctlr_el1, x5
	isb
	ret

2:	msr	mair_el2, x1
	msr	tcr_el2, x2
	msr	ttbr0_el2, x0
	isb
	tlbi	alle2
	ic	iallu
	dsb	sy
	isb
	mrs	x5, sctlr_el2
	bic	x5, x5, x7
	orr	x5, x5, x6
	msr	sctlr_el2, x5
	isb
	ret

/*
 * void arm64_start_program(unsigned long arg, unsigned long entry)
 *
 * Programs that are not UEFI programs start with address translation and data
 * cache switched off, as the Linux boot protocol demands. The caller has
 * written the caches back to memory.
 */
	.globl	arm64_start_program
	.type	arm64_start_program, %function
arm64_start_program:
	stp	x29, x30, [sp, #-96]!
	stp	x19, x20, [sp, #16]
	stp	x21, x22, [sp, #32]
	stp	x23, x24, [sp, #48]
	stp	x25, x26, [sp, #64]
	stp	x27, x28, [sp, #80]
	mov	x20, x1
	mov	x7, #(SCTLR_M | SCTLR_C)
	orr	x7, x7, #SCTLR_I
	mrs	x21, CurrentEL
	cmp	x21, #(2 << 2)
	b.eq	1f
	mrs	x19, sctlr_el1
	bic	x5, x19, x7
	msr	sctlr_el1, x5
	isb
	tlbi	vmalle1
	b	2f
1:	mrs	x19, sctlr_el2
	bic	x5, x19, x7
	msr	sctlr_el2, x5
	isb
	tlbi	alle2
2:	ic	iallu
	dsb	sy
	isb

	mov	x1, xzr
	mov	x2, xzr
	mov	x3, xzr
	blr	x20

	ic	iallu
	dsb	sy
	isb
	cmp	x21, #(2 << 2)
	b.eq	3f
	msr	sctlr_el1, x19
	b	4f
3:	msr	sctlr_el2, x19
4:	isb
	ldp	x19, x20, [sp, #16]
	ldp	x21, x22, [sp, #32]
	ldp	x23, x24, [sp, #48]
	ldp	x25, x26, [sp, #64]
	ldp	x27, x28, [sp, #80]
	ldp	x29, x30, [sp], #96
	ret
