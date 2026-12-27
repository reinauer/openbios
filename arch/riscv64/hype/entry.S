/* HS transition. Preserve interrupted VS and VU contexts. */
#include "../../../hypervisor/native.h"
	.option arch, +h, +d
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

	/* The saved array begins at byte 32 and is indexed by x register.
	 * sscratch holds the host stack during guest execution. */
	.macro guest op
	.set slot,40
	.irp reg,ra,sp,gp,tp,t0,t1,t2,s0,s1,a0,a1,a2,a3,a4,a5,a6,a7,s2,s3,s4,s5,s6,s7,s8,s9,s10,s11,t3,t4,t5,t6
	.if (slot != 48) && (slot != 128)
	\op \reg,slot(a2)
	.endif
	.set slot,slot+8
	.endr
	.endm

	.macro fp op
	.set slot,400
	.irp reg,0,1,2,3,4,5,6,7,8,9,10,11,12,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31
	\op f\reg,slot(a2)
	.set slot,slot+8
	.endr
	.endm

	.macro vs op
	.set slot,288
	.irp csr,vsstatus,vsie,vstvec,vsscratch,vsepc,vscause,vstval,vsatp,hvip
	.ifc \op,save
	csrr t5,\csr
	sd t5,slot(a2)
	.else
	ld t5,slot(a2)
	csrw \csr,t5
	.endif
	.set slot,slot+8
	.endr
	.endm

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
	ld	t5, 0(a2)
	csrw	sepc, t5
	addi	sp, sp, -240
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
	vs restore
	hfence.gvma
	hfence.vvma
	li	t5, 0x180
	csrs	hstatus, t5
	/* Restore the privilege at which the guest was interrupted. */
	li	t5, 0x120
	csrc	sstatus, t5
	ld	t5, 360(a2)
	andi	t5, t5, 0x100
	csrs	sstatus, t5
	ld	t5, 368(a2)
	beqz	t5, 2f
	li	t5, 0x6000
	csrs	sstatus, t5
	fp fld
	ld	t5, 376(a2)
	fscsr	t5
2:	guest ld
	ld	sp, 48(a2)
	ld	a2, 128(a2)
	sret
	.balign 4
vs_exit:
	csrrw	sp, sscratch, sp
	sd	a2, 224(sp)
	ld	a2, 160(sp)
	guest sd
	ld	t5, 224(sp)
	sd	t5, 128(a2)
	csrr	t5, sscratch
	sd	t5, 48(a2)
	ld	t5, 152(sp)
	csrw	sscratch, t5
	vs save
	csrr	t5, sstatus
	sd	t5, 360(a2)
	ld	t5, 368(a2)
	beqz	t5, 3f
	fp fsd
	frcsr	t5
	sd	t5, 376(a2)
3:	csrr	t5, stval
	sd	t5, 384(a2)
	csrr	t5, htinst
	sd	t5, 392(a2)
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
	addi	sp, sp, 240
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
