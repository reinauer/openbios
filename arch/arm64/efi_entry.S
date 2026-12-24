/*
 * Entry and exit of UEFI images on ARM64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

	.text

/*
 * efi_status_t efi_enter(void **frame, void *entry, efi_handle_t handle,
 *			  efi_system_table_t *st, void *stack)
 */
	.globl	efi_enter
	.type	efi_enter, %function
efi_enter:
	stp	x29, x30, [sp, #-176]!
	stp	x19, x20, [sp, #16]
	stp	x21, x22, [sp, #32]
	stp	x23, x24, [sp, #48]
	stp	x25, x26, [sp, #64]
	stp	x27, x28, [sp, #80]
	/* Images may change these, and the caller of an image that calls
	 * StartImage() can depend on them */
	stp	d8, d9, [sp, #96]
	stp	d10, d11, [sp, #112]
	stp	d12, d13, [sp, #128]
	stp	d14, d15, [sp, #144]
	str	x18, [sp, #160]
	mov	x9, sp
	str	x9, [x0]
	mov	x19, x0
	mov	x10, x1
	cbz	x4, 1f
	and	x4, x4, #~15
	mov	sp, x4
1:	mov	x0, x2
	mov	x1, x3
	mov	x29, xzr
	blr	x10
	mov	x1, x0
	ldr	x0, [x19]

/* void efi_leave(void *frame, efi_status_t status) */
	.globl	efi_leave
	.type	efi_leave, %function
efi_leave:
	mov	sp, x0
	mov	x0, x1
	ldp	x19, x20, [sp, #16]
	ldp	x21, x22, [sp, #32]
	ldp	x23, x24, [sp, #48]
	ldp	x25, x26, [sp, #64]
	ldp	x27, x28, [sp, #80]
	ldp	d8, d9, [sp, #96]
	ldp	d10, d11, [sp, #112]
	ldp	d12, d13, [sp, #128]
	ldp	d14, d15, [sp, #144]
	ldr	x18, [sp, #160]
	ldp	x29, x30, [sp], #176
	ret
