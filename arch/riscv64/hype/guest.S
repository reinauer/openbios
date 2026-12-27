	.section .text.entry,"ax"
	.globl _start,guest_yield
_start:
	la	sp, _stack_top
	call	openbios
guest_yield:
	ecall
	ret
