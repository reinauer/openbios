/*
 * Tiny Multiboot loader for the disposable Bochs test disk only.
 * Bochs starts with its own BIOS and has no QEMU -kernel option.
 * See COPYING for license details.
 */
	.code16
	.globl _start
_start:
	cli
	xorw	%ax, %ax
	movw	%ax, %ds
	inb	$0x92, %al
	orb	$2, %al			/* A20 */
	outb	%al, $0x92
	lgdt	gdtr
	movl	%cr0, %eax
	orl	$1, %eax
	movl	%eax, %cr0
	ljmp	$8, $main

	.code32
main:
	movl	$16, %eax
	movw	%ax, %ds
	movw	%ax, %es
	movw	%ax, %ss
	movl	$0x7000, %esp
	/* Model the platform's VMX policy before launching the payload. */
	movl	$0x3a, %ecx
	rdmsr
	testb	$1, %al
	jnz	1f
	andl	$~4, %eax
	orl	$FEATURE_CONTROL, %eax
	wrmsr
1:
	cld
	movl	$0x100000, %edi
	movl	$1, %ebx
sector:
	/* One LBA sector at a time from the primary ATA master. */
	movl	$0x1f6, %edx
	movb	$0xe0, %al
	outb	%al, %dx
	movl	$0x1f2, %edx
	movb	$1, %al
	outb	%al, %dx
	incl	%edx
	movl	%ebx, %eax
	outb	%al, %dx
	incl	%edx
	shrl	$8, %eax
	outb	%al, %dx
	incl	%edx
	xorl	%eax, %eax
	outb	%al, %dx
	movl	$0x1f7, %edx
	movb	$0x20, %al
	outb	%al, %dx
2:	inb	%dx, %al
	testb	$128, %al
	jnz	2b
	testb	$8, %al
	jz	2b
	movl	$0x1f0, %edx
	movl	$256, %ecx
	rep insw
	incl	%ebx
	cmpl	$DICT_LBA, %ebx
	jne	3f
	movl	$0x800000, %edi
3:	cmpl	$KERNEL_LBA, %ebx
	jne	4f
	movl	$0xa00000, %edi
4:	cmpl	$END_LBA, %ebx
	jne	sector
	movl	$0x2badb002, %eax
	movl	$info, %ebx
	movl	$ENTRY, %ecx
	jmp	*%ecx

gdt:	.quad	0, 0x00cf9b000000ffff, 0x00cf93000000ffff
gdtr:	.word	23
	.long	gdt
	.align	4
info:	.long	9, 640, 259072, 0, 0, MODULES, mods
	.zero	64
mods:	.long	0x800000, 0x800000+DICT_SIZE, 0, 0
	.long	0xa00000, 0xa00000+KERNEL_SIZE, 0, 0
	.org	510
	.word	0xaa55
