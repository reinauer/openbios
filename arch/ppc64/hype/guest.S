	.section .text.entry,"ax"
	.globl _start,guest_yield
_start:
	lis 1,_stack_top@ha
	addi 1,1,_stack_top@l
	li 0,0
	stdu 0,-64(1)
	lis 12,openbios@ha
	addi 12,12,openbios@l
	mtctr 12
	bctrl
guest_yield:
	sc 1
	blr
