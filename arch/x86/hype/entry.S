/* OF Hype. See COPYING for license details. */
#include "hype.h"

	.section .rodata
	.code64
/* Both guests touch only EAX. No stack or firmware references. */
	.macro guest name, call
	.globl \name, \name\()_call, \name\()_end
\name:
	movl	GUEST_DATA, %eax
\name\()_call:
	\call
	movl	GUEST_HOLE, %eax
	hlt
\name\()_end:
	.endm
	guest hype_amd, vmmcall
	guest hype_intel, vmcall

	.text
	.globl hype_vmx_enter
/* int hype_vmx_enter(int resume, uint64_t *guest_rax) */
hype_vmx_enter:
	pushq	%rsi
	movl	$0x6c14, %ecx	/* HOST_RSP */
	vmwrite	%rsp, %rcx
	jna	2f
	movl	$0x6c16, %ecx	/* HOST_RIP */
	leaq	3f(%rip), %rdx
	vmwrite	%rdx, %rcx
	jna	2f
	testl	%edi, %edi
	jnz	1f
	vmlaunch
	jmp	2f
1:	vmresume
2:	popq	%rsi
	movl	$1, %eax
	ret
3:	popq	%rsi
	movq	%rax, (%rsi)
	xorl	%eax, %eax
	ret
