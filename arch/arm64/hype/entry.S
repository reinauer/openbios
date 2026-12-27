/* EL2 transition. Save both sides of the AAPCS64 call boundary. */
#include "../../../hypervisor/native.h"
	.text
	.global el2_enter
	.macro context op,base
	\op x19, x20, [\base, #32]
	\op x21, x22, [\base, #48]
	\op x23, x24, [\base, #64]
	\op x25, x26, [\base, #80]
	\op x27, x28, [\base, #96]
	\op x29, x30, [\base, #112]
	.endm
el2_enter:
	mov	x9, x0
	mrs	x10, daif
	msr	daifset, #15
	mrs	x11, vbar_el2
	mrs	x12, hcr_el2
	mrs	x13, vtcr_el2
	mrs	x14, vttbr_el2
	mrs	x15, sctlr_el1
	adr	x2, vectors
	msr	vbar_el2, x2
	ldr	x2, =0x80003560
	msr	vtcr_el2, x2
	msr	vttbr_el2, x1
	dsb	ishst
	isb
	tlbi	vmalls12e1is
	dsb	ish
	isb
	ldr	x2, =0x80000001
	msr	hcr_el2, x2
	ldr	x2, =0x30d00800
	msr	sctlr_el1, x2
	ldr	x2, [x9]
	msr	elr_el2, x2
	mov	x2, #0x3c5
	msr	spsr_el2, x2
	sub	sp, sp, #208
	context stp, sp
	mrs	x16, sp_el1
	stp	x9, x10, [sp, #128]
	stp	x11, x12, [sp, #144]
	stp	x13, x14, [sp, #160]
	stp	x15, x16, [sp, #176]
	mrs	x2, vbar_el1
	str	x2, [sp, #192]
	msr	vbar_el1, xzr
	context ldp, x9
	ldr	x2, [x9, #128]
	msr	sp_el1, x2
	eret

	.balign 2048
vectors:
	.rept 16
	b	exit_el2
	.balign 128
	.endr
exit_el2:
	ldp	x9, x10, [sp, #128]
	ldp	x11, x12, [sp, #144]
	ldp	x13, x14, [sp, #160]
	ldp	x15, x16, [sp, #176]
	ldr	x2, [sp, #192]
	msr	vbar_el1, x2
	context stp, x9
	mrs	x2, sp_el1
	str	x2, [x9, #128]
	msr	sp_el1, x16
	context ldp, sp
	add	sp, sp, #208
	mrs	x2, elr_el2
	stp	x2, x0, [x9]
	mrs	x2, esr_el2
	mrs	x3, hpfar_el2
	lsl	x3, x3, #8
	stp	x2, x3, [x9, #16]
	msr	hcr_el2, x12
	isb
	tlbi	vmalls12e1is
	dsb	ish
	msr	vtcr_el2, x13
	msr	vttbr_el2, x14
	msr	sctlr_el1, x15
	msr	vbar_el2, x11
	isb
	msr	daif, x10
	ret

	.section .rodata
	.global native_guest,native_call,native_fault,native_end
native_guest:
	mov	x1, #0x12
	lsl	x1, x1, #12
	ldr	w0, [x1]
native_call:
	hvc	#0
native_fault:
	mov	x1, #TEST_HOLE
	ldr	w0, [x1]
	hvc	#0
native_end:
