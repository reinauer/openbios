/* The guest image is loaded directly into long mode, with a private CR3.
 * See COPYING for license details.
 */
	.section .hdr,"ax"
	.code64
	.globl guest_entry
guest_entry:
	cld
	leaq	_estack(%rip), %rsp
	movl	%edx, guest_khz(%rip)	/* TSC ticks per millisecond */
	movl	%edi, boot_regs+4(%rip)	/* RAM size */
	movl	%esi, boot_regs+8(%rip)	/* domain ID */
	movl	%ecx, guest_image_size(%rip)
	movl	%r8d, guest_disk(%rip)
	movl	%r9d, guest_net(%rip)
	movl	%r10d, guest_hvc(%rip)
	movl	%r11d, guest_autoboot(%rip)
	movq	%cr3, %rdi
	jmp	amd64_restart		/* install the Linux-compatible GDT */
