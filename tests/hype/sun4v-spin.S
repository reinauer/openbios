/* Guest-side HSTICK test. See COPYING. */
	.text
	.globl _start
_start:
	wrpr %g0, 4, %pstate
	wrpr %g0, 15, %pil
	! No timer vector, window spill, firmware call or mailbox poll.
1:	ba 1b
	 nop
