\ backend_arm.fs - 32-bit ARM (A32, ARMv7-A) ISA & Linux ELF32 Backend
\ Native 32-bit Forth cells (ARCH-CELL-SIZE = 4), little-endian, ARM state.
\ Needs ARMv7-A with the integer divide extension (SDIV/UDIV): Cortex-A7,
\ A12, A15, A17 and ARMv8 cores in AArch32 state.

\ Register map (AAPCS registers + Forth VM)
\  r0..r6 : scratch (r0..r5 Linux syscall args, return in r0)
\  r7  : scratch / Linux EABI syscall number
\  r8  : DSP (Forth Data Stack Pointer, 4-byte cells)
\  r9  : RSP (Forth Return Stack Pointer, 4-byte cells)
\  r10 : TOS (32-bit Top-of-Stack)
\  r11 : load base in --pie builds (set once by _start)
\  r12 : IP scratch for far calls / jumps
\  r13 : CPU stack pointer, r14 : LR, r15 : PC

8  CONSTANT A32-DSP
9  CONSTANT A32-RSP
10 CONSTANT A32-TOS
11 CONSTANT A32-BASE
12 CONSTANT A32-IP
13 CONSTANT A32-SP
14 CONSTANT A32-LR

\ Condition codes
0  CONSTANT A32-EQ
1  CONSTANT A32-NE
2  CONSTANT A32-HS
3  CONSTANT A32-LO
8  CONSTANT A32-HI
10 CONSTANT A32-GE
11 CONSTANT A32-LT
12 CONSTANT A32-GT
13 CONSTANT A32-LE
14 CONSTANT A32-AL
6  CONSTANT A32-VS
7  CONSTANT A32-VC

\ ================================================================
\ A32 Encoders
\ ================================================================
\ Every value is wrapped to 32 bits before any encoding choice, so 32- and
\ 64-bit hosts emit identical images.

: A32, (: w:int -- ) $FFFFFFFF AND B-D, ;

\ Condition for the next encoder only (A32-C cond, then the instruction).
\ Kept as cond xor AL, so the variable's initial 0 means "always".
VARIABLE A32-CC
: A32-C (: cond:int -- ) 14 XOR A32-CC ! ;
: A32-EMIT (: w:int -- ) A32-CC @ 14 XOR 28 LSHIFT OR A32, 0 A32-CC ! ;

: A32-PC (: -- va:addr ) B-HERE B-VADDR ;

\ Data processing, register form: rd, rn, rm with opcode/S bits in ob.
: A32-RRR (: rd:int rn:int rm:int ob:int -- )
  OR SWAP 16 LSHIFT OR SWAP 12 LSHIFT OR A32-EMIT ;
\ Data processing, immediate form: enc is the 12-bit rotated immediate.
: A32-RRI (: rd:int rn:int enc:int ob:int -- )
  OR $02000000 OR SWAP 16 LSHIFT OR SWAP 12 LSHIFT OR A32-EMIT ;

: A32-AND  (: rd:int rn:int rm:int -- ) $00000000 A32-RRR ;
: A32-EOR  (: rd:int rn:int rm:int -- ) $00200000 A32-RRR ;
: A32-SUB  (: rd:int rn:int rm:int -- ) $00400000 A32-RRR ;
: A32-ADD  (: rd:int rn:int rm:int -- ) $00800000 A32-RRR ;
: A32-ADDS (: rd:int rn:int rm:int -- ) $00900000 A32-RRR ;
: A32-ADC  (: rd:int rn:int rm:int -- ) $00A00000 A32-RRR ;
: A32-ADCS (: rd:int rn:int rm:int -- ) $00B00000 A32-RRR ;
: A32-SUBS (: rd:int rn:int rm:int -- ) $00500000 A32-RRR ;
: A32-SBC  (: rd:int rn:int rm:int -- ) $00C00000 A32-RRR ;
: A32-ORR  (: rd:int rn:int rm:int -- ) $01800000 A32-RRR ;
: A32-MOV  (: rd:int rm:int -- ) 0 SWAP $01A00000 A32-RRR ;
: A32-MVN  (: rd:int rm:int -- ) 0 SWAP $01E00000 A32-RRR ;
: A32-CMP  (: rn:int rm:int -- ) 0 -ROT $01500000 A32-RRR ;
\ rd = rn | (rm LSL sh)
: A32-ORR-LSL (: rd:int rn:int rm:int sh:int -- ) 7 LSHIFT OR $01800000 A32-RRR ;

\ Shifts by an immediate (type 0 LSL, 1 LSR, 2 ASR) and by a register.
: A32-SHI (: rd:int rm:int n:int type:int -- )
  5 LSHIFT SWAP 7 LSHIFT OR OR SWAP 12 LSHIFT OR $01A00000 OR A32-EMIT ;
: A32-LSLI (: rd:int rm:int n:int -- ) 0 A32-SHI ;
: A32-ASRI (: rd:int rm:int n:int -- ) 2 A32-SHI ;
: A32-SHR (: rd:int rm:int rs:int type:int -- )
  5 LSHIFT SWAP 8 LSHIFT OR OR SWAP 12 LSHIFT OR $01A00010 OR A32-EMIT ;
: A32-LSLR (: rd:int rm:int rs:int -- ) 0 A32-SHR ;
: A32-LSRR (: rd:int rm:int rs:int -- ) 1 A32-SHR ;

\ x rotated left by n (0..30) within 32 bits.
: A32-ROL (: x:int n:int -- x':int )
  DUP 0= IF DROP EXIT THEN
  2DUP LSHIFT -ROT 32 SWAP - RSHIFT OR $FFFFFFFF AND ;

\ The rotated-immediate encoding of x, if it has one.
VARIABLE A32-IX
: A32-IMM? (: x:int -- enc:int ok:bool )
  $FFFFFFFF AND A32-IX !
  16 0 DO
    A32-IX @ I 2* A32-ROL DUP 256 U< IF I 8 LSHIFT OR TRUE UNLOOP EXIT THEN DROP
  LOOP
  0 FALSE ;

: A32-MW-ENC (: rd:int imm:int base:int -- w:int )
  >R DUP $FFF AND SWAP 12 RSHIFT $F AND 16 LSHIFT OR SWAP 12 LSHIFT OR R> OR ;
: A32-MOVW (: rd:int imm:int -- ) $03000000 A32-MW-ENC A32-EMIT ;
: A32-MOVT (: rd:int imm:int -- ) $03400000 A32-MW-ENC A32-EMIT ;

\ Fixed two-word movw/movt, for values patched later.
: A32-LI32 (: rd:int v:int -- )
  $FFFFFFFF AND 2DUP $FFFF AND A32-MOVW 16 RSHIFT A32-MOVT ;
: A32-LI32! (: rd:int v:int ha:addr -- )
  >R $FFFFFFFF AND
  2DUP $FFFF AND $E3000000 A32-MW-ENC R@ B-D!
  16 RSHIFT $E3400000 A32-MW-ENC R> 4 + B-D! ;

\ Shortest load of a constant: mov, mvn, movw, or movw+movt.
: A32-LI (: rd:int v:int -- )
  $FFFFFFFF AND
  DUP A32-IMM? IF NIP 0 SWAP $01A00000 A32-RRI EXIT THEN DROP
  DUP INVERT $FFFFFFFF AND A32-IMM? IF NIP 0 SWAP $01E00000 A32-RRI EXIT THEN DROP
  2DUP $FFFF AND A32-MOVW
  16 RSHIFT DUP 0<> IF A32-MOVT ELSE 2DROP THEN ;

\ rd = rn + imm (sub for negative), via IP when it has no encoding.
: A32-ADDI (: rd:int rn:int imm:int -- )
  DUP A32-IMM? IF NIP $00800000 A32-RRI EXIT THEN DROP
  DUP NEGATE A32-IMM? IF NIP $00400000 A32-RRI EXIT THEN DROP
  A32-IP SWAP A32-LI A32-IP A32-ADD ;
: A32-SUBSI (: rd:int rn:int imm:int -- )
  A32-IMM? DROP $00500000 A32-RRI ;
: A32-EORI (: rd:int rn:int imm:int -- )
  A32-IMM? DROP $00200000 A32-RRI ;
: A32-ANDI (: rd:int rn:int imm:int -- )
  A32-IMM? DROP $00000000 A32-RRI ;
: A32-RSBI (: rd:int rn:int imm:int -- )
  A32-IMM? DROP $00600000 A32-RRI ;
: A32-MOVI (: rd:int imm:int -- )
  A32-IMM? DROP 0 SWAP $01A00000 A32-RRI ;
: A32-MVNI (: rd:int imm:int -- )
  A32-IMM? DROP 0 SWAP $01E00000 A32-RRI ;
: A32-CMPI (: rn:int imm:int -- )
  A32-IMM? DROP >R 0 SWAP R> $01500000 A32-RRI ;
: A32-TSTI (: rn:int imm:int -- )
  A32-IMM? DROP >R 0 SWAP R> $01100000 A32-RRI ;

\ Word/byte transfers with an immediate offset: base holds P/U/B/W/L, U is
\ cleared for a negative offset.
: A32-MEMI (: rt:int rn:int off:int base:int -- )
  OVER 0< IF $00800000 INVERT AND SWAP NEGATE SWAP THEN
  OR SWAP 16 LSHIFT OR SWAP 12 LSHIFT OR A32-EMIT ;
: A32-LDR       (: rt:int rn:int off:int -- ) $05900000 A32-MEMI ;
: A32-STR       (: rt:int rn:int off:int -- ) $05800000 A32-MEMI ;
: A32-LDRB      (: rt:int rn:int off:int -- ) $05D00000 A32-MEMI ;
: A32-STRB      (: rt:int rn:int off:int -- ) $05C00000 A32-MEMI ;
: A32-STR-PRE   (: rt:int rn:int off:int -- ) $05A00000 A32-MEMI ;
: A32-LDR-POST  (: rt:int rn:int off:int -- ) $04900000 A32-MEMI ;
: A32-LDRB-POST (: rt:int rn:int off:int -- ) $04D00000 A32-MEMI ;
: A32-STRB-POST (: rt:int rn:int off:int -- ) $04C00000 A32-MEMI ;
: A32-LDRB-PRE  (: rt:int rn:int off:int -- ) $05F00000 A32-MEMI ;
: A32-STRB-PRE  (: rt:int rn:int off:int -- ) $05E00000 A32-MEMI ;
\ Register offset: [rn, rm] and [rn, rm, LSL #2]
: A32-LDR-RR   (: rt:int rn:int rm:int -- ) $07900000 A32-RRR ;
: A32-STR-RR   (: rt:int rn:int rm:int -- ) $07800000 A32-RRR ;
: A32-LDR-RRS2 (: rt:int rn:int rm:int -- ) $07900100 A32-RRR ;
\ Halfword transfers at offset 0
: A32-LDRH (: rt:int rn:int -- ) 16 LSHIFT SWAP 12 LSHIFT OR $01D000B0 OR A32-EMIT ;
: A32-STRH (: rt:int rn:int -- ) 16 LSHIFT SWAP 12 LSHIFT OR $01C000B0 OR A32-EMIT ;
\ Block transfers with writeback
: A32-LDMIA! (: rn:int mask:int -- ) SWAP 16 LSHIFT OR $08B00000 OR A32-EMIT ;
: A32-STMIA! (: rn:int mask:int -- ) SWAP 16 LSHIFT OR $08A00000 OR A32-EMIT ;
: A32-LDMDB! (: rn:int mask:int -- ) SWAP 16 LSHIFT OR $09300000 OR A32-EMIT ;
: A32-STMDB! (: rn:int mask:int -- ) SWAP 16 LSHIFT OR $09200000 OR A32-EMIT ;

\ Multiply and divide
: A32-MUL (: rd:int rm:int rs:int -- )
  8 LSHIFT OR SWAP 16 LSHIFT OR $00000090 OR A32-EMIT ;
: A32-MULL (: lo:int hi:int rm:int rs:int base:int -- )
  >R 8 LSHIFT OR SWAP 16 LSHIFT OR SWAP 12 LSHIFT OR R> OR A32-EMIT ;
: A32-UMULL (: lo:int hi:int rm:int rs:int -- ) $00800090 A32-MULL ;
: A32-SMULL (: lo:int hi:int rm:int rs:int -- ) $00C00090 A32-MULL ;
\ rd = ra - rn * rm
: A32-MLS (: rd:int rn:int rm:int ra:int -- )
  12 LSHIFT >R 8 LSHIFT OR R> OR SWAP 16 LSHIFT OR $00600090 OR A32-EMIT ;
: A32-DIV (: rd:int rn:int rm:int base:int -- )
  >R 8 LSHIFT OR SWAP 16 LSHIFT OR R> OR A32-EMIT ;
: A32-SDIV (: rd:int rn:int rm:int -- ) $0710F010 A32-DIV ;
: A32-UDIV (: rd:int rn:int rm:int -- ) $0730F010 A32-DIV ;

\ Branches. A branch at p reaches p + 8 + disp.
: A32-B-W (: disp:int link:bool -- w:int )
  IF $0B000000 ELSE $0A000000 THEN SWAP $03FFFFFC AND 2 RSHIFT OR ;
: A32-REL24? (: disp:int -- flag:bool ) DUP -33554432 >= SWAP 33554428 <= AND ;
: A32-B-TO (: cond:int target:addr -- )
  A32-PC 8 + - FALSE A32-B-W SWAP 28 LSHIFT OR A32, ;
: A32-B-FWD (: cond:int -- p:addr ) A32-PC SWAP 28 LSHIFT $0A000000 OR A32, ;
\ Points the branch at p to here, keeping its condition.
: A32-PATCH (: p:addr -- )
  DUP B-V>H >R
  A32-PC SWAP 8 + - $03FFFFFC AND 2 RSHIFT
  R@ B-D@ $FF000000 AND OR R> B-D! ;
: A32-BX  (: rm:int -- ) $012FFF10 OR A32-EMIT ;
: A32-BLX (: rm:int -- ) $012FFF30 OR A32-EMIT ;
: A32-SVC (: -- ) $0F000000 A32-EMIT ;

\ ================================================================
\ Forth VM helpers
\ ================================================================

\ Address materialisation. Absolute builds load the address itself; --pie
\ builds load its offset in the image and add the load base, so the code
\ carries no text relocations.
: A32-ADDR (: rd:int va:any -- )
  PIE-MODE @ 0= IF A32-LI EXIT THEN
  PIE-VA OVER SWAP A32-LI
  DUP A32-BASE A32-ADD ;

: A32-PUSH-REG (: reg:int -- ) A32-DSP -4 A32-STR-PRE ;
: A32-POP-REG  (: reg:int -- ) A32-DSP 4 A32-LDR-POST ;
: A32-RPUSH    (: reg:int -- ) A32-RSP -4 A32-STR-PRE ;
: A32-RPOP     (: reg:int -- ) A32-RSP 4 A32-LDR-POST ;
: A32-PUSH-TOS (: -- ) A32-TOS A32-PUSH-REG ;
: A32-POP-TOS  (: -- ) A32-TOS A32-POP-REG ;

: A32-PROLOGUE (: -- ) A32-LR A32-SP -4 A32-STR-PRE ;
: A32-EPILOGUE (: -- ) A32-LR A32-SP 4 A32-LDR-POST ;
: A32-RET      (: -- ) A32-LR A32-BX ;

: A32-J-FWD (: -- p:addr ) A32-AL A32-B-FWD ;

: A32-J-VA (: dst:addr -- )
  DUP A32-PC 8 + - DUP A32-REL24? IF
    NIP FALSE A32-B-W A32-EMIT
  ELSE
    DROP A32-IP SWAP A32-ADDR A32-IP A32-BX
  THEN ;

: A32-CALL-VA (: dst:addr -- )
  DUP A32-PC 8 + - DUP A32-REL24? IF
    NIP TRUE A32-B-W A32-EMIT
  ELSE
    DROP A32-IP SWAP A32-ADDR A32-IP A32-BLX
  THEN ;

\ cmp TOS, #0 ; pop TOS ; beq <patched>
: A32-POP-BEQZ-FWD (: -- p:addr )
  A32-TOS 0 A32-CMPI A32-POP-TOS A32-EQ A32-B-FWD ;

\ TOS = flag of cond (after a compare)
: A32-SETCC (: cond:int -- )
  A32-TOS 0 A32-MOVI A32-C A32-TOS 0 A32-MVNI ;

: A32-BIN-START (: -- ) 1 A32-POP-REG ;
: A32-CMP-BODY (: cond:int -- ) A32-BIN-START 1 A32-TOS A32-CMP A32-SETCC ;

\ Primitives that are a few instructions with no call, in tiers by body
\ length (INLINE-TIERS, backend.fs): colon words emit the bodies up to
\ the --inline tier in place of a call (A32-CALL), and the primitive
\ itself is the body and a return (A32-INLINE-PRIM). One word, so the
\ optimizer's inlining of the emitter helpers is capped once. Bodies use
\ r1/r2 at most.
: A32-BODY? (: a:addr u:int max:int -- found:bool )
  >R
  R@ 1 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" DUP" ISTR= IF 2DROP R> DROP A32-PUSH-TOS TRUE EXIT THEN
  2DUP S" DROP" ISTR= IF 2DROP R> DROP A32-POP-TOS TRUE EXIT THEN
  2DUP S" 2DROP" ISTR= IF 2DROP R> DROP A32-DSP A32-DSP 4 A32-ADDI A32-POP-TOS TRUE EXIT THEN
  2DUP S" NIP" ISTR= IF 2DROP R> DROP A32-DSP A32-DSP 4 A32-ADDI TRUE EXIT THEN
  2DUP S" >R" ISTR= IF 2DROP R> DROP A32-TOS A32-RPUSH A32-POP-TOS TRUE EXIT THEN
  2DUP S" R>" ISTR= IF 2DROP R> DROP A32-PUSH-TOS A32-TOS A32-RPOP TRUE EXIT THEN
  2DUP S" R@" ISTR= IF 2DROP R> DROP A32-PUSH-TOS A32-TOS A32-RSP 0 A32-LDR TRUE EXIT THEN
  2DUP S" I" ISTR= IF 2DROP R> DROP A32-PUSH-TOS A32-TOS A32-RSP 0 A32-LDR TRUE EXIT THEN
  2DUP S" J" ISTR= IF 2DROP R> DROP A32-PUSH-TOS A32-TOS A32-RSP 8 A32-LDR TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP R> DROP A32-RSP A32-RSP 8 A32-ADDI TRUE EXIT THEN
  2DUP S" @" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 0 A32-LDR TRUE EXIT THEN
  2DUP S" C@" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 0 A32-LDRB TRUE EXIT THEN
  2DUP S" W@" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS A32-LDRH TRUE EXIT THEN
  2DUP S" L@" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 0 A32-LDR TRUE EXIT THEN
  2DUP S" +" ISTR= IF 2DROP R> DROP A32-BIN-START A32-TOS 1 A32-TOS A32-ADD TRUE EXIT THEN
  2DUP S" -" ISTR= IF 2DROP R> DROP A32-BIN-START A32-TOS 1 A32-TOS A32-SUB TRUE EXIT THEN
  2DUP S" *" ISTR= IF 2DROP R> DROP A32-BIN-START A32-TOS 1 A32-TOS A32-MUL TRUE EXIT THEN
  2DUP S" 1+" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 1 A32-ADDI TRUE EXIT THEN
  2DUP S" 1-" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS -1 A32-ADDI TRUE EXIT THEN
  2DUP S" 2*" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 1 A32-LSLI TRUE EXIT THEN
  2DUP S" 2/" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 1 A32-ASRI TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 0 A32-RSBI TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS A32-MVN TRUE EXIT THEN
  2DUP S" AND" ISTR= IF 2DROP R> DROP A32-BIN-START A32-TOS 1 A32-TOS A32-AND TRUE EXIT THEN
  2DUP S" OR" ISTR= IF 2DROP R> DROP A32-BIN-START A32-TOS 1 A32-TOS A32-ORR TRUE EXIT THEN
  2DUP S" XOR" ISTR= IF 2DROP R> DROP A32-BIN-START A32-TOS 1 A32-TOS A32-EOR TRUE EXIT THEN
  2DUP S" 0<" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 31 A32-ASRI TRUE EXIT THEN
  2DUP S" CELLS" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 2 A32-LSLI TRUE EXIT THEN
  2DUP S" CELL+" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 4 A32-ADDI TRUE EXIT THEN
  2DUP S" CHAR+" ISTR= IF 2DROP R> DROP A32-TOS A32-TOS 1 A32-ADDI TRUE EXIT THEN
  2DUP S" CHARS" ISTR= IF 2DROP R> DROP TRUE EXIT THEN
  2DUP S" PICK" ISTR= IF 2DROP R> DROP A32-TOS A32-DSP A32-TOS A32-LDR-RRS2 TRUE EXIT THEN
  R@ 2 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" SWAP" ISTR= IF 2DROP R> DROP 1 A32-DSP 0 A32-LDR A32-TOS A32-DSP 0 A32-STR A32-TOS 1 A32-MOV TRUE EXIT THEN
  2DUP S" OVER" ISTR= IF 2DROP R> DROP 1 A32-DSP 0 A32-LDR A32-PUSH-TOS A32-TOS 1 A32-MOV TRUE EXIT THEN
  2DUP S" !" ISTR= IF 2DROP R> DROP 1 A32-POP-REG 1 A32-TOS 0 A32-STR A32-POP-TOS TRUE EXIT THEN
  2DUP S" C!" ISTR= IF 2DROP R> DROP 1 A32-POP-REG 1 A32-TOS 0 A32-STRB A32-POP-TOS TRUE EXIT THEN
  2DUP S" W!" ISTR= IF 2DROP R> DROP 1 A32-POP-REG 1 A32-TOS A32-STRH A32-POP-TOS TRUE EXIT THEN
  2DUP S" L!" ISTR= IF 2DROP R> DROP 1 A32-POP-REG 1 A32-TOS 0 A32-STR A32-POP-TOS TRUE EXIT THEN
  2DUP S" 0=" ISTR= IF 2DROP R> DROP A32-TOS 0 A32-CMPI A32-EQ A32-SETCC TRUE EXIT THEN
  2DUP S" 0<>" ISTR= IF 2DROP R> DROP A32-TOS 0 A32-CMPI A32-NE A32-SETCC TRUE EXIT THEN
  2DUP S" 0>" ISTR= IF 2DROP R> DROP A32-TOS 0 A32-CMPI A32-GT A32-SETCC TRUE EXIT THEN
  R@ 3 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" =" ISTR= IF 2DROP R> DROP A32-EQ A32-CMP-BODY TRUE EXIT THEN
  2DUP S" <>" ISTR= IF 2DROP R> DROP A32-NE A32-CMP-BODY TRUE EXIT THEN
  2DUP S" <" ISTR= IF 2DROP R> DROP A32-LT A32-CMP-BODY TRUE EXIT THEN
  2DUP S" >" ISTR= IF 2DROP R> DROP A32-GT A32-CMP-BODY TRUE EXIT THEN
  2DUP S" <=" ISTR= IF 2DROP R> DROP A32-LE A32-CMP-BODY TRUE EXIT THEN
  2DUP S" >=" ISTR= IF 2DROP R> DROP A32-GE A32-CMP-BODY TRUE EXIT THEN
  2DUP S" U<" ISTR= IF 2DROP R> DROP A32-LO A32-CMP-BODY TRUE EXIT THEN
  2DUP S" U>" ISTR= IF 2DROP R> DROP A32-HI A32-CMP-BODY TRUE EXIT THEN
  R> DROP 2DROP FALSE ;

: A32-INLINE-PRIM (: a:addr u:int -- )
  2DUP TGT-MK-PRIM 3 A32-BODY? DROP A32-RET ;

\ ================================================================
\ CMOVE, CMOVE> and FILL
\ ================================================================
\ Word blocks of 16 bytes (ldm/stm of r0-r2, r5) once dst is aligned; only
\ when src and dst share alignment, so no access is ever misaligned (memory
\ with the MMU off faults on those), and only when the two areas are at
\ least a block apart, so overlapping copies keep their byte-wise result.

$27 CONSTANT A32-M-REGS

\ Byte loop on r4 (src) / r3 (dst), TOS bytes, then pop TOS and return.
: A32-M-BYTES (: dir:int -- )
  >R
  A32-TOS 0 A32-CMPI A32-EQ A32-B-FWD
  A32-PC
  R@ 0< IF 5 4 -1 A32-LDRB-PRE 5 3 -1 A32-STRB-PRE
  ELSE 5 4 1 A32-LDRB-POST 5 3 1 A32-STRB-POST THEN
  A32-TOS A32-TOS 1 A32-SUBSI
  A32-NE SWAP A32-B-TO
  A32-PATCH A32-POP-TOS A32-RET
  R> DROP ;

: A32-M-COPY (: dir:int -- )
  >R
  3 A32-POP-REG 4 A32-POP-REG
  R@ 0< IF 3 3 A32-TOS A32-ADD 4 4 A32-TOS A32-ADD THEN
  A32-TOS 16 A32-CMPI A32-LO A32-B-FWD
  R@ 0< IF 5 4 3 A32-SUB ELSE 5 3 4 A32-SUB THEN
  5 16 A32-CMPI A32-LO A32-B-FWD
  5 3 4 A32-EOR 5 3 A32-TSTI A32-NE A32-B-FWD
  \ head bytes until dst is aligned (at most 3, so 13 or more are left)
  A32-PC
  3 3 A32-TSTI A32-EQ A32-B-FWD
  R@ 0< IF 5 4 -1 A32-LDRB-PRE 5 3 -1 A32-STRB-PRE
  ELSE 5 4 1 A32-LDRB-POST 5 3 1 A32-STRB-POST THEN
  A32-TOS A32-TOS -1 A32-ADDI
  SWAP A32-AL SWAP A32-B-TO
  A32-PATCH
  \ 16-byte blocks
  A32-PC
  A32-TOS 16 A32-CMPI A32-LO A32-B-FWD
  R@ 0< IF 4 A32-M-REGS A32-LDMDB! 3 A32-M-REGS A32-STMDB!
  ELSE 4 A32-M-REGS A32-LDMIA! 3 A32-M-REGS A32-STMIA! THEN
  A32-TOS A32-TOS -16 A32-ADDI
  SWAP A32-AL SWAP A32-B-TO
  A32-PATCH A32-PATCH A32-PATCH A32-PATCH
  R> A32-M-BYTES ;

: A32-EMIT-CMOVE  (: -- ) 1 A32-M-COPY ;
: A32-EMIT-CMOVE> (: -- ) -1 A32-M-COPY ;

\ FILL: r3 count, r4 addr, TOS the byte, r0-r2/r5 the byte in every lane.
: A32-EMIT-FILL (: -- )
  3 A32-POP-REG 4 A32-POP-REG
  3 16 A32-CMPI A32-LO A32-B-FWD
  5 A32-TOS 255 A32-ANDI
  5 5 5 8 A32-ORR-LSL
  5 5 5 16 A32-ORR-LSL
  A32-PC
  4 3 A32-TSTI A32-EQ A32-B-FWD
  A32-TOS 4 1 A32-STRB-POST 3 3 -1 A32-ADDI
  SWAP A32-AL SWAP A32-B-TO
  A32-PATCH
  0 5 A32-MOV 1 5 A32-MOV 2 5 A32-MOV
  A32-PC
  3 16 A32-CMPI A32-LO A32-B-FWD
  4 A32-M-REGS A32-STMIA!
  3 3 -16 A32-ADDI
  SWAP A32-AL SWAP A32-B-TO
  A32-PATCH A32-PATCH
  3 0 A32-CMPI A32-EQ A32-B-FWD
  A32-PC
  A32-TOS 4 1 A32-STRB-POST
  3 3 1 A32-SUBSI
  A32-NE SWAP A32-B-TO
  A32-PATCH A32-POP-TOS A32-RET ;

\ ================================================================
\ ARM Slots, _start, UDIV64 & Kernel Primitives
\ ================================================================

VARIABLE A32-ENTRY-PATCH
VARIABLE A32-ARGC-SLOT
VARIABLE A32-ARGV-SLOT
VARIABLE A32-RSP0-SLOT
VARIABLE A32-CATCH-RP-SLOT
VARIABLE A32-LATEST-SLOT
VARIABLE A32-LATPTR-SLOT
VARIABLE A32-UDIV64-VA
VARIABLE A32-REL-CNT-PATCH
VARIABLE A32-SIGACT-SLOT
VARIABLE A32-FAULT-ENTER-VA
VARIABLE A32-FAULT-HANDLER-VA
VARIABLE A32-TRAP-DIV0-VA
VARIABLE A32-TRAP-NULL-VA

: A32-SP0 (: -- a:int ) OS-STACK-BASE $80000 + ;
: A32-RP0 (: -- a:int ) OS-STACK-BASE $FF000 + ;

: A32-NAME-STR (: -- a:addr u:int ) S" arm" ;

\ ----------------------------------------------------------------
\ Fault runtime: the signal handler and the --safe-runtime trap entries
\ fill the fault record (B-FAULT-REC) and run FAULT-REPORT (fault_rt.fs)
\ on fresh stacks. It never returns.
\ ----------------------------------------------------------------

\ --pie: r11 = load base, from the pc (r4 is scratch)
: A32-EMIT-LOAD-BASE (: -- )
  PIE-MODE @ 0= IF EXIT THEN
  A32-PC 8 +
  A32-BASE 15 A32-MOV
  4 SWAP PIE-VA A32-LI
  A32-BASE A32-BASE 4 A32-SUB ;

\ mprotect(va, 4096, PROT_NONE)
: A32-EMIT-GUARD (: va:any -- )
  0 SWAP A32-ADDR 1 4096 A32-LI 2 0 A32-LI 7 125 A32-LI A32-SVC ;

\ rt_sigaction(sig, &sigact, NULL, 8)
: A32-EMIT-SIGACTION (: sig:int -- )
  0 SWAP A32-LI 1 A32-SIGACT-SLOT @ A32-ADDR 2 0 A32-LI 3 8 A32-LI
  7 174 A32-LI A32-SVC ;

\ A trap entry, called from code: lr = the return address
: A32-EMIT-SAFE-TRAP (: code:int -- )
  3 B-FAULT-REC @ A32-ADDR
  0 SWAP A32-LI 0 3 0 A32-STR
  0 A32-LR -4 A32-ADDI 0 3 4 A32-STR
  0 0 A32-MOVI 0 3 8 A32-STR 0 3 24 A32-STR
  A32-DSP 3 12 A32-STR A32-RSP 3 16 A32-STR A32-SP 3 20 A32-STR
  A32-FAULT-ENTER-VA @ A32-J-VA ;

: A32-EMIT-FAULT-RUNTIME (: -- )
  \ enter: run FAULT-REPORT, or exit with 128 + signal if the image has none
  B-ALIGN A32-PC A32-FAULT-ENTER-VA !
  3 B-FAULT-REC @ A32-ADDR
  4 3 36 A32-LDR
  4 0 A32-CMPI A32-EQ A32-B-FWD
  A32-DSP A32-SP0 A32-ADDR
  A32-RSP A32-RP0 A32-ADDR
  A32-TOS 0 A32-LI
  4 A32-BLX
  A32-PATCH
  3 B-FAULT-REC @ A32-ADDR
  0 3 0 A32-LDR 0 0 128 A32-ADDI 7 1 A32-LI A32-SVC

  \ handler(sig r0, siginfo r1, ucontext r2): uc_mcontext at +20 holds
  \ r0..r10 from +32, then fp ip sp lr pc; si_addr at siginfo+12
  B-ALIGN A32-PC A32-FAULT-HANDLER-VA !
  A32-EMIT-LOAD-BASE
  3 B-FAULT-REC @ A32-ADDR
  0 3 0 A32-STR
  4 2 92 A32-LDR 4 3 4 A32-STR
  4 1 12 A32-LDR 4 3 8 A32-STR
  4 2 64 A32-LDR 4 3 12 A32-STR
  4 2 68 A32-LDR 4 3 16 A32-STR
  4 2 84 A32-LDR 4 3 20 A32-STR
  4 2 88 A32-LDR 4 3 24 A32-STR
  A32-FAULT-ENTER-VA @ A32-J-VA

  B-ALIGN A32-PC A32-TRAP-DIV0-VA ! 1001 A32-EMIT-SAFE-TRAP
  B-ALIGN A32-PC A32-TRAP-NULL-VA ! 1002 A32-EMIT-SAFE-TRAP
  A32-TRAP-DIV0-VA @ B-TRAP-DIV0 !
  A32-TRAP-NULL-VA @ B-TRAP-NULL !
  A32-FAULT-HANDLER-VA @ A32-SIGACT-SLOT @ B-V>H B-D!
  A32-SIGACT-SLOT @ B-REL-MARK ;

\ Unsigned 64-by-32 division: dlo=r1, dhi=r2, div=r3 -> quot=r0, rem=r1.
\ Uses r0-r3 and IP only.
: A32-EMIT-UDIV64 (: -- )
  2 0 A32-CMPI A32-NE A32-B-FWD
  0 1 3 A32-UDIV
  1 0 3 1 A32-MLS
  A32-RET
  A32-PATCH
  \ 32-step restoring division; the carry out of the shift counts as a 1
  0 0 A32-LI
  A32-IP 32 A32-LI
  A32-PC
  1 1 1 A32-ADDS
  2 2 2 A32-ADCS
  A32-LO A32-C 2 3 A32-CMP
  A32-HS A32-C 2 2 3 A32-SUB
  0 0 0 A32-ADC
  A32-IP A32-IP 1 A32-SUBSI
  A32-NE SWAP A32-B-TO
  1 2 A32-MOV
  A32-RET ;

: A32-EMIT-PRIMS-IMPL (: -- )
  0 CUR-WORD-SAFE-CHK !
  D-ALIGN
  D-HERE D-VADDR A32-ARGC-SLOT !     0 D-,
  D-HERE D-VADDR A32-ARGV-SLOT !     0 D-,
  D-HERE D-VADDR A32-RSP0-SLOT !     0 D-,
  D-HERE D-VADDR A32-CATCH-RP-SLOT ! 0 D-,
  D-HERE D-VADDR A32-LATEST-SLOT !   0 D-,
  D-HERE D-VADDR A32-LATPTR-SLOT !   0 D-,
  \ fault record (fault_rt.fs), then struct sigaction: handler, flags =
  \ SA_RESETHAND | SA_SIGINFO, restorer, mask[2]
  D-HERE D-VADDR B-FAULT-REC !       10 0 DO 0 D-, LOOP
  D-HERE D-VADDR A32-SIGACT-SLOT !   0 D-, $80000004 D-, 0 D-, 0 D-, 0 D-,

  0 A32-REL-CNT-PATCH !
  PIE-MODE @ IF
    \ Static-PIE self-relocator: r11 = load base, r4 = &Elf32_Rel[0], r5 = count
    A32-PC 8 +
    A32-BASE 15 A32-MOV                    \ mov r11, pc  (reads its own address + 8)
    0 SWAP PIE-VA A32-LI
    A32-BASE A32-BASE 0 A32-SUB
    4 PIE-RELA-OFF A32-LI
    4 4 A32-BASE A32-ADD
    A32-PC A32-REL-CNT-PATCH !
    5 0 A32-LI32
    5 0 A32-CMPI A32-EQ A32-B-FWD
    A32-PC
    6 4 8 A32-LDR-POST                     \ r_offset; skip r_info
    7 A32-BASE 6 A32-LDR-RR
    7 7 A32-BASE A32-ADD
    7 A32-BASE 6 A32-STR-RR
    5 5 1 A32-SUBSI
    A32-NE SWAP A32-B-TO
    A32-PATCH
  THEN
  \ Linux ARM _start: [sp]=argc, sp+4=argv
  1 A32-SP 0 A32-LDR
  2 A32-SP 4 A32-ADDI
  3 A32-ARGC-SLOT @ A32-ADDR
  1 3 0 A32-STR
  3 A32-ARGV-SLOT @ A32-ADDR
  2 3 0 A32-STR
  \ backtrace scan limit and stack region for the fault report
  3 B-FAULT-REC @ A32-ADDR
  A32-SP 3 28 A32-STR
  0 OS-STACK-BASE A32-ADDR 0 3 32 A32-STR
  \ Guard pages: below the data stack, data-stack underflow, return-stack underflow
  OS-STACK-BASE A32-EMIT-GUARD
  A32-SP0 A32-EMIT-GUARD
  A32-RP0 A32-EMIT-GUARD
  11 A32-EMIT-SIGACTION                      \ SIGSEGV
  7  A32-EMIT-SIGACTION                      \ SIGBUS
  8  A32-EMIT-SIGACTION                      \ SIGFPE
  A32-DSP A32-SP0 A32-ADDR
  A32-RSP A32-RP0 A32-ADDR
  3 A32-RSP0-SLOT @ A32-ADDR
  A32-RSP 3 0 A32-STR
  A32-TOS 0 A32-LI
  A32-PC A32-ENTRY-PATCH ! $EB000000 A32,
  0 0 A32-LI
  7 1 A32-LI \ SYS_exit
  A32-SVC

  A32-EMIT-FAULT-RUNTIME

  B-ALIGN A32-PC A32-UDIV64-VA ! A32-EMIT-UDIV64

  S" FAULT-REC" TGT-MK-PRIM
  A32-PUSH-TOS A32-TOS B-FAULT-REC @ A32-ADDR A32-RET

  S" ARGC@" TGT-MK-PRIM
  A32-PUSH-TOS 1 A32-ARGC-SLOT @ A32-ADDR A32-TOS 1 0 A32-LDR A32-RET

  S" ARGV@" TGT-MK-PRIM
  A32-PUSH-TOS 1 A32-ARGV-SLOT @ A32-ADDR A32-TOS 1 0 A32-LDR A32-RET

  S" EXIT"   TGT-MK-PRIM A32-EPILOGUE A32-RET
  S" DUP"    A32-INLINE-PRIM
  S" DROP"   A32-INLINE-PRIM
  S" SWAP"   A32-INLINE-PRIM
  S" OVER"   A32-INLINE-PRIM
  S" ROT"    TGT-MK-PRIM
  1 A32-DSP 0 A32-LDR 2 A32-DSP 4 A32-LDR
  A32-TOS A32-DSP 0 A32-STR 1 A32-DSP 4 A32-STR A32-TOS 2 A32-MOV A32-RET
  S" 2DUP"   TGT-MK-PRIM
  1 A32-DSP 0 A32-LDR A32-PUSH-TOS 1 A32-PUSH-REG A32-RET
  S" 2DROP"  A32-INLINE-PRIM
  S" NIP"    A32-INLINE-PRIM
  S" >R"     A32-INLINE-PRIM
  S" R>"     A32-INLINE-PRIM
  S" R@"     A32-INLINE-PRIM
  S" I"      A32-INLINE-PRIM
  S" J"      A32-INLINE-PRIM
  S" UNLOOP" A32-INLINE-PRIM

  S" @"      A32-INLINE-PRIM
  S" !"      A32-INLINE-PRIM
  S" C@"     A32-INLINE-PRIM
  S" C!"     A32-INLINE-PRIM
  S" W@"     A32-INLINE-PRIM
  S" W!"     A32-INLINE-PRIM
  S" L@"     A32-INLINE-PRIM
  S" L!"     A32-INLINE-PRIM

  S" +"      A32-INLINE-PRIM
  S" -"      A32-INLINE-PRIM
  S" *"      A32-INLINE-PRIM
  S" 1+"     A32-INLINE-PRIM
  S" 1-"     A32-INLINE-PRIM
  S" 2*"     A32-INLINE-PRIM
  S" 2/"     A32-INLINE-PRIM
  S" NEGATE" A32-INLINE-PRIM
  S" INVERT" A32-INLINE-PRIM
  S" AND"    A32-INLINE-PRIM
  S" OR"     A32-INLINE-PRIM
  S" XOR"    A32-INLINE-PRIM

  S" ="      A32-INLINE-PRIM
  S" <>"     A32-INLINE-PRIM
  S" <"      A32-INLINE-PRIM
  S" >"      A32-INLINE-PRIM
  S" <="     A32-INLINE-PRIM
  S" >="     A32-INLINE-PRIM
  S" U<"     A32-INLINE-PRIM
  S" U>"     A32-INLINE-PRIM
  S" 0="     A32-INLINE-PRIM
  S" 0<>"    A32-INLINE-PRIM
  S" 0<"     A32-INLINE-PRIM
  S" 0>"     A32-INLINE-PRIM
  S" CELLS"  A32-INLINE-PRIM
  S" CELL+"  A32-INLINE-PRIM
  S" CHAR+"  A32-INLINE-PRIM
  S" CHARS"  A32-INLINE-PRIM

  S" PICK"   A32-INLINE-PRIM

  S" DEPTH"  TGT-MK-PRIM
  1 A32-SP0 A32-ADDR 1 1 A32-DSP A32-SUB 1 1 2 A32-ASRI
  A32-PUSH-TOS A32-TOS 1 A32-MOV A32-RET

  S" UM*"   TGT-MK-PRIM
  1 A32-DSP 0 A32-LDR 2 3 1 A32-TOS A32-UMULL
  2 A32-DSP 0 A32-STR A32-TOS 3 A32-MOV A32-RET

  S" M*"    TGT-MK-PRIM
  1 A32-DSP 0 A32-LDR 2 3 1 A32-TOS A32-SMULL
  2 A32-DSP 0 A32-STR A32-TOS 3 A32-MOV A32-RET

  S" UM/MOD" TGT-MK-PRIM
  A32-PROLOGUE
  2 A32-POP-REG 1 A32-POP-REG 3 A32-TOS A32-MOV
  A32-UDIV64-VA @ A32-CALL-VA
  1 A32-PUSH-REG A32-TOS 0 A32-MOV
  A32-EPILOGUE A32-RET

  \ Symmetric: |d| / |n| unsigned, the remainder takes the dividend's sign
  \ (r6), the quotient the sign of both (r7).
  S" SM/REM" TGT-MK-PRIM
  A32-PROLOGUE
  2 A32-POP-REG 1 A32-POP-REG 3 A32-TOS A32-MOV
  4 2 31 A32-ASRI
  5 3 31 A32-ASRI
  7 4 5 A32-EOR
  6 4 A32-MOV
  1 1 4 A32-EOR 2 2 4 A32-EOR 1 1 4 A32-SUBS 2 2 4 A32-SBC
  3 3 5 A32-EOR 3 3 5 A32-SUB
  A32-UDIV64-VA @ A32-CALL-VA
  1 1 6 A32-EOR 1 1 6 A32-SUB
  0 0 7 A32-EOR 0 0 7 A32-SUB
  1 A32-PUSH-REG A32-TOS 0 A32-MOV
  A32-EPILOGUE A32-RET

  S" /MOD"   TGT-MK-PRIM
  1 A32-POP-REG 0 1 A32-TOS A32-SDIV 2 0 A32-TOS 1 A32-MLS
  2 A32-PUSH-REG A32-TOS 0 A32-MOV A32-RET

  S" U/MOD"  TGT-MK-PRIM
  1 A32-POP-REG 0 1 A32-TOS A32-UDIV 2 0 A32-TOS 1 A32-MLS
  2 A32-PUSH-REG A32-TOS 0 A32-MOV A32-RET

  S" /"      TGT-MK-PRIM 1 A32-POP-REG A32-TOS 1 A32-TOS A32-SDIV A32-RET
  S" MOD"    TGT-MK-PRIM
  1 A32-POP-REG 0 1 A32-TOS A32-SDIV A32-TOS 0 A32-TOS 1 A32-MLS A32-RET

  \ Register shifts already give 0 for 32..255; the compare covers the rest.
  S" LSHIFT" TGT-MK-PRIM
  1 A32-POP-REG
  A32-TOS 32 A32-CMPI
  A32-HS A32-C A32-TOS 0 A32-MOVI
  A32-LO A32-C A32-TOS 1 A32-TOS A32-LSLR
  A32-RET

  S" RSHIFT" TGT-MK-PRIM
  1 A32-POP-REG
  A32-TOS 32 A32-CMPI
  A32-HS A32-C A32-TOS 0 A32-MOVI
  A32-LO A32-C A32-TOS 1 A32-TOS A32-LSRR
  A32-RET

  S" CMOVE"  TGT-MK-PRIM A32-EMIT-CMOVE
  S" CMOVE>" TGT-MK-PRIM A32-EMIT-CMOVE>
  S" FILL"   TGT-MK-PRIM A32-EMIT-FILL

  S" EXECUTE" TGT-MK-PRIM
  A32-IP A32-TOS A32-MOV A32-POP-TOS A32-IP A32-BX

  \ Linux EABI: number in r7, arguments in r0-r5, -errno in r0 on failure.
  S" SYSCALL6" TGT-MK-PRIM
  5 A32-POP-REG
  4 A32-POP-REG
  3 A32-POP-REG
  2 A32-POP-REG
  1 A32-POP-REG
  0 A32-POP-REG
  7 A32-TOS A32-MOV
  A32-SVC
  A32-TOS 0 A32-MOV
  A32-RET

  S" CATCH"  TGT-MK-PRIM
  A32-PROLOGUE
  3 A32-TOS A32-MOV
  A32-RSP A32-RSP -12 A32-ADDI
  1 A32-CATCH-RP-SLOT @ A32-ADDR
  2 1 0 A32-LDR
  2 A32-RSP 0 A32-STR
  A32-DSP A32-RSP 4 A32-STR
  A32-SP  A32-RSP 8 A32-STR
  A32-RSP 1 0 A32-STR
  A32-POP-TOS
  3 A32-BLX
  1 A32-CATCH-RP-SLOT @ A32-ADDR
  2 A32-RSP 0 A32-LDR
  2 1 0 A32-STR
  A32-RSP A32-RSP 12 A32-ADDI
  A32-PUSH-TOS
  A32-TOS 0 A32-LI
  A32-EPILOGUE A32-RET

  S" THROW"  TGT-MK-PRIM
  A32-TOS 0 A32-CMPI A32-EQ A32-B-FWD >R
  1 A32-CATCH-RP-SLOT @ A32-ADDR
  2 1 0 A32-LDR
  2 0 A32-CMPI A32-EQ A32-B-FWD >R
  A32-RSP 2 A32-MOV
  0 A32-RSP 0 A32-LDR
  0 1 0 A32-STR
  A32-DSP A32-RSP 4 A32-LDR
  A32-SP  A32-RSP 8 A32-LDR
  A32-RSP A32-RSP 12 A32-ADDI
  A32-EPILOGUE A32-RET
  R> A32-PATCH
  0 1 A32-LI 7 1 A32-LI A32-SVC
  R> A32-PATCH
  A32-POP-TOS A32-RET

  \ ARCH-JIT-FLUSH ( rx:addr len:int -- ) through the ARM cacheflush syscall
  S" ARCH-JIT-FLUSH" TGT-MK-PRIM
  0 A32-POP-REG
  1 0 A32-TOS A32-ADD
  A32-POP-TOS
  2 0 A32-LI
  7 $F0002 A32-LI
  A32-SVC
  A32-RET
  TGT-END-PRIM ;

: A32-EMIT-CONST-IMPL (: val:any -- xt:addr )
  B-ALIGN A32-PC >R A32-PUSH-TOS A32-TOS SWAP A32-LI A32-RET R> ;

: A32-EMIT-CREATE-IMPL (: body:addr -- xt:addr )
  B-ALIGN A32-PC >R A32-PUSH-TOS A32-TOS SWAP A32-ADDR A32-RET R> ;

: A32-EMIT-VALUE-IMPL (: slot:addr -- xt:addr )
  B-ALIGN A32-PC >R A32-PUSH-TOS 1 SWAP A32-ADDR A32-TOS 1 0 A32-LDR A32-RET R> ;

: A32-EMIT-DEFER-IMPL (: slot:addr -- xt:addr )
  B-ALIGN A32-PC >R A32-IP SWAP A32-ADDR A32-IP A32-IP 0 A32-LDR A32-IP A32-BX R> ;

: A32-EMIT-DOES-IMPL (: body:addr dxt:addr -- xt:addr )
  B-ALIGN A32-PC >R
  A32-PUSH-TOS
  A32-TOS ROT A32-ADDR
  A32-J-VA R> ;

CREATE A32-CF 256 CELLS ALLOT
VARIABLE A32-CFSP
CREATE A32-LV 64 CELLS ALLOT
VARIABLE A32-LVSP

: A32-CF-PUSH (: v:any -- ) A32-CF A32-CFSP @ CELLS + ! 1 A32-CFSP +! ;
: A32-CF-POP  (: -- v:any ) -1 A32-CFSP +! A32-CF A32-CFSP @ CELLS + @ ;
: A32-LV-PUSH (: p:addr -- ) A32-LV A32-LVSP @ CELLS + ! 1 A32-LVSP +! ;

: A32-PATCH-LEAVES (: base:int -- )
  BEGIN A32-LVSP @ OVER > WHILE
    -1 A32-LVSP +!
    A32-LV A32-LVSP @ CELLS + @ A32-PATCH
  REPEAT DROP ;

: A32-EMIT-DIV0-CHK (: -- )
  B-TRAP-DIV0 @ 0= IF EXIT THEN
  A32-TOS 0 A32-CMPI
  A32-NE A32-B-FWD >R
  B-TRAP-DIV0 @ A32-CALL-VA
  R> A32-PATCH ;

: A32-EMIT-NULL-CHK (: -- )
  B-TRAP-NULL @ 0= IF EXIT THEN
  A32-TOS 4096 A32-CMPI
  A32-HS A32-B-FWD >R
  B-TRAP-NULL @ A32-CALL-VA
  R> A32-PATCH ;

\ A call from a colon word: the --safe-runtime check, then the body of a
\ small primitive in place, or a call
: A32-CALL (: hdr:addr -- )
  CUR-WORD-SAFE-CHK @ 0<> IF
    DUP B-HDR-NAME
    2DUP B-DIV-NAME? IF 2DROP A32-EMIT-DIV0-CHK ELSE
    B-DEREF-NAME? IF A32-EMIT-NULL-CHK THEN THEN
  THEN
  DUP B-V>H HDR-FLAGS B-TH@ FLG-PRIM AND 0<> IF
    DUP B-HDR-NAME INLINE-TIERS @ A32-BODY? IF DROP EXIT THEN
  THEN
  B-V>H HDR-XT B-TH@ A32-CALL-VA ;

\ n + / n - / 2^k * as one instruction (B-FOLD-CAND)
: A32-FOLD (: n:int op:int -- folded:bool )
  CASE
    1 OF A32-TOS A32-TOS ROT A32-ADDI TRUE ENDOF
    2 OF NEGATE A32-TOS A32-TOS ROT A32-ADDI TRUE ENDOF
    3 OF
      POW2-SHIFT? IF
        DUP 32 < IF A32-TOS A32-TOS ROT A32-LSLI TRUE ELSE DROP FALSE THEN
      ELSE FALSE THEN
    ENDOF
    >R DROP FALSE R>
  ENDCASE ;

VARIABLE A32-CUR-XT
: A32-COMPILE-IR-IMPL (: ir:addr len:int wva:addr -- xt:addr clen:int )
  B-PREP-SAFE-CHK
  OPT-COPY OPT-SIMPLIFY
  0 A32-CFSP ! 0 A32-LVSP !
  B-ALIGN
  A32-PC DUP A32-CUR-XT ! >R
  A32-PROLOGUE
  OPT-LEN @ 0 ?DO
    I B-FOLD-CAND ?DUP IF A32-FOLD IF I B-FOLD-DONE THEN ELSE DROP THEN
    I OPT-IR@ >R
    R@ IR-OP + @
    CASE
      OP-LIT OF
        A32-PUSH-TOS
        R@ IR-ARG2 + @ 0<> IF
          A32-TOS R> IR-ARG1 + @ A32-ADDR
        ELSE
          A32-TOS R> IR-ARG1 + @ A32-LI
        THEN
      ENDOF
      OP-CALL OF R> IR-ARG1 + @ A32-CALL ENDOF
      OP-SLIT OF
        A32-PUSH-TOS A32-TOS R@ IR-ARG1 + @ A32-ADDR
        A32-PUSH-TOS A32-TOS R> IR-ARG2 + @ A32-LI
      ENDOF
      OP-DOTS OF
        A32-PUSH-TOS A32-TOS R@ IR-ARG1 + @ A32-ADDR
        A32-PUSH-TOS A32-TOS R> IR-ARG2 + @ A32-LI
        CUR-DOTS-HDR @ ?DUP IF B-V>H HDR-XT B-TH@ A32-CALL-VA THEN
      ENDOF
      OP-IF OF
        R> DROP
        A32-POP-BEQZ-FWD A32-CF-PUSH
        1 A32-CF-PUSH
      ENDOF
      OP-ELSE OF
        R> DROP
        A32-J-FWD
        A32-CF-POP DROP
        A32-CF-POP A32-PATCH
        A32-CF-PUSH
        0 A32-CF-PUSH
      ENDOF
      OP-THEN OF
        R> DROP
        A32-CF-POP DROP
        A32-CF-POP A32-PATCH
      ENDOF
      OP-BEGIN OF
        R> DROP
        A32-PC A32-CF-PUSH
        2 A32-CF-PUSH
      ENDOF
      OP-WHILE OF
        R> DROP
        A32-POP-BEQZ-FWD
        A32-CF-POP A32-CF-POP 2>R
        A32-CF-PUSH 1 A32-CF-PUSH
        2R> A32-CF-PUSH A32-CF-PUSH
      ENDOF
      OP-REPEAT OF
        R> DROP
        A32-CF-POP DROP A32-CF-POP A32-J-VA
        A32-CF-POP DROP A32-CF-POP A32-PATCH
      ENDOF
      OP-UNTIL OF
        R> DROP
        A32-CF-POP DROP
        A32-TOS 0 A32-CMPI A32-POP-TOS
        A32-EQ A32-CF-POP A32-B-TO
      ENDOF
      OP-AGAIN OF
        R> DROP
        A32-CF-POP DROP
        A32-CF-POP A32-J-VA
      ENDOF
      OP-DO OF
        R> DROP
        1 A32-TOS A32-MOV 2 A32-POP-REG A32-POP-TOS
        A32-RSP A32-RSP -8 A32-ADDI
        2 A32-RSP 4 A32-STR
        1 A32-RSP 0 A32-STR
        A32-PC A32-CF-PUSH
        A32-LVSP @ A32-CF-PUSH
      ENDOF
      OP-QDO OF
        R> DROP
        A32-LVSP @ A32-CF-PUSH
        1 A32-TOS A32-MOV 2 A32-POP-REG A32-POP-TOS
        2 1 A32-CMP
        A32-EQ A32-B-FWD A32-LV-PUSH
        A32-RSP A32-RSP -8 A32-ADDI
        2 A32-RSP 4 A32-STR
        1 A32-RSP 0 A32-STR
        A32-PC A32-CF-PUSH
        A32-CF-POP A32-CF-POP SWAP A32-CF-PUSH A32-CF-PUSH
      ENDOF
      OP-LEAVE OF
        R> DROP
        A32-RSP A32-RSP 8 A32-ADDI
        A32-J-FWD A32-LV-PUSH
      ENDOF
      OP-LOOP OF
        R> DROP
        A32-CF-POP >R
        A32-CF-POP
        1 A32-RSP 0 A32-LDR 1 1 1 A32-ADDI 1 A32-RSP 0 A32-STR
        2 A32-RSP 4 A32-LDR 1 2 A32-CMP
        A32-NE SWAP A32-B-TO
        A32-RSP A32-RSP 8 A32-ADDI
        R> A32-PATCH-LEAVES
      ENDOF
      OP-PLOOP OF
        \ Leaves when (index - limit) xor $80000000 overflows on adding the step
        R> DROP
        A32-CF-POP >R
        A32-CF-POP
        1 A32-TOS A32-MOV A32-POP-TOS          \ step
        2 A32-RSP 0 A32-LDR                    \ index
        3 A32-RSP 4 A32-LDR                    \ limit
        4 2 3 A32-SUB
        4 4 $80000000 A32-EORI
        2 2 1 A32-ADD
        2 A32-RSP 0 A32-STR
        4 4 1 A32-ADDS
        A32-VC SWAP A32-B-TO
        A32-RSP A32-RSP 8 A32-ADDI
        R> A32-PATCH-LEAVES
      ENDOF
      OP-EXIT OF
        R> DROP A32-EPILOGUE A32-RET
      ENDOF
      OP-RECURSE OF
        R> DROP A32-CUR-XT @ A32-CALL-VA
      ENDOF
      OP-DOES OF
        R> IR-ARG1 + @ B-V>H HDR-XT B-TH@ >R
        A32-PUSH-TOS
        A32-PC >R
        A32-TOS 0 A32-LI32
        PIE-MODE @ IF A32-TOS A32-TOS A32-BASE A32-ADD THEN
        R> R> SWAP >R
        A32-CALL-VA
        A32-EPILOGUE A32-RET
        B-ALIGN
        A32-PC PIE-VA-IF R> B-V>H >R A32-TOS SWAP R> A32-LI32!
        A32-PROLOGUE
      ENDOF
      R> DROP
    ENDCASE
  LOOP
  A32-EPILOGUE A32-RET
  R> DUP A32-PC SWAP - ;

: A32-PATCH-TARGET-IMPL (: entry-xt:addr latest-va:any latptr-va:any -- )
  A32-LATPTR-SLOT @ B-REL-MARK
  A32-LATEST-SLOT @ B-REL-MARK
  A32-LATPTR-SLOT @ B-V>H B-T!
  A32-LATEST-SLOT @ B-V>H B-T!
  B-FAULT-XT @ ?DUP IF
    B-FAULT-REC @ 36 + DUP B-REL-MARK B-V>H B-T!
  THEN
  A32-ENTRY-PATCH @ SWAP OVER 8 + - TRUE A32-B-W $E0000000 OR SWAP B-V>H B-D! ;

\ B-REL-PATCH-CNT: store the R_ARM_RELATIVE count into the self-relocator
: A32-PATCH-REL-CNT (: buf:addr cnt:int -- )
  A32-REL-CNT-PATCH @ ?DUP IF
    OS-IMAGE-BASE - ROT + >R 5 SWAP R> A32-LI32!
  ELSE 2DROP THEN ;

: A32-WIRE-TARGET-IMPL (: -- )
  S" A32-COMPILE-IR-IMPL"  S" HOOK-COMPILE-IR"  TGT-WIRE-HOOK
  S" A32-EMIT-DEFER-IMPL"  S" HOOK-EMIT-DEFER"  TGT-WIRE-HOOK
  S" A32-EMIT-CONST-IMPL"  S" HOOK-EMIT-CONST"  TGT-WIRE-HOOK
  S" A32-EMIT-CREATE-IMPL" S" HOOK-EMIT-CREATE" TGT-WIRE-HOOK
  S" A32-EMIT-VALUE-IMPL"  S" HOOK-EMIT-VALUE"  TGT-WIRE-HOOK
  S" A32-EMIT-DOES-IMPL"   S" HOOK-EMIT-DOES"   TGT-WIRE-HOOK
  S" A32-NAME-STR"         S" HOOK-ARCH-NAME"   TGT-WIRE-HOOK
  S" ARCH-JIT-FLUSH"       S" HOOK-JIT-FLUSH"   TGT-WIRE-HOOK
  A32-TRAP-DIV0-VA @ DUP S" INIT-TRAP-DIV0" TGT-SET-SLOT S" B-TRAP-DIV0" TGT-SET-SLOT
  A32-TRAP-NULL-VA @ DUP S" INIT-TRAP-NULL" TGT-SET-SLOT S" B-TRAP-NULL" TGT-SET-SLOT ;

\ ================================================================
\ Linux/ARM ELF32 OS Backend
\ ================================================================

[DEFINED] ELF32-LE-EMIT-HEADER-IMPL [IF]
: ELF32-ARM-NAME-STR (: -- a:addr u:int ) S" linux" ;

\ EM_ARM, EABI version 5 with the soft-float ABI, R_ARM_RELATIVE
: ELF32-ARM-EMIT-HEADER-IMPL (: buf:addr -- )
  40 ELF-MACH ! $05000200 ELF-FLAGS ! 23 REL-RELA-TYPE !
  ['] A32-PATCH-REL-CNT IS B-REL-PATCH-CNT
  ELF32-LE-EMIT-HEADER-IMPL ;

\ DWARF ARM registers: r8 data stack, r9 return stack, sp=13, lr=14
: ELF32-ARM-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  14 ELF-DF-RA ! 13 ELF-DF-SP ! 4 ELF-DF-CALIGN ! -4 ELF-DF-DALIGN ! 0 ELF-DF-CFA-OFF !
  8 ELF-DF-R1 ! 9 ELF-DF-R2 !
  ELF32-LE-FINALIZE-IMPL ;

: ELF32-ARM-WIRE-TARGET-IMPL (: -- )
  S" ELF32-ARM-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;

: ARM-EMIT-SYSCALLS-IMPL (: -- )
  3   S" SYS-READ"         TGT-MK-CONST
  4   S" SYS-WRITE"        TGT-MK-CONST
  5   S" SYS-OPEN"         TGT-MK-CONST
  6   S" SYS-CLOSE"        TGT-MK-CONST
  192 S" SYS-MMAP"         TGT-MK-CONST \ mmap2 (offset in pages; callers pass 0)
  125 S" SYS-MPROTECT"     TGT-MK-CONST
  91  S" SYS-MUNMAP"       TGT-MK-CONST
  1   S" SYS-EXIT"         TGT-MK-CONST
  93  S" SYS-FTRUNCATE"    TGT-MK-CONST
  322 S" SYS-OPENAT"       TGT-MK-CONST
  385 S" SYS-MEMFD-CREATE" TGT-MK-CONST
  120 S" SYS-CLONE"        TGT-MK-CONST
  11  S" SYS-EXECVE"       TGT-MK-CONST
  114 S" SYS-WAIT4"        TGT-MK-CONST
  358 S" SYS-DUP3"         TGT-MK-CONST
  359 S" SYS-PIPE2"        TGT-MK-CONST
  328 S" SYS-UNLINKAT"     TGT-MK-CONST ;
[THEN]

: REG-ARM (: -- )
  ['] A32-WIRE-TARGET-IMPL
  ['] A32-PATCH-TARGET-IMPL
  ['] A32-EMIT-PRIMS-IMPL
  ['] A32-EMIT-DOES-IMPL
  ['] A32-EMIT-VALUE-IMPL
  ['] A32-EMIT-CREATE-IMPL
  ['] A32-EMIT-CONST-IMPL
  ['] A32-EMIT-DEFER-IMPL
  ['] A32-COMPILE-IR-IMPL
  4 S" arm" REGISTER-ARCH DROP

[DEFINED] ELF32-LE-EMIT-HEADER-IMPL [IF]
  ['] ELF32-ARM-WIRE-TARGET-IMPL
  ['] ELF64-SET-OUTBUF-IMPL
  ['] ELF64-SET-LAYOUT-IMPL
  ['] ARM-EMIT-SYSCALLS-IMPL
  ['] B-WRITE-EXEC-IMPL
  ['] ELF32-ARM-FINALIZE-IMPL
  ['] ELF32-ARM-EMIT-HEADER-IMPL
  ELF-HDR-SZ ELF-STACK-BASE ELF-META-BASE ELF-DATA-BASE ELF-BASE
  S" arm" S" linux" REGISTER-OS DROP
[THEN] ;
