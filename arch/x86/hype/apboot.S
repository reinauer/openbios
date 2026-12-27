/* Startup IPI page for the QEMU service processor. See COPYING. */
#include "hype.h"
#include "../segment.h"

	.section .rodata
	.code16
	.globl hype_ap_start, hype_ap_end
hype_ap_start:
	cli
	cld
	movw	%cs, %ax
	movw	%ax, %ds
	lgdtl	(gdtr - hype_ap_start)
	movl	$0x620, %eax	/* PAE, OSFXSR, OSXMMEXCPT */
	movl	%eax, %cr4
	movl	(AP_ARGS - AP_PAGE), %eax
	movl	%eax, %cr3
	movl	$0xc0000080, %ecx
	rdmsr
	orl	$0x100, %eax	/* EFER.LME */
	wrmsr
	movl	$0x80010033, %eax
	movl	%eax, %cr0
	ljmpl	$FLAT_CS64, $(AP_PAGE + long_entry - hype_ap_start)
	.balign 8
gdt:
	.quad 0, 0, 0x00af9a000000ffff, 0x00cf92000000ffff
gdtr:
	.word gdtr - gdt - 1
	.long AP_PAGE + gdt - hype_ap_start

	.code64
long_entry:
	movl	$FLAT_DS64, %eax
	movw	%ax, %ds
	movw	%ax, %es
	movw	%ax, %ss
	movw	%ax, %fs
	movw	%ax, %gs
	fninit
	movq	AP_ARGS + 8, %rsp
	call	*AP_ARGS + 16
1:	cli
	hlt
	jmp	1b
hype_ap_end:
