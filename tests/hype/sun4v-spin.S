/* Guest-side HSTICK test. See COPYING. */
	.text
	.globl _start
_start:
	wrpr %g0, 4, %pstate
	wrpr %g0, 15, %pil
	! No timer vector, window spill, firmware call or mailbox poll.
1:	ba 1b
	 nop

	! Access a private page through both the real and virtual paths.
	.org 0x40
	set 0x402000, %o0
	set 0x1234abcd, %o1
	stwa %o1, [%o0] 0x14
	membar #Sync
	lduwa [%o0] 0x14, %o2
	retl
	 stw %o2, [%o0 + 4]

	! First page above 64 MiB must raise a real translation miss.
	.org 0x80
	set 0x4000000, %o0
	lduwa [%o0] 0x14, %o1
	retl
	 nop
