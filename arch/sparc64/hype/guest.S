	.register %g2, #scratch
	.register %g3, #scratch
	.register %g6, #scratch
	.register %g7, #scratch
	.section ".text.entry","ax"
	.globl _start,guest_yield
_start:
	set vectors, %g1
	wrpr %g1, %tba
	set _stack_top, %g1
	sub %g1, 2047+176, %sp
	! Direct Linux boot passes the client interface entry in %o1.
	brz %o1, 1f
	 clr %fp
	jmp %o1
	 nop
1:	wrpr %g0, 6, %pstate
	call openbios
	 clr %fp
guest_yield:
	save %sp, -176, %sp
	flushw
	ta 0xfd
	ret
	 restore
	! IRQ 14 arrives with a fresh global bank. Save the return
	! pair and condition codes in a private scratch area. Drop to
	! TL 0 with IE clear so flushw can use the normal spill vectors.
guest_tick:
	rdpr %tpc, %g1
	stx %g1, [%g0 + 0x100]
	rdpr %tnpc, %g1
	stx %g1, [%g0 + 0x108]
	rdpr %tstate, %g1
	stx %g1, [%g0 + 0x110]
	rd %y, %g1
	stx %g1, [%g0 + 0x118]
	set tick_save, %g1
	wrpr %g1, %tnpc
	rdpr %cwp, %g1
	or %g1, 0x400, %g1
	wrpr %g1, %tstate
	done
tick_save:
	.set slot, 0x120
	.irp reg,g1,g2,g3,g4,g5,g6,g7,o0,o1,o2,o3,o4,o5,o6,o7
	stx %\reg, [%g0 + slot]
	.set slot, slot+8
	.endr
	save %sp, -176, %sp
	flushw
	ta 0xfe
	restore
	wrpr %g0, 1, %tl
	ldx [%g0 + 0x100], %g1
	wrpr %g1, %tpc
	ldx [%g0 + 0x108], %g1
	wrpr %g1, %tnpc
	ldx [%g0 + 0x110], %g1
	andn %g1, 0x1f, %g1
	rdpr %cwp, %g2
	or %g1, %g2, %g1
	wrpr %g1, %tstate
	ldx [%g0 + 0x118], %g1
	wr %g1, %g0, %y
	.set slot, 0x120
	.irp reg,g1,g2,g3,g4,g5,g6,g7,o0,o1,o2,o3,o4,o5,o6,o7
	ldx [%g0 + slot], %\reg
	.set slot, slot+8
	.endr
	retry
	.balign 32768
#define HYPE_GUEST
#include "windows.h"
