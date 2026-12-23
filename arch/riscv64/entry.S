/*
 * RISC-V 64-bit bare-metal entry point
 *
 * Works in both M-mode (QEMU -bios none -kernel) and S-mode (OpenSBI /
 * coreboot payload) without relying on M-mode-only CSRs.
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
	/* Park secondary harts (hartid passed in a0) */
	bnez	a0, .Lpark

	/* Preserve bootloader arguments across BSS clear */
	mv	s0, a0
	mv	s1, a1

	/* Set up firmware stack (16-byte aligned) */
	la	sp, _stack_top

	/* Install minimal M-mode trap handler for crash diagnostics */
	la	t0, riscv64_trap_entry
	csrw	mtvec, t0

	/* Zero .bss */
	la	t0, _bss
	la	t1, _ebss
1:
	bgeu	t0, t1, 2f
	sd	zero, 0(t0)
	addi	t0, t0, 8
	j	1b
2:
	/* Publish boot hartid and boot_arg (DTB or coreboot table pointer) */
	la	t0, riscv64_boot_hartid
	sd	s0, 0(t0)
	la	t0, riscv64_boot_arg
	sd	s1, 0(t0)

	call	openbios

.Lpark:
	wfi
	j	.Lpark

	.align 4
riscv64_trap_entry:
	csrr	a0, mcause
	csrr	a1, mepc
	csrr	a2, mtval
	mv	a3, ra
	call	riscv64_trap_handler
	j	.Lpark

	.section .bss
	.align 4
_stack_bottom:
	.space	32768
	.globl _stack_top
_stack_top:
