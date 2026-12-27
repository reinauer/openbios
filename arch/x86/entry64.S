/*
 * Entry point, context switch and exception vectors for 64-bit x86
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "autoconf.h"
#include "segment.h"

#define CR0_PE		(1 << 0)
#define CR0_MP		(1 << 1)
#define CR0_EM		(1 << 2)
#define CR0_TS		(1 << 3)
#define CR0_PG		(1 << 31)
#define CR4_PAE		(1 << 5)
#define CR4_OSFXSR	(1 << 9)
#define CR4_OSXMMEXCPT	(1 << 10)
#define MSR_EFER	0xc0000080
#define EFER_LME	(1 << 8)

#define PTE_TABLE	0x003		/* present, writable */
#define PTE_LARGE	0x083		/* present, writable, 2 MiB page */

	.text
	.code32

/*
 * Boot loaders start us in 32-bit protected mode with flat segments. The
 * image is linked position independent, so all addresses are relative to 1b.
 */
	.globl	entry
entry:
	cli
	cld
	movl	%eax, %esi
	movl	%ebx, %edi
	movl	4(%esp), %edx
	call	1f
1:	popl	%ebp
	leal	(boot_regs - 1b)(%ebp), %ecx
	movl	%esi, 0(%ecx)
	movl	%edi, 4(%ecx)
	movl	%edx, 8(%ecx)
	leal	(_estack - 1b)(%ebp), %esp

	/* CPUID exists if the ID flag can be changed */
	pushfl
	popl	%eax
	movl	%eax, %ecx
	xorl	$0x200000, %eax
	pushl	%eax
	popfl
	pushfl
	popl	%eax
	xorl	%ecx, %eax
	testl	$0x200000, %eax
	jz	no_long_mode
	movl	$0x80000000, %eax
	cpuid
	cmpl	$0x80000001, %eax
	jb	no_long_mode
	movl	$0x80000001, %eax
	cpuid
	btl	$29, %edx
	jnc	no_long_mode

	/* Map the first 4 GiB one to one */
	leal	(pgtables - 1b)(%ebp), %edi
	movl	%edi, %ebx
	xorl	%eax, %eax
	movl	$(6 * 1024), %ecx
	rep stosl
	leal	(0x1000 + PTE_TABLE)(%ebx), %eax
	movl	%eax, (%ebx)
	leal	0x1000(%ebx), %edi
	movl	$4, %ecx
2:	addl	$0x1000, %eax
	movl	%eax, (%edi)
	addl	$8, %edi
	loop	2b
	leal	0x2000(%ebx), %edi
	movl	$PTE_LARGE, %eax
	movl	$2048, %ecx
3:	movl	%eax, (%edi)
	addl	$0x200000, %eax
	addl	$8, %edi
	loop	3b

	/* Enter long mode; the loaded OS may use SSE */
	movl	%cr4, %eax
	orl	$(CR4_PAE | CR4_OSFXSR | CR4_OSXMMEXCPT), %eax
	movl	%eax, %cr4
	movl	%ebx, %cr3
	movl	$MSR_EFER, %ecx
	rdmsr
	orl	$EFER_LME, %eax
	wrmsr
	movl	%cr0, %eax
	andl	$~(CR0_EM | CR0_TS), %eax
	orl	$(CR0_PG | CR0_MP | CR0_PE), %eax
	movl	%eax, %cr0

	leal	(gdt64 - 1b)(%ebp), %eax
	pushl	%eax
	pushw	$(gdt64_end - gdt64 - 1)
	lgdt	(%esp)
	leal	(start64 - 1b)(%ebp), %eax
	pushl	$FLAT_CS64
	pushl	%eax
	lret

no_long_mode:
	leal	(no_long_mode_msg - 1b)(%ebp), %esi
4:	movw	$0x3fd, %dx
5:	inb	%dx, %al
	testb	$0x20, %al
	jz	5b
	lodsb
	testb	%al, %al
	jz	6f
	movw	$0x3f8, %dx
	outb	%al, %dx
	jmp	4b
6:	hlt
	jmp	6b

	.code64
start64:
	movl	$FLAT_DS64, %eax
	movl	%eax, %ds
	movl	%eax, %es
	movl	%eax, %fs
	movl	%eax, %gs
	movl	%eax, %ss
	xorl	%edi, %edi
	jmp	5f

/* void amd64_restart(void *pgtables): continue in the relocated image */
	.globl	amd64_restart
amd64_restart:
	movq	%rdi, %cr3
	subq	$16, %rsp
	leaq	gdt64(%rip), %rax
	movw	$(gdt64_end - gdt64 - 1), 6(%rsp)
	movq	%rax, 8(%rsp)
	lgdt	6(%rsp)
	movl	$1, %edi
5:	leaq	_estack(%rip), %rsp
	xorl	%ebp, %ebp
	call	amd64_start

	.globl	arch_halt
arch_halt:	cli
	hlt
	jmp	arch_halt

/*
 * Save the registers on the current stack and continue with the context in
 * __context. The layout must match struct context.
 */
	.globl	__switch_context
__switch_context:
	pushfq
	pushq	%rax
	pushq	%rcx
	pushq	%rdx
	pushq	%rbx
	pushq	%rbp
	pushq	%rsi
	pushq	%rdi
	pushq	%r8
	pushq	%r9
	pushq	%r10
	pushq	%r11
	pushq	%r12
	pushq	%r13
	pushq	%r14
	pushq	%r15
	cli
	movq	%rsp, %rax
	xchgq	%rax, __context(%rip)
	movq	%rax, %rsp
	popq	%r15
	popq	%r14
	popq	%r13
	popq	%r12
	popq	%r11
	popq	%r10
	popq	%r9
	popq	%r8
	popq	%rdi
	popq	%rsi
	popq	%rbp
	popq	%rbx
	popq	%rdx
	popq	%rcx
	popq	%rax
	popfq
	ret

/* A client program returns here, and again if it is restarted */
	.globl	__exit_context
__exit_context:
	call	__switch_context
	jmp	__exit_context

/* Exception vectors, 16 bytes each */
	.macro	vector num
	.balign	16
	.if	(\num == 8) || (\num == 17) || ((\num >= 10) && (\num <= 14))
	.else
	pushq	$0
	.endif
	pushq	$\num
	jmp	exception_common
	.endm

	.balign	16
	.globl	exception_vectors
exception_vectors:
	.irp	num, 0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 13, 14, 15, 16, 17, 18, 19
	vector	\num
	.endr

/* The layout must match struct eregs */
exception_common:
	pushq	%rax
	pushq	%rcx
	pushq	%rdx
	pushq	%rbx
	pushq	%rbp
	pushq	%rsi
	pushq	%rdi
	pushq	%r8
	pushq	%r9
	pushq	%r10
	pushq	%r11
	pushq	%r12
	pushq	%r13
	pushq	%r14
	pushq	%r15
	cld
	movq	%rsp, %rdi
	call	x86_exception
	popq	%r15
	popq	%r14
	popq	%r13
	popq	%r12
	popq	%r11
	popq	%r10
	popq	%r9
	popq	%r8
	popq	%rdi
	popq	%rsi
	popq	%rbp
	popq	%rbx
	popq	%rdx
	popq	%rcx
	popq	%rax
	addq	$16, %rsp
	iretq

/* int x86_probe_read(ucell addr, int size, ucell *val) */
	.globl	x86_probe_read
x86_probe_read:
	cmpl	$1, %esi
	je	1f
	cmpl	$2, %esi
	je	2f
	cmpl	$4, %esi
	je	4f
	movq	(%rdi), %rax
	jmp	5f
1:	movzbl	(%rdi), %eax
	jmp	5f
2:	movzwl	(%rdi), %eax
	jmp	5f
4:	movl	(%rdi), %eax
5:	movq	%rax, (%rdx)
	xorl	%eax, %eax
	ret

/* int x86_probe_write(ucell addr, int size, ucell val) */
	.globl	x86_probe_write
x86_probe_write:
	cmpl	$1, %esi
	je	1f
	cmpl	$2, %esi
	je	2f
	cmpl	$4, %esi
	je	4f
	movq	%rdx, (%rdi)
	jmp	5f
1:	movb	%dl, (%rdi)
	jmp	5f
2:	movw	%dx, (%rdi)
	jmp	5f
4:	movl	%edx, (%rdi)
5:	xorl	%eax, %eax
	ret

	.globl	x86_peek_recovery
x86_peek_recovery:
	movl	$-1, %eax
	ret

/* int arch_client_callback(prom_uarg_t fn, prom_args_t *pb) */
	.globl	arch_client_callback
arch_client_callback:
	movq	%rdi, %rax
	movq	%rsi, %rdi
	subq	$8, %rsp
	call	*%rax
	addq	$8, %rsp
	ret

	.section .rodata
no_long_mode_msg:
	.asciz	"OpenBIOS: this build needs a 64-bit CPU\r\n"

	.data
	.balign	8
/* The selectors are the ones the 64-bit Linux boot protocol asks for */
gdt64:
	.quad	0
	.quad	0
	.quad	0x00af9b000000ffff	/* FLAT_CS64 */
	.quad	0x00cf93000000ffff	/* FLAT_DS64 */
#ifdef CONFIG_OF_HYPE
	.globl hype_tss_desc
hype_tss_desc:
	.quad 0, 0
#endif
gdt64_end:

	.globl	boot_regs
boot_regs:
	.long	0, 0, 0			/* eax, ebx, first stack argument */

/* PML4, one PDPT and four page directories */
	.section .pgtables, "aw", @nobits
	.balign	4096
	.globl	pgtables
pgtables:
	.skip	6 * 4096
