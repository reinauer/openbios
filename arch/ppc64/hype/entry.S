/* Book III-S hypervisor transitions including HDEC interrupts. See COPYING. */
#include "../../../hypervisor/native.h"
	.text
	.globl power_enter, hypercall, hds_isr, his_isr, hdec_isr
	.macro context op, base
	.set pos,32
	.irp reg,2,13,14,15,16,17,18,19,20,21,22,23,24,25,26,27,28,29,30,31
	\op \reg,pos(\base)
	.set pos,pos+8
	.endr
	.endm
	/* HDEC can interrupt any instruction. The host stack frame
	 * uses only context. Keep the volatile guest state separately. */
	.macro volatile_regs op
	.set pos,224
	.irp reg,0,3,4,5,6,7,8,9,10,12
	\op \reg,pos(11)
	.set pos,pos+8
	.endr
	.endm
power_enter:
	mflr 0
	mfcr 4
	stdu 1,-256(1)
	std 0,192(1)
	std 4,200(1)
	std 3,208(1)
	mfspr 0,304
	std 0,216(1)
	mtspr 304,1
	context std,1
	mr 11,3
	ld 4,360(11)
	mtspr 26,4
	ld 4,368(11)
	mtspr 27,4
	ld 4,0(11)
	mtspr 314,4
	ld 4,328(11)
	mtspr 315,4
	context ld,11
	ld 0,192(11)
	mtlr 0
	ld 0,200(11)
	mtcr 0
	ld 1,208(11)
	ld 0,312(11)
	mtctr 0
	ld 0,320(11)
	mtxer 0
	volatile_regs ld
	ld 11,304(11)
	hrfid

	.macro snapshot
	mtspr 305,11
	mfspr 11,304
	ld 11,208(11)
	volatile_regs std
	mfspr 0,305
	std 0,304(11)
	mfctr 0
	std 0,312(11)
	mfxer 0
	std 0,320(11)
	/* The next domain's sc 1 overwrites the guest return pair. */
	mfspr 0,26
	std 0,360(11)
	mfspr 0,27
	std 0,368(11)
	.endm
hdec_isr:
	snapshot
	mfspr 0,315
	std 0,328(11)
	li 5,0x980
	li 3,TIMER_EXIT
	b fault
hypercall:
	snapshot
	mfspr 0,27
	std 0,328(11)
	mr 6,3
	li 5,0xc00
	mfspr 4,26
	addi 4,4,-4
	li 3,TEST_CALL
	b done
hds_isr:
	snapshot
	mfspr 0,315
	std 0,328(11)
	mfspr 0,816
	std 0,352(11)
	mfspr 7,307
	li 5,0xe00
	li 3,TEST_FAULT
	b fault
his_isr:
	li 5,0xe20
	li 3,0
fault:
	mfspr 4,314
done:
	mfspr 10,304
	ld 11,208(10)
	std 6,8(11)
	std 7,24(11)
	context std,11
	mflr 0
	std 0,192(11)
	mfcr 0
	std 0,200(11)
	std 1,208(11)
	mr 1,10
	ld 0,216(1)
	mtspr 304,0
	ld 0,192(1)
	mtlr 0
	ld 0,200(1)
	mtcr 0
	context ld,1
	addi 1,1,256
	std 4,0(11)
	std 5,16(11)
	blr

	.section .rodata
	.globl native_guest,native_call,native_fault,native_end
native_guest:
	lis 4,1
	lwz 3,0x2000(4)
native_call:
	sc 1
native_fault:
	lis 4,2
	lwz 3,0(4)
	sc 1
native_end:
