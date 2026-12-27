/* EL2 transition. Preserve interrupted EL1 and EL0 state. */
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
	.macro guest op
	\op x0, x1, [x9, #32]
	\op x2, x3, [x9, #48]
	\op x4, x5, [x9, #64]
	\op x6, x7, [x9, #80]
	\op x10, x11, [x9, #112]
	\op x12, x13, [x9, #128]
	\op x14, x15, [x9, #144]
	\op x16, x17, [x9, #160]
	\op x18, x19, [x9, #176]
	\op x20, x21, [x9, #192]
	\op x22, x23, [x9, #208]
	\op x24, x25, [x9, #224]
	\op x26, x27, [x9, #240]
	\op x28, x29, [x9, #256]
	.endm
	.macro system op
	.set slot,280
	.irp reg,sp_el1,spsr_el2,sctlr_el1,vbar_el1,ttbr0_el1,ttbr1_el1,tcr_el1,mair_el1,contextidr_el1,sp_el0,elr_el1,spsr_el1,tpidr_el0,tpidrro_el0,tpidr_el1,cpacr_el1,esr_el1,far_el1,cntv_ctl_el0,cntv_cval_el0
	.ifc \op,save
	mrs x2,\reg
	str x2,[x9,#slot]
	.else
	ldr x2,[x9,#slot]
	msr \reg,x2
	.endif
	.set slot,slot+8
	.endr
	.endm
	.macro simd op
	.set ofs, 496
	.irp n,0,2,4,6,8,10,12,14,16,18,20,22,24,26,28,30
	\op q\n, [x9, #ofs]
	.set ofs, ofs+32
	.endr
	.set ofs, 512
	.irp n,1,3,5,7,9,11,13,15,17,19,21,23,25,27,29,31
	\op q\n, [x9, #ofs]
	.set ofs, ofs+32
	.endr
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
	ldr	x2, =0x80000039
	ldr	x3, [x9, #456]
	orr	x2, x2, x3
	msr	hcr_el2, x2
	ldr	x2, [x9]
	msr	elr_el2, x2
	sub	sp, sp, #208
	context stp, sp
	mrs	x16, sp_el1
	stp	x9, x10, [sp, #128]
	stp	x11, x12, [sp, #144]
	stp	x13, x14, [sp, #160]
	stp	x15, x16, [sp, #176]
	mrs	x2, vbar_el1
	str	x2, [sp, #192]
	mrs	x2, cntkctl_el1
	str	x2, [sp, #200]
	ldr	x2, [x9, #464]
	msr	cntkctl_el1, x2
	ldr	x2, [x9, #472]
	msr	fpsr, x2
	ldr	x2, [x9, #480]
	msr	fpcr, x2
	simd ldr
	system restore
	guest ldp
	ldr	x30, [x9, #272]
	ldp	x8, x9, [x9, #96]
	eret

	.balign 2048
vectors:
	.set vec, 0
	.rept 16
	stp	x8, x9, [sp]
	mov	x8, #vec
	b	exit_el2
	.balign 128
	.set vec, vec+1
	.endr
exit_el2:
	ldr	x9, [sp, #128]
	guest stp
	str	x30, [x9, #272]
	str	x8, [x9, #440]
	ldp	x2, x3, [sp]
	stp	x2, x3, [x9, #96]
	system save
	simd str
	mrs	x2, cntkctl_el1
	str	x2, [x9, #464]
	ldr	x2, [sp, #200]
	msr	cntkctl_el1, x2
	mrs	x2, fpsr
	str	x2, [x9, #472]
	mrs	x2, fpcr
	str	x2, [x9, #480]
	msr	cntv_ctl_el0, xzr
	ldr	x10, [sp, #136]
	ldp	x11, x12, [sp, #144]
	ldp	x13, x14, [sp, #160]
	ldp	x15, x16, [sp, #176]
	ldr	x2, [sp, #192]
	msr	vbar_el1, x2
	msr	sp_el1, x16
	context ldp, sp
	add	sp, sp, #208
	mrs	x2, elr_el2
	stp	x2, x0, [x9]
	mrs	x2, esr_el2
	mrs	x3, hpfar_el2
	lsl	x3, x3, #8
	stp	x2, x3, [x9, #16]
	mrs	x2, far_el2
	str	x2, [x9, #448]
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
