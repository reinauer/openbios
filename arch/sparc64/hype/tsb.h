/* Linux context-zero TSB pair for the 64 MiB Niagara guest.
 * The kernel uses direct-mapped 8 KiB and 4 MiB tables. Check each
 * descriptor before replacing the domain's host pointers to the tables.
 * Trap globals belong to the monitor. Never borrow the guest's stack.
 */
	.register %g6, #scratch
	.register %g7, #scratch
tsb_ctx0:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	brz %o0, clear_tsb
	 cmp %o0, 2
	bne %xcc, invalid
	 andcc %o1, 7, %g0
	bnz %xcc, bad_align
	 ldx [%g1 + SLOT(HV_SIZE)], %g2
	sethi %hi(0x4000000), %g3
	cmp %g2, %g3
	bne %xcc, unsupported
	 sub %g2, 64, %g2
	cmp %o1, %g2
	bgu %xcc, bad_addr
	 ldx [%g1 + SLOT(HV_RAM)], %g3
	add %g3, %o1, %g3
	.macro descriptor base, format, mask, size, dest
	ldx [%g3 + \base], %g2
	setx \format, %g4, %g5
	cmp %g2, %g5
	bne %xcc, bad_tsb
	 ldx [%g3 + \base + 8], %g2
	cmp %g2, \mask
	bne %xcc, bad_tsb
	 ldx [%g3 + \base + 24], %g2
	brnz %g2, bad_tsb
	 ldx [%g3 + \base + 16], \dest
	set \size-1, %g4
	btst %g4, \dest
	bnz %xcc, bad_align
	 sethi %hi(0x4000000), %g4
	cmp \dest, %g4
	bgeu %xcc, bad_addr
	 nop
	.endm
	descriptor 0, 0x0000000100000800, 1, 32768, %g6
	descriptor 32, 0x0003000100001000, 8, 65536, %g7
	ldx [%g1 + SLOT(HV_RAM)], %g2
	add %g6, %g2, %g6
	add %g7, %g2, %g7
	ba commit_tsb
	 nop
bad_align:
	mov 8, %o0
	done
bad_tsb:
	mov 5, %o0
	done
clear_tsb:
	clr %g6
	clr %g7
commit_tsb:
	stx %g6, [%g1 + SLOT(HV_TSB_8K)]
	stx %g7, [%g1 + SLOT(HV_TSB_4M)]
	.globl sun4v_demap
sun4v_demap:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_SIZE)], %g2
	sethi %hi(0x4000000), %g3
	cmp %g2, %g3
	bne %xcc, unsupported
	 nop
	! Slot 63 holds the non-permanent virtual mapping.
	mov 0x5f8, %g1
	stxa %g0, [%g1] 0x55
	stxa %g0, [%g1] 0x5d
	membar #Sync
	ba success
	 nop

	! Guest RAM consists of aligned 4 MiB pages. Keep one real slot
	! per page for Linux so a page table walk can touch several pages
	! without repeatedly evicting the TSB. Other domains share slot 62.
	.globl sun4v_ireal, sun4v_dreal
sun4v_ireal:
	ba real_miss
	 ldxa [%g1] 0x50, %g2
sun4v_dreal:
	ldxa [%g1] 0x58, %g2
real_miss:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_SIZE)], %g4
	cmp %g2, %g4
	bgeu %xcc, sun4v_miss
	 srlx %g4, 22, %g4
	cmp %g4, 62
	bgu %xcc, sun4v_miss
	 ldx [%g1 + SLOT(HV_RAM)], %g5
	srlx %g2, 22, %g2
	sllx %g2, 3, %g6
	add %g6, 0x700, %g6	! 0x600 (sun4v real) + slot 32 * 8
	cmp %g4, 16
	movne %xcc, 0x7f0, %g6
	sllx %g2, 22, %g2
	add %g2, %g5, %g5
	mov 1, %g4
	sllx %g4, 63, %g4
	or %g5, %g4, %g5
	or %g5, 0x143, %g5
	mov 0x30, %g4
	rdpr %tt, %g3
	cmp %g3, 0x3e
	be %xcc, 1f
	 nop
	stxa %g2, [%g4] 0x58
	stxa %g5, [%g6] 0x5d
	membar #Sync
	retry
1:	stxa %g2, [%g4] 0x50
	stxa %g5, [%g6] 0x55
	membar #Sync
	retry

	.globl sun4v_dmiss, sun4v_imiss
sun4v_dmiss:
	mov 0x30, %g2
	ba lookup_tsb
	 ldxa [%g2] 0x58, %g2
sun4v_imiss:
	mov 0x30, %g2
	ldxa [%g2] 0x50, %g2
lookup_tsb:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_TSB_8K)], %g3
	brz %g3, sun4v_miss
	 srlx %g2, 22, %g4
	sllx %g2, 51, %g5
	brnz %g5, forward_miss
	 srlx %g2, 13, %g5
	and %g5, 2047, %g5
	sllx %g5, 4, %g5
	add %g3, %g5, %g5
	ldx [%g5], %g6
	cmp %g6, %g4
	be %xcc, validate_tte
	 clr %g7
	ldx [%g1 + SLOT(HV_TSB_4M)], %g3
	and %g4, 4095, %g5
	sllx %g5, 4, %g5
	add %g3, %g5, %g5
	ldx [%g5], %g6
	cmp %g6, %g4
	bne %xcc, forward_miss
	 mov 3, %g7
validate_tte:
	ldx [%g5 + 8], %g3
	brgez %g3, sun4v_miss
	 and %g3, 0xf, %g6
	cmp %g6, %g7
	bne %xcc, sun4v_miss
	 sllx %g3, 8, %g5
	! A real address must fit in the 26-bit domain. Keep TTE flags.
	srlx %g5, 34, %g5
	brnz %g5, sun4v_miss
	 ldx [%g1 + SLOT(HV_RAM)], %g5
	add %g3, %g5, %g3
	rdpr %tt, %g6
	cmp %g6, 0x64
	be %xcc, 1f
	 mov 0x5f8, %g1
	stxa %g3, [%g1] 0x5d
	membar #Sync
	retry
1:	btst 0x80, %g3
	bz %xcc, sun4v_miss
	 nop
	stxa %g3, [%g1] 0x55
	membar #Sync
	retry

	! mmu_map_addr(va, context, tte, flags). Linux resolves cold
	! misses with its own page tables and returns the translation
	! here. Only the live guest may populate this transient slot.
	.globl sun4v_map
sun4v_map:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_TSB_8K)], %g3
	brz %g3, invalid
	 srlx %o1, 13, %g2
	brnz %g2, invalid
	 sub %o3, 1, %g2
	cmp %g2, 2
	bgu %xcc, invalid
	 and %o2, 0xf, %g3
	brgez %o2, invalid
	 sllx %o2, 8, %g5
	srlx %g5, 34, %g5
	brnz %g5, bad_addr
	 cmp %g3, 3
	be %xcc, 1f
	 nop
	brnz,a %g3, 2f
	 mov 4, %o0		! EBADPGSZ
1:	btst 2, %o3
	bz %xcc, 3f
	 nop
	btst 0x80, %o2
	bz %xcc, invalid
	 nop
3:	srlx %o0, 13, %g2
	sllx %g2, 13, %g2
	or %g2, %o1, %g2
	ldx [%g1 + SLOT(HV_RAM)], %g5
	add %o2, %g5, %g3
	mov 0x30, %g4
	mov 0x5f8, %g5
	btst 1, %o3
	bz %xcc, 4f
	 nop
	stxa %g2, [%g4] 0x58
	stxa %g3, [%g5] 0x5d
4:	btst 2, %o3
	bz %xcc, 5f
	 nop
	stxa %g2, [%g4] 0x50
	stxa %g3, [%g5] 0x55
5:	membar #Sync
	clr %o0
2:	done

	! Drop the transient mapping before Linux handles a copy-on-write
	! fault. A retry must consult the updated page table.
	.globl sun4v_dprot
sun4v_dprot:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	mov 0x30, %g2
	ldxa [%g2] 0x58, %g2
	ldx [%g1 + SLOT(HV_TSB_8K)], %g3
	brz %g3, sun4v_miss
	 mov 0x5f8, %g4
	stxa %g0, [%g4] 0x5d
	membar #Sync
	! Deliver demand and protection faults to Linux. Preserve the
	! faulting state at TL1 or, for window fills and spills, TL2.
	! Return from one level higher into the matching trap table.
forward_miss:
	rdpr %tl, %g3
	cmp %g3, 2
	bgu %xcc, sun4v_miss
	 sllx %g2, 51, %g5
	srlx %g5, 51, %g5
	ldxa [%g0] 0x4f, %g3
	btst 63, %g3
	bnz %xcc, sun4v_miss
	 nop
	sethi %hi(0x4000000), %g6
	sub %g6, 128, %g6
	cmp %g3, %g6
	bgu %xcc, sun4v_miss
	 ldx [%g1 + SLOT(HV_RAM)], %g4
	add %g3, %g4, %g3
	rdpr %tt, %g6
	cmp %g6, 0x64
	be %xcc, 1f
	 mov 9, %g7
	add %g3, 64, %g3
	cmp %g6, 0x6c
	mov 0x31, %g7
	move %xcc, 0x6c, %g7
1:	cmp %g6, 0x6c
	mov 3, %g4
	move %xcc, 2, %g4
	stx %g4, [%g3]
	sub %g2, %g5, %g4
	stx %g4, [%g3 + 8]
	stx %g5, [%g3 + 16]
	wrpr %g7, 0, %tt
	rdpr %tba, %g6
	sllx %g7, 5, %g7
	add %g6, %g7, %g6
	rdpr %tl, %g3
	sub %g3, 1, %g4
	sllx %g4, 14, %g4
	add %g6, %g4, %g6
	sllx %g3, 40, %g4
	rd %asi, %g7
	sllx %g7, 24, %g7
	or %g4, %g7, %g4
	sethi %hi(0x1400), %g7
	or %g4, %g7, %g4
	rdpr %cwp, %g7
	or %g4, %g7, %g4
	inc %g3
	wrpr %g3, 0, %tl
	wrhpr %g0, 0, %htstate
	wrpr %g4, 0, %tstate
	wrpr %g6, 0, %tnpc
	done
