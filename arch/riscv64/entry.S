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

	.section .text.entry, "ax"
	.globl _start
	.type _start, @function
_start:
	/* Only M-mode can read mhartid. In S-mode this traps to 1f. */
	la	t0, 1f
	csrw	stvec, t0
	li	s2, 0
	csrr	t1, mhartid

	/* All harts start at the same time. Park all but the first. */
	bnez	a0, .Lpark
	j	2f
	.align	2
1:	li	s2, 1		/* the SBI firmware has picked one hart */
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

	.section .bss
	.align 4
_stack_bottom:
	.space	32768
	.globl _stack_top
_stack_top:
