\ backend_ppc64.fs - PowerPC64 Big-Endian (PPC64 ELFv1) ISA & Linux ELF64-BE Backend

\ Register map (PowerPC64 BE + Forth VM)
\  r0  : scratch / Linux syscall number (reads as 0 as base reg in addi/ld/std!)
\  r1  : CPU stack pointer (16-byte aligned)
\  r2  : TOC pointer (reserved, 0 in static code)
\  r3..r8  : Linux syscall args r3..r8 (return value in r3; error if CR0.SO=1)
\  r9..r12 : scratch (r11/r12 for indirect CTR calls)
\  r14 : TOS (64-bit Top-of-Stack)
\  r15 : DSP (Forth Data Stack Pointer)
\  r16 : RSP (Forth Return Stack Pointer)

0  CONSTANT P-R0
1  CONSTANT P-SP
3  CONSTANT P-R3
4  CONSTANT P-R4
5  CONSTANT P-R5
6  CONSTANT P-R6
7  CONSTANT P-R7
8  CONSTANT P-R8
9  CONSTANT P-R9
10 CONSTANT P-R10
11 CONSTANT P-R11
12 CONSTANT P-R12
14 CONSTANT P-TOS
15 CONSTANT P-DSP
16 CONSTANT P-RSP
17 CONSTANT P64-BASE

\ Big-endian 32-bit instruction emitter (shared with backend_ppc.fs)
: PPC-D, (: inst:int -- ) B-BE-D, ;

\ Power ISA instruction encoders (MSB = bit 0, LSB = bit 31)
: PPC-DFORM (: op:int rd:int ra:int imm:int -- )
  $FFFF AND >R
  16 LSHIFT >R
  21 LSHIFT >R
  26 LSHIFT R> OR R> OR R> OR PPC-D, ;

: PPC-DSFORM (: op:int rd:int ra:int ds:int xo:int -- )
  3 AND >R
  $FFFC AND >R
  16 LSHIFT >R
  21 LSHIFT >R
  26 LSHIFT R> OR R> OR R> OR R> OR PPC-D, ;

: PPC-XO (: rd:int ra:int rb:int xo:int -- )
  1 LSHIFT >R
  11 LSHIFT >R
  16 LSHIFT >R
  21 LSHIFT 31 26 LSHIFT OR R> OR R> OR R> OR PPC-D, ;

: PPC-X (: ra:int rs:int rb:int xo:int -- )
  1 LSHIFT >R
  11 LSHIFT >R
  21 LSHIFT >R
  16 LSHIFT 31 26 LSHIFT OR R> OR R> OR R> OR PPC-D, ;

: PPC-CMP (: l:int ra:int rb:int xo:int -- )
  1 LSHIFT >R
  11 LSHIFT >R
  16 LSHIFT >R
  21 LSHIFT 31 26 LSHIFT OR R> OR R> OR R> OR PPC-D, ;

: PPC-B-ENC (: disp:int lk:int -- inst:int )
  1 AND SWAP $03FFFFFC AND OR 18 26 LSHIFT OR ;

: PPC-BC-ENC (: bo:int bi:int disp:int -- inst:int )
  $FFFC AND >R
  16 LSHIFT >R
  21 LSHIFT 16 26 LSHIFT OR R> OR R> OR ;

\ Core ALU / Load / Store / Branch mnemonics (shared by PPC32 & PPC64)
: PPC-NOP    (: -- ) $60000000 PPC-D, ;
: PPC-SC     (: -- ) $44000002 PPC-D, ;
: PPC-SYNC   (: -- ) $7C0004AC PPC-D, ;
: PPC-ISYNC  (: -- ) $4C00012C PPC-D, ;
: PPC-BLR    (: -- ) $4E800020 PPC-D, ;
: PPC-BCTR   (: -- ) $4E800420 PPC-D, ;
: PPC-BCTRL  (: -- ) $4E800421 PPC-D, ;
: PPC-DCBST  (: r:int -- ) 11 LSHIFT $7C00006C OR PPC-D, ;
: PPC-ICBI   (: r:int -- ) 11 LSHIFT $7C0007AC OR PPC-D, ;
: PPC-MFLR   (: rd:int -- ) 21 LSHIFT 31 26 LSHIFT OR 8 16 LSHIFT OR 339 1 LSHIFT OR PPC-D, ;
: PPC-MTLR   (: rs:int -- ) 21 LSHIFT 31 26 LSHIFT OR 8 16 LSHIFT OR 467 1 LSHIFT OR PPC-D, ;
: PPC-MTCTR  (: rs:int -- ) 21 LSHIFT 31 26 LSHIFT OR 9 16 LSHIFT OR 467 1 LSHIFT OR PPC-D, ;

: PPC-LI16   (: rd:int imm:int -- ) >R 14 SWAP 0 R> PPC-DFORM ;
: PPC-LIS    (: rd:int imm:int -- ) >R 15 SWAP 0 R> PPC-DFORM ;
: PPC-ADDI   (: rd:int ra:int imm:int -- ) >R >R >R 14 R> R> R> PPC-DFORM ;
: PPC-ADDIS  (: rd:int ra:int imm:int -- ) >R >R >R 15 R> R> R> PPC-DFORM ;
: PPC-ORI    (: ra:int rs:int uimm:int -- ) >R SWAP 24 -ROT R> PPC-DFORM ;
: PPC-ORIS   (: ra:int rs:int uimm:int -- ) >R SWAP 25 -ROT R> PPC-DFORM ;
: PPC-XORI   (: ra:int rs:int uimm:int -- ) >R SWAP 26 -ROT R> PPC-DFORM ;
: PPC-ANDI.  (: ra:int rs:int uimm:int -- ) >R SWAP 28 -ROT R> PPC-DFORM ;

: PPC-LBZ    (: rd:int ra:int d:int -- ) >R >R >R 34 R> R> R> PPC-DFORM ;
: PPC-STB    (: rs:int ra:int d:int -- ) >R >R >R 38 R> R> R> PPC-DFORM ;
: PPC-LWZ    (: rd:int ra:int d:int -- ) >R >R >R 32 R> R> R> PPC-DFORM ;
: PPC-LHZ    (: rd:int ra:int d:int -- ) >R >R >R 40 R> R> R> PPC-DFORM ;
: PPC-STH    (: rs:int ra:int d:int -- ) >R >R >R 44 R> R> R> PPC-DFORM ;
: PPC-STW    (: rs:int ra:int d:int -- ) >R >R >R 36 R> R> R> PPC-DFORM ;
: PPC-STWU   (: rs:int ra:int d:int -- ) >R >R >R 37 R> R> R> PPC-DFORM ;
: PPC-LD     (: rd:int ra:int ds:int -- ) >R >R >R 58 R> R> R> 0 PPC-DSFORM ;
: PPC-STD    (: rs:int ra:int ds:int -- ) >R >R >R 62 R> R> R> 0 PPC-DSFORM ;
: PPC-STDU   (: rs:int ra:int ds:int -- ) >R >R >R 62 R> R> R> 1 PPC-DSFORM ;

: PPC-ADD    (: rd:int ra:int rb:int -- ) 266 PPC-XO ;
: PPC-ADDC   (: rd:int ra:int rb:int -- ) 10  PPC-XO ;
: PPC-ADDE   (: rd:int ra:int rb:int -- ) 138 PPC-XO ;
\ NOTE: SUBF rd, ra, rb computes rd = rb - ra
: PPC-SUBF   (: rd:int ra:int rb:int -- ) 40  PPC-XO ;
: PPC-SUBFC  (: rd:int ra:int rb:int -- ) 8   PPC-XO ;
: PPC-SUBFE  (: rd:int ra:int rb:int -- ) 136 PPC-XO ;
: PPC-NEG    (: rd:int ra:int -- ) 0 104 PPC-XO ;

: PPC-MULLW  (: rd:int ra:int rb:int -- ) 235 PPC-XO ;
: PPC-MULHW  (: rd:int ra:int rb:int -- ) 75  PPC-XO ;
: PPC-MULHWU (: rd:int ra:int rb:int -- ) 11  PPC-XO ;
: PPC-DIVW   (: rd:int ra:int rb:int -- ) 491 PPC-XO ;
: PPC-DIVWU  (: rd:int ra:int rb:int -- ) 459 PPC-XO ;
: PPC-MULLD  (: rd:int ra:int rb:int -- ) 233 PPC-XO ;
: PPC-MULHD  (: rd:int ra:int rb:int -- ) 73  PPC-XO ;
: PPC-MULHDU (: rd:int ra:int rb:int -- ) 9   PPC-XO ;
: PPC-DIVD   (: rd:int ra:int rb:int -- ) 489 PPC-XO ;
: PPC-DIVDU  (: rd:int ra:int rb:int -- ) 457 PPC-XO ;

: PPC-AND    (: ra:int rs:int rb:int -- ) 28  PPC-X ;
: PPC-OR     (: ra:int rs:int rb:int -- ) 444 PPC-X ;
: PPC-XOR    (: ra:int rs:int rb:int -- ) 316 PPC-X ;
: PPC-NOR    (: ra:int rs:int rb:int -- ) 124 PPC-X ;
: PPC-MR     (: rd:int rs:int -- ) DUP PPC-OR ;
: PPC-NOT    (: rd:int rs:int -- ) DUP PPC-NOR ;
: PPC-SLW    (: ra:int rs:int rb:int -- ) 24  PPC-X ;
: PPC-SRW    (: ra:int rs:int rb:int -- ) 536 PPC-X ;
: PPC-SRAW   (: ra:int rs:int rb:int -- ) 792 PPC-X ;
: PPC-SLD    (: ra:int rs:int rb:int -- ) 27  PPC-X ;
: PPC-SRD    (: ra:int rs:int rb:int -- ) 539 PPC-X ;
: PPC-SRAD   (: ra:int rs:int rb:int -- ) 794 PPC-X ;

: PPC-CMPW   (: ra:int rb:int -- ) 0 -ROT 0  PPC-CMP ;
: PPC-CMPLW  (: ra:int rb:int -- ) 0 -ROT 32 PPC-CMP ;
: PPC-CMPD   (: ra:int rb:int -- ) 1 -ROT 0  PPC-CMP ;
: PPC-CMPLD  (: ra:int rb:int -- ) 1 -ROT 32 PPC-CMP ;
: PPC-CMPWI  (: ra:int imm:int -- ) 11 0 2SWAP PPC-DFORM ;
: PPC-CMPDI  (: ra:int imm:int -- ) 11 1 2SWAP PPC-DFORM ;
: PPC-CMPLWI (: ra:int imm:int -- ) 10 0 2SWAP PPC-DFORM ;
: PPC-CMPLDI (: ra:int imm:int -- ) 10 1 2SWAP PPC-DFORM ;

: PPC-RLWINM (: ra:int rs:int sh:int mb:int me:int -- )
  1 LSHIFT >R
  6 LSHIFT >R
  11 LSHIFT >R
  21 LSHIFT >R
  16 LSHIFT 21 26 LSHIFT OR R> OR R> OR R> OR R> OR PPC-D, ;

: PPC-SRAWI (: ra:int rs:int sh:int -- )
  31 AND 11 LSHIFT >R
  21 LSHIFT >R
  16 LSHIFT 31 26 LSHIFT OR R> OR R> OR 824 1 LSHIFT OR PPC-D, ;

: PPC-SRADI (: ra:int rs:int sh:int -- )
  DUP 5 RSHIFT 1 AND 1 LSHIFT >R
  31 AND 11 LSHIFT >R
  21 LSHIFT >R
  16 LSHIFT 31 26 LSHIFT OR R> OR R> OR R> OR 413 2 LSHIFT OR PPC-D, ;

: PPC-MD-FORM (: ra:int rs:int sh:int mbme:int xo:int -- )
  2 LSHIFT >R
  DUP 31 AND 6 LSHIFT SWAP 5 RSHIFT 1 AND 5 LSHIFT OR >R
  DUP 31 AND 11 LSHIFT SWAP 5 RSHIFT 1 AND 1 LSHIFT OR >R
  21 LSHIFT >R
  16 LSHIFT 30 26 LSHIFT OR R> OR R> OR R> OR R> OR PPC-D, ;

: PPC-SLDI (: ra:int rs:int sh:int -- )
  63 AND DUP 63 SWAP - 1 PPC-MD-FORM ;

: PPC-SRDI (: ra:int rs:int sh:int -- )
  63 AND DUP 64 SWAP - 63 AND SWAP 0 PPC-MD-FORM ;

\ Branch helpers (BEQ=12/2, BNE=4/2, BLT=12/0, BGE=4/0, BGT=12/1, BLE=4/1, BSO=12/3)
: PPC-B     (: disp:int -- ) 0 PPC-B-ENC PPC-D, ;
: PPC-BL    (: disp:int -- ) 1 PPC-B-ENC PPC-D, ;
: PPC-BC    (: bo:int bi:int disp:int -- ) PPC-BC-ENC PPC-D, ;
: PPC-BEQ   (: disp:int -- ) 12 2 ROT PPC-BC ;
: PPC-BNE   (: disp:int -- ) 4  2 ROT PPC-BC ;
: PPC-BLT   (: disp:int -- ) 12 0 ROT PPC-BC ;
: PPC-BGE   (: disp:int -- ) 4  0 ROT PPC-BC ;
: PPC-BGT   (: disp:int -- ) 12 1 ROT PPC-BC ;
: PPC-BLE   (: disp:int -- ) 4  1 ROT PPC-BC ;
: PPC-BSO   (: disp:int -- ) 12 3 ROT PPC-BC ;
: PPC-BC-FWD (: bo:int bi:int -- patch:addr )
  B-HERE B-VADDR >R 0 PPC-BC R> ;
: PPC-BC-PATCH (: patch:addr bo:int bi:int -- )
  ROT DUP >R B-HERE B-VADDR SWAP - PPC-BC-ENC R> B-V>H B-BE-D! ;

: PPC-REL26? (: disp:int -- flag:bool )
  DUP -33554432 >= SWAP 33554428 <= AND ;

: PPC-LI32 (: rd:int imm:any -- )
  DUP -32768 >= OVER 32767 <= AND IF PPC-LI16 EXIT THEN
  OVER OVER 16 RSHIFT $FFFF AND PPC-LIS
  DUP $FFFF AND ?DUP IF
    2 PICK DUP ROT PPC-ORI
  THEN 2DROP ;

\ CMOVE, CMOVE> and FILL for ppc and ppc64. Copies of at least four words
\ whose source and destination are equally aligned go a word at a time,
\ four words per iteration, after a byte loop up to the next word boundary;
\ everything else, and the tail, goes byte by byte. Words are only ever
\ accessed aligned, so the copies are safe on cache-inhibited memory such
\ as framebuffers. A block runs only when the regions are at least one
\ block apart in the copy direction, so every byte it reads is final and
\ the result is that of the byte-by-byte ANS definition, including
\ overlapping propagation such as  S 1+ S n CMOVE .
\ r3 dst/addr, r4 src/count, r5 scratch, r6..r9 block data.
VARIABLE PPC-MW    \ word size: 4 or 8
VARIABLE PPC-MTOS  \ TOS register
VARIABLE PPC-MDSP  \ data stack pointer register
: PPC-M-SETUP (: w:int tos:int dsp:int -- ) PPC-MDSP ! PPC-MTOS ! PPC-MW ! ;
: PPC-MB    (: -- n:int ) PPC-MW @ 4 * ;
: PPC-M-TOS (: -- r:int ) PPC-MTOS @ ;
: PPC-M-LW  (: rd:int ra:int d:int -- ) PPC-MW @ 8 = IF PPC-LD ELSE PPC-LWZ THEN ;
: PPC-M-SW  (: rs:int ra:int d:int -- ) PPC-MW @ 8 = IF PPC-STD ELSE PPC-STW THEN ;
: PPC-M-CMPLI (: ra:int imm:int -- ) PPC-MW @ 8 = IF PPC-CMPLDI ELSE PPC-CMPLWI THEN ;
: PPC-M-POP (: reg:int -- ) PPC-MDSP @ 0 PPC-M-LW PPC-MDSP @ DUP PPC-MW @ PPC-ADDI ;
\ Points the conditional branch at p to here, keeping its BO/BI.
: PPC-M-PATCH (: p:addr -- )
  B-HERE B-VADDR OVER - $FFFC AND
  OVER B-V>H B-BE-D@ OR SWAP B-V>H B-BE-D! ;
: PPC-M-BACK (: bo:int bi:int target:addr -- ) B-HERE B-VADDR - PPC-BC ;
: PPC-M-HERE (: -- a:addr ) B-HERE B-VADDR ;
: PPC-M-BLT-FWD (: -- p:addr ) 12 0 PPC-BC-FWD ;
: PPC-M-BEQ-FWD (: -- p:addr ) 12 2 PPC-BC-FWD ;
: PPC-M-BNE-FWD (: -- p:addr ) 4 2 PPC-BC-FWD ;
\ Branches to the byte loop unless dst and src (r3, r4) share alignment.
: PPC-M-ALIGNED? (: -- p:addr )
  P-R5 P-R3 P-R4 PPC-XOR P-R5 P-R5 PPC-MW @ 1- PPC-ANDI. PPC-M-BNE-FWD ;
: PPC-M-BLOCK (: dir:int -- )
  >R
  P-R6 P-R4 R@ 0 < IF PPC-MW @ NEGATE ELSE 0 THEN PPC-M-LW
  P-R7 P-R4 PPC-MW @ R@ 0 < IF 2 * NEGATE THEN PPC-M-LW
  P-R8 P-R4 PPC-MW @ R@ 0 < IF 3 * NEGATE ELSE 2 * THEN PPC-M-LW
  P-R9 P-R4 PPC-MW @ R@ 0 < IF 4 * NEGATE ELSE 3 * THEN PPC-M-LW
  P-R6 P-R3 R@ 0 < IF PPC-MW @ NEGATE ELSE 0 THEN PPC-M-SW
  P-R7 P-R3 PPC-MW @ R@ 0 < IF 2 * NEGATE THEN PPC-M-SW
  P-R8 P-R3 PPC-MW @ R@ 0 < IF 3 * NEGATE ELSE 2 * THEN PPC-M-SW
  P-R9 P-R3 PPC-MW @ R@ 0 < IF 4 * NEGATE ELSE 3 * THEN PPC-M-SW
  P-R4 P-R4 PPC-MB R@ * PPC-ADDI
  P-R3 P-R3 PPC-MB R> * PPC-ADDI
  PPC-M-TOS DUP PPC-MB NEGATE PPC-ADDI ;
\ Block loop: runs while at least one block is left.
: PPC-M-BLOCKS (: dir:int -- p:addr )
  PPC-M-TOS PPC-MB PPC-M-CMPLI PPC-M-BLT-FWD
  PPC-M-HERE ROT PPC-M-BLOCK
  PPC-M-TOS PPC-MB PPC-M-CMPLI >R 4 0 R> PPC-M-BACK ;
: PPC-M-BYTE (: dir:int -- )
  DUP 0 < IF P-R4 P-R4 -1 PPC-ADDI P-R3 P-R3 -1 PPC-ADDI THEN
  P-R5 P-R4 0 PPC-LBZ P-R5 P-R3 0 PPC-STB
  0 < 0= IF P-R4 P-R4 1 PPC-ADDI P-R3 P-R3 1 PPC-ADDI THEN
  PPC-M-TOS DUP -1 PPC-ADDI ;
\ Byte loop, then pops the new TOS and returns.
: PPC-M-BYTES (: dir:int -- )
  PPC-M-TOS 0 PPC-M-CMPLI PPC-M-BEQ-FWD
  PPC-M-HERE ROT PPC-M-BYTE
  PPC-M-TOS 0 PPC-M-CMPLI >R 4 2 R> PPC-M-BACK
  PPC-M-PATCH PPC-M-TOS PPC-M-POP PPC-BLR ;
: PPC-M-COPY (: dir:int -- )
  >R
  P-R3 PPC-M-POP P-R4 PPC-M-POP
  R@ 0 < IF P-R3 P-R3 PPC-M-TOS PPC-ADD P-R4 P-R4 PPC-M-TOS PPC-ADD THEN
  PPC-M-TOS PPC-MB PPC-M-CMPLI PPC-M-BLT-FWD
  R@ 0 < IF P-R5 P-R3 P-R4 PPC-SUBF ELSE P-R5 P-R4 P-R3 PPC-SUBF THEN
  P-R5 PPC-MB PPC-M-CMPLI PPC-M-BLT-FWD
  PPC-M-ALIGNED?
  PPC-M-HERE
  P-R5 P-R3 PPC-MW @ 1- PPC-ANDI. PPC-M-BEQ-FWD
  SWAP R@ PPC-M-BYTE >R 20 0 R> PPC-M-BACK
  PPC-M-PATCH
  R@ PPC-M-BLOCKS
  PPC-M-PATCH PPC-M-PATCH PPC-M-PATCH PPC-M-PATCH
  R> PPC-M-BYTES ;
: PPC-EMIT-CMOVE  (: -- ) 1 PPC-M-COPY ;
: PPC-EMIT-CMOVE> (: -- ) -1 PPC-M-COPY ;
\ FILL: r3 count, r4 addr, TOS the byte, r5 the byte in every lane.
: PPC-M-FILL-BYTE (: -- )
  PPC-M-TOS P-R4 0 PPC-STB P-R4 P-R4 1 PPC-ADDI P-R3 P-R3 -1 PPC-ADDI ;
: PPC-EMIT-FILL (: -- )
  P-R3 PPC-M-POP P-R4 PPC-M-POP
  P-R3 PPC-MB PPC-M-CMPLI PPC-M-BLT-FWD
  P-R5 PPC-M-TOS 255 PPC-ANDI.
  P-R6 P-R5 8 0 23 PPC-RLWINM P-R5 P-R5 P-R6 PPC-OR
  P-R6 P-R5 16 0 15 PPC-RLWINM P-R5 P-R5 P-R6 PPC-OR
  PPC-MW @ 8 = IF P-R6 P-R5 32 PPC-SLDI P-R5 P-R5 P-R6 PPC-OR THEN
  PPC-M-HERE
  P-R6 P-R4 PPC-MW @ 1- PPC-ANDI. PPC-M-BEQ-FWD
  SWAP PPC-M-FILL-BYTE >R 20 0 R> PPC-M-BACK
  PPC-M-PATCH
  P-R3 PPC-MB PPC-M-CMPLI PPC-M-BLT-FWD
  PPC-M-HERE
  P-R5 P-R4 0 PPC-M-SW P-R5 P-R4 PPC-MW @ PPC-M-SW
  P-R5 P-R4 PPC-MW @ 2 * PPC-M-SW P-R5 P-R4 PPC-MW @ 3 * PPC-M-SW
  P-R4 P-R4 PPC-MB PPC-ADDI P-R3 P-R3 PPC-MB NEGATE PPC-ADDI
  P-R3 PPC-MB PPC-M-CMPLI >R 4 0 R> PPC-M-BACK
  PPC-M-PATCH PPC-M-PATCH
  P-R3 0 PPC-M-CMPLI PPC-M-BEQ-FWD
  PPC-M-HERE PPC-M-FILL-BYTE
  P-R3 0 PPC-M-CMPLI >R 4 2 R> PPC-M-BACK
  PPC-M-PATCH PPC-M-TOS PPC-M-POP PPC-BLR ;

\ ================================================================
\ PPC64 Specific Helpers
\ ================================================================

VARIABLE P64-LIR
VARIABLE P64-LIV
: P64-LI (: rd:int imm:any -- )
  DUP -2147483648 >= OVER 2147483647 <= AND IF PPC-LI32 EXIT THEN
  P64-LIV ! P64-LIR !
  P64-LIR @ P64-LIV @ 48 RSHIFT $FFFF AND PPC-LIS
  P64-LIV @ 32 RSHIFT $FFFF AND ?DUP IF P64-LIR @ DUP ROT PPC-ORI THEN
  P64-LIR @ DUP 32 PPC-SLDI
  P64-LIV @ 16 RSHIFT $FFFF AND ?DUP IF P64-LIR @ DUP ROT PPC-ORIS THEN
  P64-LIV @ $FFFF AND ?DUP IF P64-LIR @ DUP ROT PPC-ORI THEN ;

: P64-ADDR (: rd:int va:any -- )
  PIE-MODE @ IF PIE-VA OVER SWAP P64-LI DUP P64-BASE PPC-ADD EXIT THEN
  P64-LI ;

: P64-PUSH-REG (: reg:int -- ) P-DSP P-DSP -8 PPC-ADDI P-DSP 0 PPC-STD ;
: P64-POP-REG  (: reg:int -- ) P-DSP 0 PPC-LD P-DSP P-DSP 8 PPC-ADDI ;
: P64-RPUSH    (: reg:int -- ) P-RSP P-RSP -8 PPC-ADDI P-RSP 0 PPC-STD ;
: P64-RPOP     (: reg:int -- ) P-RSP 0 PPC-LD P-RSP P-RSP 8 PPC-ADDI ;
: P64-PUSH-TOS (: -- ) P-TOS P64-PUSH-REG ;
: P64-POP-TOS  (: -- ) P-TOS P64-POP-REG ;

: P64-PROLOGUE (: -- )
  P-SP P-SP -32 PPC-ADDI
  P-R0 PPC-MFLR
  P-R0 P-SP 16 PPC-STD ;

: P64-EPILOGUE (: -- )
  P-R0 P-SP 16 PPC-LD
  P-R0 PPC-MTLR
  P-SP P-SP 32 PPC-ADDI ;

: P64-J-FWD (: -- patch:addr ) B-HERE B-VADDR 0 PPC-D, ;
: P64-PATCH-J (: patch:addr -- )
  B-HERE B-VADDR OVER - 0 PPC-B-ENC SWAP B-V>H B-BE-D! ;

: P64-J-VA (: dst:addr -- )
  DUP B-HERE B-VADDR - PPC-REL26? IF
    B-HERE B-VADDR - PPC-B
  ELSE
    P-R11 SWAP P64-LI
    P-R11 PPC-MTCTR PPC-BCTR
  THEN ;

: P64-CALL-VA (: dst:addr -- )
  DUP B-HERE B-VADDR - PPC-REL26? IF
    B-HERE B-VADDR - PPC-BL
  ELSE
    P-R11 SWAP P64-LI
    P-R11 PPC-MTCTR PPC-BCTRL
  THEN ;

\ Long-range conditional branch forward: (cmp reg, 0) BNE +8; B fwd32
: P64-BEQZ-FWD (: reg:int -- patch:addr )
  0 PPC-CMPDI
  8 PPC-BNE
  P64-J-FWD ;

: P64-SETCC (: bo:int bi:int -- )
  P-TOS -1 PPC-LI16
  8 PPC-BC
  P-TOS 0 PPC-LI16 ;

: P64-BIN-START (: -- ) P-R3 P64-POP-REG ;

\ ================================================================
\ PPC64 Slots, _start, UDIV128 & 66 Kernel Primitives
\ ================================================================

VARIABLE P64-ENTRY-PATCH
VARIABLE P64-OPD-SLOT
VARIABLE P64-ARGC-SLOT
VARIABLE P64-ARGV-SLOT
VARIABLE P64-RSP0-SLOT
VARIABLE P64-CATCH-RP-SLOT
VARIABLE P64-LATEST-SLOT
VARIABLE P64-LATPTR-SLOT
VARIABLE P64-UDIV-VA

: P64-SP0 (: -- a:int ) OS-STACK-BASE $80000 + ;
: P64-RP0 (: -- a:int ) OS-STACK-BASE $FF000 + ;

: P64-NAME-STR (: -- a:addr u:int ) S" ppc64" ;

\ ----------------------------------------------------------------
\ Fault runtime: the signal handler and the --safe-runtime trap entries
\ fill the fault record (B-FAULT-REC) and run FAULT-REPORT (fault_rt.fs)
\ on fresh stacks. It never returns.
\ ----------------------------------------------------------------

VARIABLE P64-SIGACT-SLOT
VARIABLE P64-SIGDESC-SLOT
VARIABLE P64-FAULT-ENTER-VA
VARIABLE P64-FAULT-HANDLER-VA
VARIABLE P64-TRAP-DIV0-VA
VARIABLE P64-TRAP-NULL-VA

\ mprotect(va, 4096, PROT_NONE)
: P64-EMIT-GUARD (: va:any -- )
  P-R3 SWAP P64-LI P-R4 4096 PPC-LI32 P-R5 0 PPC-LI16
  P-R0 125 PPC-LI16 PPC-SC ;

\ rt_sigaction(sig, &sigact, NULL, 8)
: P64-EMIT-SIGACTION (: sig:int -- )
  P-R3 SWAP PPC-LI16 P-R4 P64-SIGACT-SLOT @ P64-LI
  P-R5 0 PPC-LI16 P-R6 8 PPC-LI16 P-R0 173 PPC-LI16 PPC-SC ;

\ A trap entry, called from code: lr = the return address
: P64-EMIT-SAFE-TRAP (: code:int -- )
  P-R9 B-FAULT-REC @ P64-LI
  P-R10 SWAP PPC-LI32 P-R10 P-R9 0 PPC-STD
  P-R10 PPC-MFLR P-R10 P-R10 -4 PPC-ADDI P-R10 P-R9 8 PPC-STD
  P-R10 0 PPC-LI16 P-R10 P-R9 16 PPC-STD P-R10 P-R9 48 PPC-STD
  P-DSP P-R9 24 PPC-STD P-RSP P-R9 32 PPC-STD P-SP P-R9 40 PPC-STD
  P64-FAULT-ENTER-VA @ P64-J-VA ;

\ Copy [base + src] to record field off
: P64-FLD (: src:int base:int off:int -- )
  >R P-R10 SWAP ROT PPC-LD P-R10 P-R9 R> PPC-STD ;

: P64-EMIT-FAULT-RUNTIME (: -- )
  \ enter: run FAULT-REPORT, or exit with 128 + signal if the image has none
  B-ALIGN B-HERE B-VADDR P64-FAULT-ENTER-VA !
  P-R9 B-FAULT-REC @ P64-LI
  P-R10 P-R9 72 PPC-LD
  P-R10 P64-BEQZ-FWD
  P-DSP P64-SP0 P64-LI
  P-RSP P64-RP0 P64-LI
  P-TOS 0 PPC-LI16
  P-R10 PPC-MTCTR PPC-BCTRL
  P64-PATCH-J
  P-R9 B-FAULT-REC @ P64-LI
  P-R3 P-R9 0 PPC-LD P-R3 P-R3 128 PPC-ADDI
  P-R0 1 PPC-LI16 PPC-SC

  \ handler(sig r3, siginfo r4, ucontext r5): uc_mcontext.gp_regs at +232
  \ holds r0..r31, nip (+256), link (+288); si_addr at siginfo+16
  B-ALIGN B-HERE B-VADDR P64-FAULT-HANDLER-VA !
  P-R9 B-FAULT-REC @ P64-LI
  P-R3 P-R9 0 PPC-STD
  488 P-R5 8 P64-FLD  16 P-R4 16 P64-FLD
  P-DSP 8 * 232 + P-R5 24 P64-FLD  P-RSP 8 * 232 + P-R5 32 P64-FLD
  P-SP 8 * 232 + P-R5 40 P64-FLD  520 P-R5 48 P64-FLD
  P64-FAULT-ENTER-VA @ P64-J-VA

  B-ALIGN B-HERE B-VADDR P64-TRAP-DIV0-VA ! 1001 P64-EMIT-SAFE-TRAP
  B-ALIGN B-HERE B-VADDR P64-TRAP-NULL-VA ! 1002 P64-EMIT-SAFE-TRAP
  P64-TRAP-DIV0-VA @ B-TRAP-DIV0 !
  P64-TRAP-NULL-VA @ B-TRAP-NULL !
  \ ELFv1: sa_handler is a function descriptor
  P64-FAULT-HANDLER-VA @ P64-SIGDESC-SLOT @ B-V>H B-T!
  P64-SIGDESC-SLOT @ B-REL-MARK
  P64-SIGDESC-SLOT @ P64-SIGACT-SLOT @ B-V>H B-T!
  P64-SIGACT-SLOT @ B-REL-MARK ;

: P64-EMIT-UDIV128 (: -- )
  \ (r4=lo, r5=hi, r6=div) -> (r3=quot, r4=rem)
  P-R5 0 PPC-CMPDI
  20 PPC-BNE
  P-R3 P-R4 P-R6 PPC-DIVDU
  P-R7 P-R3 P-R6 PPC-MULLD
  P-R4 P-R7 P-R4 PPC-SUBF \ r4 = r4 - r7
  PPC-BLR
  \ Slow 64-step restoring division
  P-R3 0 PPC-LI16
  P-R7 64 PPC-LI16
  B-HERE B-VADDR >R
  P-R9 P-R5 63 PPC-SRDI \ bit shifted out of the remainder (then >= div)
  P-R8 P-R4 63 PPC-SRDI
  P-R5 P-R5 1 PPC-SLDI
  P-R5 P-R5 P-R8 PPC-OR
  P-R4 P-R4 1 PPC-SLDI
  P-R3 P-R3 1 PPC-SLDI
  P-R9 0 PPC-CMPDI
  12 PPC-BNE
  P-R5 P-R6 PPC-CMPLD
  12 PPC-BLT
  P-R5 P-R6 P-R5 PPC-SUBF \ r5 = r5 - r6
  P-R3 P-R3 1 PPC-ADDI
  P-R7 P-R7 -1 PPC-ADDI
  P-R7 0 PPC-CMPDI
  R> B-HERE B-VADDR - PPC-BNE
  P-R4 P-R5 PPC-MR
  PPC-BLR ;

\ Primitives that are a few instructions with no call, in tiers by body
\ length (INLINE-TIERS, backend.fs): colon words emit the bodies up to
\ the --inline tier in place of a call (P64-CALL), and the primitive
\ itself is the body and a return (P64-INLINE-PRIM). One word, so the
\ optimizer's inlining of the emitter helpers is capped once.
: P64-BODY? (: a:addr u:int max:int -- found:bool )
  >R
  R@ 1 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" DUP" ISTR= IF 2DROP R> DROP P64-PUSH-TOS TRUE EXIT THEN
  2DUP S" DROP" ISTR= IF 2DROP R> DROP P64-POP-TOS TRUE EXIT THEN
  2DUP S" 2DROP" ISTR= IF 2DROP R> DROP P-DSP P-DSP 8 PPC-ADDI P64-POP-TOS TRUE EXIT THEN
  2DUP S" NIP" ISTR= IF 2DROP R> DROP P-DSP P-DSP 8 PPC-ADDI TRUE EXIT THEN
  2DUP S" >R" ISTR= IF 2DROP R> DROP P-TOS P64-RPUSH P64-POP-TOS TRUE EXIT THEN
  2DUP S" R>" ISTR= IF 2DROP R> DROP P64-PUSH-TOS P-TOS P64-RPOP TRUE EXIT THEN
  2DUP S" R@" ISTR= IF 2DROP R> DROP P64-PUSH-TOS P-TOS P-RSP 0 PPC-LD TRUE EXIT THEN
  2DUP S" I" ISTR= IF 2DROP R> DROP P64-PUSH-TOS P-TOS P-RSP 0 PPC-LD TRUE EXIT THEN
  2DUP S" J" ISTR= IF 2DROP R> DROP P64-PUSH-TOS P-TOS P-RSP 16 PPC-LD TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP R> DROP P-RSP P-RSP 16 PPC-ADDI TRUE EXIT THEN
  2DUP S" @" ISTR= IF 2DROP R> DROP P-TOS P-TOS 0 PPC-LD TRUE EXIT THEN
  2DUP S" C@" ISTR= IF 2DROP R> DROP P-TOS P-TOS 0 PPC-LBZ TRUE EXIT THEN
  2DUP S" W@" ISTR= IF 2DROP R> DROP P-TOS P-TOS 0 PPC-LHZ TRUE EXIT THEN
  2DUP S" L@" ISTR= IF 2DROP R> DROP P-TOS P-TOS 0 PPC-LWZ TRUE EXIT THEN
  2DUP S" +" ISTR= IF 2DROP R> DROP P64-BIN-START P-TOS P-R3 P-TOS PPC-ADD TRUE EXIT THEN
  2DUP S" -" ISTR= IF 2DROP R> DROP P64-BIN-START P-TOS P-TOS P-R3 PPC-SUBF TRUE EXIT THEN
  2DUP S" *" ISTR= IF 2DROP R> DROP P64-BIN-START P-TOS P-R3 P-TOS PPC-MULLD TRUE EXIT THEN
  2DUP S" 1+" ISTR= IF 2DROP R> DROP P-TOS P-TOS 1 PPC-ADDI TRUE EXIT THEN
  2DUP S" 1-" ISTR= IF 2DROP R> DROP P-TOS P-TOS -1 PPC-ADDI TRUE EXIT THEN
  2DUP S" 2*" ISTR= IF 2DROP R> DROP P-TOS P-TOS 1 PPC-SLDI TRUE EXIT THEN
  2DUP S" 2/" ISTR= IF 2DROP R> DROP P-TOS P-TOS 1 PPC-SRADI TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP R> DROP P-TOS P-TOS PPC-NEG TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP R> DROP P-TOS P-TOS PPC-NOT TRUE EXIT THEN
  2DUP S" AND" ISTR= IF 2DROP R> DROP P64-BIN-START P-TOS P-R3 P-TOS PPC-AND TRUE EXIT THEN
  2DUP S" OR" ISTR= IF 2DROP R> DROP P64-BIN-START P-TOS P-R3 P-TOS PPC-OR TRUE EXIT THEN
  2DUP S" XOR" ISTR= IF 2DROP R> DROP P64-BIN-START P-TOS P-R3 P-TOS PPC-XOR TRUE EXIT THEN
  2DUP S" 0<" ISTR= IF 2DROP R> DROP P-TOS P-TOS 63 PPC-SRADI TRUE EXIT THEN
  2DUP S" CELLS" ISTR= IF 2DROP R> DROP P-TOS P-TOS 3 PPC-SLDI TRUE EXIT THEN
  2DUP S" CELL+" ISTR= IF 2DROP R> DROP P-TOS P-TOS 8 PPC-ADDI TRUE EXIT THEN
  2DUP S" CHAR+" ISTR= IF 2DROP R> DROP P-TOS P-TOS 1 PPC-ADDI TRUE EXIT THEN
  2DUP S" CHARS" ISTR= IF 2DROP R> DROP TRUE EXIT THEN
  2DUP S" PICK" ISTR= IF 2DROP R> DROP P-R3 P-TOS 3 PPC-SLDI P-R3 P-DSP P-R3 PPC-ADD P-TOS P-R3 0 PPC-LD TRUE EXIT THEN
  R@ 2 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" SWAP" ISTR= IF 2DROP R> DROP P-R3 P-DSP 0 PPC-LD P-TOS P-DSP 0 PPC-STD P-TOS P-R3 PPC-MR TRUE EXIT THEN
  2DUP S" OVER" ISTR= IF 2DROP R> DROP P-R3 P-DSP 0 PPC-LD P64-PUSH-TOS P-TOS P-R3 PPC-MR TRUE EXIT THEN
  2DUP S" !" ISTR= IF 2DROP R> DROP P-R3 P64-POP-REG P-R3 P-TOS 0 PPC-STD P64-POP-TOS TRUE EXIT THEN
  2DUP S" C!" ISTR= IF 2DROP R> DROP P-R3 P64-POP-REG P-R3 P-TOS 0 PPC-STB P64-POP-TOS TRUE EXIT THEN
  2DUP S" W!" ISTR= IF 2DROP R> DROP P-R3 P64-POP-REG P-R3 P-TOS 0 PPC-STH P64-POP-TOS TRUE EXIT THEN
  2DUP S" L!" ISTR= IF 2DROP R> DROP P-R3 P64-POP-REG P-R3 P-TOS 0 PPC-STW P64-POP-TOS TRUE EXIT THEN
  2DUP S" 0=" ISTR= IF 2DROP R> DROP P-TOS 0 PPC-CMPDI 12 2 P64-SETCC TRUE EXIT THEN
  2DUP S" 0<>" ISTR= IF 2DROP R> DROP P-TOS 0 PPC-CMPDI 4 2 P64-SETCC TRUE EXIT THEN
  2DUP S" 0>" ISTR= IF 2DROP R> DROP P-TOS 0 PPC-CMPDI 12 1 P64-SETCC TRUE EXIT THEN
  R@ 3 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" =" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPD 12 2 P64-SETCC TRUE EXIT THEN
  2DUP S" <>" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPD 4 2 P64-SETCC TRUE EXIT THEN
  2DUP S" <" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPD 12 0 P64-SETCC TRUE EXIT THEN
  2DUP S" >" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPD 12 1 P64-SETCC TRUE EXIT THEN
  2DUP S" <=" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPD 4 1 P64-SETCC TRUE EXIT THEN
  2DUP S" >=" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPD 4 0 P64-SETCC TRUE EXIT THEN
  2DUP S" U<" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPLD 12 0 P64-SETCC TRUE EXIT THEN
  2DUP S" U>" ISTR= IF 2DROP R> DROP P64-BIN-START P-R3 P-TOS PPC-CMPLD 12 1 P64-SETCC TRUE EXIT THEN
  R> DROP 2DROP FALSE ;

: P64-INLINE-PRIM (: a:addr u:int -- )
  2DUP TGT-MK-PRIM 3 P64-BODY? DROP PPC-BLR ;

: P64-EMIT-PRIMS-IMPL (: -- )
  0 CUR-WORD-SAFE-CHK !
  D-ALIGN
  D-HERE D-VADDR P64-OPD-SLOT !      0 D-, 0 D-, 0 D-,
  D-HERE D-VADDR P64-ARGC-SLOT !     0 D-,
  D-HERE D-VADDR P64-ARGV-SLOT !     0 D-,
  D-HERE D-VADDR P64-RSP0-SLOT !     0 D-,
  D-HERE D-VADDR P64-CATCH-RP-SLOT ! 0 D-,
  D-HERE D-VADDR P64-LATEST-SLOT !   0 D-,
  D-HERE D-VADDR P64-LATPTR-SLOT !   0 D-,
  \ fault record (fault_rt.fs), the handler's descriptor, then struct
  \ sigaction: handler, flags = SA_RESETHAND | SA_SIGINFO, restorer, mask
  D-HERE D-VADDR B-FAULT-REC !       10 0 DO 0 D-, LOOP
  D-HERE D-VADDR P64-SIGDESC-SLOT !  0 D-, 0 D-, 0 D-,
  D-HERE D-VADDR P64-SIGACT-SLOT !   0 D-, $80000004 D-, 0 D-, 0 D-,

  \ Store code _start VA into ELFv1 OPD descriptor slot[0]
  P64-OPD-SLOT @ B-REL-MARK
  B-HERE B-VADDR P64-OPD-SLOT @ B-V>H !

  \ Linux PPC64 _start: [r1]=argc, r1+8=argv
  P-R3 P-SP 0 PPC-LD
  P-R4 P-SP 8 PPC-ADDI
  P-R5 P64-ARGC-SLOT @ P64-ADDR
  P-R3 P-R5 0 PPC-STD
  P-R5 P64-ARGV-SLOT @ P64-ADDR
  P-R4 P-R5 0 PPC-STD
  \ backtrace scan limit and stack region for the fault report
  P-R9 B-FAULT-REC @ P64-ADDR
  P-SP P-R9 56 PPC-STD
  P-R10 OS-STACK-BASE P64-ADDR P-R10 P-R9 64 PPC-STD
  \ Guard pages: below the data stack, data-stack underflow, return-stack underflow
  OS-STACK-BASE P64-EMIT-GUARD
  P64-SP0 P64-EMIT-GUARD
  P64-RP0 P64-EMIT-GUARD
  11 P64-EMIT-SIGACTION                      \ SIGSEGV
  7  P64-EMIT-SIGACTION                      \ SIGBUS
  8  P64-EMIT-SIGACTION                      \ SIGFPE
  P-DSP P64-SP0 P64-ADDR
  P-RSP P64-RP0 P64-ADDR
  P-R5 P64-RSP0-SLOT @ P64-ADDR
  P-RSP P-R5 0 PPC-STD
  P-TOS 0 PPC-LI16
  B-HERE B-VADDR P64-ENTRY-PATCH ! 0 PPC-D,
  P-R3 0 PPC-LI16
  P-R0 1 PPC-LI16 \ SYS_exit
  PPC-SC

  P64-EMIT-FAULT-RUNTIME

  B-ALIGN
  B-HERE B-VADDR P64-UDIV-VA !
  P64-EMIT-UDIV128

  S" FAULT-REC" TGT-MK-PRIM
  P64-PUSH-TOS P-TOS B-FAULT-REC @ P64-ADDR PPC-BLR

  S" ARGC@" TGT-MK-PRIM
  P64-PUSH-TOS P-R3 P64-ARGC-SLOT @ P64-ADDR P-TOS P-R3 0 PPC-LD PPC-BLR

  S" ARGV@" TGT-MK-PRIM
  P64-PUSH-TOS P-R3 P64-ARGV-SLOT @ P64-ADDR P-TOS P-R3 0 PPC-LD PPC-BLR

  S" EXIT"   TGT-MK-PRIM P64-EPILOGUE PPC-BLR
  S" DUP"    P64-INLINE-PRIM
  S" DROP"   P64-INLINE-PRIM
  S" SWAP"   P64-INLINE-PRIM
  S" OVER"   P64-INLINE-PRIM
  S" ROT"    TGT-MK-PRIM
  P-R3 P-DSP 0 PPC-LD P-R4 P-DSP 8 PPC-LD
  P-TOS P-DSP 0 PPC-STD P-R3 P-DSP 8 PPC-STD P-TOS P-R4 PPC-MR PPC-BLR
  S" 2DUP"   TGT-MK-PRIM
  P-R3 P-DSP 0 PPC-LD P64-PUSH-TOS P-R3 P64-PUSH-REG PPC-BLR
  S" 2DROP"  P64-INLINE-PRIM
  S" NIP"    P64-INLINE-PRIM
  S" >R"     P64-INLINE-PRIM
  S" R>"     P64-INLINE-PRIM
  S" R@"     P64-INLINE-PRIM
  S" I"      P64-INLINE-PRIM
  S" J"      P64-INLINE-PRIM
  S" UNLOOP" P64-INLINE-PRIM
  S" @"      P64-INLINE-PRIM
  S" !"      P64-INLINE-PRIM
  S" C@"     P64-INLINE-PRIM
  S" C!"     P64-INLINE-PRIM
  S" W@"     P64-INLINE-PRIM
  S" W!"     P64-INLINE-PRIM
  S" L@"     P64-INLINE-PRIM
  S" L!"     P64-INLINE-PRIM
  S" +"      P64-INLINE-PRIM
  S" -"      P64-INLINE-PRIM
  S" *"      P64-INLINE-PRIM
  S" 1+"     P64-INLINE-PRIM
  S" 1-"     P64-INLINE-PRIM
  S" 2*"     P64-INLINE-PRIM
  S" 2/"     P64-INLINE-PRIM
  S" NEGATE" P64-INLINE-PRIM
  S" INVERT" P64-INLINE-PRIM
  S" AND"    P64-INLINE-PRIM
  S" OR"     P64-INLINE-PRIM
  S" XOR"    P64-INLINE-PRIM

  S" ="      P64-INLINE-PRIM
  S" <>"     P64-INLINE-PRIM
  S" <"      P64-INLINE-PRIM
  S" >"      P64-INLINE-PRIM
  S" <="     P64-INLINE-PRIM
  S" >="     P64-INLINE-PRIM
  S" U<"     P64-INLINE-PRIM
  S" U>"     P64-INLINE-PRIM
  S" 0="     P64-INLINE-PRIM
  S" 0<>"    P64-INLINE-PRIM
  S" 0<"     P64-INLINE-PRIM
  S" 0>"     P64-INLINE-PRIM
  S" CELLS"  P64-INLINE-PRIM
  S" CELL+"  P64-INLINE-PRIM
  S" CHAR+"  P64-INLINE-PRIM
  S" CHARS"  P64-INLINE-PRIM

  S" PICK"   P64-INLINE-PRIM

  S" DEPTH"  TGT-MK-PRIM
  P-R3 P64-SP0 P64-ADDR P-R3 P-DSP P-R3 PPC-SUBF P-R3 P-R3 3 PPC-SRADI
  P64-PUSH-TOS P-TOS P-R3 PPC-MR PPC-BLR

  S" UM*"   TGT-MK-PRIM
  P-R3 P-DSP 0 PPC-LD P-R4 P-R3 P-TOS PPC-MULLD P-TOS P-R3 P-TOS PPC-MULHDU
  P-R4 P-DSP 0 PPC-STD PPC-BLR

  S" M*"    TGT-MK-PRIM
  P-R3 P-DSP 0 PPC-LD P-R4 P-R3 P-TOS PPC-MULLD P-TOS P-R3 P-TOS PPC-MULHD
  P-R4 P-DSP 0 PPC-STD PPC-BLR

  S" UM/MOD" TGT-MK-PRIM
  P64-PROLOGUE
  P-R5 P64-POP-REG P-R4 P64-POP-REG P-R6 P-TOS PPC-MR
  P64-UDIV-VA @ P64-CALL-VA
  P-R4 P64-PUSH-REG P-TOS P-R3 PPC-MR
  P64-EPILOGUE PPC-BLR

  S" SM/REM" TGT-MK-PRIM
  P64-PROLOGUE
  P-R5 P64-POP-REG P-R4 P64-POP-REG P-R6 P-TOS PPC-MR
  P-R9  P-R5 63 PPC-SRADI  \ s_d
  P-R10 P-R6 63 PPC-SRADI  \ s_v
  P-R11 P-R9 PPC-MR        \ s_rem
  P-R12 P-R9 P-R10 PPC-XOR \ s_quot
  P-R4 P-R4 P-R9 PPC-XOR
  P-R5 P-R5 P-R9 PPC-XOR
  P-R7 P-R9 63 PPC-SRDI
  P-R4 P-R4 P-R7 PPC-ADDC
  P-R8 0 PPC-LI16
  P-R5 P-R5 P-R8 PPC-ADDE
  P-R6 P-R6 P-R10 PPC-XOR
  P-R6 P-R10 P-R6 PPC-SUBF
  P64-UDIV-VA @ P64-CALL-VA
  P-R4 P-R4 P-R11 PPC-XOR
  P-R4 P-R11 P-R4 PPC-SUBF
  P-R3 P-R3 P-R12 PPC-XOR
  P-R3 P-R12 P-R3 PPC-SUBF
  P-R4 P64-PUSH-REG P-TOS P-R3 PPC-MR
  P64-EPILOGUE PPC-BLR

  S" /MOD"   TGT-MK-PRIM
  P-R3 P64-POP-REG P-R4 P-R3 P-TOS PPC-DIVD
  P-R5 P-R4 P-TOS PPC-MULLD P-R5 P-R5 P-R3 PPC-SUBF
  P-R5 P64-PUSH-REG P-TOS P-R4 PPC-MR PPC-BLR

  S" U/MOD"  TGT-MK-PRIM
  P-R3 P64-POP-REG P-R4 P-R3 P-TOS PPC-DIVDU
  P-R5 P-R4 P-TOS PPC-MULLD P-R5 P-R5 P-R3 PPC-SUBF
  P-R5 P64-PUSH-REG P-TOS P-R4 PPC-MR PPC-BLR

  S" /"      TGT-MK-PRIM P-R3 P64-POP-REG P-TOS P-R3 P-TOS PPC-DIVD PPC-BLR
  S" MOD"    TGT-MK-PRIM
  P-R3 P64-POP-REG P-R4 P-R3 P-TOS PPC-DIVD
  P-R5 P-R4 P-TOS PPC-MULLD P-TOS P-R5 P-R3 PPC-SUBF PPC-BLR

  S" LSHIFT" TGT-MK-PRIM P-R3 P64-POP-REG P-TOS P-R3 P-TOS PPC-SLD PPC-BLR
  S" RSHIFT" TGT-MK-PRIM P-R3 P64-POP-REG P-TOS P-R3 P-TOS PPC-SRD PPC-BLR

  8 P-TOS P-DSP PPC-M-SETUP
  S" CMOVE"  TGT-MK-PRIM PPC-EMIT-CMOVE
  S" CMOVE>" TGT-MK-PRIM PPC-EMIT-CMOVE>
  S" FILL"   TGT-MK-PRIM PPC-EMIT-FILL

  S" EXECUTE" TGT-MK-PRIM
  P-R11 P-TOS PPC-MR P64-POP-TOS P-R11 PPC-MTCTR PPC-BCTR

  S" SYSCALL6" TGT-MK-PRIM
  P-R8 P64-POP-REG
  P-R7 P64-POP-REG
  P-R6 P64-POP-REG
  P-R5 P64-POP-REG
  P-R4 P64-POP-REG
  P-R3 P64-POP-REG
  P-R0 P-TOS PPC-MR
  PPC-SC
  12 PPC-BSO
  P-TOS P-R3 PPC-MR
  8 PPC-B
  P-TOS P-R3 PPC-NEG
  PPC-BLR

  S" CATCH"  TGT-MK-PRIM
  P64-PROLOGUE
  P-R11 P-TOS PPC-MR
  P-RSP P-RSP -24 PPC-ADDI
  P-R9 P64-CATCH-RP-SLOT @ P64-ADDR
  P-R10 P-R9 0 PPC-LD
  P-R10 P-RSP 0 PPC-STD
  P-DSP P-RSP 8 PPC-STD
  P-SP  P-RSP 16 PPC-STD
  P-RSP P-R9 0 PPC-STD
  P64-POP-TOS
  P-R11 PPC-MTCTR PPC-BCTRL
  P-R9 P64-CATCH-RP-SLOT @ P64-ADDR
  P-R10 P-RSP 0 PPC-LD
  P-R10 P-R9 0 PPC-STD
  P-RSP P-RSP 24 PPC-ADDI
  P64-PUSH-TOS
  P-TOS 0 PPC-LI16
  P64-EPILOGUE PPC-BLR

  S" THROW"  TGT-MK-PRIM
  P-TOS P64-BEQZ-FWD >R \ if 0, drop & ret
  P-R9 P64-CATCH-RP-SLOT @ P64-ADDR
  P-R10 P-R9 0 PPC-LD
  P-R10 P64-BEQZ-FWD >R \ if no frame, exit(1)
  P-RSP P-R10 PPC-MR
  P-R8 P-RSP 0 PPC-LD
  P-R8 P-R9 0 PPC-STD
  P-DSP P-RSP 8 PPC-LD
  P-SP  P-RSP 16 PPC-LD
  P-RSP P-RSP 24 PPC-ADDI
  P64-EPILOGUE PPC-BLR
  R> P64-PATCH-J
  P-R3 1 PPC-LI16 P-R0 1 PPC-LI16 PPC-SC
  R> P64-PATCH-J
  P64-POP-TOS PPC-BLR

  \ ARCH-JIT-FLUSH ( rx:addr len:int -- ) dcbst; sync; icbi; isync
  S" ARCH-JIT-FLUSH" TGT-MK-PRIM
  P-R3 P64-POP-REG \ rx
  P-R4 P-TOS PPC-MR \ len
  P64-POP-TOS
  P-R4 0 PPC-CMPDI
  32 PPC-BLE
  B-HERE B-VADDR >R
  P-R3 PPC-DCBST
  PPC-SYNC
  P-R3 PPC-ICBI
  P-R3 P-R3 32 PPC-ADDI
  P-R4 P-R4 -32 PPC-ADDI
  P-R4 0 PPC-CMPDI
  R> B-HERE B-VADDR - PPC-BGT
  PPC-ISYNC
  PPC-BLR
  TGT-END-PRIM ;

: P64-EMIT-CONST-IMPL (: val:any -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R P64-PUSH-TOS P-TOS SWAP P64-LI PPC-BLR R> ;

: P64-EMIT-CREATE-IMPL (: body:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R P64-PUSH-TOS P-TOS SWAP P64-ADDR PPC-BLR R> ;

: P64-EMIT-VALUE-IMPL (: slot:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R P64-PUSH-TOS P-R3 SWAP P64-ADDR P-TOS P-R3 0 PPC-LD PPC-BLR R> ;

: P64-EMIT-DEFER-IMPL (: slot:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R P-R11 SWAP P64-ADDR P-R11 P-R11 0 PPC-LD P-R11 PPC-MTCTR PPC-BCTR R> ;

: P64-EMIT-DOES-IMPL (: body:addr dxt:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R
  P64-PUSH-TOS
  P-TOS ROT P64-ADDR
  P-R11 SWAP P64-ADDR
  P-R11 PPC-MTCTR PPC-BCTR R> ;

CREATE P64-CF 256 CELLS ALLOT
VARIABLE P64-CFSP
CREATE P64-LV 64 CELLS ALLOT
VARIABLE P64-LVSP

: P64-CF-PUSH (: v:any -- ) P64-CF P64-CFSP @ CELLS + ! 1 P64-CFSP +! ;
: P64-CF-POP  (: -- v:any ) -1 P64-CFSP +! P64-CF P64-CFSP @ CELLS + @ ;

: P64-PATCH-LEAVES (: base:int -- )
  BEGIN P64-LVSP @ OVER > WHILE
    -1 P64-LVSP +!
    P64-LV P64-LVSP @ CELLS + @ P64-PATCH-J
  REPEAT DROP ;

: P64-PATCH-DOES-LI (: target:any patch:addr -- )
  >R
  DUP 48 RSHIFT $FFFF AND 15 26 LSHIFT P-TOS 21 LSHIFT OR OR R@ B-V>H B-BE-D!
  DUP 32 RSHIFT $FFFF AND 24 26 LSHIFT P-TOS 21 LSHIFT OR P-TOS 16 LSHIFT OR OR R@ 4 + B-V>H B-BE-D!
  DUP 16 RSHIFT $FFFF AND 25 26 LSHIFT P-TOS 21 LSHIFT OR P-TOS 16 LSHIFT OR OR R@ 12 + B-V>H B-BE-D!
  $FFFF AND 24 26 LSHIFT P-TOS 21 LSHIFT OR P-TOS 16 LSHIFT OR OR R> 16 + B-V>H B-BE-D! ;

: P64-EMIT-DIV0-CHK (: -- )
  B-TRAP-DIV0 @ 0= IF EXIT THEN
  P-TOS 0 PPC-CMPDI
  4 2 PPC-BC-FWD >R
  B-TRAP-DIV0 @ P64-CALL-VA
  R> 4 2 PPC-BC-PATCH ;

: P64-EMIT-NULL-CHK (: -- )
  B-TRAP-NULL @ 0= IF EXIT THEN
  P-TOS 4096 PPC-CMPLDI
  4 0 PPC-BC-FWD >R
  B-TRAP-NULL @ P64-CALL-VA
  R> 4 0 PPC-BC-PATCH ;

\ n + / n - / 2^k * as one instruction (B-FOLD-CAND)
: P64-FOLD (: n:int op:int -- folded:bool )
  CASE
    1 OF DUP -32768 >= OVER 32767 <= AND IF P-TOS P-TOS ROT PPC-ADDI TRUE ELSE DROP FALSE THEN ENDOF
    2 OF NEGATE DUP -32768 >= OVER 32767 <= AND IF P-TOS P-TOS ROT PPC-ADDI TRUE ELSE DROP FALSE THEN ENDOF
    3 OF
      POW2-SHIFT? IF
        DUP 64 < IF P-TOS P-TOS ROT PPC-SLDI TRUE ELSE DROP FALSE THEN
      ELSE FALSE THEN
    ENDOF
    >R DROP FALSE R>
  ENDCASE ;

\ A call from a colon word: the --safe-runtime check, then the body of a
\ small primitive in place (INLINE-TIERS), or a call
: P64-CALL (: hdr:addr -- )
  CUR-WORD-SAFE-CHK @ 0<> IF
    DUP B-HDR-NAME
    2DUP B-DIV-NAME? IF 2DROP P64-EMIT-DIV0-CHK ELSE
    B-DEREF-NAME? IF P64-EMIT-NULL-CHK THEN THEN
  THEN
  DUP B-V>H HDR-FLAGS B-TH@ FLG-PRIM AND 0<> IF
    DUP B-HDR-NAME INLINE-TIERS @ P64-BODY? IF DROP EXIT THEN
  THEN
  B-V>H HDR-XT + @ P64-CALL-VA ;

VARIABLE P64-CUR-XT
: P64-COMPILE-IR-IMPL (: ir:addr len:int wva:addr -- xt:addr clen:int )
  B-PREP-SAFE-CHK
  OPT-COPY OPT-SIMPLIFY
  0 P64-CFSP ! 0 P64-LVSP !
  B-ALIGN
  B-HERE B-VADDR DUP P64-CUR-XT ! >R
  P64-PROLOGUE
  OPT-LEN @ 0 ?DO
    I B-FOLD-CAND ?DUP IF P64-FOLD IF I B-FOLD-DONE THEN ELSE DROP THEN
    I OPT-IR@ >R
    R@ IR-OP + @
    CASE
      OP-LIT OF
        P64-PUSH-TOS
        R@ IR-ARG2 + @ 0<> PIE-MODE @ 0<> AND IF
          P-TOS R> IR-ARG1 + @ P64-ADDR
        ELSE
          P-TOS R> IR-ARG1 + @ P64-LI
        THEN
      ENDOF
      OP-CALL OF R> IR-ARG1 + @ P64-CALL ENDOF
      OP-SLIT OF
        P64-PUSH-TOS P-TOS R@ IR-ARG1 + @ P64-ADDR
        P64-PUSH-TOS P-TOS R> IR-ARG2 + @ P64-LI
      ENDOF
      OP-DOTS OF
        P64-PUSH-TOS P-TOS R@ IR-ARG1 + @ P64-ADDR
        P64-PUSH-TOS P-TOS R> IR-ARG2 + @ P64-LI
        CUR-DOTS-HDR @ ?DUP IF B-V>H HDR-XT + @ P64-CALL-VA THEN
      ENDOF
      OP-IF OF
        R> DROP
        P-R3 P-TOS PPC-MR P64-POP-TOS
        P-R3 P64-BEQZ-FWD P64-CF-PUSH
        1 P64-CF-PUSH
      ENDOF
      OP-ELSE OF
        R> DROP
        P64-J-FWD
        P64-CF-POP DROP
        P64-CF-POP P64-PATCH-J
        P64-CF-PUSH
        0 P64-CF-PUSH
      ENDOF
      OP-THEN OF
        R> DROP
        P64-CF-POP DROP
        P64-CF-POP P64-PATCH-J
      ENDOF
      OP-BEGIN OF
        R> DROP
        B-HERE B-VADDR P64-CF-PUSH
        2 P64-CF-PUSH
      ENDOF
      OP-WHILE OF
        R> DROP
        P-R3 P-TOS PPC-MR P64-POP-TOS
        P-R3 P64-BEQZ-FWD
        P64-CF-POP P64-CF-POP 2>R
        P64-CF-PUSH 1 P64-CF-PUSH
        2R> P64-CF-PUSH P64-CF-PUSH
      ENDOF
      OP-REPEAT OF
        R> DROP
        P64-CF-POP DROP P64-CF-POP P64-J-VA
        P64-CF-POP DROP P64-CF-POP P64-PATCH-J
      ENDOF
      OP-UNTIL OF
        R> DROP
        P-R3 P-TOS PPC-MR P64-POP-TOS
        P64-CF-POP DROP
        P-R3 0 PPC-CMPDI
        4 2 PPC-BC-FWD >R
        P64-CF-POP P64-J-VA
        R> 4 2 PPC-BC-PATCH
      ENDOF
      OP-AGAIN OF
        R> DROP
        P64-CF-POP DROP
        P64-CF-POP P64-J-VA
      ENDOF
      OP-DO OF
        R> DROP
        P-R3 P-TOS PPC-MR P-R4 P64-POP-REG P64-POP-TOS
        P-RSP P-RSP -16 PPC-ADDI
        P-R4 P-RSP 8 PPC-STD
        P-R3 P-RSP 0 PPC-STD
        B-HERE B-VADDR P64-CF-PUSH
        P64-LVSP @ P64-CF-PUSH
      ENDOF
      OP-QDO OF
        R> DROP
        P64-LVSP @ P64-CF-PUSH
        P-R3 P-TOS PPC-MR P-R4 P64-POP-REG P64-POP-TOS
        P-R4 P-R3 PPC-CMPD
        8 PPC-BNE
        P64-J-FWD P64-LV P64-LVSP @ CELLS + ! 1 P64-LVSP +!
        P-RSP P-RSP -16 PPC-ADDI
        P-R4 P-RSP 8 PPC-STD
        P-R3 P-RSP 0 PPC-STD
        B-HERE B-VADDR P64-CF-PUSH
        P64-CF-POP P64-CF-POP SWAP P64-CF-PUSH P64-CF-PUSH
      ENDOF
      OP-LEAVE OF
        R> DROP
        P-RSP P-RSP 16 PPC-ADDI
        P64-J-FWD P64-LV P64-LVSP @ CELLS + ! 1 P64-LVSP +!
      ENDOF
      OP-LOOP OF
        R> DROP
        P64-CF-POP >R
        P64-CF-POP
        P-R3 P-RSP 0 PPC-LD P-R3 P-R3 1 PPC-ADDI P-R3 P-RSP 0 PPC-STD
        P-R4 P-RSP 8 PPC-LD P-R3 P-R4 PPC-CMPD
        12 2 PPC-BC-FWD >R
        P64-J-VA
        R> 12 2 PPC-BC-PATCH
        P-RSP P-RSP 16 PPC-ADDI
        R> P64-PATCH-LEAVES
      ENDOF
      OP-PLOOP OF
        R> DROP
        P64-CF-POP >R
        P64-CF-POP
        P-R3 P-TOS PPC-MR P64-POP-TOS \ step
        P-R4 P-RSP 0 PPC-LD \ idx
        P-R5 P-RSP 8 PPC-LD \ limit
        P-R6 P-R5 P-R4 PPC-SUBF \ r6 = idx - limit
        P-R7 1 PPC-LI16 P-R7 P-R7 63 PPC-SLDI
        P-R6 P-R6 P-R7 PPC-XOR \ s
        P-R4 P-R4 P-R3 PPC-ADD
        P-R4 P-RSP 0 PPC-STD
        P-R7 P-R6 P-R3 PPC-ADD \ new_s
        P-R8 P-R7 P-R6 PPC-XOR
        P-R9 P-R7 P-R3 PPC-XOR
        P-R8 P-R8 P-R9 PPC-AND
        P-R8 0 PPC-CMPDI
        12 0 PPC-BC-FWD >R
        P64-J-VA
        R> 12 0 PPC-BC-PATCH
        P-RSP P-RSP 16 PPC-ADDI
        R> P64-PATCH-LEAVES
      ENDOF
      OP-EXIT OF
        R> DROP P64-EPILOGUE PPC-BLR
      ENDOF
      OP-RECURSE OF
        R> DROP P64-CUR-XT @ P64-CALL-VA
      ENDOF
      OP-DOES OF
        R> IR-ARG1 + @ B-V>H HDR-XT + @ >R
        P64-PUSH-TOS
        B-HERE B-VADDR >R
        P-TOS 0 PPC-LIS
        P-TOS P-TOS 0 PPC-ORI
        P-TOS P-TOS 32 PPC-SLDI
        P-TOS P-TOS 0 PPC-ORIS
        P-TOS P-TOS 0 PPC-ORI
        PIE-MODE @ IF P-TOS P-TOS P64-BASE PPC-ADD THEN
        R> R> SWAP >R
        P64-CALL-VA
        P64-EPILOGUE PPC-BLR
        B-ALIGN
        B-HERE B-VADDR PIE-VA-IF R> P64-PATCH-DOES-LI
        P64-PROLOGUE
      ENDOF
      R> DROP
    ENDCASE
  LOOP
  P64-EPILOGUE PPC-BLR
  R> DUP B-HERE B-VADDR SWAP - ;

: P64-PATCH-TARGET-IMPL (: entry-xt:addr latest-va:any latptr-va:any -- )
  P64-LATPTR-SLOT @ B-REL-MARK
  P64-LATEST-SLOT @ B-REL-MARK
  P64-LATPTR-SLOT @ B-V>H !
  P64-LATEST-SLOT @ B-V>H !
  B-FAULT-XT @ ?DUP IF
    B-FAULT-REC @ 72 + DUP B-REL-MARK B-V>H B-T!
  THEN
  P64-ENTRY-PATCH @ SWAP
  OVER - 1 PPC-B-ENC SWAP B-V>H B-BE-D! ;

: P64-WIRE-TARGET-IMPL (: -- )
  S" P64-COMPILE-IR-IMPL"  S" HOOK-COMPILE-IR"  TGT-WIRE-HOOK
  S" P64-EMIT-DEFER-IMPL"  S" HOOK-EMIT-DEFER"  TGT-WIRE-HOOK
  S" P64-EMIT-CONST-IMPL"  S" HOOK-EMIT-CONST"  TGT-WIRE-HOOK
  S" P64-EMIT-CREATE-IMPL" S" HOOK-EMIT-CREATE" TGT-WIRE-HOOK
  S" P64-EMIT-VALUE-IMPL"  S" HOOK-EMIT-VALUE"  TGT-WIRE-HOOK
  S" P64-EMIT-DOES-IMPL"   S" HOOK-EMIT-DOES"   TGT-WIRE-HOOK
  S" P64-NAME-STR"         S" HOOK-ARCH-NAME"   TGT-WIRE-HOOK
  S" ARCH-JIT-FLUSH"       S" HOOK-JIT-FLUSH"   TGT-WIRE-HOOK
  P64-TRAP-DIV0-VA @ DUP S" INIT-TRAP-DIV0" TGT-SET-SLOT S" B-TRAP-DIV0" TGT-SET-SLOT
  P64-TRAP-NULL-VA @ DUP S" INIT-TRAP-NULL" TGT-SET-SLOT S" B-TRAP-NULL" TGT-SET-SLOT ;

\ ================================================================
\ Linux/PPC64 ELF64-BE ELFv1 OS Backend
\ ================================================================

[DEFINED] ELF64-BE-EMIT-HEADER-IMPL [IF]
: ELF64-PPC64-NAME-STR (: -- a:addr u:int ) S" linux" ;

: ELF64-PPC64-EMIT-HEADER-IMPL (: buf:addr -- )
  PIE-MODE @ IF ." Error: --pie is not supported on linux/ppc64" CR ABORT THEN
  21 ELF-MACH ! 1 ELF-FLAGS ! \ EM_PPC64, ELFv1 ABI
  ELF64-BE-EMIT-HEADER-IMPL ;

: ELF64-PPC64-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  65 ELF-DF-RA ! 1 ELF-DF-SP ! 4 ELF-DF-CALIGN ! -8 ELF-DF-DALIGN ! 0 ELF-DF-CFA-OFF !
  15 ELF-DF-R1 ! 16 ELF-DF-R2 !
  P64-OPD-SLOT @ ELF64-BE-ENTRY-OVERRIDE !
  ELF64-BE-FINALIZE-IMPL ;

: ELF64-PPC64-WIRE-TARGET-IMPL (: -- )
  S" ELF64-PPC64-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;
[THEN]

: REG-PPC64 (: -- )
  ['] P64-WIRE-TARGET-IMPL
  ['] P64-PATCH-TARGET-IMPL
  ['] P64-EMIT-PRIMS-IMPL
  ['] P64-EMIT-DOES-IMPL
  ['] P64-EMIT-VALUE-IMPL
  ['] P64-EMIT-CREATE-IMPL
  ['] P64-EMIT-CONST-IMPL
  ['] P64-EMIT-DEFER-IMPL
  ['] P64-COMPILE-IR-IMPL
  8 S" ppc64" REGISTER-ARCH SET-ARCH-BE

[DEFINED] ELF64-BE-EMIT-HEADER-IMPL [IF]
  ['] ELF64-PPC64-WIRE-TARGET-IMPL
  ['] ELF64-SET-OUTBUF-IMPL
  ['] ELF64-SET-LAYOUT-IMPL
  ['] PPC-EMIT-SYSCALLS-IMPL
  ['] B-WRITE-EXEC-IMPL
  ['] ELF64-PPC64-FINALIZE-IMPL
  ['] ELF64-PPC64-EMIT-HEADER-IMPL
  ELF-HDR-SZ ELF-STACK-BASE ELF-META-BASE ELF-DATA-BASE ELF-BASE
  S" ppc64" S" linux" REGISTER-OS DROP
[THEN] ;
