/*
 * Entry and exit of UEFI images on RISC-V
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
 *
 * The images use the lp64 ABI (UEFI specification 2.10, section 2.3.7), where
 * calls preserve no floating point registers.
 */
	.globl	efi_enter
	.type	efi_enter, @function
efi_enter:
	addi	sp, sp, -128
	sd	ra, 0(sp)
	sd	s0, 8(sp)
	sd	s1, 16(sp)
	sd	s2, 24(sp)
	sd	s3, 32(sp)
	sd	s4, 40(sp)
	sd	s5, 48(sp)
	sd	s6, 56(sp)
	sd	s7, 64(sp)
	sd	s8, 72(sp)
	sd	s9, 80(sp)
	sd	s10, 88(sp)
	sd	s11, 96(sp)
	sd	gp, 104(sp)
	sd	tp, 112(sp)
	sd	sp, 0(a0)
	mv	s1, a0
	mv	t0, a1
	beqz	a4, 1f
	andi	sp, a4, -16
1:	mv	a0, a2
	mv	a1, a3
	li	s0, 0
	jalr	t0
	mv	a1, a0
	ld	a0, 0(s1)

/* void efi_leave(void *frame, efi_status_t status) */
	.globl	efi_leave
	.type	efi_leave, @function
efi_leave:
	mv	sp, a0
	mv	a0, a1
	ld	ra, 0(sp)
	ld	s0, 8(sp)
	ld	s1, 16(sp)
	ld	s2, 24(sp)
	ld	s3, 32(sp)
	ld	s4, 40(sp)
	ld	s5, 48(sp)
	ld	s6, 56(sp)
	ld	s7, 64(sp)
	ld	s8, 72(sp)
	ld	s9, 80(sp)
	ld	s10, 88(sp)
	ld	s11, 96(sp)
	ld	gp, 104(sp)
	ld	tp, 112(sp)
	addi	sp, sp, 128
	ret
