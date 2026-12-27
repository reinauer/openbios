	.section ".text.entry","ax"
	.globl _start,guest_yield
_start:
	set vectors, %g1
	wrpr %g1, %tba
	set _stack_top, %g1
	sub %g1, 2047+176, %sp
	call openbios
	 clr %fp
guest_yield:
	save %sp, -176, %sp
	flushw
	ta 0x80
	ret
	 restore
	.balign 32768
#define HYPE_GUEST
#include "windows.h"
