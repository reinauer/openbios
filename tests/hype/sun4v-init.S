/* Freestanding Linux/SPARC64 init for the sun4v smoke test. See COPYING. */
	.text
	.globl _start
_start:
	mov 20, %g1		! getpid()
	ta 0x6d
	cmp %o0, 1
	bne %xcc, fail
	 nop

	set delay, %o0
	clr %o1
	mov 249, %g1		! nanosleep(&delay, NULL)
	ta 0x6d
	brnz %o0, fail
	 nop

	! Ask Linux to return a cookie through the PROM boot argument.
	set 0xfee1dead, %o0
	set 672274793, %o1
	set 0xa1b2c3d4, %o2	! LINUX_REBOOT_CMD_RESTART2
	set cookie, %o3
	mov 55, %g1		! reboot()
	ta 0x6d
fail:
	mov 1, %o0
	mov 1, %g1		! exit(1)
	ta 0x6d

	.balign 8
delay:	.xword 0, 20000000
cookie:	.asciz "sun4v-pid1-awake"
	.section .note.GNU-stack,"",@progbits
