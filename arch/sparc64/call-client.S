#include "cpustate.h"
#include "pstate.h"
#include <asm/asi.h>

	.globl	sparc64_of_client_interface, client_tba
	.globl	firmware_owner, firmware_depth


/*
 * SAVE_WINDOW_STATE and RESTORE_WINDOW_STATE are used to ensure
 * that the CPU window state is preserved across CIF calls. This is
 * to workaround a *BSD restriction that window fill/spill traps must
 * be minimised during trap table takeover, and likely emulates the
 * behaviour of OBP.
 */

	.data
	.align	8

/*
 * There is one Forth engine, and one place each to save the state of the
 * caller. Only the processor whose number + 1 is here may be in the firmware.
 * It can come in again, for example with a TLB miss, and leaves with the last
 * return. We cannot rely on a lock of the operating system: a processor that
 * was just started has TLB misses before it could take one.
 */
firmware_owner:
	.xword	0
firmware_depth:
	.xword	0

client_context:
	.xword	0
client_stack:
	.xword	0
client_window:
	.skip	2048


	.text
	.align	4
        .register %g2, #scratch
        .register %g3, #scratch
        .register %g6, #scratch
        .register %g7, #scratch
/*
	make some more space on stack since linux kernel only provides 128 bytes
	without memory to spill registers (used by gcc in -O0 mode)

	No interrupt may come while we save or restore the state: we store below
	the stack pointer of the caller, switch windows, and raise %tl. Solaris
	panics when its clock interrupt arrives with %tl > 0. The caller does not
	need %o5, and it is in the saved state at 0x98.
*/

sparc64_of_client_interface:

	rdpr	%pstate, %o5
	andn	%o5, PSTATE_IE, %o4
	wrpr	%o4, 0, %pstate

	/* Save globals on callers stack */
	stx	%g1, [%sp + 2047 - 248 + 192]
	stx	%g2, [%sp + 2047 - 248 + 200]
	stx	%g3, [%sp + 2047 - 248 + 208]
	stx	%g4, [%sp + 2047 - 248 + 216]
	stx	%g5, [%sp + 2047 - 248 + 224]
	stx	%g6, [%sp + 2047 - 248 + 232]
	stx	%g7, [%sp + 2047 - 248 + 240]

	/* Wait until no other processor is in the firmware */
	setx	firmware_owner, %g6, %g7
	CPU_NUMBER(%g5)
	add	%g5, 1, %g5
1:	mov	%g5, %g4
	casx	[%g7], %g0, %g4
	brz,pt	%g4, 2f
	 cmp	%g4, %g5
	bne,pn	%xcc, 1b
	 nop
2:	membar	#LoadLoad | #LoadStore
	ldx	[%g7 + 8], %g4
	add	%g4, 1, %g4
	stx	%g4, [%g7 + 8]

	/* Save existing stack */
	setx	client_stack, %g6, %g7
	stx	%sp, [%g7]

	/* Save windows */
	FCSTACK_PTR(%g6, %g7)
	ldx	[%g7], %g1
	add	%g1, -CONTEXT_STATE_SIZE, %g1
	stx	%g1, [%g7]
	
	/* Save globals */
	ldx	[%sp + 2047 - 248 + 192], %g7
	stx	%g7, [%g1 + 0x30]
	ldx	[%sp + 2047 - 248 + 200], %g7
	stx	%g7, [%g1 + 0x38]
	ldx	[%sp + 2047 - 248 + 208], %g7
	stx	%g7, [%g1 + 0x40]
	ldx	[%sp + 2047 - 248 + 216], %g7
	stx	%g7, [%g1 + 0x48]
	ldx	[%sp + 2047 - 248 + 224], %g7
	stx	%g7, [%g1 + 0x50]
	ldx	[%sp + 2047 - 248 + 232], %g7
	stx	%g7, [%g1 + 0x58]
	ldx	[%sp + 2047 - 248 + 240], %g7
	stx	%g7, [%g1 + 0x60]
	
	/* Save %pc */
	mov	%o7, %g7
	add	%g7, 8, %g7
	stx	%g7, [%g1 + 0x4d0]
	
	SAVE_CPU_STATE(cif)
	
	RESET_CPU_WINDOW_STATE(cif)
	
	/* Update __context to point to saved area */
	setx	__context, %g6, %g7
	ldx	[%g7], %g3
	setx	client_context, %g4, %g5
	stx	%g3, [%g5]
	stx	%g1, [%g7]
	
	/* Move to OpenBIOS context stack */
	FCSTACK_PTR(%g6, %g7)
	ldx	[%g7], %g6
	setx	CONTEXT_STACK_SIZE, %g4, %g5
	sub	%g6, %g5, %g6
	stx	%g6, [%g7]
	
	setx	- 2047 - 192, %g6, %g7
	add	%g1, %g7, %g7
	mov	%g7, %sp

	/* Interrupts as the caller had them */
	ldx	[%g1 + 0x98], %g7
	wrpr	%g7, 0, %pstate

	/* Call client inteface */
	call of_client_interface
	 ldx	[%g1 + 0x70], %o0

	rdpr	%pstate, %g7
	andn	%g7, PSTATE_IE, %g7
	wrpr	%g7, 0, %pstate

	/* Restore windows */
	FCSTACK_PTR(%g6, %g7)
	ldx	[%g7], %g1
	setx	CONTEXT_STACK_SIZE, %g4, %g5
	add	%g1, %g5, %g1
	stx	%g1, [%g7]
	
	/* Return value */
	stx	%o0, [%g1 + 0x70]
	
	/* Restore __context */
	setx	client_context, %g4, %g5
	ldx	[%g5], %g3
	setx	__context, %g6, %g7
	stx	%g3, [%g7]
	
	RESTORE_CPU_STATE(cif)
	
	add	%g1, CONTEXT_STATE_SIZE, %g5
	FCSTACK_PTR(%g6, %g7)
	stx	%g5, [%g7]
	
	/* Restore stack */
	setx	client_stack, %g6, %g7
	ldx	[%g7], %sp

	/* Let the other processors in */
	setx	firmware_owner, %g6, %g7
	ldx	[%g7 + 8], %g5
	subcc	%g5, 1, %g5
	stx	%g5, [%g7 + 8]
	membar	#StoreStore | #LoadStore
	be,a,pt	%xcc, 1f
	 stx	%g0, [%g7]
1:
	/* Restore %pc */
	ldx	[%g1 + 0x4d0], %o7
	
	/* Restore globals */
	ldx	[%g1 + 0x38], %g2
	ldx	[%g1 + 0x40], %g3
	ldx	[%g1 + 0x48], %g4 
	ldx	[%g1 + 0x50], %g5 
	ldx	[%g1 + 0x58], %g6
	ldx	[%g1 + 0x60], %g7
	ldx	[%g1 + 0x30], %g1

	jmp	%o7
	 wrpr	%o5, 0, %pstate

/* prom_arg_t arch_client_callback(prom_uarg_t fn, prom_args_t *pb) */
	.globl arch_client_callback
arch_client_callback:
	save	%sp, -256, %sp
	stx	%g1, [%sp + 2047 + 192 + 0x00]
	stx	%g2, [%sp + 2047 + 192 + 0x08]
	stx	%g3, [%sp + 2047 + 192 + 0x10]
	stx	%g4, [%sp + 2047 + 192 + 0x18]
	stx	%g5, [%sp + 2047 + 192 + 0x20]
	stx	%g6, [%sp + 2047 + 192 + 0x28]
	stx	%g7, [%sp + 2047 + 192 + 0x30]

	mov	%i1, %o0
	jmpl	%i0, %o7
	 nop

	ldx	[%sp + 2047 + 192 + 0x00], %g1
	ldx	[%sp + 2047 + 192 + 0x08], %g2
	ldx	[%sp + 2047 + 192 + 0x10], %g3
	ldx	[%sp + 2047 + 192 + 0x18], %g4
	ldx	[%sp + 2047 + 192 + 0x20], %g5
	ldx	[%sp + 2047 + 192 + 0x28], %g6
	ldx	[%sp + 2047 + 192 + 0x30], %g7

	ret
	 restore %o0, %g0, %o0
