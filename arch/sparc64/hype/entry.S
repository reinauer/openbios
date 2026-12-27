/* Hyperprivileged monitor with a single guest window. See COPYING. */
#include "../../../hypervisor/native.h"
	.text
	.globl sun4v_enter, sun4v_call, sun4v_miss, sun4v_tick
sun4v_enter:
	! Spill all older windows. Only this leaf frame must be switched.
	save %sp, -176, %sp
	flushw
	mov %i0, %o0
	stxa %o0, [%g0] 0x4f
	stx %sp, [%o0 + 64]
	stx %fp, [%o0 + 72]
	stx %i7, [%o0 + 80]
	ldx [%o0 + 32], %sp
	ldx [%o0 + 40], %fp
	ldx [%o0 + 48], %i7
	mov 12, %o5
	stxa %o5, [%g0] 0x45
	membar #Sync
	wrpr %g0, 1, %tl
	wrhpr %g0, 0, %htstate
	rdpr %cwp, %o4
	ldx [%o0 + 88], %o3
	or %o4, %o3, %o4
	or %o4, 0x400, %o4
	wrpr %o4, %tstate
	ldx [%o0], %o4
	wrpr %o4, %tpc
	add %o4, 4, %o4
	wrpr %o4, %tnpc
	retry

sun4v_tick:
	ldxa [%g0] 0x4f, %o0
	stx %g0, [%o0 + 88]
	ba done_guest
	 mov TIMER_EXIT, %o1
sun4v_call:
	ldxa [%g0] 0x4f, %o0
	stx %o1, [%o0 + 8]
	mov 0x200, %o3
	stx %o3, [%o0 + 88]
	ba done_guest
	 mov TEST_CALL, %o1
sun4v_miss:
	ldxa [%g0] 0x4f, %o0
	mov 0x30, %o3
	ldxa [%o3] 0x58, %o4
	stx %o4, [%o0 + 24]
	mov TEST_FAULT, %o1
done_guest:
	rdpr %tpc, %o4
	stx %o4, [%o0]
	rdpr %tt, %o4
	stx %o4, [%o0 + 16]
	wrpr %g0, 0, %tl
	wrpr %g0, 0, %gl
	wrpr %g0, 4, %pstate
	stxa %g0, [%g0] 0x45
	membar #Sync
	stx %sp, [%o0 + 32]
	stx %fp, [%o0 + 40]
	stx %i7, [%o0 + 48]
	ldx [%o0 + 64], %sp
	ldx [%o0 + 72], %fp
	ldx [%o0 + 80], %i7
	mov %o1, %i0
	ret
	 restore

	.section ".rodata"
	.globl native_guest,native_call,native_fault,native_end
native_guest:
	sethi %hi(TEST_DATA), %o2
	lduw [%o2], %o1
native_call:
	ta 0x80
native_fault:
	sethi %hi(TEST_HOLE), %o2
	lduw [%o2], %o1
	ta 0x80
native_end:
