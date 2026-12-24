/*
 * Entry and exit of UEFI images on amd64
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

	.text

/*
 * efi_status_t efi_enter(void **frame, void *entry, efi_handle_t handle,
 *			  efi_system_table_t *st, void *stack)
 *
 * Images use the Microsoft calling convention: arguments in rcx and rdx,
 * and 32 bytes of stack for the called function.
 */
	.globl	efi_enter
efi_enter:
	pushq	%rbp
	pushq	%rbx
	pushq	%r12
	pushq	%r13
	pushq	%r14
	pushq	%r15
	movq	%rsp, (%rdi)
	movq	%rdi, %r12
	testq	%r8, %r8
	jz	1f
	movq	%r8, %rsp
1:	andq	$-16, %rsp
	subq	$32, %rsp
	xchgq	%rcx, %rdx
	xorl	%ebp, %ebp
	call	*%rsi
	movq	(%r12), %rdi
	movq	%rax, %rsi

/* void efi_leave(void *frame, efi_status_t status) */
	.globl	efi_leave
efi_leave:
	cld
	movq	%rdi, %rsp
	movq	%rsi, %rax
	popq	%r15
	popq	%r14
	popq	%r13
	popq	%r12
	popq	%rbx
	popq	%rbp
	ret
