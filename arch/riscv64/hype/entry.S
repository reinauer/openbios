/* HS transition. Save the integer ABI on both sides of each ECALL. */
#include "../../../hypervisor/native.h"
	.option arch, +h
	.option norvc
	.text
	.globl hs_probe
hs_probe:
	/* An absent H extension raises an illegal-instruction trap.
	 * Preserve the host trap record and mask IRQs around the probe. */
	csrrci	t1, sstatus, 2
	csrr	t3, sepc
	csrr	t4, scause
	csrr	t5, stval
	la	t0, 1f
	csrrw	t0, stvec, t0
	li	a0, 0
	csrr	t2, hgatp
	seqz	a0, t2
	.balign 4
1:	csrw	stvec, t0
	csrw	sepc, t3
	csrw	scause, t4
	csrw	stval, t5
	csrw	sstatus, t1
	ret

	.globl hs_enter
	.macro context op, base
	.set pos,32
	.irp r,ra,gp,tp,s0,s1,s2,s3,s4,s5,s6,s7,s8,s9,s10,s11
	\op \r, pos(\base)
	.set pos,pos+8
	.endr
	.endm
hs_enter:
	mv	a2, a0
	csrrci	t2, sstatus, 2
	la	t0, vs_exit
	csrrw	t0, stvec, t0
	csrr	t1, hstatus
	csrr	t3, sepc
	csrrw	t4, vsatp, zero
	csrw	hgatp, a1
	csrr	t5, hgatp
	bne	t5, a1, unsupported
	hfence.gvma
	hfence.vvma
	fence.i
	li	t5, 0x180
	csrs	hstatus, t5
	li	t5, 0x20
	csrc	sstatus, t5
	li	t5, 0x100
	csrs	sstatus, t5
	ld	t5, 0(a2)
	csrw	sepc, t5
	addi	sp, sp, -224
	context sd, sp
	csrrw	t5, sscratch, sp
	sd	t5, 152(sp)
	sd	a2, 160(sp)
	sd	t0, 168(sp)
	sd	t1, 176(sp)
	sd	t2, 184(sp)
	sd	t3, 192(sp)
	sd	t4, 200(sp)
	csrr	t5, scause
	sd	t5, 208(sp)
	csrr	t5, stval
	sd	t5, 216(sp)
	context ld, a2
	ld	sp, 152(a2)
	sret
	.balign 4
vs_exit:
	csrrw	sp, sscratch, sp
	ld	a2, 160(sp)
	context sd, a2
	csrr	t5, sscratch
	sd	t5, 152(a2)
	ld	t5, 152(sp)
	csrw	sscratch, t5
	ld	t0, 168(sp)
	ld	t1, 176(sp)
	ld	t2, 184(sp)
	ld	t3, 192(sp)
	ld	t4, 200(sp)
	context ld, sp
	csrr	t5, sepc
	sd	t5, 0(a2)
	sd	a0, 8(a2)
	csrr	t5, scause
	sd	t5, 16(a2)
	csrr	t5, htval
	slli	t5, t5, 2
	sd	t5, 24(a2)
	ld	t5, 208(sp)
	csrw	scause, t5
	ld	t5, 216(sp)
	csrw	stval, t5
	addi	sp, sp, 224
unsupported:
	csrw	hgatp, zero
	hfence.gvma
	hfence.vvma
	csrw	vsatp, t4
	csrw	sepc, t3
	csrw	hstatus, t1
	csrw	stvec, t0
	csrw	sstatus, t2
	ret

	.section .rodata
	.globl native_guest,native_call,native_fault,native_end
native_guest:
	li	a1, TEST_DATA
	lwu	a0, 0(a1)
native_call:
	ecall
native_fault:
	li	a1, TEST_HOLE
	lwu	a0, 0(a1)
	ecall
native_end:
