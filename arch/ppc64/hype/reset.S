/* PowerNV direct firmware entry, one thread, HRMOR=0. See COPYING. */
	.section .text.reset,"ax"
	.globl _start
_start:
	.org 0x10
	b boot
	.org 0x980
	b hdec_isr
	.org 0xc00
	b hypercall
	.org 0xe00
	b hds_isr
	.org 0xe20
	b his_isr
	.org 0xe40
	b his_isr
	.org 0x3000
boot:
	mfmsr 3
	li 4,1
	sldi 4,4,63
	or 3,3,4
	mtmsrd 3
	isync
	lis 1,_stack_top@ha
	addi 1,1,_stack_top@l
	li 0,0
	stdu 0,-64(1)
	lis 12,openbios@ha
	addi 12,12,openbios@l
	mtctr 12
	bctrl
1:	b 1b
