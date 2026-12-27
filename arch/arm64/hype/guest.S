	.section .text.entry,"ax"
	.global _start,guest_yield
_start:
	ldr	x0, =_stack_top
	mov	sp, x0
	bl	openbios
guest_yield:
	hvc	#0
	ret
