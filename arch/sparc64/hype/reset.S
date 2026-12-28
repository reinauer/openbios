/* Niagara T1 hyperprivileged reset and V9 window handling. See COPYING. */
	.section ".text.reset","ax"
	.globl _start
_start:
	wrpr %g0, 4, %pstate
	wrpr %g0, 0, %tl
	wrpr %g0, 0, %gl
	! Leave RED state with HPRIV and the required T1 bit 11 set.
	wrhpr %g0, 0x804, %hpstate
	wrpr %g0, 0, %cwp
	wrpr %g0, 6, %cleanwin
	wrpr %g0, 6, %cansave
	wrpr %g0, 0, %canrestore
	wrpr %g0, 0, %otherwin
	wrpr %g0, 0, %wstate
	! Linux reads STICK from the userspace vDSO. Clear the reset
	! non-privileged trap bit without restarting the counter.
	rd %asr24, %g1
	sllx %g1, 1, %g1
	srlx %g1, 1, %g1
	wr %g1, 0, %asr24
	set vectors, %g1
	wrhpr %g1, 0, %htba
	set _stack_top, %g1
	sub %g1, 2047+176, %sp
	call openbios
	 clr %fp
1:	ba 1b
	 nop

	.balign 16384
#include "windows.h"
