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
	movl	$1, %edi		/* already placed at top of RAM */
	call	amd64_start
	hlt
