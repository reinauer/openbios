/* V9 register window traps shared by the T1 host and guest. */
vectors:
	.org vectors + 0x24*32
	rdpr %cleanwin, %l0
	inc %l0
	wrpr %l0, %cleanwin
	.irp reg,l0,l1,l2,l3,l4,l5,l6,l7,o0,o1,o2,o3,o4,o5,o6,o7
	clr %\reg
	.endr
	retry
#ifdef HYPE_GUEST
	.org vectors + 0x4e*32
	ba guest_tick
	 nop
#else
	.org vectors + 0x3e*32
	ba sun4v_ireal
	 mov 0x30, %g1
	.org vectors + 0x3f*32
	ba sun4v_dreal
	 mov 0x30, %g1
	.org vectors + 0x5e*32
	ba sun4v_hstick
	 nop
	.org vectors + 0x64*32
	ba sun4v_imiss
	 nop
	.org vectors + 0x68*32
	ba sun4v_dmiss
	 nop
	.org vectors + 0x6c*32
	ba sun4v_dprot
	 nop
#endif
	.org vectors + 0x80*32
	.set bias,2047
	.irp reg,l0,l1,l2,l3,l4,l5,l6,l7,i0,i1,i2,i3,i4,i5,i6,i7
	stx %\reg, [%sp + bias]
	.set bias,bias+8
	.endr
	saved
	retry
	.org vectors + 0xc0*32
	.set bias,2047
	.irp reg,l0,l1,l2,l3,l4,l5,l6,l7,i0,i1,i2,i3,i4,i5,i6,i7
	ldx [%sp + bias], %\reg
	.set bias,bias+8
	.endr
	restored
	retry
#ifndef HYPE_GUEST
	.org vectors + 0x180*32
	ba sun4v_fast
	 nop
	.org vectors + 0x183*32
	ba sun4v_map
	 nop
	.org vectors + 0x184*32
	ba sun4v_demap
	 nop
	.org vectors + 0x1fd*32
	ba sun4v_call
	 nop
	.org vectors + 0x1fe*32
	ba sun4v_tick
	 nop
	.org vectors + 0x1ff*32
	ba sun4v_core
	 nop
#endif
	.org vectors + 0x4000
