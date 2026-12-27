/*
 * RISC-V 64-bit bare-metal entry point
 *
 * Works in both M-mode (QEMU -bios none) and S-mode (after OpenSBI, also as
 * a payload of coreboot).
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "autoconf.h"

	.section .text.entry, "ax"
	.globl _start
	.type _start, @function
_start:
#ifndef CONFIG_RISCV_SMODE_ONLY
	/* Only M-mode can read mhartid. In S-mode this traps to 1f. */
	la	t0, 1f
	csrw	stvec, t0
	li	s2, 0
	csrr	t1, mhartid

	/* All harts start at the same time. Park all but the first. */
	bnez	a0, .Lpark
	j	2f
	.align	2
1:
#endif
	li	s2, 1		/* the SBI firmware has picked one hart */
	csrw	sie, zero
2:
	/* Preserve bootloader arguments across BSS clear */
	mv	s0, a0
	mv	s1, a1

	/* Set up firmware stack (16-byte aligned) */
	la	sp, _stack_top

	/* Install minimal trap handler for crash diagnostics */
	la	t0, riscv64_trap_entry
	csrw	stvec, t0
	bnez	s2, 1f
	csrw	mtvec, t0
1:

	/*
	 * After a reset the image can still be the one in memory, as in QEMU
	 * with -bios. Save .data the first time, and restore it after that.
	 */
	la	t0, _data
	la	t1, _edata
	la	t2, _saved
	ld	t3, data_saved
	bnez	t3, 2f
1:
	bgeu	t0, t1, 3f
	ld	t4, 0(t0)
	sd	t4, 0(t2)
	addi	t0, t0, 8
	addi	t2, t2, 8
	j	1b
2:
	bgeu	t0, t1, 3f
	ld	t4, 0(t2)
	sd	t4, 0(t0)
	addi	t0, t0, 8
	addi	t2, t2, 8
	j	2b
3:
	li	t3, 1
	la	t0, data_saved
	sd	t3, 0(t0)

	/* Zero .bss */
	la	t0, _bss
	la	t1, _ebss
1:
	bgeu	t0, t1, 2f
	sd	zero, 0(t0)
	addi	t0, t0, 8
	j	1b
2:
	/* Publish the mode, boot hartid and boot_arg (DTB or coreboot table pointer) */
	la	t0, riscv64_boot_hartid
	sd	s0, 0(t0)
	la	t0, riscv64_smode
	sw	s2, 0(t0)
	la	t0, boot_arg
	sd	s1, 0(t0)

	call	openbios

.Lpark:
	wfi
	j	.Lpark

	.align 4
riscv64_trap_entry:
	/* A probe has failed. It is a function, so t0 to t2 are free then. */
	lw	t0, riscv64_smode
	csrr	t1, sepc
	bnez	t0, 1f
	csrr	t1, mepc
1:	la	t2, arch_probe_start
	bltu	t1, t2, 3f
	la	t2, arch_probe_end
	bgeu	t1, t2, 3f
	la	t2, arch_probe_fail
	bnez	t0, 2f
	csrw	mepc, t2
	mret
2:	csrw	sepc, t2
	sret
3:
	mv	a3, ra
	lw	a0, riscv64_smode
	bnez	a0, 1f
	csrr	a0, mcause
	csrr	a1, mepc
	csrr	a2, mtval
	j	2f
1:	csrr	a0, scause
	csrr	a1, sepc
	csrr	a2, stval
2:
	call	riscv64_trap_handler
	j	.Lpark

	.globl arch_probe_read
	.globl arch_probe_write
arch_probe_start:
arch_probe_read:
	li	t0, 2
	bltu	a1, t0, 1f
	beq	a1, t0, 2f
	li	t0, 4
	beq	a1, t0, 4f
	ld	t1, 0(a0)
	j	9f
1:	lbu	t1, 0(a0)
	j	9f
2:	lhu	t1, 0(a0)
	j	9f
4:	lwu	t1, 0(a0)
9:	fence
	sd	t1, 0(a2)
	li	a0, 0
	ret

arch_probe_write:
	li	t0, 2
	bltu	a1, t0, 1f
	beq	a1, t0, 2f
	li	t0, 4
	beq	a1, t0, 4f
	sd	a2, 0(a0)
	j	9f
1:	sb	a2, 0(a0)
	j	9f
2:	sh	a2, 0(a0)
	j	9f
4:	sw	a2, 0(a0)
9:	fence
	li	a0, 0
	ret
arch_probe_end:

arch_probe_fail:
	li	a0, -1
	ret

	.section .data
	.align 3
data_saved:
	.dword	0

	.section .bss
	.align 4
_stack_bottom:
	.space	32768
	.globl _stack_top
_stack_top:
