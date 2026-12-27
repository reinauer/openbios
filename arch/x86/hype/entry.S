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

/* Flat service guest. The client never maps this guest's disk image.
 * RSI is a validated byte offset, RCX is a byte count, RDI is nonzero
 * for writes. Only the private staging area crosses the VM boundary. */
	.globl hype_service, hype_service_hlt, hype_service_end
hype_service:
	cld
1:	addq	$SERVICE_STORE, %rsi
	testq	%rdi, %rdi
	movl	$SERVICE_BUFFER, %edi
	jz	2f
	xchgq	%rsi, %rdi
2:	rep movsb
	movl	$GUEST_MAGIC, %eax
	movl	$HYPE_DISK_DONE, %edx
hype_service_hlt:
	hlt
	jmp	1b
hype_service_end:

	.text
/* Save the host ABI registers and a pointer to struct hype_regs.
 * The processor saves and restores RSP on both backends. */
	.macro save_host
	pushq	%rbx
	pushq	%rbp
	pushq	%r12
	pushq	%r13
	pushq	%r14
	pushq	%r15
	pushq	%rsi
	.endm

	.macro load_guest
	movq	8(%rsi), %rbx
	movq	16(%rsi), %rcx
	movq	24(%rsi), %rdx
	movq	40(%rsi), %rdi
	movq	48(%rsi), %rbp
	movq	56(%rsi), %r8
	movq	64(%rsi), %r9
	movq	72(%rsi), %r10
	movq	80(%rsi), %r11
	movq	88(%rsi), %r12
	movq	96(%rsi), %r13
	movq	104(%rsi), %r14
	movq	112(%rsi), %r15
	movq	32(%rsi), %rsi
	.endm

	.globl hype_svm_enter
hype_svm_enter:
	save_host
	movq	%rdx, %rax
	vmsave	%rax
	movq	%rdi, %rax	/* SVM saves guest RAX in the VMCB */
	vmload	%rax
	pushq	%rdx
	load_guest
	/* V_INTR_MASKING uses the host IF saved by VMRUN. GIF keeps
	 * host interrupts blocked until we restore the firmware IF. */
	clgi
	sti
	vmrun	%rax
	cli
	vmsave	%rax
	popq	%rax
	vmload	%rax
	stgi
	jmp	save_guest

	.globl hype_timer_irq
hype_timer_irq:
	iretq

	.globl hype_vmx_enter
hype_vmx_enter:
	save_host
	movl	$0x6c14, %ecx	/* HOST_RSP */
	vmwrite	%rsp, %rcx
	jna	entry_failed
	movl	$0x6c16, %ecx	/* HOST_RIP */
	leaq	save_guest(%rip), %rdx
	vmwrite	%rdx, %rcx
	jna	entry_failed
	testl	%edi, %edi
	movq	(%rsi), %rax
	load_guest		/* leaves ZF unchanged */
	jnz	1f
	vmlaunch
	jmp	entry_failed
1:	vmresume
entry_failed:
	movl	$1, %eax
	jmp	restore_host

save_guest:
	pushq	%rsi
	movq	8(%rsp), %rsi
	movq	%rax, (%rsi)
	movq	%rbx, 8(%rsi)
	movq	%rcx, 16(%rsi)
	movq	%rdx, 24(%rsi)
	popq	32(%rsi)
	movq	%rdi, 40(%rsi)
	movq	%rbp, 48(%rsi)
	movq	%r8, 56(%rsi)
	movq	%r9, 64(%rsi)
	movq	%r10, 72(%rsi)
	movq	%r11, 80(%rsi)
	movq	%r12, 88(%rsi)
	movq	%r13, 96(%rsi)
	movq	%r14, 104(%rsi)
	movq	%r15, 112(%rsi)
	xorl	%eax, %eax
restore_host:
	addq	$8, %rsp
	popq	%r15
	popq	%r14
	popq	%r13
	popq	%r12
	popq	%rbp
	popq	%rbx
	ret
