\ backend_sparc64.fs - SPARC V9 64-bit Big-Endian ISA & Linux ELF64-BE Backend

\ Register map (SPARC V9 LP64 + Forth VM; flat non-windowed calls using %o7)
\  %g0 (0)  : hardwired zero
\  %g1 (1)  : Linux syscall number / scratch
\  %g2..%g5 : scratch (%g6/%g7 reserved by Linux/TLS)
\  %o0..%o5 : Linux syscall args %o0..%o5 (ret in %o0; err if %icc.C=1)
\  %sp/%o6 (14) : CPU stack pointer (biased by 2047 on SPARC64)
\  %o7 (15) : link register (written by CALL / JMPL)
\  %l0 (16) : DSP (Forth Data Stack Pointer)
\  %l1 (17) : RSP (Forth Return Stack Pointer)
\  %l2 (18) : TOS (64-bit Top-of-Stack on SPARC64; TOS-hi on SPARC32)
\  %l3 (19) : scratch on SPARC64 (TOS-lo on SPARC32)
\  %l4..%l7 : scratch

0  CONSTANT S-G0
1  CONSTANT S-G1
2  CONSTANT S-G2
3  CONSTANT S-G3
4  CONSTANT S-G4
5  CONSTANT S-G5
8  CONSTANT S-O0
9  CONSTANT S-O1
10 CONSTANT S-O2
11 CONSTANT S-O3
12 CONSTANT S-O4
13 CONSTANT S-O5
14 CONSTANT S-SP
15 CONSTANT S-O7
16 CONSTANT S-DSP
17 CONSTANT S-RSP
18 CONSTANT S-TOS
19 CONSTANT S-L3
19 CONSTANT S64-BASE
20 CONSTANT S-L4
21 CONSTANT S-L5
22 CONSTANT S-L6
23 CONSTANT S-L7

2047 CONSTANT S64-BIAS

\ Big-endian 32-bit instruction emitter (shared with backend_sparc.fs)
: SP-D, (: inst:int -- ) B-BE-D, ;

\ SPARC V8/V9 encoders
: SP-NOP (: -- ) $01000000 SP-D, ; \ sethi 0, %g0

: SP-SETHI (: rd:int imm22:int -- )
  $3FFFFF AND SWAP 25 LSHIFT OR 4 22 LSHIFT OR SP-D, ;

: SP-CALL-ENC (: disp:int -- inst:int )
  2 RSHIFT $3FFFFFFF AND 1 30 LSHIFT OR ;

: SP-F3-R (: op:int op3:int rd:int rs1:int rs2:int -- )
  31 AND >R
  14 LSHIFT >R
  25 LSHIFT >R
  19 LSHIFT >R
  30 LSHIFT R> OR R> OR R> OR R> OR SP-D, ;

: SP-F3-I (: op:int op3:int rd:int rs1:int simm13:int -- )
  $1FFF AND 1 13 LSHIFT OR >R
  14 LSHIFT >R
  25 LSHIFT >R
  19 LSHIFT >R
  30 LSHIFT R> OR R> OR R> OR R> OR SP-D, ;

: SP-SHX-I (: op3:int rd:int rs1:int sh6:int -- )
  63 AND 1 13 LSHIFT OR 1 12 LSHIFT OR >R
  14 LSHIFT >R
  25 LSHIFT >R
  19 LSHIFT 2 30 LSHIFT OR R> OR R> OR R> OR SP-D, ;

: SP-SHX-R (: op3:int rd:int rs1:int rs2:int -- )
  31 AND 1 12 LSHIFT OR >R
  14 LSHIFT >R
  25 LSHIFT >R
  19 LSHIFT 2 30 LSHIFT OR R> OR R> OR R> OR SP-D, ;

: SP-BICC-ENC (: cond:int disp:int -- inst:int )
  2 RSHIFT $3FFFFF AND SWAP 25 LSHIFT OR 2 22 LSHIFT OR ;

: SP-BPCC-ENC (: cond:int cc:int disp:int -- inst:int )
  2 RSHIFT $7FFFF AND >R
  20 LSHIFT >R
  25 LSHIFT 1 22 LSHIFT OR 1 19 LSHIFT OR R> OR R> OR ;

: SP-BICC-FWD (: cond:int -- patch:addr )
  B-HERE B-VADDR >R 0 SP-BICC-ENC SP-D, SP-NOP R> ;
: SP-BICC-PATCH (: patch:addr cond:int -- )
  SWAP DUP >R B-HERE B-VADDR SWAP - SP-BICC-ENC R> B-V>H B-BE-D! ;
: SP-BPCC-FWD (: cond:int cc:int -- patch:addr )
  B-HERE B-VADDR >R 0 SP-BPCC-ENC SP-D, SP-NOP R> ;
: SP-BPCC-PATCH (: patch:addr cond:int cc:int -- )
  ROT DUP >R B-HERE B-VADDR SWAP - SP-BPCC-ENC R> B-V>H B-BE-D! ;

\ Core ALU (Format 3, op=2) - arg order: ( rd rs1 rs2/imm -- )
: SP-ADD    (: rd:int rs1:int rs2:int -- ) >R >R 2 0  ROT R> R> SP-F3-R ;
: SP-ADDI   (: rd:int rs1:int imm:int -- ) >R >R 2 0  ROT R> R> SP-F3-I ;
: SP-AND    (: rd:int rs1:int rs2:int -- ) >R >R 2 1  ROT R> R> SP-F3-R ;
: SP-OR     (: rd:int rs1:int rs2:int -- ) >R >R 2 2  ROT R> R> SP-F3-R ;
: SP-ORI    (: rd:int rs1:int imm:int -- ) >R >R 2 2  ROT R> R> SP-F3-I ;
: SP-XOR    (: rd:int rs1:int rs2:int -- ) >R >R 2 3  ROT R> R> SP-F3-R ;
: SP-XORI   (: rd:int rs1:int imm:int -- ) >R >R 2 3  ROT R> R> SP-F3-I ;
: SP-SUB    (: rd:int rs1:int rs2:int -- ) >R >R 2 4  ROT R> R> SP-F3-R ;
: SP-SUBI   (: rd:int rs1:int imm:int -- ) >R >R 2 4  ROT R> R> SP-F3-I ;
: SP-XNOR   (: rd:int rs1:int rs2:int -- ) >R >R 2 7  ROT R> R> SP-F3-R ;
: SP-ADDC   (: rd:int rs1:int rs2:int -- ) >R >R 2 8  ROT R> R> SP-F3-R ;
: SP-ADDCC  (: rd:int rs1:int rs2:int -- ) >R >R 2 $10 ROT R> R> SP-F3-R ;
: SP-ADDCCC (: rd:int rs1:int rs2:int -- ) >R >R 2 $18 ROT R> R> SP-F3-R ;
: SP-SUBC   (: rd:int rs1:int rs2:int -- ) >R >R 2 $0C ROT R> R> SP-F3-R ;
: SP-SUBCC  (: rd:int rs1:int rs2:int -- ) >R >R 2 $14 ROT R> R> SP-F3-R ;
: SP-SUBCCC (: rd:int rs1:int rs2:int -- ) >R >R 2 $1C ROT R> R> SP-F3-R ;
: SP-SUBCCI (: rd:int rs1:int imm:int -- ) >R >R 2 $14 ROT R> R> SP-F3-I ;

: SP-MULX   (: rd:int rs1:int rs2:int -- ) >R >R 2 $09 ROT R> R> SP-F3-R ;
: SP-UMUL   (: rd:int rs1:int rs2:int -- ) >R >R 2 $0A ROT R> R> SP-F3-R ;
: SP-SMUL   (: rd:int rs1:int rs2:int -- ) >R >R 2 $0B ROT R> R> SP-F3-R ;
: SP-UDIVX  (: rd:int rs1:int rs2:int -- ) >R >R 2 $0D ROT R> R> SP-F3-R ;
: SP-SDIVX  (: rd:int rs1:int rs2:int -- ) >R >R 2 $2D ROT R> R> SP-F3-R ;
: SP-RDY    (: rd:int -- ) 2 $28 ROT 0 0 SP-F3-R ;
: SP-WRY    (: rs1:int -- ) >R 2 $30 0 R> 0 SP-F3-R ;
: SP-ANDCC  (: rd:int rs1:int rs2:int -- ) >R >R 2 $11 ROT R> R> SP-F3-R ;
: SP-MULSCC (: rd:int rs1:int rs2:int -- ) >R >R 2 $24 ROT R> R> SP-F3-R ;

: SP-SLL    (: rd:int rs1:int rs2:int -- ) >R >R 2 $25 ROT R> R> SP-F3-R ;
: SP-SLLI   (: rd:int rs1:int sh:int -- )  31 AND >R >R 2 $25 ROT R> R> SP-F3-I ;
: SP-SRL    (: rd:int rs1:int rs2:int -- ) >R >R 2 $26 ROT R> R> SP-F3-R ;
: SP-SRLI   (: rd:int rs1:int sh:int -- )  31 AND >R >R 2 $26 ROT R> R> SP-F3-I ;
: SP-SRA    (: rd:int rs1:int rs2:int -- ) >R >R 2 $27 ROT R> R> SP-F3-R ;
: SP-SRAI   (: rd:int rs1:int sh:int -- )  31 AND >R >R 2 $27 ROT R> R> SP-F3-I ;

: SP-SLLX   (: rd:int rs1:int rs2:int -- ) >R >R $25 SWAP R> R> SP-SHX-R ;
: SP-SLLXI  (: rd:int rs1:int sh:int -- )  >R >R $25 SWAP R> R> SP-SHX-I ;
: SP-SRLX   (: rd:int rs1:int rs2:int -- ) >R >R $26 SWAP R> R> SP-SHX-R ;
: SP-SRLXI  (: rd:int rs1:int sh:int -- )  >R >R $26 SWAP R> R> SP-SHX-I ;
: SP-SRAX   (: rd:int rs1:int rs2:int -- ) >R >R $27 SWAP R> R> SP-SHX-R ;
: SP-SRAXI  (: rd:int rs1:int sh:int -- )  >R >R $27 SWAP R> R> SP-SHX-I ;

: SP-MV     (: rd:int rs:int -- ) S-G0 SWAP SP-OR ;
: SP-NEG    (: rd:int rs:int -- ) S-G0 SWAP SP-SUB ;
: SP-NOT    (: rd:int rs:int -- ) S-G0 SP-XNOR ;
: SP-CMP    (: rs1:int rs2:int -- ) S-G0 -ROT SP-SUBCC ;
: SP-CMPI   (: rs1:int imm:int -- ) S-G0 -ROT SP-SUBCCI ;

\ Load / Store (Format 3, op=3) - arg order: ( rd/rs rs1_base disp -- )
: SP-LD     (: rd:int rs1:int disp:int -- )  >R >R 3 0   ROT R> R> SP-F3-I ;
: SP-LDUW   (: rd:int rs1:int disp:int -- )  SP-LD ;
: SP-LDUB   (: rd:int rs1:int disp:int -- )  >R >R 3 1   ROT R> R> SP-F3-I ;
: SP-LDUH   (: rd:int rs1:int disp:int -- )  >R >R 3 2   ROT R> R> SP-F3-I ;
: SP-STH    (: rs:int rs1:int disp:int -- )  >R >R 3 6   ROT R> R> SP-F3-I ;
: SP-LDX    (: rd:int rs1:int disp:int -- )  >R >R 3 $0B ROT R> R> SP-F3-I ;
: SP-ST     (: rs:int rs1:int disp:int -- )  >R >R 3 4   ROT R> R> SP-F3-I ;
: SP-STW    (: rs:int rs1:int disp:int -- )  SP-ST ;
: SP-STB    (: rs:int rs1:int disp:int -- )  >R >R 3 5   ROT R> R> SP-F3-I ;
: SP-STX    (: rs:int rs1:int disp:int -- )  >R >R 3 $0E ROT R> R> SP-F3-I ;

: SP-JMPL   (: rs1:int rd:int -- ) SWAP >R >R 2 $38 R> R> 0 SP-F3-I ;
: SP-RETL   (: -- ) $81C3E008 SP-D, SP-NOP ;
: SP-FLUSH  (: rs1:int -- ) 14 LSHIFT $81D80000 OR SP-D, ;
: SP-TA     (: trap:int -- ) $7F AND $91D02000 OR SP-D, ;

\ Immediate loaders
: SP-LI32 (: rd:int imm:any -- )
  DUP -4096 >= OVER 4095 <= AND IF
    S-G0 SWAP SP-ORI EXIT
  THEN
  OVER OVER 10 RSHIFT $3FFFFF AND SP-SETHI
  $3FF AND ?DUP IF
    OVER SWAP SP-ORI
  ELSE DROP THEN ;

\ CMOVE, CMOVE> and FILL for sparc and sparc64, laid out like the ppc ones
\ (see PPC-M-COPY): equally aligned copies of at least four words go four
\ words per iteration, others and the tail byte by byte; words are only
\ accessed aligned, and a block runs only when the regions are at least a
\ block apart in the copy direction, so results match the byte-by-byte
\ definition. sparc branches on icc, sparc64 on xcc.
\ %g2 dst/addr, %g3 src/count, %g4 scratch, %o0..%o3 block data.
VARIABLE SP-MW   \ word size: 4 or 8
: SP-MB    (: -- n:int ) SP-MW @ 4 * ;
: SP-M-64? (: -- f:bool ) SP-MW @ 8 = ;
: SP-M-LW  (: rd:int rs1:int d:int -- ) SP-M-64? IF SP-LDX ELSE SP-LD THEN ;
: SP-M-SW  (: rs:int rs1:int d:int -- ) SP-M-64? IF SP-STX ELSE SP-ST THEN ;
: SP-M-ANDCCI (: rd:int rs1:int imm:int -- ) >R >R 2 $11 ROT R> R> SP-F3-I ;
: SP-M-ANDI   (: rd:int rs1:int imm:int -- ) >R >R 2 1 ROT R> R> SP-F3-I ;
: SP-M-POP (: reg:int -- ) S-DSP 0 SP-M-LW S-DSP S-DSP SP-MW @ SP-ADDI ;
: SP-M-HERE (: -- a:addr ) B-HERE B-VADDR ;
\ Conditions: 1 be, 9 bne, 5 blu, 13 bgeu, 8 ba.
: SP-M-FWD (: cond:int -- p:addr )
  SP-M-64? IF 2 SP-BPCC-FWD ELSE SP-BICC-FWD THEN ;
: SP-M-BACK (: cond:int target:addr -- )
  SP-M-HERE -
  SP-M-64? IF 2 SWAP SP-BPCC-ENC ELSE SP-BICC-ENC THEN SP-D, SP-NOP ;
\ Points the branch at p to here, keeping its condition.
: SP-M-PATCH (: p:addr -- )
  SP-M-HERE OVER - 2 RSHIFT SP-M-64? IF $7FFFF ELSE $3FFFFF THEN AND
  OVER B-V>H B-BE-D@ OR SWAP B-V>H B-BE-D! ;
: SP-M-BLOCK (: dir:int -- )
  >R
  S-O0 S-G3 R@ 0 < IF SP-MW @ NEGATE ELSE 0 THEN SP-M-LW
  S-O1 S-G3 SP-MW @ R@ 0 < IF 2 * NEGATE THEN SP-M-LW
  S-O2 S-G3 SP-MW @ R@ 0 < IF 3 * NEGATE ELSE 2 * THEN SP-M-LW
  S-O3 S-G3 SP-MW @ R@ 0 < IF 4 * NEGATE ELSE 3 * THEN SP-M-LW
  S-O0 S-G2 R@ 0 < IF SP-MW @ NEGATE ELSE 0 THEN SP-M-SW
  S-O1 S-G2 SP-MW @ R@ 0 < IF 2 * NEGATE THEN SP-M-SW
  S-O2 S-G2 SP-MW @ R@ 0 < IF 3 * NEGATE ELSE 2 * THEN SP-M-SW
  S-O3 S-G2 SP-MW @ R@ 0 < IF 4 * NEGATE ELSE 3 * THEN SP-M-SW
  S-G3 S-G3 SP-MB R@ * SP-ADDI
  S-G2 S-G2 SP-MB R> * SP-ADDI
  S-TOS S-TOS SP-MB NEGATE SP-ADDI ;
: SP-M-BLOCKS (: dir:int -- p:addr )
  S-TOS SP-MB SP-CMPI 5 SP-M-FWD
  SP-M-HERE ROT SP-M-BLOCK
  S-TOS SP-MB SP-CMPI 13 SWAP SP-M-BACK ;
: SP-M-BYTE (: dir:int -- )
  DUP 0 < IF S-G3 S-G3 -1 SP-ADDI S-G2 S-G2 -1 SP-ADDI THEN
  S-G4 S-G3 0 SP-LDUB S-G4 S-G2 0 SP-STB
  0 < 0= IF S-G3 S-G3 1 SP-ADDI S-G2 S-G2 1 SP-ADDI THEN
  S-TOS S-TOS -1 SP-ADDI ;
: SP-M-BYTES (: dir:int -- )
  S-TOS 0 SP-CMPI 1 SP-M-FWD
  SP-M-HERE ROT SP-M-BYTE
  S-TOS 0 SP-CMPI 9 SWAP SP-M-BACK
  SP-M-PATCH S-TOS SP-M-POP SP-RETL ;
: SP-M-COPY (: dir:int -- )
  >R
  S-G2 SP-M-POP S-G3 SP-M-POP
  R@ 0 < IF S-G2 S-G2 S-TOS SP-ADD S-G3 S-G3 S-TOS SP-ADD THEN
  S-TOS SP-MB SP-CMPI 5 SP-M-FWD
  R@ 0 < IF S-G4 S-G3 S-G2 SP-SUB ELSE S-G4 S-G2 S-G3 SP-SUB THEN
  S-G4 SP-MB SP-CMPI 5 SP-M-FWD
  S-G4 S-G2 S-G3 SP-XOR S-G4 S-G4 SP-MW @ 1- SP-M-ANDCCI 9 SP-M-FWD
  SP-M-HERE
  S-G4 S-G2 SP-MW @ 1- SP-M-ANDCCI 1 SP-M-FWD
  SWAP R@ SP-M-BYTE 8 SWAP SP-M-BACK
  SP-M-PATCH
  R@ SP-M-BLOCKS
  SP-M-PATCH SP-M-PATCH SP-M-PATCH SP-M-PATCH
  R> SP-M-BYTES ;
: SP-EMIT-CMOVE  (: -- ) 1 SP-M-COPY ;
: SP-EMIT-CMOVE> (: -- ) -1 SP-M-COPY ;
\ FILL: %g3 count, %g2 addr, TOS the byte, %g4 the byte in every lane.
: SP-M-FILL-BYTE (: -- )
  S-TOS S-G2 0 SP-STB S-G2 S-G2 1 SP-ADDI S-G3 S-G3 -1 SP-ADDI ;
: SP-EMIT-FILL (: -- )
  S-G3 SP-M-POP S-G2 SP-M-POP
  S-G3 SP-MB SP-CMPI 5 SP-M-FWD
  S-G4 S-TOS 255 SP-M-ANDI
  S-O0 S-G4 8 SP-SLLI S-G4 S-G4 S-O0 SP-OR
  S-O0 S-G4 16 SP-SLLI S-G4 S-G4 S-O0 SP-OR
  SP-M-64? IF S-O0 S-G4 32 SP-SLLXI S-G4 S-G4 S-O0 SP-OR THEN
  SP-M-HERE
  S-O0 S-G2 SP-MW @ 1- SP-M-ANDCCI 1 SP-M-FWD
  SWAP SP-M-FILL-BYTE 8 SWAP SP-M-BACK
  SP-M-PATCH
  S-G3 SP-MB SP-CMPI 5 SP-M-FWD
  SP-M-HERE
  S-G4 S-G2 0 SP-M-SW S-G4 S-G2 SP-MW @ SP-M-SW
  S-G4 S-G2 SP-MW @ 2 * SP-M-SW S-G4 S-G2 SP-MW @ 3 * SP-M-SW
  S-G2 S-G2 SP-MB SP-ADDI S-G3 S-G3 SP-MB NEGATE SP-ADDI
  S-G3 SP-MB SP-CMPI 13 SWAP SP-M-BACK
  SP-M-PATCH SP-M-PATCH
  S-G3 0 SP-CMPI 1 SP-M-FWD
  SP-M-HERE SP-M-FILL-BYTE
  S-G3 0 SP-CMPI 9 SWAP SP-M-BACK
  SP-M-PATCH S-TOS SP-M-POP SP-RETL ;

VARIABLE S64-LIR
VARIABLE S64-LIV
: S64-LI (: rd:int imm:any -- )
  DUP -4096 >= OVER 4095 <= AND IF
    S-G0 SWAP SP-ORI EXIT
  THEN
  DUP 0>= OVER $FFFFFFFF <= AND IF
    SP-LI32 EXIT
  THEN
  S64-LIV ! S64-LIR !
  S64-LIR @ S64-LIV @ 32 RSHIFT $FFFFFFFF AND SP-LI32
  S64-LIR @ DUP 32 SP-SLLXI
  S64-LIV @ $FFFFFFFF AND ?DUP IF
    S-G4 SWAP SP-LI32
    S64-LIR @ DUP S-G4 SP-OR
  THEN ;

: S64-ADDR (: rd:int va:any -- )
  PIE-MODE @ IF PIE-VA OVER SWAP S64-LI DUP S64-BASE SP-ADD EXIT THEN
  S64-LI ;

\ Stack & Frame Helpers (SPARC64 biased %sp)
: S64-PUSH-REG (: reg:int -- ) S-DSP S-DSP -8 SP-ADDI S-DSP 0 SP-STX ;
: S64-POP-REG  (: reg:int -- ) S-DSP 0 SP-LDX S-DSP S-DSP 8 SP-ADDI ;
: S64-RPUSH    (: reg:int -- ) S-RSP S-RSP -8 SP-ADDI S-RSP 0 SP-STX ;
: S64-RPOP     (: reg:int -- ) S-RSP 0 SP-LDX S-RSP S-RSP 8 SP-ADDI ;
: S64-PUSH-TOS (: -- ) S-TOS S64-PUSH-REG ;
: S64-POP-TOS  (: -- ) S-TOS S64-POP-REG ;

\ The kernel spills the current register window (%l0-%l7, %i0-%i7) to the
\ 128 bytes at %sp+2047 on a context switch or signal, so frames live above
\ that save area: %sp+2047 always points S64-SAVE bytes below the newest
\ frame. The gap is constant, not per frame, so frames stay 16 bytes.
128 CONSTANT S64-SAVE
: S64-FRAME (: -- off:int ) S64-BIAS S64-SAVE + ;

: S64-PROLOGUE (: -- )
  S-SP S-SP -16 SP-ADDI
  S-O7 S-SP S64-FRAME SP-STX ;

: S64-EPILOGUE (: -- )
  S-O7 S-SP S64-FRAME SP-LDX
  S-SP S-SP 16 SP-ADDI ;

: S64-J-FWD (: -- patch:addr ) B-HERE B-VADDR 0 SP-D, SP-NOP ;
: S64-PATCH-J (: patch:addr -- )
  B-HERE B-VADDR OVER - 8 SWAP SP-BICC-ENC SWAP B-V>H B-BE-D! ;

: S64-REL22? (: disp:int -- flag:bool )
  DUP -8388608 >= SWAP 8388604 <= AND ;

: S64-J-VA (: dst:addr -- )
  DUP B-HERE B-VADDR - S64-REL22? IF
    8 SWAP B-HERE B-VADDR - SP-BICC-ENC SP-D, SP-NOP
  ELSE
    S-G5 SWAP S64-LI
    S-G5 S-G0 SP-JMPL SP-NOP
  THEN ;

: S64-CALL-VA (: dst:addr -- )
  B-HERE B-VADDR - SP-CALL-ENC SP-D, SP-NOP ;

\ Branch forward if reg == 0 (%xcc): bne %xcc, +16; nop; ba fwd; nop
: S64-BEQZ-FWD (: reg:int -- patch:addr )
  0 SP-CMPI
  9 2 16 SP-BPCC-ENC SP-D, SP-NOP
  S64-J-FWD ;

\ Set TOS = -1 if %xcc condition true else 0
: S64-SETCC (: cond:int -- )
  S-TOS S-G0 -1 SP-ORI
  2 12 SP-BPCC-ENC SP-D, SP-NOP
  S-TOS S-G0 0 SP-ORI ;

: S64-BIN-START (: -- ) S-G2 S64-POP-REG ;

\ ================================================================
\ SPARC64 Slots, _start, UDIV128, MULHU64 & 66 Kernel Primitives
\ ================================================================

VARIABLE S64-ENTRY-PATCH
VARIABLE S64-ARGC-SLOT
VARIABLE S64-ARGV-SLOT
VARIABLE S64-RSP0-SLOT
VARIABLE S64-CATCH-RP-SLOT
VARIABLE S64-LATEST-SLOT
VARIABLE S64-LATPTR-SLOT
VARIABLE S64-UDIV-VA
VARIABLE S64-UMULH-VA

: S64-SP0 (: -- a:int ) OS-STACK-BASE $80000 + ;
: S64-RP0 (: -- a:int ) OS-STACK-BASE $FF000 + ;

: S64-NAME-STR (: -- a:addr u:int ) S" sparc64" ;

\ ----------------------------------------------------------------
\ Fault runtime: the signal handler and the --safe-runtime trap entries
\ fill the fault record (B-FAULT-REC) and run FAULT-REPORT (fault_rt.fs)
\ on fresh stacks. It never returns. The record holds %sp + 2047 +
\ S64-SAVE, the newest frame, where the saved %o7 values start.
\ ----------------------------------------------------------------

VARIABLE S64-SIGACT-SLOT
VARIABLE S64-FAULT-ENTER-VA
VARIABLE S64-FAULT-HANDLER-VA
VARIABLE S64-TRAP-DIV0-VA
VARIABLE S64-TRAP-NULL-VA

\ mprotect(va, 4096, PROT_NONE)
: S64-EMIT-GUARD (: va:any -- )
  S-O0 SWAP S64-LI S-O1 4096 S64-LI S-O2 S-G0 0 SP-ORI
  S-G1 S-G0 74 SP-ORI $6D SP-TA ;

\ rt_sigaction(sig, &sigact, NULL, restorer = 0, 8)
: S64-EMIT-SIGACTION (: sig:int -- )
  S-O0 S-G0 ROT SP-ORI S-O1 S64-SIGACT-SLOT @ S64-LI
  S-O2 S-G0 0 SP-ORI S-O3 S-G0 0 SP-ORI S-O4 S-G0 8 SP-ORI
  S-G1 S-G0 102 SP-ORI $6D SP-TA ;

\ A trap entry, called from code: %o7 = the call instruction
: S64-EMIT-SAFE-TRAP (: code:int -- )
  S-G2 B-FAULT-REC @ S64-LI
  S-G3 SWAP S64-LI S-G3 S-G2 0 SP-STX
  S-O7 S-G2 8 SP-STX
  S-G0 S-G2 16 SP-STX S-G0 S-G2 48 SP-STX
  S-DSP S-G2 24 SP-STX S-RSP S-G2 32 SP-STX
  S-G3 S-SP S64-FRAME SP-ADDI S-G3 S-G2 40 SP-STX
  S64-FAULT-ENTER-VA @ S64-J-VA ;

\ Copy [base + src] to record field off
: S64-FLD (: src:int base:int off:int -- )
  >R S-G3 SWAP ROT SP-LDX S-G3 S-G2 R> SP-STX ;

: S64-EMIT-FAULT-RUNTIME (: -- )
  \ enter: run FAULT-REPORT, or exit with 128 + signal if the image has none
  B-ALIGN B-HERE B-VADDR S64-FAULT-ENTER-VA !
  S-G2 B-FAULT-REC @ S64-LI
  S-G5 S-G2 72 SP-LDX
  S-G5 S64-BEQZ-FWD
  S-DSP S64-SP0 S64-LI
  S-RSP S64-RP0 S64-LI
  S-TOS S-G0 0 SP-ORI
  S-G5 S-O7 SP-JMPL SP-NOP
  S64-PATCH-J
  S-G2 B-FAULT-REC @ S64-LI
  S-O0 S-G2 0 SP-LDX S-O0 S-O0 128 SP-ADDI
  S-G1 S-G0 1 SP-ORI $6D SP-TA

  \ handler(sig %o0, siginfo %o1, siginfo %o2): the rt frame's pt_regs follow
  \ the 128-byte siginfo: %o6 (sp) at +112, %o7 at +120, tpc at +136;
  \ si_addr at siginfo+16. %l0 and %l1 still hold the stack pointers.
  B-ALIGN B-HERE B-VADDR S64-FAULT-HANDLER-VA !
  S-G2 B-FAULT-REC @ S64-LI
  S-O0 S-G2 0 SP-STX
  S-G4 S-O1 128 SP-ADDI
  136 S-G4 8 S64-FLD  16 S-O1 16 S64-FLD
  S-DSP S-G2 24 SP-STX S-RSP S-G2 32 SP-STX
  S-G3 S-G4 112 SP-LDX S-G3 S-G3 S64-FRAME SP-ADDI S-G3 S-G2 40 SP-STX
  120 S-G4 48 S64-FLD
  S64-FAULT-ENTER-VA @ S64-J-VA

  B-ALIGN B-HERE B-VADDR S64-TRAP-DIV0-VA ! 1001 S64-EMIT-SAFE-TRAP
  B-ALIGN B-HERE B-VADDR S64-TRAP-NULL-VA ! 1002 S64-EMIT-SAFE-TRAP
  S64-TRAP-DIV0-VA @ B-TRAP-DIV0 !
  S64-TRAP-NULL-VA @ B-TRAP-NULL !
  S64-FAULT-HANDLER-VA @ S64-SIGACT-SLOT @ B-V>H B-T!
  S64-SIGACT-SLOT @ B-REL-MARK ;

: S64-EMIT-UDIV128 (: -- )
  \ (o1=lo, o2=hi, o3=div) -> (o0=quot, o1=rem)
  S-O2 0 SP-CMPI
  9 2 28 SP-BPCC-ENC SP-D, SP-NOP \ bne %xcc, slow
  S-O0 S-O1 S-O3 SP-UDIVX
  S-O4 S-O0 S-O3 SP-MULX
  S-O1 S-O1 S-O4 SP-SUB
  SP-RETL
  \ Slow 64-step restoring division
  S-O0 S-G0 0 SP-ORI
  S-O4 S-G0 64 SP-ORI
  B-HERE B-VADDR >R
  S-G5 S-O2 63 SP-SRLXI \ bit shifted out of the remainder (then >= div)
  S-O5 S-O1 63 SP-SRLXI
  S-O2 S-O2 1 SP-SLLXI
  S-O2 S-O2 S-O5 SP-OR
  S-O1 S-O1 1 SP-SLLXI
  S-O0 S-O0 1 SP-SLLXI
  S-G5 0 SP-CMPI
  9 2 20 SP-BPCC-ENC SP-D, SP-NOP \ bne %xcc -> subtract
  S-O2 S-O3 SP-CMP
  5 2 16 SP-BPCC-ENC SP-D, SP-NOP \ bcs %xcc, +16 (skip sub, add)
  S-O2 S-O2 S-O3 SP-SUB
  S-O0 S-O0 1 SP-ADDI
  S-O4 S-O4 -1 SP-ADDI
  S-O4 0 SP-CMPI
  9 2 R> B-HERE B-VADDR - SP-BPCC-ENC SP-D, SP-NOP
  S-O1 S-O2 SP-MV
  SP-RETL ;

: S64-EMIT-UMULH (: -- )
  \ Unsigned high 64 bits of o0 * o1 -> o0 (4x 32x32 schoolbook using MULX)
  S-G5 S-G0 -1 SP-ORI S-G5 S-G5 32 SP-SRLXI \ mask = 0xFFFFFFFF
  S-O2 S-O0 S-G5 SP-AND   \ a_lo
  S-O3 S-O0 32 SP-SRLXI   \ a_hi
  S-O4 S-O1 S-G5 SP-AND   \ b_lo
  S-O5 S-O1 32 SP-SRLXI   \ b_hi
  S-G1 S-O2 S-O4 SP-MULX  \ p0 = a_lo * b_lo
  S-G2 S-O3 S-O4 SP-MULX  \ p1 = a_hi * b_lo
  S-G3 S-O2 S-O5 SP-MULX  \ p2 = a_lo * b_hi
  S-O0 S-O3 S-O5 SP-MULX  \ p3 = a_hi * b_hi
  S-G1 S-G1 32 SP-SRLXI   \ carry0 = p0 >> 32
  S-G2 S-G2 S-G1 SP-ADD   \ t = p1 + carry0
  S-G1 S-G2 S-G5 SP-AND   \ t_lo
  S-G2 S-G2 32 SP-SRLXI   \ t_hi
  S-O0 S-O0 S-G2 SP-ADD
  S-G3 S-G3 S-G1 SP-ADD   \ t2 = p2 + t_lo
  S-G3 S-G3 32 SP-SRLXI
  S-O0 S-O0 S-G3 SP-ADD
  SP-RETL ;

\ Primitives that are a few instructions with no call, in tiers by body
\ length (INLINE-TIERS, backend.fs): colon words emit the bodies up to
\ the --inline tier in place of a call (S64-CALL), and the primitive
\ itself is the body and a return (S64-INLINE-PRIM). One word, so the
\ optimizer's inlining of the emitter helpers is capped once.
: S64-BODY? (: a:addr u:int max:int -- found:bool )
  >R
  R@ 1 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" DUP" ISTR= IF 2DROP R> DROP S64-PUSH-TOS TRUE EXIT THEN
  2DUP S" DROP" ISTR= IF 2DROP R> DROP S64-POP-TOS TRUE EXIT THEN
  2DUP S" 2DROP" ISTR= IF 2DROP R> DROP S-DSP S-DSP 8 SP-ADDI S64-POP-TOS TRUE EXIT THEN
  2DUP S" NIP" ISTR= IF 2DROP R> DROP S-DSP S-DSP 8 SP-ADDI TRUE EXIT THEN
  2DUP S" >R" ISTR= IF 2DROP R> DROP S-TOS S64-RPUSH S64-POP-TOS TRUE EXIT THEN
  2DUP S" R>" ISTR= IF 2DROP R> DROP S64-PUSH-TOS S-TOS S64-RPOP TRUE EXIT THEN
  2DUP S" R@" ISTR= IF 2DROP R> DROP S64-PUSH-TOS S-TOS S-RSP 0 SP-LDX TRUE EXIT THEN
  2DUP S" I" ISTR= IF 2DROP R> DROP S64-PUSH-TOS S-TOS S-RSP 0 SP-LDX TRUE EXIT THEN
  2DUP S" J" ISTR= IF 2DROP R> DROP S64-PUSH-TOS S-TOS S-RSP 16 SP-LDX TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP R> DROP S-RSP S-RSP 16 SP-ADDI TRUE EXIT THEN
  2DUP S" @" ISTR= IF 2DROP R> DROP S-TOS S-TOS 0 SP-LDX TRUE EXIT THEN
  2DUP S" C@" ISTR= IF 2DROP R> DROP S-TOS S-TOS 0 SP-LDUB TRUE EXIT THEN
  2DUP S" W@" ISTR= IF 2DROP R> DROP S-TOS S-TOS 0 SP-LDUH TRUE EXIT THEN
  2DUP S" L@" ISTR= IF 2DROP R> DROP S-TOS S-TOS 0 SP-LDUW TRUE EXIT THEN
  2DUP S" +" ISTR= IF 2DROP R> DROP S64-BIN-START S-TOS S-G2 S-TOS SP-ADD TRUE EXIT THEN
  2DUP S" -" ISTR= IF 2DROP R> DROP S64-BIN-START S-TOS S-G2 S-TOS SP-SUB TRUE EXIT THEN
  2DUP S" *" ISTR= IF 2DROP R> DROP S64-BIN-START S-TOS S-G2 S-TOS SP-MULX TRUE EXIT THEN
  2DUP S" 1+" ISTR= IF 2DROP R> DROP S-TOS S-TOS 1 SP-ADDI TRUE EXIT THEN
  2DUP S" 1-" ISTR= IF 2DROP R> DROP S-TOS S-TOS -1 SP-ADDI TRUE EXIT THEN
  2DUP S" 2*" ISTR= IF 2DROP R> DROP S-TOS S-TOS 1 SP-SLLXI TRUE EXIT THEN
  2DUP S" 2/" ISTR= IF 2DROP R> DROP S-TOS S-TOS 1 SP-SRAXI TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP R> DROP S-TOS S-TOS SP-NEG TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP R> DROP S-TOS S-TOS SP-NOT TRUE EXIT THEN
  2DUP S" AND" ISTR= IF 2DROP R> DROP S64-BIN-START S-TOS S-G2 S-TOS SP-AND TRUE EXIT THEN
  2DUP S" OR" ISTR= IF 2DROP R> DROP S64-BIN-START S-TOS S-G2 S-TOS SP-OR TRUE EXIT THEN
  2DUP S" XOR" ISTR= IF 2DROP R> DROP S64-BIN-START S-TOS S-G2 S-TOS SP-XOR TRUE EXIT THEN
  2DUP S" 0<" ISTR= IF 2DROP R> DROP S-TOS S-TOS 63 SP-SRAXI TRUE EXIT THEN
  2DUP S" CELLS" ISTR= IF 2DROP R> DROP S-TOS S-TOS 3 SP-SLLXI TRUE EXIT THEN
  2DUP S" CELL+" ISTR= IF 2DROP R> DROP S-TOS S-TOS 8 SP-ADDI TRUE EXIT THEN
  2DUP S" CHAR+" ISTR= IF 2DROP R> DROP S-TOS S-TOS 1 SP-ADDI TRUE EXIT THEN
  2DUP S" CHARS" ISTR= IF 2DROP R> DROP TRUE EXIT THEN
  2DUP S" PICK" ISTR= IF 2DROP R> DROP S-G2 S-TOS 3 SP-SLLXI S-G2 S-DSP S-G2 SP-ADD S-TOS S-G2 0 SP-LDX TRUE EXIT THEN
  R@ 2 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" SWAP" ISTR= IF 2DROP R> DROP S-G2 S-DSP 0 SP-LDX S-TOS S-DSP 0 SP-STX S-TOS S-G2 SP-MV TRUE EXIT THEN
  2DUP S" OVER" ISTR= IF 2DROP R> DROP S-G2 S-DSP 0 SP-LDX S64-PUSH-TOS S-TOS S-G2 SP-MV TRUE EXIT THEN
  2DUP S" !" ISTR= IF 2DROP R> DROP S-G2 S64-POP-REG S-G2 S-TOS 0 SP-STX S64-POP-TOS TRUE EXIT THEN
  2DUP S" C!" ISTR= IF 2DROP R> DROP S-G2 S64-POP-REG S-G2 S-TOS 0 SP-STB S64-POP-TOS TRUE EXIT THEN
  2DUP S" W!" ISTR= IF 2DROP R> DROP S-G2 S64-POP-REG S-G2 S-TOS 0 SP-STH S64-POP-TOS TRUE EXIT THEN
  2DUP S" L!" ISTR= IF 2DROP R> DROP S-G2 S64-POP-REG S-G2 S-TOS 0 SP-STW S64-POP-TOS TRUE EXIT THEN
  2DUP S" 0=" ISTR= IF 2DROP R> DROP S-TOS 0 SP-CMPI 1 S64-SETCC TRUE EXIT THEN
  2DUP S" 0<>" ISTR= IF 2DROP R> DROP S-TOS 0 SP-CMPI 9 S64-SETCC TRUE EXIT THEN
  2DUP S" 0>" ISTR= IF 2DROP R> DROP S-TOS 0 SP-CMPI 10 S64-SETCC TRUE EXIT THEN
  R@ 3 < IF R> DROP 2DROP FALSE EXIT THEN
  2DUP S" =" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 1 S64-SETCC TRUE EXIT THEN
  2DUP S" <>" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 9 S64-SETCC TRUE EXIT THEN
  2DUP S" <" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 3 S64-SETCC TRUE EXIT THEN
  2DUP S" >" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 10 S64-SETCC TRUE EXIT THEN
  2DUP S" <=" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 2 S64-SETCC TRUE EXIT THEN
  2DUP S" >=" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 11 S64-SETCC TRUE EXIT THEN
  2DUP S" U<" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 5 S64-SETCC TRUE EXIT THEN
  2DUP S" U>" ISTR= IF 2DROP R> DROP S64-BIN-START S-G2 S-TOS SP-CMP 12 S64-SETCC TRUE EXIT THEN
  R> DROP 2DROP FALSE ;

: S64-INLINE-PRIM (: a:addr u:int -- )
  2DUP TGT-MK-PRIM 3 S64-BODY? DROP SP-RETL ;

: S64-EMIT-PRIMS-IMPL (: -- )
  0 CUR-WORD-SAFE-CHK !
  D-ALIGN
  D-HERE D-VADDR S64-ARGC-SLOT !     0 D-,
  D-HERE D-VADDR S64-ARGV-SLOT !     0 D-,
  D-HERE D-VADDR S64-RSP0-SLOT !     0 D-,
  D-HERE D-VADDR S64-CATCH-RP-SLOT ! 0 D-,
  D-HERE D-VADDR S64-LATEST-SLOT !   0 D-,
  D-HERE D-VADDR S64-LATPTR-SLOT !   0 D-,
  \ fault record (fault_rt.fs), then struct sigaction: handler, flags =
  \ SA_RESETHAND | SA_SIGINFO, restorer, mask
  D-HERE D-VADDR B-FAULT-REC !       10 0 DO 0 D-, LOOP
  D-HERE D-VADDR S64-SIGACT-SLOT !   0 D-, $204 D-, 0 D-, 0 D-,

  \ Linux SPARC64 _start: argc at [%sp+2047+128], argv at %sp+2047+136
  S-O0 S-SP S64-BIAS 128 + SP-LDX
  S-O1 S-SP S64-BIAS 136 + SP-ADDI
  S-G2 S64-ARGC-SLOT @ S64-ADDR
  S-O0 S-G2 0 SP-STX
  S-G2 S64-ARGV-SLOT @ S64-ADDR
  S-O1 S-G2 0 SP-STX
  \ backtrace scan limit and stack region for the fault report
  S-G2 B-FAULT-REC @ S64-ADDR
  S-G3 S-SP S64-FRAME SP-ADDI S-G3 S-G2 56 SP-STX
  S-G3 OS-STACK-BASE S64-ADDR S-G3 S-G2 64 SP-STX
  \ Guard pages: below the data stack, data-stack underflow, return-stack underflow
  OS-STACK-BASE S64-EMIT-GUARD
  S64-SP0 S64-EMIT-GUARD
  S64-RP0 S64-EMIT-GUARD
  11 S64-EMIT-SIGACTION                      \ SIGSEGV
  10 S64-EMIT-SIGACTION                      \ SIGBUS
  8  S64-EMIT-SIGACTION                      \ SIGFPE
  S-DSP S64-SP0 S64-ADDR
  S-RSP S64-RP0 S64-ADDR
  S-G2 S64-RSP0-SLOT @ S64-ADDR
  S-RSP S-G2 0 SP-STX
  S-TOS S-G0 0 SP-ORI
  B-HERE B-VADDR S64-ENTRY-PATCH ! 0 SP-D, SP-NOP
  S-O0 S-G0 0 SP-ORI
  S-G1 S-G0 1 SP-ORI \ SYS_exit
  $6D SP-TA

  S64-EMIT-FAULT-RUNTIME

  B-ALIGN B-HERE B-VADDR S64-UDIV-VA !  S64-EMIT-UDIV128

  S" FAULT-REC" TGT-MK-PRIM
  S64-PUSH-TOS S-TOS B-FAULT-REC @ S64-ADDR SP-RETL
  B-ALIGN B-HERE B-VADDR S64-UMULH-VA ! S64-EMIT-UMULH

  S" ARGC@" TGT-MK-PRIM
  S64-PUSH-TOS S-G2 S64-ARGC-SLOT @ S64-ADDR S-TOS S-G2 0 SP-LDX SP-RETL

  S" ARGV@" TGT-MK-PRIM
  S64-PUSH-TOS S-G2 S64-ARGV-SLOT @ S64-ADDR S-TOS S-G2 0 SP-LDX SP-RETL

  S" EXIT"   TGT-MK-PRIM S64-EPILOGUE SP-RETL
  S" DUP"    S64-INLINE-PRIM
  S" DROP"   S64-INLINE-PRIM
  S" SWAP"   S64-INLINE-PRIM
  S" OVER"   S64-INLINE-PRIM
  S" ROT"    TGT-MK-PRIM
  S-G2 S-DSP 0 SP-LDX S-G3 S-DSP 8 SP-LDX
  S-TOS S-DSP 0 SP-STX S-G2 S-DSP 8 SP-STX S-TOS S-G3 SP-MV SP-RETL
  S" 2DUP"   TGT-MK-PRIM
  S-G2 S-DSP 0 SP-LDX S64-PUSH-TOS S-G2 S64-PUSH-REG SP-RETL
  S" 2DROP"  S64-INLINE-PRIM
  S" NIP"    S64-INLINE-PRIM
  S" >R"     S64-INLINE-PRIM
  S" R>"     S64-INLINE-PRIM
  S" R@"     S64-INLINE-PRIM
  S" I"      S64-INLINE-PRIM
  S" J"      S64-INLINE-PRIM
  S" UNLOOP" S64-INLINE-PRIM
  S" @"      S64-INLINE-PRIM
  S" !"      S64-INLINE-PRIM
  S" C@"     S64-INLINE-PRIM
  S" C!"     S64-INLINE-PRIM
  S" W@"     S64-INLINE-PRIM
  S" W!"     S64-INLINE-PRIM
  S" L@"     S64-INLINE-PRIM
  S" L!"     S64-INLINE-PRIM
  S" +"      S64-INLINE-PRIM
  S" -"      S64-INLINE-PRIM
  S" *"      S64-INLINE-PRIM
  S" 1+"     S64-INLINE-PRIM
  S" 1-"     S64-INLINE-PRIM
  S" 2*"     S64-INLINE-PRIM
  S" 2/"     S64-INLINE-PRIM
  S" NEGATE" S64-INLINE-PRIM
  S" INVERT" S64-INLINE-PRIM
  S" AND"    S64-INLINE-PRIM
  S" OR"     S64-INLINE-PRIM
  S" XOR"    S64-INLINE-PRIM

  S" ="      S64-INLINE-PRIM
  S" <>"     S64-INLINE-PRIM
  S" <"      S64-INLINE-PRIM
  S" >"      S64-INLINE-PRIM
  S" <="     S64-INLINE-PRIM
  S" >="     S64-INLINE-PRIM
  S" U<"     S64-INLINE-PRIM
  S" U>"     S64-INLINE-PRIM
  S" 0="     S64-INLINE-PRIM
  S" 0<>"    S64-INLINE-PRIM
  S" 0<"     S64-INLINE-PRIM
  S" 0>"     S64-INLINE-PRIM
  S" CELLS"  S64-INLINE-PRIM
  S" CELL+"  S64-INLINE-PRIM
  S" CHAR+"  S64-INLINE-PRIM
  S" CHARS"  S64-INLINE-PRIM

  S" PICK"   S64-INLINE-PRIM

  S" DEPTH"  TGT-MK-PRIM
  S-G2 S64-SP0 S64-ADDR S-G2 S-G2 S-DSP SP-SUB S-G2 S-G2 3 SP-SRAXI
  S64-PUSH-TOS S-TOS S-G2 SP-MV SP-RETL

  S" UM*"   TGT-MK-PRIM
  S64-PROLOGUE
  S-O0 S-DSP 0 SP-LDX S-O1 S-TOS SP-MV
  S-L4 S-O0 S-O1 SP-MULX
  S64-UMULH-VA @ S64-CALL-VA
  S-L4 S-DSP 0 SP-STX S-TOS S-O0 SP-MV
  S64-EPILOGUE SP-RETL

  S" M*"    TGT-MK-PRIM
  S64-PROLOGUE
  S-O0 S-DSP 0 SP-LDX S-O1 S-TOS SP-MV
  S-L4 S-O0 S-O1 SP-MULX
  S-L5 S-O0 63 SP-SRAXI
  S-L6 S-O1 63 SP-SRAXI
  S-L5 S-L5 S-O1 SP-AND
  S-L6 S-L6 S-O0 SP-AND
  S-L5 S-L5 S-L6 SP-ADD
  S64-UMULH-VA @ S64-CALL-VA
  S-TOS S-O0 S-L5 SP-SUB
  S-L4 S-DSP 0 SP-STX
  S64-EPILOGUE SP-RETL

  S" UM/MOD" TGT-MK-PRIM
  S64-PROLOGUE
  S-O2 S64-POP-REG S-O1 S64-POP-REG S-O3 S-TOS SP-MV
  S64-UDIV-VA @ S64-CALL-VA
  S-O1 S64-PUSH-REG S-TOS S-O0 SP-MV
  S64-EPILOGUE SP-RETL

  S" SM/REM" TGT-MK-PRIM
  S64-PROLOGUE
  S-O2 S64-POP-REG S-O1 S64-POP-REG S-O3 S-TOS SP-MV
  S-L4 S-O2 63 SP-SRAXI \ s_d
  S-L5 S-O3 63 SP-SRAXI \ s_v
  S-L6 S-L4 SP-MV        \ s_rem
  S-L7 S-L4 S-L5 SP-XOR  \ s_quot
  S-O1 S-O1 S-L4 SP-XOR
  S-O2 S-O2 S-L4 SP-XOR
  S-G2 S-L4 63 SP-SRLXI
  S-O1 S-O1 S-G2 SP-ADD
  S-O1 S-G2 SP-CMP
  S-G3 S-G0 0 SP-ORI
  13 2 12 SP-BPCC-ENC SP-D, SP-NOP \ bcc %xcc, +12
  S-G3 S-G0 1 SP-ORI
  S-O2 S-O2 S-G3 SP-ADD
  S-O3 S-O3 S-L5 SP-XOR
  S-O3 S-O3 S-L5 SP-SUB
  S64-UDIV-VA @ S64-CALL-VA
  S-O1 S-O1 S-L6 SP-XOR
  S-O1 S-O1 S-L6 SP-SUB
  S-O0 S-O0 S-L7 SP-XOR
  S-O0 S-O0 S-L7 SP-SUB
  S-O1 S64-PUSH-REG S-TOS S-O0 SP-MV
  S64-EPILOGUE SP-RETL

  S" /MOD"   TGT-MK-PRIM
  S-G2 S64-POP-REG S-G3 S-G2 S-TOS SP-SDIVX
  S-G4 S-G3 S-TOS SP-MULX S-G4 S-G2 S-G4 SP-SUB
  S-G4 S64-PUSH-REG S-TOS S-G3 SP-MV SP-RETL

  S" U/MOD"  TGT-MK-PRIM
  S-G2 S64-POP-REG S-G3 S-G2 S-TOS SP-UDIVX
  S-G4 S-G3 S-TOS SP-MULX S-G4 S-G2 S-G4 SP-SUB
  S-G4 S64-PUSH-REG S-TOS S-G3 SP-MV SP-RETL

  S" /"      TGT-MK-PRIM S-G2 S64-POP-REG S-TOS S-G2 S-TOS SP-SDIVX SP-RETL
  S" MOD"    TGT-MK-PRIM
  S-G2 S64-POP-REG S-G3 S-G2 S-TOS SP-SDIVX
  S-G4 S-G3 S-TOS SP-MULX S-TOS S-G2 S-G4 SP-SUB SP-RETL

  S" LSHIFT" TGT-MK-PRIM
  S-G2 S64-POP-REG S-G3 S-G2 S-TOS SP-SLLX
  S-TOS 64 SP-CMPI
  5 2 12 SP-BPCC-ENC SP-D, SP-NOP \ bcs %xcc (u < 64)
  S-G3 S-G0 0 SP-ORI
  S-TOS S-G3 SP-MV SP-RETL

  S" RSHIFT" TGT-MK-PRIM
  S-G2 S64-POP-REG S-G3 S-G2 S-TOS SP-SRLX
  S-TOS 64 SP-CMPI
  5 2 12 SP-BPCC-ENC SP-D, SP-NOP
  S-G3 S-G0 0 SP-ORI
  S-TOS S-G3 SP-MV SP-RETL

  8 SP-MW !
  S" CMOVE"  TGT-MK-PRIM SP-EMIT-CMOVE
  S" CMOVE>" TGT-MK-PRIM SP-EMIT-CMOVE>
  S" FILL"   TGT-MK-PRIM SP-EMIT-FILL

  S" EXECUTE" TGT-MK-PRIM
  S-G5 S-TOS SP-MV S64-POP-TOS S-G5 S-G0 SP-JMPL SP-NOP

  S" SYSCALL6" TGT-MK-PRIM
  S-O5 S64-POP-REG
  S-O4 S64-POP-REG
  S-O3 S64-POP-REG
  S-O2 S64-POP-REG
  S-O1 S64-POP-REG
  S-O0 S64-POP-REG
  S-G1 S-TOS SP-MV
  $6D SP-TA
  \ On SPARC Linux error, %icc.C (carry) is set and %o0 = +errno
  5 20 SP-BICC-ENC SP-D, SP-NOP \ bcs +20 (to neg)
  S-TOS S-O0 SP-MV
  8 12 SP-BICC-ENC SP-D, SP-NOP \ ba +12 (to retl)
  S-TOS S-O0 SP-NEG
  SP-RETL

  S" CATCH"  TGT-MK-PRIM
  S64-PROLOGUE
  S-G5 S-TOS SP-MV
  S-RSP S-RSP -24 SP-ADDI
  S-G2 S64-CATCH-RP-SLOT @ S64-ADDR
  S-G3 S-G2 0 SP-LDX
  S-G3 S-RSP 0 SP-STX
  S-DSP S-RSP 8 SP-STX
  S-SP  S-RSP 16 SP-STX
  S-RSP S-G2 0 SP-STX
  S64-POP-TOS
  S-G5 S-O7 SP-JMPL SP-NOP
  S-G2 S64-CATCH-RP-SLOT @ S64-ADDR
  S-G3 S-RSP 0 SP-LDX
  S-G3 S-G2 0 SP-STX
  S-RSP S-RSP 24 SP-ADDI
  S64-PUSH-TOS
  S-TOS S-G0 0 SP-ORI
  S64-EPILOGUE SP-RETL

  S" THROW"  TGT-MK-PRIM
  S-TOS S64-BEQZ-FWD >R
  S-G2 S64-CATCH-RP-SLOT @ S64-ADDR
  S-G3 S-G2 0 SP-LDX
  S-G3 S64-BEQZ-FWD >R
  S-RSP S-G3 SP-MV
  S-G4 S-RSP 0 SP-LDX
  S-G4 S-G2 0 SP-STX
  S-DSP S-RSP 8 SP-LDX
  S-SP  S-RSP 16 SP-LDX
  S-RSP S-RSP 24 SP-ADDI
  S64-EPILOGUE SP-RETL
  R> S64-PATCH-J
  S-O0 S-G0 1 SP-ORI S-G1 S-G0 1 SP-ORI $6D SP-TA
  R> S64-PATCH-J
  S64-POP-TOS SP-RETL

  \ ARCH-JIT-FLUSH ( rx:addr len:int -- ) flush instruction cache lines
  S" ARCH-JIT-FLUSH" TGT-MK-PRIM
  S-G2 S64-POP-REG \ rx
  S-G3 S-TOS SP-MV \ len
  S64-POP-TOS
  S-G3 0 SP-CMPI
  2 2 32 SP-BPCC-ENC SP-D, SP-NOP \ ble %xcc, done
  B-HERE B-VADDR >R
  S-G2 SP-FLUSH
  S-G2 S-G2 8 SP-ADDI
  S-G3 S-G3 -8 SP-ADDI
  S-G3 0 SP-CMPI
  10 2 R> B-HERE B-VADDR - SP-BPCC-ENC SP-D, SP-NOP \ bg %xcc, loop
  SP-RETL
  TGT-END-PRIM ;

: S64-EMIT-CONST-IMPL (: val:any -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R S64-PUSH-TOS S-TOS SWAP S64-LI SP-RETL R> ;

: S64-EMIT-CREATE-IMPL (: body:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R S64-PUSH-TOS S-TOS SWAP S64-ADDR SP-RETL R> ;

: S64-EMIT-VALUE-IMPL (: slot:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R S64-PUSH-TOS S-G2 SWAP S64-ADDR S-TOS S-G2 0 SP-LDX SP-RETL R> ;

: S64-EMIT-DEFER-IMPL (: slot:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R S-G5 SWAP S64-ADDR S-G5 S-G5 0 SP-LDX S-G5 S-G0 SP-JMPL SP-NOP R> ;

: S64-EMIT-DOES-IMPL (: body:addr dxt:addr -- xt:addr )
  B-ALIGN B-HERE B-VADDR >R
  S64-PUSH-TOS
  S-TOS ROT S64-ADDR
  S-G5 SWAP S64-ADDR
  S-G5 S-G0 SP-JMPL SP-NOP R> ;

CREATE S64-CF 256 CELLS ALLOT
VARIABLE S64-CFSP
CREATE S64-LV 64 CELLS ALLOT
VARIABLE S64-LVSP

: S64-CF-PUSH (: v:any -- ) S64-CF S64-CFSP @ CELLS + ! 1 S64-CFSP +! ;
: S64-CF-POP  (: -- v:any ) -1 S64-CFSP +! S64-CF S64-CFSP @ CELLS + @ ;

: S64-PATCH-LEAVES (: base:int -- )
  BEGIN S64-LVSP @ OVER > WHILE
    -1 S64-LVSP +!
    S64-LV S64-LVSP @ CELLS + @ S64-PATCH-J
  REPEAT DROP ;

VARIABLE SP-PD-T
VARIABLE SP-PD-P
: SP-PATCH-DOES-LI (: reg:int target:any patch:addr -- )
  SP-PD-P ! SP-PD-T !
  SP-PD-T @ 10 RSHIFT $3FFFFF AND OVER 25 LSHIFT OR 4 22 LSHIFT OR SP-PD-P @ B-V>H B-BE-D!
  SP-PD-T @ $3FF AND 1 13 LSHIFT OR 2 30 LSHIFT OR 2 19 LSHIFT OR OVER 25 LSHIFT OR SWAP 14 LSHIFT OR SP-PD-P @ 4 + B-V>H B-BE-D! ;

: S64-EMIT-DIV0-CHK (: -- )
  B-TRAP-DIV0 @ 0= IF EXIT THEN
  S-TOS 0 SP-CMPI
  9 2 SP-BPCC-FWD >R
  B-TRAP-DIV0 @ S64-CALL-VA
  R> 9 2 SP-BPCC-PATCH ;

: S64-EMIT-NULL-CHK (: -- )
  B-TRAP-NULL @ 0= IF EXIT THEN
  S-TOS 4095 SP-CMPI
  12 2 SP-BPCC-FWD >R
  B-TRAP-NULL @ S64-CALL-VA
  R> 12 2 SP-BPCC-PATCH ;

\ n + / n - / 2^k * as one instruction (B-FOLD-CAND)
: S64-FOLD (: n:int op:int -- folded:bool )
  CASE
    1 OF DUP -4096 >= OVER 4095 <= AND IF S-TOS S-TOS ROT SP-ADDI TRUE ELSE DROP FALSE THEN ENDOF
    2 OF NEGATE DUP -4096 >= OVER 4095 <= AND IF S-TOS S-TOS ROT SP-ADDI TRUE ELSE DROP FALSE THEN ENDOF
    3 OF
      POW2-SHIFT? IF
        DUP 64 < IF S-TOS S-TOS ROT SP-SLLXI TRUE ELSE DROP FALSE THEN
      ELSE FALSE THEN
    ENDOF
    >R DROP FALSE R>
  ENDCASE ;

\ A call from a colon word: the --safe-runtime check, then the body of a
\ small primitive in place (INLINE-TIERS), or a call
: S64-CALL (: hdr:addr -- )
  CUR-WORD-SAFE-CHK @ 0<> IF
    DUP B-HDR-NAME
    2DUP B-DIV-NAME? IF 2DROP S64-EMIT-DIV0-CHK ELSE
    B-DEREF-NAME? IF S64-EMIT-NULL-CHK THEN THEN
  THEN
  DUP B-V>H HDR-FLAGS B-TH@ FLG-PRIM AND 0<> IF
    DUP B-HDR-NAME INLINE-TIERS @ S64-BODY? IF DROP EXIT THEN
  THEN
  B-V>H HDR-XT + @ S64-CALL-VA ;

VARIABLE S64-CUR-XT
: S64-COMPILE-IR-IMPL (: ir:addr len:int wva:addr -- xt:addr clen:int )
  B-PREP-SAFE-CHK
  OPT-COPY OPT-SIMPLIFY
  0 S64-CFSP ! 0 S64-LVSP !
  B-ALIGN
  B-HERE B-VADDR DUP S64-CUR-XT ! >R
  S64-PROLOGUE
  OPT-LEN @ 0 ?DO
    I B-FOLD-CAND ?DUP IF S64-FOLD IF I B-FOLD-DONE THEN ELSE DROP THEN
    I OPT-IR@ >R
    R@ IR-OP + @
    CASE
      OP-LIT OF
        S64-PUSH-TOS
        R@ IR-ARG2 + @ 0<> PIE-MODE @ 0<> AND IF
          S-TOS R> IR-ARG1 + @ S64-ADDR
        ELSE
          S-TOS R> IR-ARG1 + @ S64-LI
        THEN
      ENDOF
      OP-CALL OF R> IR-ARG1 + @ S64-CALL ENDOF
      OP-SLIT OF
        S64-PUSH-TOS S-TOS R@ IR-ARG1 + @ S64-ADDR
        S64-PUSH-TOS S-TOS R> IR-ARG2 + @ S64-LI
      ENDOF
      OP-DOTS OF
        S64-PUSH-TOS S-TOS R@ IR-ARG1 + @ S64-ADDR
        S64-PUSH-TOS S-TOS R> IR-ARG2 + @ S64-LI
        CUR-DOTS-HDR @ ?DUP IF B-V>H HDR-XT + @ S64-CALL-VA THEN
      ENDOF
      OP-IF OF
        R> DROP
        S-G2 S-TOS SP-MV S64-POP-TOS
        S-G2 S64-BEQZ-FWD S64-CF-PUSH
        1 S64-CF-PUSH
      ENDOF
      OP-ELSE OF
        R> DROP
        S64-J-FWD
        S64-CF-POP DROP
        S64-CF-POP S64-PATCH-J
        S64-CF-PUSH
        0 S64-CF-PUSH
      ENDOF
      OP-THEN OF
        R> DROP
        S64-CF-POP DROP
        S64-CF-POP S64-PATCH-J
      ENDOF
      OP-BEGIN OF
        R> DROP
        B-HERE B-VADDR S64-CF-PUSH
        2 S64-CF-PUSH
      ENDOF
      OP-WHILE OF
        R> DROP
        S-G2 S-TOS SP-MV S64-POP-TOS
        S-G2 S64-BEQZ-FWD
        S64-CF-POP S64-CF-POP 2>R
        S64-CF-PUSH 1 S64-CF-PUSH
        2R> S64-CF-PUSH S64-CF-PUSH
      ENDOF
      OP-REPEAT OF
        R> DROP
        S64-CF-POP DROP S64-CF-POP S64-J-VA
        S64-CF-POP DROP S64-CF-POP S64-PATCH-J
      ENDOF
      OP-UNTIL OF
        R> DROP
        S-G2 S-TOS SP-MV S64-POP-TOS
        S64-CF-POP DROP
        S-G2 0 SP-CMPI
        9 2 SP-BPCC-FWD >R
        S64-CF-POP S64-J-VA
        R> 9 2 SP-BPCC-PATCH
      ENDOF
      OP-AGAIN OF
        R> DROP
        S64-CF-POP DROP
        S64-CF-POP S64-J-VA
      ENDOF
      OP-DO OF
        R> DROP
        S-G2 S-TOS SP-MV S-G3 S64-POP-REG S64-POP-TOS
        S-RSP S-RSP -16 SP-ADDI
        S-G3 S-RSP 8 SP-STX
        S-G2 S-RSP 0 SP-STX
        B-HERE B-VADDR S64-CF-PUSH
        S64-LVSP @ S64-CF-PUSH
      ENDOF
      OP-QDO OF
        R> DROP
        S64-LVSP @ S64-CF-PUSH
        S-G2 S-TOS SP-MV S-G3 S64-POP-REG S64-POP-TOS
        S-G3 S-G2 SP-CMP
        9 2 16 SP-BPCC-ENC SP-D, SP-NOP
        S64-J-FWD S64-LV S64-LVSP @ CELLS + ! 1 S64-LVSP +!
        S-RSP S-RSP -16 SP-ADDI
        S-G3 S-RSP 8 SP-STX
        S-G2 S-RSP 0 SP-STX
        B-HERE B-VADDR S64-CF-PUSH
        S64-CF-POP S64-CF-POP SWAP S64-CF-PUSH S64-CF-PUSH
      ENDOF
      OP-LEAVE OF
        R> DROP
        S-RSP S-RSP 16 SP-ADDI
        S64-J-FWD S64-LV S64-LVSP @ CELLS + ! 1 S64-LVSP +!
      ENDOF
      OP-LOOP OF
        R> DROP
        S64-CF-POP >R
        S64-CF-POP
        S-G2 S-RSP 0 SP-LDX S-G2 S-G2 1 SP-ADDI S-G2 S-RSP 0 SP-STX
        S-G3 S-RSP 8 SP-LDX S-G2 S-G3 SP-CMP
        1 2 SP-BPCC-FWD >R
        S64-J-VA
        R> 1 2 SP-BPCC-PATCH
        S-RSP S-RSP 16 SP-ADDI
        R> S64-PATCH-LEAVES
      ENDOF
      OP-PLOOP OF
        R> DROP
        S64-CF-POP >R
        S64-CF-POP
        S-G2 S-TOS SP-MV S64-POP-TOS
        S-G3 S-RSP 0 SP-LDX
        S-G4 S-RSP 8 SP-LDX
        S-G5 S-G3 S-G4 SP-SUB
        S-L4 S-G0 1 SP-ORI S-L4 S-L4 63 SP-SLLXI
        S-G5 S-G5 S-L4 SP-XOR
        S-G3 S-G3 S-G2 SP-ADD
        S-G3 S-RSP 0 SP-STX
        S-L4 S-G5 S-G2 SP-ADD
        S-L5 S-L4 S-G5 SP-XOR
        S-L6 S-L4 S-G2 SP-XOR
        S-L5 S-L5 S-L6 SP-AND
        S-L5 0 SP-CMPI
        3 2 SP-BPCC-FWD >R
        S64-J-VA
        R> 3 2 SP-BPCC-PATCH
        S-RSP S-RSP 16 SP-ADDI
        R> S64-PATCH-LEAVES
      ENDOF
      OP-EXIT OF
        R> DROP S64-EPILOGUE SP-RETL
      ENDOF
      OP-RECURSE OF
        R> DROP S64-CUR-XT @ S64-CALL-VA
      ENDOF
      OP-DOES OF
        R> IR-ARG1 + @ B-V>H HDR-XT + @ >R
        S64-PUSH-TOS
        B-HERE B-VADDR >R
        S-TOS 0 SP-SETHI
        S-TOS S-TOS 0 SP-ORI
        PIE-MODE @ IF S-TOS S-TOS S64-BASE SP-ADD THEN
        R> R> SWAP >R
        S64-CALL-VA
        S64-EPILOGUE SP-RETL
        B-ALIGN
        S-TOS B-HERE B-VADDR PIE-VA-IF R> SP-PATCH-DOES-LI
        S64-PROLOGUE
      ENDOF
      R> DROP
    ENDCASE
  LOOP
  S64-EPILOGUE SP-RETL
  R> DUP B-HERE B-VADDR SWAP - ;

: S64-PATCH-TARGET-IMPL (: entry-xt:addr latest-va:any latptr-va:any -- )
  S64-LATPTR-SLOT @ B-REL-MARK
  S64-LATEST-SLOT @ B-REL-MARK
  S64-LATPTR-SLOT @ B-V>H !
  S64-LATEST-SLOT @ B-V>H !
  B-FAULT-XT @ ?DUP IF
    B-FAULT-REC @ 72 + DUP B-REL-MARK B-V>H B-T!
  THEN
  S64-ENTRY-PATCH @ SWAP
  OVER - SP-CALL-ENC SWAP B-V>H B-BE-D! ;

: S64-WIRE-TARGET-IMPL (: -- )
  S" S64-COMPILE-IR-IMPL"  S" HOOK-COMPILE-IR"  TGT-WIRE-HOOK
  S" S64-EMIT-DEFER-IMPL"  S" HOOK-EMIT-DEFER"  TGT-WIRE-HOOK
  S" S64-EMIT-CONST-IMPL"  S" HOOK-EMIT-CONST"  TGT-WIRE-HOOK
  S" S64-EMIT-CREATE-IMPL" S" HOOK-EMIT-CREATE" TGT-WIRE-HOOK
  S" S64-EMIT-VALUE-IMPL"  S" HOOK-EMIT-VALUE"  TGT-WIRE-HOOK
  S" S64-EMIT-DOES-IMPL"   S" HOOK-EMIT-DOES"   TGT-WIRE-HOOK
  S" S64-NAME-STR"         S" HOOK-ARCH-NAME"   TGT-WIRE-HOOK
  S" ARCH-JIT-FLUSH"       S" HOOK-JIT-FLUSH"   TGT-WIRE-HOOK
  S64-TRAP-DIV0-VA @ DUP S" INIT-TRAP-DIV0" TGT-SET-SLOT S" B-TRAP-DIV0" TGT-SET-SLOT
  S64-TRAP-NULL-VA @ DUP S" INIT-TRAP-NULL" TGT-SET-SLOT S" B-TRAP-NULL" TGT-SET-SLOT ;

\ ================================================================
\ Linux/SPARC64 ELF64-BE OS Backend
\ ================================================================

[DEFINED] ELF64-BE-EMIT-HEADER-IMPL [IF]
: ELF64-SPARC64-NAME-STR (: -- a:addr u:int ) S" linux" ;

: ELF64-SPARC64-EMIT-HEADER-IMPL (: buf:addr -- )
  PIE-MODE @ IF ." Error: --pie is not supported on linux/sparc64" CR ABORT THEN
  43 ELF-MACH ! 0 ELF-FLAGS ! \ EM_SPARCV9
  ELF64-BE-EMIT-HEADER-IMPL ;

: ELF64-SPARC64-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  15 ELF-DF-RA ! 14 ELF-DF-SP ! 4 ELF-DF-CALIGN ! -8 ELF-DF-DALIGN ! 0 ELF-DF-CFA-OFF !
  16 ELF-DF-R1 ! 17 ELF-DF-R2 !
  ELF64-BE-FINALIZE-IMPL ;

: ELF64-SPARC64-WIRE-TARGET-IMPL (: -- )
  S" ELF64-SPARC64-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;
[THEN]

: REG-SPARC64 (: -- )
  ['] S64-WIRE-TARGET-IMPL
  ['] S64-PATCH-TARGET-IMPL
  ['] S64-EMIT-PRIMS-IMPL
  ['] S64-EMIT-DOES-IMPL
  ['] S64-EMIT-VALUE-IMPL
  ['] S64-EMIT-CREATE-IMPL
  ['] S64-EMIT-CONST-IMPL
  ['] S64-EMIT-DEFER-IMPL
  ['] S64-COMPILE-IR-IMPL
  8 S" sparc64" REGISTER-ARCH SET-ARCH-BE

[DEFINED] ELF64-BE-EMIT-HEADER-IMPL [IF]
  ['] ELF64-SPARC64-WIRE-TARGET-IMPL
  ['] ELF64-SET-OUTBUF-IMPL
  ['] ELF64-SET-LAYOUT-IMPL
  ['] SPARC-EMIT-SYSCALLS-IMPL
  ['] B-WRITE-EXEC-IMPL
  ['] ELF64-SPARC64-FINALIZE-IMPL
  ['] ELF64-SPARC64-EMIT-HEADER-IMPL
  ELF-HDR-SZ ELF-STACK-BASE ELF-META-BASE ELF-DATA-BASE ELF-BASE
  S" sparc64" S" linux" REGISTER-OS DROP
[THEN] ;
