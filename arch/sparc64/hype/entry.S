/* Niagara hyperprivileged monitor. See COPYING. */
#include "../../../hypervisor/native.h"
#include "state.h"
	.register %g2, #scratch
	.register %g3, #scratch
	.text
#include "mdesc.h"
	.globl sun4v_enter, sun4v_call, sun4v_miss, sun4v_tick
sun4v_enter:
	! Spill all older host windows. Preserve this leaf frame below.
	save %sp, -176, %sp
	flushw
	mov %i0, %o0
	! 0x00 belongs to the guest's MMU fault area. Slots 0x20 and
	! 0x28 are reserved for the hypervisor on Niagara.
	mov 0x20, %o5
	stxa %o0, [%o5] 0x4f
	stx %sp, [%o0 + 64]
	stx %fp, [%o0 + 72]
	stx %i7, [%o0 + 80]
	rdpr %cwp, %o4
	stx %o4, [%o0 + SLOT(HV_HOST_CWP)]
	ldx [%o0 + 8], %o1
	ldx [%o0 + SLOT(HV_TBA)], %o4
	ldx [%o0 + SLOT(HV_TL)], %o3
	or %o4, %o3, %o5
	brz %o5, 1f
	 nop
	wrpr %o4, 0, %tba
	ldx [%o0 + SLOT(HV_CLEANWIN)], %o4
	wrpr %o4, 0, %cleanwin
	mov %o0, %g1
	ldx [%o0 + SLOT(HV_CWP)], %o4
	wrpr %o4, 0, %cwp
	mov %g1, %o0
	ldx [%o0 + SLOT(HV_PIL)], %o4
	wrpr %o4, 0, %pil
	ldx [%o0 + SLOT(HV_WSTATE)], %o4
	wrpr %o4, 0, %wstate
	ldx [%o0 + SLOT(HV_SECONDARY)], %o4
	mov 16, %o5
	stxa %o4, [%o5] 0x21
	.irp offset,0,8,16,24,48,56
	mov \offset, %o5
	ldx [%o0 + SLOT(HV_SCRATCH) + \offset], %o4
	stxa %o4, [%o5] 0x4f
	.endr
	ldx [%o0 + SLOT(HV_SOFTINT)], %o4
	wr %o4, 0, %softint
	ldx [%o0 + SLOT(HV_STICK)], %o4
	wr %o4, 0, %asr25
1:	ldx [%o0 + 32], %sp
	ldx [%o0 + 40], %fp
	ldx [%o0 + 48], %i7
	mov 12, %o5
	stxa %o5, [%g0] 0x45
	membar #Sync
	ldx [%o0 + SLOT(HV_TL)], %o4
	brnz %o4, resume_full
	 nop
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

	! Linux uses %o5 for its function selector. Return directly with
	! done, keeping the caller's globals, windows and trap level.
	.globl sun4v_core, sun4v_fast
sun4v_core:
	cmp %o5, 1
	be %xcc, putchar
	 cmp %o0, 1
	bgu %xcc, unsupported
	 cmp %o5, 3
	! Per-domain negotiated major versions for SUN4V and CORE.
	! Both groups offer minor zero.
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	add %g1, SLOT(HV_VERSIONS), %g1
	be %xcc, get_version
	 cmp %o5, 0
	bne %xcc, bad_trap
	 cmp %o1, 1
	bgu %xcc, unsupported
	 nop
	stb %o1, [%g1 + %o0]
	ba success
	 clr %o1
get_version:
	ldub [%g1 + %o0], %o1
	ba success
	 clr %o2
sun4v_fast:
	cmp %o5, 1
	be %xcc, mach_desc
	 sub %o5, 0x22, %g1	! mmu_demap_page, ctx, all
	cmp %g1, 2
	bleu %xcc, sun4v_demap
	 cmp %o5, 0x20
	be %xcc, tsb_ctx0
	 nop
	cmp %o5, 0x14		! cpu_qconf / cpu_qinfo
	be %xcc, queue
	 cmp %o5, 0x15
	be %xcc, queue
	 nop
	cmp %o5, 0x16		! cpu_myid
	be,a %xcc, success
	 clr %o1
	cmp %o5, 0x25		! mmu_map_perm_addr
	be %xcc, map_perm
	 nop
	cmp %o5, 0x50		! tod_get
	be %xcc, tod_get
	 cmp %o5, 0x60		! cons_getchar
	be %xcc, cons_getchar
	 nop
	cmp %o5, 0x61		! cons_putchar
	be %xcc, putchar
	 nop
	ba bad_trap
	 nop
tod_get:
	! QEMU Niagara exposes seconds since the epoch as two BE words.
	setx 0xfff0c1fff8, %g2, %g1
1:	lduw [%g1], %g2
	lduw [%g1 + 4], %o1
	lduw [%g1], %g3
	cmp %g2, %g3
	bne %xcc, 1b
	 sllx %g2, 32, %g2
	ba success
	 or %g2, %o1, %o1
cons_getchar:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_HEAD)], %g2
	ldx [%g1 + SLOT(HV_TAIL)], %g3
	cmp %g2, %g3
	be,a %xcc, 1f
	 mov 9, %o0		! EWOULDBLOCK
	ldx [%g1 + SLOT(HV_INPUT)], %g3
	ldub [%g3 + %g2], %o1
	inc %g2
	and %g2, 255, %g2
	ba success
	 stx %g2, [%g1 + SLOT(HV_HEAD)]
putchar:
	cmp %o0, 255
	bgu,a %xcc, 1f
	 mov 6, %o0		! EINVAL
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_OUT)], %g2
	ldx [%g1 + SLOT(HV_OUT_END)], %g3
	cmp %g2, %g3
	bgeu,a %xcc, 1f
	 mov 9, %o0		! EWOULDBLOCK
	stb %o0, [%g2]
	inc %g2
	stx %g2, [%g1 + SLOT(HV_OUT)]
success:
	clr %o0
1:	done
bad_trap:
	mov 7, %o0
	done
unsupported:
	mov 13, %o0
	done

	! Four interrupt queues per vCPU. Each entry is 64 bytes.
	! Keep the guest address and count; there is no external producer.
queue:
	sub %o0, 0x3c, %g2
	cmp %g2, 3
	bgu %xcc, invalid
	 mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	sllx %g2, 4, %g2
	cmp %o5, 0x15
	be %xcc, queue_info
	 add %g1, %g2, %g2
	brz %o2, queue_store
	 sub %o2, 2, %g3
	cmp %g3, 126
	bgu %xcc, invalid
	 sub %o2, 1, %g3
	btst %g3, %o2
	bnz %xcc, invalid
	 sllx %o2, 6, %g3
	dec %g3
	btst %g3, %o1
	bnz %xcc, bad_align
	 ldx [%g1 + SLOT(HV_SIZE)], %g1
	cmp %o1, %g1
	bgeu %xcc, bad_addr
	 nop
queue_store:
	stx %o1, [%g2 + SLOT(HV_QUEUE_BASE)]
	stx %o2, [%g2 + SLOT(HV_QUEUE_COUNT)]
	ba success
	 nop
queue_info:
	ldx [%g2 + SLOT(HV_QUEUE_BASE)], %o1
	ba success
	 ldx [%g2 + SLOT(HV_QUEUE_COUNT)], %o2

	! mach_desc(buffer GPA, length). A zero size queries the length.
mach_desc:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	mov md_end-mdesc, %g2
	cmp %o1, %g2
	blu %xcc, invalid
	 mov %g2, %o1
	btst 15, %o0
	bnz,a 1f
	 mov 8, %o0
	ldx [%g1 + SLOT(HV_SIZE)], %g3
	cmp %g3, %g2
	blu %xcc, bad_addr
	 sub %g3, %g2, %g3
	cmp %o0, %g3
	bgu %xcc, bad_addr
	 nop
	ldx [%g1 + SLOT(HV_RAM)], %g3
	add %g3, %o0, %o0
	set mdesc, %g1
2:	sub %g2, 8, %g2
	ldx [%g1 + %g2], %g3
	stx %g3, [%o0 + %g2]
	brnz %g2, 2b
	 nop
	ba success
	 nop
bad_addr:
	mov 2, %o0
1:	done

	! The existing context-zero translations are permanently pinned.
	! Accept only valid 4 MiB identity mappings within this domain.
map_perm:
	brnz %o1, invalid
	 sub %o3, 1, %g2
	cmp %g2, 2
	bgu %xcc, invalid
	 and %o2, 0xf, %g2
	cmp %g2, 3
	bne %xcc, invalid
	 sethi %hi(0x400000), %g3
	dec %g3
	btst %g3, %o0
	bnz %xcc, invalid
	 nop
	brgez %o2, invalid
	 sllx %o2, 8, %g2
	srlx %g2, 21, %g2
	sllx %g2, 13, %g2
	cmp %g2, %o0
	bne %xcc, invalid
	 mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	ldx [%g1 + SLOT(HV_SIZE)], %g2
	cmp %o0, %g2
	blu %xcc, success
	 nop
invalid:
	mov 6, %o0
	done

sun4v_tick:
	mov 0x20, %o0
	ldxa [%o0] 0x4f, %o0
	stx %g0, [%o0 + 88]
	ba done_guest
	 mov TIMER_EXIT, %o1
sun4v_call:
	mov 0x20, %g1
	ldxa [%g1] 0x4f, %g1
	stx %o1, [%g1 + 8]
	ldx [%g1 + SLOT(HV_FULL)], %g2
	brnz %g2, save_full
	 nop
	mov %g1, %o0
	! Keep the interrupt mask and ASI of the yielding kernel.
	rdpr %tstate, %o3
	andn %o3, 0x1f, %o3
	stx %o3, [%o0 + 88]
	ba done_guest
	 mov TEST_CALL, %o1
#include "tsb.h"
#include "hstick.h"
sun4v_miss:
	mov 0x20, %o0
	ldxa [%o0] 0x4f, %o0
	stx %g2, [%o0 + 24]
	mov TEST_FAULT, %o1
done_guest:
	rdpr %tpc, %o4
	stx %o4, [%o0]
	rdpr %tt, %o4
	stx %o4, [%o0 + 16]
	rdpr %cwp, %o4
	stx %o4, [%o0 + SLOT(HV_CWP)]
	rdpr %cleanwin, %o4
	stx %o4, [%o0 + SLOT(HV_CLEANWIN)]
	rdpr %tba, %o4
	stx %o4, [%o0 + SLOT(HV_TBA)]
	rdpr %pil, %o4
	stx %o4, [%o0 + SLOT(HV_PIL)]
	rdpr %wstate, %o4
	stx %o4, [%o0 + SLOT(HV_WSTATE)]
	rd %asr25, %o4
	stx %o4, [%o0 + SLOT(HV_STICK)]
	! Suppress the fallback firmware TICK but retain guest interrupts
	! on an independent hypervisor timer exit.
	rd %softint, %o4
	ldx [%o0 + SLOT(HV_TL)], %o5
	brz,a %o5, 1f
	 andn %o4, 1, %o4
1:	stx %o4, [%o0 + SLOT(HV_SOFTINT)]
	mov 16, %o5
	ldxa [%o5] 0x21, %o4
	stx %o4, [%o0 + SLOT(HV_SECONDARY)]
	.irp offset,0,8,16,24,48,56
	mov \offset, %o5
	ldxa [%o5] 0x4f, %o4
	stx %o4, [%o0 + SLOT(HV_SCRATCH) + \offset]
	.endr
	wrpr %g0, 0, %tl
	wrpr %g0, 0, %gl
	wrpr %g0, 4, %pstate
	! Linux can leave user windows, a secondary context and a live
	! STICK deadline behind. Restore the host's reset conventions
	! before the first register fill or another guest entry.
	wrpr %g0, 0, %wstate
	wrpr %g0, 0, %otherwin
	wrpr %g0, 0, %canrestore
	wrpr %g0, 6, %cansave
	wrpr %g0, 6, %cleanwin
	wrpr %g0, 0, %pil
	wr %g0, 0, %asi
	mov 8, %o4
	stxa %g0, [%o4] 0x21
	mov 16, %o4
	stxa %g0, [%o4] 0x21
	mov 1, %o4
	sllx %o4, 63, %o4
	wr %o4, 0, %asr25
	wr %g0, 0, %softint
	stxa %g0, [%g0] 0x45
	membar #Sync
	stx %sp, [%o0 + 32]
	stx %fp, [%o0 + 40]
	stx %i7, [%o0 + 48]
	mov %o0, %g1
	mov %o1, %g2
	ldx [%o0 + SLOT(HV_HOST_CWP)], %o4
	wrpr %o4, 0, %cwp
	mov %g1, %o0
	mov %g2, %o1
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
	ta 0xfd
native_fault:
	sethi %hi(TEST_HOLE), %o2
	lduw [%o2], %o1
	ta 0xfd
native_end:
