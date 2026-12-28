/* Niagara timer and scheduling exits. See COPYING.
 *
 * No guest stack or flushw is safe at an arbitrary interruption point.
 * GL 3 is private to the monitor. Walk CWP directly, saving the locals
 * and inputs of each window exactly once (outputs alias the next inputs).
 */
	.macro windows op
	.set off, SLOT(HV_WINDOWS)
	.irp window,0,1,2,3,4,5,6,7
	wrpr %g0, \window, %cwp
	.irp reg,l0,l1,l2,l3,l4,l5,l6,l7,i0,i1,i2,i3,i4,i5,i6,i7
	.ifc \op,save
	stx %\reg, [%g1 + off]
	.else
	ldx [%g1 + off], %\reg
	.endif
	.set off, off+8
	.endr
	.endr
	.endm

	.macro globals op
	.irp bank,0,1,2
	wrpr %g0, \bank, %gl
	.set off, SLOT(HV_GLOBALS) + 64*\bank + 8
	.irp reg,g1,g2,g3,g4,g5,g6,g7
	.ifc \op,save
	stx %\reg, [%o0 + off]
	.else
	ldx [%o0 + off], %\reg
	.endif
	.set off, off+8
	.endr
	.endr
	wrpr %g0, 3, %gl
	.endm

	.macro fpregs op
	.set off, SLOT(HV_FLOAT)
	.irp reg,0,2,4,6,8,10,12,14,16,18,20,22,24,26,28,30,32,34,36,38,40,42,44,46,48,50,52,54,56,58,60,62
	.ifc \op,save
	std %f\reg, [%g1 + off]
	.else
	ldd [%g1 + off], %f\reg
	.endif
	.set off, off+8
	.endr
	.endm

	.globl sun4v_hstick
sun4v_hstick:
	wrhpr %g0, 0, %hintp
save_full:
	! Explicit device calls are scheduling points too. Another Linux
	! guest may overwrite this strand's floating point and MMU state.
	wrpr %g0, 3, %gl
	! Niagara permits two guest trap levels plus this interrupt.
	rdpr %tl, %g2
	cmp %g2, 3
	bgu %xcc, sun4v_miss
	 mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	rdpr %cwp, %g2
	windows save
	wrpr %g2, 0, %cwp
	mov %g1, %o0
	globals save
	rdpr %cansave, %g2
	stx %g2, [%g1 + SLOT(HV_CANSAVE)]
	rdpr %canrestore, %g2
	stx %g2, [%g1 + SLOT(HV_CANRESTORE)]
	rdpr %otherwin, %g2
	stx %g2, [%g1 + SLOT(HV_OTHERWIN)]
	rd %y, %g2
	stx %g2, [%g1 + SLOT(HV_Y)]
	mov 8, %g2
	ldxa [%g2] 0x21, %g2
	stx %g2, [%g1 + SLOT(HV_PRIMARY)]
	rd %tick_cmpr, %g2
	stx %g2, [%g1 + SLOT(HV_TICK)]
	mov 1, %g2
	sllx %g2, 63, %g2
	wr %g2, 0, %tick_cmpr
	rd %fprs, %g2
	stx %g2, [%g1 + SLOT(HV_FPRS)]
	wr %g0, 4, %fprs
	stx %fsr, [%g1 + SLOT(HV_FSR)]
	rd %gsr, %g2
	stx %g2, [%g1 + SLOT(HV_GSR)]
	fpregs save
	wr %g0, 0, %fprs

	! TL 1..2 may already be in use by Linux. Keep the full return
	! pair, including the destination of an interrupted delayed branch.
	rdpr %tl, %g2
	stx %g2, [%g1 + SLOT(HV_TL)]
	add %g1, SLOT(HV_TRAPS), %g3
	mov 1, %g4
1:	wrpr %g4, 0, %tl
	rdpr %tpc, %g5
	stx %g5, [%g3]
	rdpr %tnpc, %g5
	stx %g5, [%g3 + 8]
	rdpr %tstate, %g5
	stx %g5, [%g3 + 16]
	rdpr %tt, %g5
	stx %g5, [%g3 + 24]
	rdhpr %htstate, %g5
	stx %g5, [%g3 + 32]
	inc %g4
	cmp %g4, %g2
	bleu %xcc, 1b
	 add %g3, 40, %g3
	rdpr %tt, %g2
	cmp %g2, 0x1fd
	mov TIMER_EXIT, %o1
	ba done_guest
	 move %xcc, TEST_CALL, %o1

resume_full:
	wrpr %g0, 3, %gl
	mov %o0, %g1
	ldx [%g1 + SLOT(HV_TL)], %g2
	stx %g0, [%g1 + SLOT(HV_TL)]
	add %g1, SLOT(HV_TRAPS), %g3
	mov 1, %g4
1:	wrpr %g4, 0, %tl
	ldx [%g3], %g5
	wrpr %g5, 0, %tpc
	ldx [%g3 + 8], %g5
	wrpr %g5, 0, %tnpc
	ldx [%g3 + 16], %g5
	wrpr %g5, 0, %tstate
	ldx [%g3 + 24], %g5
	wrpr %g5, 0, %tt
	ldx [%g3 + 32], %g5
	wrhpr %g5, 0, %htstate
	inc %g4
	cmp %g4, %g2
	bleu %xcc, 1b
	 add %g3, 40, %g3

	wrpr %g0, 0x14, %pstate
	wr %g0, 4, %fprs
	fpregs restore
	ldx [%g1 + SLOT(HV_FSR)], %fsr
	ldx [%g1 + SLOT(HV_GSR)], %g2
	wr %g2, 0, %gsr
	ldx [%g1 + SLOT(HV_FPRS)], %g2
	wr %g2, 0, %fprs
	ldx [%g1 + SLOT(HV_TICK)], %g2
	wr %g2, 0, %tick_cmpr
	ldx [%g1 + SLOT(HV_PRIMARY)], %g2
	mov 8, %g3
	stxa %g2, [%g3] 0x21
	ldx [%g1 + SLOT(HV_Y)], %g2
	wr %g2, 0, %y
	ldx [%g1 + SLOT(HV_OTHERWIN)], %g2
	wrpr %g2, 0, %otherwin
	ldx [%g1 + SLOT(HV_CANRESTORE)], %g2
	wrpr %g2, 0, %canrestore
	ldx [%g1 + SLOT(HV_CANSAVE)], %g2
	wrpr %g2, 0, %cansave
	globals restore
	windows restore
	! Complete the yielding trap or retry an interrupted instruction.
	rdpr %tt, %g2
	cmp %g2, 0x1fd
	be %xcc, 1f
	 nop
	retry
1:	done
