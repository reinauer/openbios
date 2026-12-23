\ backend_i386.fs - i386 (IA-32) Assembler, Optimizing Compiler & Linux ELF32 Registration
\ Native 32-bit Forth cells (ARCH-CELL-SIZE = 4), little-endian.
\ The code generator follows backend_amd64.fs (register stack cache, inline
\ primitives, literal folding) without REX prefixes and with 4-byte cells.
\
\ Register map (IA-32 + Forth VM)
\  EBX : cached Top-of-Stack (TOS)
\  EBP : Forth data stack pointer (grows down from SP0; NOS is [EBP])
\  ESI : Forth return stack pointer (grows down from RP0; I is [ESI], limit [ESI+4])
\  ESP : hardware call/return stack only (CALL/RET, CATCH/THROW snapshots)
\  EDI, EDX : stack-cache registers (together with EBX)
\  EAX, ECX : scratch (ECX holds shift counts and byte-store values)
\  Linux syscalls: int $80, EAX = number, EBX ECX EDX ESI EDI EBP = args 1..6
\
\ --pie: addresses are formed PC-relatively (call/pop/add), so the image has
\ no text relocations; _start applies R_386_RELATIVE fixups to .data/.meta.
\
\ Immediates are wrapped to 32 bits (B-OPT-WRAP) before any encoding choice
\ (xor vs mov, imm8 vs imm32, folding), so a 64-bit host and an i386 host
\ emit byte-identical code.

0 CONSTANT I3-EAX   1 CONSTANT I3-ECX   2 CONSTANT I3-EDX   3 CONSTANT I3-EBX
4 CONSTANT I3-ESP   5 CONSTANT I3-EBP   6 CONSTANT I3-ESI   7 CONSTANT I3-EDI

\ ================================================================
\ IA-32 Instruction Emitters
\ ================================================================

: X3-MODRM (: mod:int reg:int rm:int -- )
  7 AND SWAP 7 AND 3 LSHIFT OR SWAP 3 AND 6 LSHIFT OR B-C, ;

: X3-RR3 (: reg:int rm:int -- ) 3 -ROT X3-MODRM ;

: X3-S8? (: n:int -- flag:bool ) DUP -128 >= SWAP 127 <= AND ;

\ ModRM (+disp) for [base+disp]; base is never ESP here.
: X3-MEM (: reg:int base:int disp:int -- )
  DUP 0= 2 PICK I3-EBP <> AND IF DROP 0 -ROT X3-MODRM EXIT THEN
  DUP X3-S8? IF >R 1 -ROT X3-MODRM R> B-C, EXIT THEN
  >R 2 -ROT X3-MODRM R> B-D, ;

\ ModRM for an absolute [disp32] operand.
: X3-ABS (: reg:int va:any -- ) SWAP 0 SWAP 5 X3-MODRM B-D, ;

: X3-LOAD      (: reg:int base:int disp:int -- ) $8B B-C, X3-MEM ;
: X3-STORE     (: reg:int base:int disp:int -- ) $89 B-C, X3-MEM ;
: X3-LOAD-ABS  (: reg:int va:any -- ) $8B B-C, X3-ABS ;
: X3-STORE-ABS (: reg:int va:any -- ) $89 B-C, X3-ABS ;
: X3-LOAD-EBP  (: reg:int disp:int -- ) I3-EBP SWAP X3-LOAD ;
: X3-STORE-EBP (: disp:int reg:int -- ) SWAP I3-EBP SWAP X3-STORE ;

: X3-MOV-RR (: dst:int src:int -- )
  2DUP = IF 2DROP EXIT THEN
  $89 B-C, SWAP X3-RR3 ;

: X3-MOV-RI32 (: dst:int imm:any -- ) SWAP $B8 + B-C, B-D, ;

: X3-MOV-RI (: dst:int imm:any -- )
  B-OPT-WRAP
  DUP 0= IF DROP $31 B-C, DUP X3-RR3 EXIT THEN
  X3-MOV-RI32 ;

: X3-ALU-RR (: op:int dst:int src:int -- )
  ROT 3 LSHIFT 1 OR B-C, SWAP X3-RR3 ;

: X3-ALU-RI (: op:int dst:int imm:int -- )
  B-OPT-WRAP
  DUP X3-S8? IF
    $83 B-C, >R X3-RR3 R> B-C,
  ELSE
    $81 B-C, >R X3-RR3 R> B-D,
  THEN ;

: X3-IMUL-RR (: dst:int src:int -- ) $0F B-C, $AF B-C, X3-RR3 ;

: X3-IMUL-RI (: dst:int imm:int -- )
  B-OPT-WRAP
  DUP X3-S8? IF
    $6B B-C, >R DUP X3-RR3 R> B-C,
  ELSE
    $69 B-C, >R DUP X3-RR3 R> B-D,
  THEN ;

: X3-UNARY-R  (: opext:int dst:int -- ) $F7 B-C, X3-RR3 ;
: X3-INC-R    (: dst:int -- ) $40 + B-C, ;
: X3-DEC-R    (: dst:int -- ) $48 + B-C, ;
: X3-SHIFT-RCL (: opext:int dst:int -- ) $D3 B-C, X3-RR3 ;

: X3-SHIFT-RI (: opext:int dst:int cnt:int -- )
  DUP 1 = IF DROP $D1 B-C, X3-RR3 EXIT THEN
  >R $C1 B-C, X3-RR3 R> B-C, ;

\ setcc al ; movzx dst, al ; neg dst  ->  dst = flag ? -1 : 0
: X3-SETCC-R (: cc:int dst:int -- )
  >R $0F B-C, B-C, $C0 B-C,
  $0F B-C, $B6 B-C, R@ I3-EAX X3-RR3
  3 R> X3-UNARY-R ;

: X3-TEST-RR (: reg:int -- ) $85 B-C, DUP X3-RR3 ;

: X3-SUB-EBP (: n:int -- ) DUP 0= IF DROP EXIT THEN 5 I3-EBP ROT X3-ALU-RI ;
: X3-ADD-EBP (: n:int -- ) DUP 0= IF DROP EXIT THEN 0 I3-EBP ROT X3-ALU-RI ;
: X3-RSUB    (: n:int -- ) $83 B-C, $EE B-C, B-C, ;
: X3-RADD    (: n:int -- ) $83 B-C, $C6 B-C, B-C, ;

: X3-PUSH-TOS (: -- ) 4 X3-SUB-EBP $89 B-C, $5D B-C, 0 B-C, ;
: X3-POP-TOS  (: -- ) $8B B-C, $5D B-C, 0 B-C, 4 X3-ADD-EBP ;

: X3-LIT (: n:any -- ) X3-PUSH-TOS I3-EBX SWAP X3-MOV-RI ;

: X3-RET     (: -- ) $C3 B-C, ;
: X3-INT80   (: -- ) $CD B-C, $80 B-C, ;
: X3-REL,    (: target-va:any -- ) B-HERE 4 + B-VADDR - B-D, ;
: X3-CALL-VADDR (: target:addr -- ) $E8 B-C, X3-REL, ;
: X3-JMP-VADDR  (: target:addr -- ) $E9 B-C, X3-REL, ;

: X3-PATCH-REL32 (: patch-va:addr target-va:addr -- )
  OVER 4 + - SWAP B-V>H B-D! ;

\ Store a 32-bit value (e.g. an address) into code at patch-va.
: X3-PATCH32 (: v:any patch-va:addr -- ) B-V>H B-D! ;

\ Address materialisation. Absolute builds use mov reg, imm32. --pie builds
\ stay free of text relocations: call $+5 ; pop reg ; add reg, target - pc
\ (CPUs special-case the zero-displacement call, so return prediction holds).
: X3-ADDR (: dst:int va:any -- )
  PIE-MODE @ 0= IF X3-MOV-RI32 EXIT THEN
  $E8 B-C, 0 B-D,
  B-HERE B-VADDR >R
  OVER $58 + B-C,
  $81 B-C, 0 2 PICK X3-RR3
  R> B-REL-DISP B-D, DROP ;

\ reg <- [va]
: I3-LDA (: reg:int va:any -- )
  PIE-MODE @ 0= IF X3-LOAD-ABS EXIT THEN
  OVER SWAP X3-ADDR DUP 0 X3-LOAD ;

\ [va] <- src (tmp is clobbered in --pie builds)
: I3-STA (: src:int va:any tmp:int -- )
  PIE-MODE @ 0= IF DROP X3-STORE-ABS EXIT THEN
  >R R@ SWAP X3-ADDR R> 0 X3-STORE ;

\ dword [va] <- imm (tmp is clobbered in --pie builds)
: I3-STI (: va:any imm:any tmp:int -- )
  PIE-MODE @ 0= IF DROP SWAP $C7 B-C, 0 SWAP X3-ABS B-D, EXIT THEN
  ROT OVER SWAP X3-ADDR
  $C7 B-C, 0 SWAP 0 X3-MEM B-D, ;

\ Push an address literal onto the (canonical) data stack.
: X3-LIT-ADDR (: va:any -- )
  PIE-MODE @ 0= IF X3-LIT EXIT THEN
  X3-PUSH-TOS I3-EBX SWAP X3-ADDR ;

\ Forward 32-bit branches for the runtime code.
: X3-JMP>     (: -- patch:addr ) $E9 B-C, B-HERE B-VADDR 0 B-D, ;
: X3-RESOLVE  (: patch:addr -- ) B-HERE B-VADDR X3-PATCH-REL32 ;

: X3-JCC-FWD8  (: cc:int -- patch:addr ) B-C, B-HERE B-VADDR 0 B-C, ;
: X3-PATCH8    (: patch:addr -- ) B-HERE B-VADDR OVER - 1- SWAP B-V>H C! ;
: X3-JCC-FWD32 (: cc:int -- patch:addr ) $0F B-C, B-C, B-HERE B-VADDR 0 B-D, ;
: X3-JCC-BACK32 (: cc:int dst-va:addr -- ) SWAP $0F B-C, B-C, X3-REL, ;

\ Fold 32-bit LSHIFT/RSHIFT counts >= 32 to zero (x86 masks counts to 5 bits).
\ cmp ecx, 32 ; sbb eax, eax ; and dst, eax
: X3-SHIFT-CLAMP (: dst:int -- )
  $83 B-C, $F9 B-C, 32 B-C,
  $19 B-C, $C0 B-C,
  4 SWAP I3-EAX X3-ALU-RR ;

\ x / 2^k rounding toward zero (dst <- dst / 2^k)
: X3-SAR-DIV (: dst:int k:int -- )
  >R
  I3-EAX OVER X3-MOV-RR
  R@ 1 = IF
    5 I3-EAX 31 X3-SHIFT-RI
    0 OVER I3-EAX X3-ALU-RR
    7 SWAP 1 X3-SHIFT-RI R> DROP EXIT
  THEN
  7 I3-EAX 31 X3-SHIFT-RI
  5 I3-EAX 32 R@ - X3-SHIFT-RI
  0 OVER I3-EAX X3-ALU-RR
  7 SWAP R> X3-SHIFT-RI ;

: X3-EMIT-NULL-CHK (: reg:int -- )
  B-TRAP-NULL @ 0= IF DROP EXIT THEN
  $81 B-C, 7 SWAP X3-RR3 4096 B-D,
  $73 B-C, 5 B-C,
  B-TRAP-NULL @ X3-CALL-VADDR ;

: X3-EMIT-DIV0-CHK (: reg:int -- )
  B-TRAP-DIV0 @ 0= IF DROP EXIT THEN
  X3-TEST-RR
  $75 B-C, 5 B-C,
  B-TRAP-DIV0 @ X3-CALL-VADDR ;

\ ================================================================
\ Register Stack Cache (EBX, EDI, EDX)
\ ================================================================
\ Entry kinds: 0 = value held in register VAL, 1 = immediate VAL.
\ Canonical state (block boundaries, calls): one entry, EBX.

16 CONSTANT S3-MAX
CREATE S3-KIND S3-MAX CELLS ALLOT
CREATE S3-VAL  S3-MAX CELLS ALLOT
VARIABLE S3-SP
VARIABLE S3-PIN1
VARIABLE S3-PIN2

: S3-C* (: n:int -- bytes:int ) 2 LSHIFT ;

: S3-INIT-CANON (: -- )
  1 S3-SP ! 0 S3-KIND ! I3-EBX S3-VAL !
  -1 S3-PIN1 ! -1 S3-PIN2 ! ;

: S3-K@ (: i:int -- k:int ) CELLS S3-KIND + @ ;
: S3-V@ (: i:int -- v:any ) CELLS S3-VAL + @ ;
: S3-K! (: k:int i:int -- ) CELLS S3-KIND + ! ;
: S3-V! (: v:any i:int -- ) CELLS S3-VAL + ! ;

: S3-REG-AT (: i:int -- reg:int )
  DUP S3-K@ 0= IF S3-V@ ELSE DROP -1 THEN ;

: S3-REG-USES (: reg:int -- cnt:int )
  0 SWAP
  S3-SP @ 0 ?DO
    I S3-REG-AT OVER = IF SWAP 1+ SWAP THEN
  LOOP DROP ;

\ mov dword [ebp+disp], imm32
: S3-STORE-IMM-EBP (: disp:int imm:any -- )
  $C7 B-C, SWAP 0 I3-EBP ROT X3-MEM B-D, ;

: S3-SPILL-BOTTOM (: -- )
  4 X3-SUB-EBP
  0 S3-K@ 0= IF
    0 0 S3-V@ X3-STORE-EBP
  ELSE
    0 0 S3-V@ S3-STORE-IMM-EBP
  THEN
  -1 S3-SP +!
  S3-SP @ 0 ?DO
    I 1+ S3-K@ I S3-K!
    I 1+ S3-V@ I S3-V!
  LOOP ;

3 CONSTANT S3-NREGS
: S3-REG-POOL (: idx:int -- reg:int )
  CASE
    0 OF I3-EBX ENDOF
    1 OF I3-EDI ENDOF
    2 OF I3-EDX ENDOF
    I3-EBX SWAP
  ENDCASE ;

: S3-FREE-REG? (: -- reg:int true | false )
  S3-NREGS 0 ?DO
    I S3-REG-POOL
    DUP S3-PIN1 @ <> OVER S3-PIN2 @ <> AND IF
      DUP S3-REG-USES 0= IF TRUE UNLOOP EXIT THEN
    THEN DROP
  LOOP FALSE ;

: S3-ALLOC-REG (: -- reg:int )
  BEGIN
    S3-FREE-REG? IF EXIT THEN
    S3-SP @ 0= IF I3-EBX EXIT THEN
    S3-SPILL-BOTTOM
  AGAIN ;

: S3-PUSH (: kind:int val:any -- )
  OVER 0<> IF B-OPT-WRAP THEN
  S3-SP @ S3-MAX >= IF S3-SPILL-BOTTOM THEN
  S3-SP @ S3-V!
  S3-SP @ S3-K!
  1 S3-SP +! ;

: S3-PUSH-IMM (: v:any -- ) 1 SWAP S3-PUSH ;
: S3-PUSH-REG (: r:int -- ) 0 SWAP S3-PUSH ;

: S3-POP (: -- kind:int val:any )
  -1 S3-SP +!
  S3-SP @ S3-K@
  S3-SP @ S3-V@ ;

VARIABLE S3E-NEED
VARIABLE S3E-I
: S3-ENSURE (: n:int -- )
  DUP S3-SP @ <= IF DROP EXIT THEN
  S3-SP @ - S3E-NEED !
  S3-SP @ 0> IF
    S3-SP @ 1- BEGIN DUP 0>= WHILE
      DUP S3-K@ OVER S3E-NEED @ + S3-K!
      DUP S3-V@ OVER S3E-NEED @ + S3-V!
      1-
    REPEAT DROP
  THEN
  S3E-NEED @ 0 ?DO 1 I S3-K! LOOP
  S3E-NEED @ S3-SP +!
  -1 S3-PIN1 ! -1 S3-PIN2 !
  S3E-NEED @ 1- S3E-I !
  BEGIN S3E-I @ 0>= WHILE
    S3-ALLOC-REG
    DUP S3E-NEED @ S3E-I @ - 1- S3-C* X3-LOAD-EBP
    0 S3E-I @ S3-K!
    S3E-I @ S3-V!
    -1 S3E-I +!
  REPEAT
  S3E-NEED @ S3-C* X3-ADD-EBP ;

: S3-FLUSH (: -- )
  S3-SP @ 0= IF
    I3-EBX 0 X3-LOAD-EBP
    4 X3-ADD-EBP
    S3-INIT-CANON EXIT
  THEN
  S3-SP @ 1 = IF
    0 S3-K@ 0= IF
      I3-EBX 0 S3-V@ X3-MOV-RR
    ELSE
      I3-EBX 0 S3-V@ X3-MOV-RI
    THEN
    S3-INIT-CANON EXIT
  THEN
  S3-SP @ 1- S3-C* X3-SUB-EBP
  S3-SP @ 1- 0 ?DO
    S3-SP @ 2 - I -
    DUP S3-K@ 0= IF
      I S3-C* SWAP S3-V@ X3-STORE-EBP
    ELSE
      I S3-C* SWAP S3-V@ S3-STORE-IMM-EBP
    THEN
  LOOP
  S3-SP @ 1- DUP S3-K@ 0= IF
    S3-V@ I3-EBX SWAP X3-MOV-RR
  ELSE
    S3-V@ I3-EBX SWAP X3-MOV-RI
  THEN
  S3-INIT-CANON ;

: S3-POP-TO-REG (: dst:int -- )
  S3-SP @ 0= IF
    0 X3-LOAD-EBP 4 X3-ADD-EBP EXIT
  THEN
  S3-POP SWAP 0= IF X3-MOV-RR ELSE X3-MOV-RI THEN ;

\ Return a register holding (k,v) that may be overwritten.
: S3-WRITE-REG (: k:int v:any -- dst:int )
  SWAP 0= IF
    DUP S3-REG-USES 0= IF EXIT THEN
    DUP S3-PIN1 ! S3-ALLOC-REG -1 S3-PIN1 !
    DUP ROT X3-MOV-RR EXIT
  THEN
  S3-ALLOC-REG DUP ROT X3-MOV-RI ;

: S3-DUP (: -- )
  1 S3-ENSURE
  S3-SP @ 1- S3-K@
  S3-SP @ 1- S3-V@
  S3-PUSH ;

: S3-DROP (: -- )
  S3-SP @ 0> IF -1 S3-SP +! ELSE 4 X3-ADD-EBP THEN ;

: S3-2DROP (: -- )
  S3-SP @ 2 >= IF -2 S3-SP +! EXIT THEN
  2 S3-SP @ - S3-C* X3-ADD-EBP 0 S3-SP ! ;

: S3-NIP (: -- )
  S3-SP @ 2 >= IF
    S3-SP @ 1- S3-K@ S3-SP @ 2 - S3-K!
    S3-SP @ 1- S3-V@ S3-SP @ 2 - S3-V!
    -1 S3-SP +! EXIT
  THEN
  1 S3-ENSURE 4 X3-ADD-EBP ;

: S3-SWAP (: -- )
  2 S3-ENSURE
  S3-SP @ 2 - S3-K@  S3-SP @ 1- S3-K@  S3-SP @ 2 - S3-K!  S3-SP @ 1- S3-K!
  S3-SP @ 2 - S3-V@  S3-SP @ 1- S3-V@  S3-SP @ 2 - S3-V!  S3-SP @ 1- S3-V! ;

: S3-OVER (: -- )
  2 S3-ENSURE
  S3-SP @ 2 - S3-K@
  S3-SP @ 2 - S3-V@
  S3-PUSH ;

: S3-TUCK (: -- ) S3-SWAP S3-OVER ;

: S3-ROT (: -- )
  3 S3-ENSURE
  S3-SP @ 3 - S3-K@ >R
  S3-SP @ 2 - S3-K@ S3-SP @ 3 - S3-K!
  S3-SP @ 1- S3-K@ S3-SP @ 2 - S3-K!
  R> S3-SP @ 1- S3-K!
  S3-SP @ 3 - S3-V@ >R
  S3-SP @ 2 - S3-V@ S3-SP @ 3 - S3-V!
  S3-SP @ 1- S3-V@ S3-SP @ 2 - S3-V!
  R> S3-SP @ 1- S3-V! ;

: S3-MROT (: -- ) S3-ROT S3-ROT ;

: S3-2DUP (: -- ) 2 S3-ENSURE S3-OVER S3-OVER ;

: S3-BOOL>INT (: f:bool -- n:int ) IF -1 ELSE 0 THEN ;

VARIABLE S3U-K
VARIABLE S3U-V
: S3-UNARY (: ukind:int -- )
  1 S3-ENSURE
  S3-POP S3U-V ! S3U-K !
  S3U-K @ 0<> IF
    S3U-V @ SWAP CASE
      0  OF 1+ ENDOF
      1  OF 1- ENDOF
      2  OF 2* ENDOF
      3  OF 2/ ENDOF
      4  OF NEGATE ENDOF
      5  OF INVERT ENDOF
      6  OF 2 LSHIFT ENDOF
      7  OF 4 + ENDOF
      8  OF 1+ ENDOF
      9  OF 0=  S3-BOOL>INT ENDOF
      10 OF 0<> S3-BOOL>INT ENDOF
      11 OF 0<  S3-BOOL>INT ENDOF
      12 OF 0>  S3-BOOL>INT ENDOF
      NIP 0 SWAP
    ENDCASE
    B-OPT-WRAP S3-PUSH-IMM EXIT
  THEN
  DUP 9 >= OVER 11 <> AND IF
    S3U-V @ S3-REG-USES 0= IF S3U-V @ ELSE
      S3U-V @ S3-PIN1 ! S3-ALLOC-REG -1 S3-PIN1 !
    THEN
    S3U-V @ X3-TEST-RR
    SWAP CASE
      9  OF $94 ENDOF
      10 OF $95 ENDOF
      12 OF $9F ENDOF
      $94 SWAP
    ENDCASE
    OVER X3-SETCC-R
    S3-PUSH-REG EXIT
  THEN
  S3U-K @ S3U-V @ S3-WRITE-REG SWAP
  CASE
    0  OF DUP X3-INC-R ENDOF
    1  OF DUP X3-DEC-R ENDOF
    2  OF 4 OVER 1 X3-SHIFT-RI ENDOF
    3  OF 7 OVER 1 X3-SHIFT-RI ENDOF
    4  OF 3 OVER X3-UNARY-R ENDOF
    5  OF 2 OVER X3-UNARY-R ENDOF
    6  OF 4 OVER 2 X3-SHIFT-RI ENDOF
    7  OF 0 OVER 4 X3-ALU-RI ENDOF
    8  OF DUP X3-INC-R ENDOF
    11 OF 7 OVER 31 X3-SHIFT-RI ENDOF
  ENDCASE
  S3-PUSH-REG ;

: S3-CMP-CC (: bkind:int -- cc:int )
  CASE
    10 OF $94 ENDOF
    11 OF $95 ENDOF
    12 OF $9C ENDOF
    13 OF $9F ENDOF
    14 OF $9E ENDOF
    15 OF $9D ENDOF
    16 OF $92 ENDOF
    17 OF $97 ENDOF
    $94 SWAP
  ENDCASE ;

: S3-FLIP-CMP (: bkind:int -- bkind':int )
  CASE
    12 OF 13 ENDOF
    13 OF 12 ENDOF
    14 OF 15 ENDOF
    15 OF 14 ENDOF
    16 OF 17 ENDOF
    17 OF 16 ENDOF
    DUP
  ENDCASE ;

: S3-COMM-CMP? (: bkind:int -- flag:bool )
  DUP 0= OVER 2 = OR OVER 3 = OR OVER 4 = OR OVER 5 = OR
  OVER 10 >= ROT 17 <= AND OR ;

VARIABLE S3B-OP
VARIABLE S3B-K1
VARIABLE S3B-V1
VARIABLE S3B-K2
VARIABLE S3B-V2
VARIABLE S3B-DST

: S3-PIN-OPS (: -- )
  S3B-K1 @ 0= IF S3B-V1 @ ELSE -1 THEN S3-PIN1 !
  S3B-K2 @ 0= IF S3B-V2 @ ELSE -1 THEN S3-PIN2 ! ;

: S3-UNPIN (: -- ) -1 S3-PIN1 ! -1 S3-PIN2 ! ;

\ Address literal: an immediate in absolute builds, a PC-relative register in --pie.
: S3-PUSH-ADDR (: va:any -- )
  PIE-MODE @ 0= IF S3-PUSH-IMM EXIT THEN
  S3-UNPIN S3-ALLOC-REG DUP ROT X3-ADDR S3-PUSH-REG ;

: S3-MOV-V1 (: dst:int -- )
  S3B-K1 @ 0= IF S3B-V1 @ X3-MOV-RR ELSE S3B-V1 @ X3-MOV-RI THEN ;

: S3-ALLOC-DST-BIN (: -- dst:int )
  S3B-K1 @ 0= IF
    S3B-V1 @ S3-REG-USES 0= IF S3B-V1 @ EXIT THEN
  THEN
  S3-PIN-OPS S3-ALLOC-REG S3-UNPIN
  DUP S3-MOV-V1 ;

: S3-ALLOC-CMP-DST (: -- dst:int )
  S3B-K1 @ 0= IF
    S3B-V1 @ S3-REG-USES 0= IF S3B-V1 @ EXIT THEN
  THEN
  S3-PIN-OPS S3-ALLOC-REG S3-UNPIN ;

: S3-SWAP-OPS (: -- )
  S3B-K1 @ S3B-K2 @ S3B-K1 ! S3B-K2 !
  S3B-V1 @ S3B-V2 @ S3B-V1 ! S3B-V2 !
  S3B-OP @ S3-FLIP-CMP S3B-OP ! ;

: S3-FOLD-BIN (: a:any b:any op:int -- r:any )
  CASE
    0  OF + B-OPT-WRAP ENDOF
    1  OF - B-OPT-WRAP ENDOF
    2  OF * B-OPT-WRAP ENDOF
    3  OF AND B-OPT-WRAP ENDOF
    4  OF OR B-OPT-WRAP ENDOF
    5  OF XOR B-OPT-WRAP ENDOF
    6  OF B-OPT-LSHIFT ENDOF
    7  OF B-OPT-RSHIFT ENDOF
    10 OF =  S3-BOOL>INT ENDOF
    11 OF <> S3-BOOL>INT ENDOF
    12 OF <  S3-BOOL>INT ENDOF
    13 OF >  S3-BOOL>INT ENDOF
    14 OF <= S3-BOOL>INT ENDOF
    15 OF >= S3-BOOL>INT ENDOF
    16 OF B-OPT-U< S3-BOOL>INT ENDOF
    17 OF B-OPT-U> S3-BOOL>INT ENDOF
    NIP NIP 0 SWAP
  ENDCASE ;

: S3-BINOP (: bkind:int -- )
  S3B-OP !
  2 S3-ENSURE
  S3-POP S3B-V2 ! S3B-K2 !
  S3-POP S3B-V1 ! S3B-K1 !
  S3B-K1 @ 0<> S3B-K2 @ 0<> AND IF
    S3B-V1 @ S3B-V2 @ S3B-OP @ S3-FOLD-BIN S3-PUSH-IMM EXIT
  THEN
  S3B-K1 @ 0<> S3B-K2 @ 0= AND IF
    S3B-OP @ S3-COMM-CMP? IF
      S3-SWAP-OPS
    ELSE S3B-OP @ 1 = S3B-V1 @ 0= AND IF
      S3B-K2 @ S3B-V2 @ S3-WRITE-REG
      3 OVER X3-UNARY-R S3-PUSH-REG EXIT
    THEN THEN
  THEN
  S3B-K1 @ 0= S3B-K2 @ 0= AND IF
    S3B-OP @ S3-COMM-CMP? IF
      S3B-V1 @ S3-REG-USES 0> S3B-V2 @ S3-REG-USES 0= AND IF
        S3-SWAP-OPS
      THEN
    THEN
  THEN
  S3B-K2 @ 0<> IF
    S3B-OP @ 2 = S3B-V2 @ 0= AND IF 0 S3-PUSH-IMM EXIT THEN
    S3B-OP @ 3 = S3B-V2 @ 0= AND IF 0 S3-PUSH-IMM EXIT THEN
    S3B-OP @ 6 = S3B-OP @ 7 = OR IF
      S3B-V2 @ DUP 0< SWAP 32 >= OR IF 0 S3-PUSH-IMM EXIT THEN
    THEN
    S3B-OP @ 0= S3B-OP @ 1 = OR S3B-OP @ 4 = OR S3B-OP @ 5 = OR
    S3B-OP @ 6 = OR S3B-OP @ 7 = OR S3B-V2 @ 0= AND IF
      S3B-K1 @ S3B-V1 @ S3-PUSH EXIT
    THEN
    S3B-OP @ 2 = S3B-V2 @ 1 = AND IF S3B-K1 @ S3B-V1 @ S3-PUSH EXIT THEN
    S3B-OP @ 3 = S3B-V2 @ -1 = AND IF S3B-K1 @ S3B-V1 @ S3-PUSH EXIT THEN
    S3B-OP @ 2 = IF
      S3B-V2 @ POW2-SHIFT? IF
        >R S3B-K1 @ S3B-V1 @ S3-WRITE-REG
        DUP 4 SWAP R> X3-SHIFT-RI S3-PUSH-REG EXIT
      THEN
    THEN
    S3B-OP @ 6 = IF
      S3B-K1 @ S3B-V1 @ S3-WRITE-REG
      4 OVER S3B-V2 @ X3-SHIFT-RI S3-PUSH-REG EXIT
    THEN
    S3B-OP @ 7 = IF
      S3B-K1 @ S3B-V1 @ S3-WRITE-REG
      5 OVER S3B-V2 @ X3-SHIFT-RI S3-PUSH-REG EXIT
    THEN
    S3B-OP @ 10 >= IF
      S3-ALLOC-CMP-DST S3B-DST !
      7 S3B-V1 @ S3B-V2 @ X3-ALU-RI
      S3B-OP @ S3-CMP-CC S3B-DST @ X3-SETCC-R
      S3B-DST @ S3-PUSH-REG EXIT
    THEN
    S3-ALLOC-DST-BIN S3B-DST !
    S3B-OP @ CASE
      0 OF 0 S3B-DST @ S3B-V2 @ X3-ALU-RI ENDOF
      1 OF 5 S3B-DST @ S3B-V2 @ X3-ALU-RI ENDOF
      2 OF S3B-DST @ S3B-V2 @ X3-IMUL-RI ENDOF
      3 OF 4 S3B-DST @ S3B-V2 @ X3-ALU-RI ENDOF
      4 OF 1 S3B-DST @ S3B-V2 @ X3-ALU-RI ENDOF
      5 OF 6 S3B-DST @ S3B-V2 @ X3-ALU-RI ENDOF
    ENDCASE
    S3B-DST @ S3-PUSH-REG EXIT
  THEN
  S3B-OP @ 10 >= IF
    S3-ALLOC-CMP-DST S3B-DST !
    S3B-K1 @ 0<> IF
      I3-EAX S3B-V1 @ X3-MOV-RI
      7 I3-EAX S3B-V2 @ X3-ALU-RR
    ELSE
      7 S3B-V1 @ S3B-V2 @ X3-ALU-RR
    THEN
    S3B-OP @ S3-CMP-CC S3B-DST @ X3-SETCC-R
    S3B-DST @ S3-PUSH-REG EXIT
  THEN
  S3B-OP @ 6 = S3B-OP @ 7 = OR IF
    S3-PIN-OPS
    S3B-K1 @ 0= S3B-V1 @ S3-REG-USES 0= AND IF
      S3B-V1 @
    ELSE
      S3-ALLOC-REG DUP S3-MOV-V1
    THEN
    S3-UNPIN
    I3-ECX S3B-V2 @ X3-MOV-RR
    S3B-OP @ 6 = IF 4 ELSE 5 THEN OVER X3-SHIFT-RCL
    DUP X3-SHIFT-CLAMP
    S3-PUSH-REG EXIT
  THEN
  S3-ALLOC-DST-BIN S3B-DST !
  S3B-OP @ CASE
    0 OF 0 S3B-DST @ S3B-V2 @ X3-ALU-RR ENDOF
    1 OF 5 S3B-DST @ S3B-V2 @ X3-ALU-RR ENDOF
    2 OF S3B-DST @ S3B-V2 @ X3-IMUL-RR ENDOF
    3 OF 4 S3B-DST @ S3B-V2 @ X3-ALU-RR ENDOF
    4 OF 1 S3B-DST @ S3B-V2 @ X3-ALU-RR ENDOF
    5 OF 6 S3B-DST @ S3B-V2 @ X3-ALU-RR ENDOF
  ENDCASE
  S3B-DST @ S3-PUSH-REG ;

\ Load from [reg] (or from an absolute address when it is a literal).
\ Fetches and stores take the access size in bytes: 1, 2 or 4. Narrow
\ fetches zero-extend (movzx).
: S3-LOAD-OP, (: size:int -- )
  DUP 1 = IF DROP $0F B-C, $B6 B-C, EXIT THEN
  2 = IF $0F B-C, $B7 B-C, ELSE $8B B-C, THEN ;

: S3-FETCH (: size:int -- )
  >R 1 S3-ENSURE
  S3-POP
  OVER 0<> CUR-WORD-SAFE-CHK @ 0= AND IF
    NIP S3-UNPIN S3-ALLOC-REG SWAP
    R> S3-LOAD-OP,
    OVER SWAP X3-ABS
    S3-PUSH-REG EXIT
  THEN
  S3-WRITE-REG
  CUR-WORD-SAFE-CHK @ 0<> IF DUP X3-EMIT-NULL-CHK THEN
  R> S3-LOAD-OP,
  DUP 0 SWAP DUP X3-MODRM
  S3-PUSH-REG ;

VARIABLE S3S-A
VARIABLE S3S-ABS
: S3-ADDR, (: reg:int -- )
  S3S-ABS @ IF S3S-A @ X3-ABS ELSE 0 SWAP S3S-A @ X3-MODRM THEN ;

VARIABLE S3S-SZ
: S3-STORE (: size:int -- )
  DUP S3S-SZ ! 1 = >R 2 S3-ENSURE
  0 S3S-ABS !
  S3-POP SWAP 0= IF
    S3S-A !
  ELSE
    CUR-WORD-SAFE-CHK @ 0<> IF
      I3-EAX SWAP X3-MOV-RI I3-EAX S3S-A !
    ELSE
      S3S-A ! 1 S3S-ABS !
    THEN
  THEN
  CUR-WORD-SAFE-CHK @ 0<> IF S3S-A @ X3-EMIT-NULL-CHK THEN
  S3-POP
  R> IF
    SWAP 0= IF
      I3-ECX SWAP X3-MOV-RR
      $88 B-C, I3-ECX S3-ADDR,
    ELSE
      $C6 B-C, 0 S3-ADDR, 255 AND B-C,
    THEN
  ELSE
    S3S-SZ @ 2 = IF $66 B-C, THEN
    SWAP 0= IF
      $89 B-C, S3-ADDR,
    ELSE
      $C7 B-C, 0 S3-ADDR, S3S-SZ @ 2 = IF B-W, ELSE B-D, THEN
    THEN
  THEN ;

: S3-TOR (: -- )
  1 S3-ENSURE
  4 X3-RSUB
  S3-POP SWAP 0= IF
    I3-ESI 0 X3-STORE
  ELSE
    $C7 B-C, $46 B-C, 0 B-C, B-D,
  THEN ;

: S3-RLOAD (: disp:int -- )
  S3-UNPIN
  S3-ALLOC-REG
  DUP ROT I3-ESI SWAP X3-LOAD
  S3-PUSH-REG ;

: S3-RFROM (: -- ) 0 S3-RLOAD 4 X3-RADD ;

: S3-DIV-POW2? (: -- flag:bool )
  S3-SP @ 0= IF FALSE EXIT THEN
  S3-SP @ 1- S3-K@ 0= IF FALSE EXIT THEN
  S3-SP @ 1- S3-V@ POW2-SHIFT? 0= IF FALSE EXIT THEN
  -1 S3-SP +!
  >R
  1 S3-ENSURE
  S3-POP S3-WRITE-REG
  DUP R> X3-SAR-DIV
  S3-PUSH-REG TRUE ;

: S3-EMIT-INLINE? (: na:addr nu:int -- flag:bool )
  2DUP S" +"      ISTR= IF 2DROP 0 S3-BINOP TRUE EXIT THEN
  2DUP S" -"      ISTR= IF 2DROP 1 S3-BINOP TRUE EXIT THEN
  2DUP S" *"      ISTR= IF 2DROP 2 S3-BINOP TRUE EXIT THEN
  2DUP S" AND"    ISTR= IF 2DROP 3 S3-BINOP TRUE EXIT THEN
  2DUP S" OR"     ISTR= IF 2DROP 4 S3-BINOP TRUE EXIT THEN
  2DUP S" XOR"    ISTR= IF 2DROP 5 S3-BINOP TRUE EXIT THEN
  2DUP S" LSHIFT" ISTR= IF 2DROP 6 S3-BINOP TRUE EXIT THEN
  2DUP S" RSHIFT" ISTR= IF 2DROP 7 S3-BINOP TRUE EXIT THEN
  2DUP S" ="      ISTR= IF 2DROP 10 S3-BINOP TRUE EXIT THEN
  2DUP S" <>"     ISTR= IF 2DROP 11 S3-BINOP TRUE EXIT THEN
  2DUP S" <"      ISTR= IF 2DROP 12 S3-BINOP TRUE EXIT THEN
  2DUP S" >"      ISTR= IF 2DROP 13 S3-BINOP TRUE EXIT THEN
  2DUP S" <="     ISTR= IF 2DROP 14 S3-BINOP TRUE EXIT THEN
  2DUP S" >="     ISTR= IF 2DROP 15 S3-BINOP TRUE EXIT THEN
  2DUP S" U<"     ISTR= IF 2DROP 16 S3-BINOP TRUE EXIT THEN
  2DUP S" U>"     ISTR= IF 2DROP 17 S3-BINOP TRUE EXIT THEN
  2DUP S" /"      ISTR= IF 2DROP S3-DIV-POW2? EXIT THEN
  2DUP S" 1+"     ISTR= IF 2DROP 0 S3-UNARY TRUE EXIT THEN
  2DUP S" 1-"     ISTR= IF 2DROP 1 S3-UNARY TRUE EXIT THEN
  2DUP S" 2*"     ISTR= IF 2DROP 2 S3-UNARY TRUE EXIT THEN
  2DUP S" 2/"     ISTR= IF 2DROP 3 S3-UNARY TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP 4 S3-UNARY TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP 5 S3-UNARY TRUE EXIT THEN
  2DUP S" CELLS"  ISTR= IF 2DROP 6 S3-UNARY TRUE EXIT THEN
  2DUP S" CELL+"  ISTR= IF 2DROP 7 S3-UNARY TRUE EXIT THEN
  2DUP S" CHAR+"  ISTR= IF 2DROP 8 S3-UNARY TRUE EXIT THEN
  2DUP S" CHARS"  ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" 0="     ISTR= IF 2DROP 9 S3-UNARY TRUE EXIT THEN
  2DUP S" 0<>"    ISTR= IF 2DROP 10 S3-UNARY TRUE EXIT THEN
  2DUP S" 0<"     ISTR= IF 2DROP 11 S3-UNARY TRUE EXIT THEN
  2DUP S" 0>"     ISTR= IF 2DROP 12 S3-UNARY TRUE EXIT THEN
  2DUP S" DUP"    ISTR= IF 2DROP S3-DUP TRUE EXIT THEN
  2DUP S" DROP"   ISTR= IF 2DROP S3-DROP TRUE EXIT THEN
  2DUP S" 2DROP"  ISTR= IF 2DROP S3-2DROP TRUE EXIT THEN
  2DUP S" NIP"    ISTR= IF 2DROP S3-NIP TRUE EXIT THEN
  2DUP S" SWAP"   ISTR= IF 2DROP S3-SWAP TRUE EXIT THEN
  2DUP S" OVER"   ISTR= IF 2DROP S3-OVER TRUE EXIT THEN
  2DUP S" TUCK"   ISTR= IF 2DROP S3-TUCK TRUE EXIT THEN
  2DUP S" ROT"    ISTR= IF 2DROP S3-ROT TRUE EXIT THEN
  2DUP S" -ROT"   ISTR= IF 2DROP S3-MROT TRUE EXIT THEN
  2DUP S" 2DUP"   ISTR= IF 2DROP S3-2DUP TRUE EXIT THEN
  2DUP S" @"      ISTR= IF 2DROP 4 S3-FETCH TRUE EXIT THEN
  2DUP S" C@"     ISTR= IF 2DROP 1 S3-FETCH TRUE EXIT THEN
  2DUP S" W@"     ISTR= IF 2DROP 2 S3-FETCH TRUE EXIT THEN
  2DUP S" L@"     ISTR= IF 2DROP 4 S3-FETCH TRUE EXIT THEN
  2DUP S" !"      ISTR= IF 2DROP 4 S3-STORE TRUE EXIT THEN
  2DUP S" C!"     ISTR= IF 2DROP 1 S3-STORE TRUE EXIT THEN
  2DUP S" W!"     ISTR= IF 2DROP 2 S3-STORE TRUE EXIT THEN
  2DUP S" L!"     ISTR= IF 2DROP 4 S3-STORE TRUE EXIT THEN
  2DUP S" >R"     ISTR= IF 2DROP S3-TOR TRUE EXIT THEN
  2DUP S" R>"     ISTR= IF 2DROP S3-RFROM TRUE EXIT THEN
  2DUP S" R@"     ISTR= IF 2DROP 0 S3-RLOAD TRUE EXIT THEN
  2DUP S" I"      ISTR= IF 2DROP 0 S3-RLOAD TRUE EXIT THEN
  2DUP S" J"      ISTR= IF 2DROP 8 S3-RLOAD TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP 8 X3-RADD TRUE EXIT THEN
  2DROP FALSE ;

\ ================================================================
\ IR -> IA-32 Compiler
\ ================================================================

CREATE S3-CF 256 CELLS ALLOT
VARIABLE S3-CFSP
: S3-CF-PUSH (: x:any -- ) S3-CF S3-CFSP @ CELLS + ! 1 S3-CFSP +! ;
: S3-CF-POP  (: -- x:any ) -1 S3-CFSP +! S3-CF S3-CFSP @ CELLS + @ ;

CREATE S3-LV 64 CELLS ALLOT
VARIABLE S3-LVSP
: S3-LV-PUSH (: patch:addr -- ) S3-LV S3-LVSP @ CELLS + ! 1 S3-LVSP +! ;

: S3-PATCH-LEAVES (: base:int -- )
  >R
  BEGIN S3-LVSP @ R@ > WHILE
    -1 S3-LVSP +!
    S3-LV S3-LVSP @ CELLS + @ B-HERE B-VADDR X3-PATCH-REL32
  REPEAT R> DROP ;

\ Pop TOS into EAX, flush, test eax,eax ; jz rel32 (forward)
: I3-EMIT-JZ0 (: -- patch:addr )
  I3-EAX S3-POP-TO-REG
  S3-FLUSH
  I3-EAX X3-TEST-RR
  $84 X3-JCC-FWD32 ;

\ sub esi,8 ; mov [esi+4],eax (limit) ; mov [esi],ecx (index)
: I3-EMIT-DO-FRAME (: -- )
  8 X3-RSUB
  I3-EAX I3-ESI 4 X3-STORE
  I3-ECX I3-ESI 0 X3-STORE ;

: I3-XT@ (: hdr:addr -- xt:addr ) B-V>H HDR-XT B-TH@ ;

: I386-COMPILE-IR-IMPL (: ir:addr len:int wva:addr -- xt:addr clen:int )
  B-PREP-SAFE-CHK
  OPT-COPY OPT-SIMPLIFY
  0 S3-CFSP ! 0 S3-LVSP !
  S3-INIT-CANON
  B-HERE B-VADDR DUP CUR-CODE-START ! >R
  FALSE >R

  0 BEGIN DUP OPT-LEN @ < WHILE
    DUP OPT-IR@ >R
    R@ IR-OP + @
    DUP OP-NOP <> OVER OP-ASSERT <> AND OVER OP-INV <> AND OVER OP-VAR <> AND IF
      B-HERE B-VADDR R@ IR-LOC + @ DBG-REC-LOC
    THEN
    CASE
      OP-NOP    OF R> DROP 1+ ENDOF
      OP-ASSERT OF R> DROP 1+ ENDOF
      OP-INV    OF R> DROP 1+ ENDOF
      OP-VAR    OF R> DROP 1+ ENDOF

      OP-LIT OF
        R@ IR-ARG2 + @ 0<> IF
          R> IR-ARG1 + @ S3-PUSH-ADDR
        ELSE
          R> IR-ARG1 + @ S3-PUSH-IMM
        THEN
        1+
      ENDOF

      OP-SLIT OF
        R@ IR-ARG1 + @ S3-PUSH-ADDR
        R> IR-ARG2 + @ S3-PUSH-IMM
        1+
      ENDOF

      OP-DOTS OF
        S3-FLUSH
        R@ IR-ARG1 + @ X3-LIT-ADDR
        R> IR-ARG2 + @ X3-LIT
        CUR-DOTS-HDR @ ?DUP IF I3-XT@ X3-CALL-VADDR THEN
        1+
      ENDOF

      OP-CALL OF
        S3-SP @ 1 = IF
          0 S3-K@ 0= 0 S3-V@ I3-EBX = AND IF
            DUP 1+ OPT-LEN @ < IF
              DUP S" OVER" CALL-NAME? OVER 1+ S" +" CALL-NAME? AND IF
                $03 B-C, $5D B-C, 0 B-C, 2 + FALSE
              ELSE TRUE THEN
            ELSE TRUE THEN
          ELSE TRUE THEN
        ELSE TRUE THEN
        IF
          R@ IR-ARG1 + @ B-HDR-NAME S3-EMIT-INLINE? IF
            R> DROP 1+
          ELSE
            S3-FLUSH
            CUR-WORD-SAFE-CHK @ 0<> IF
              R@ IR-ARG1 + @ B-HDR-NAME B-DIV-NAME? IF
                I3-EBX X3-EMIT-DIV0-CHK
              THEN
            THEN
            DUP 1+ OPT-LEN @ < IF
              DUP 1+ OPT-IR@ IR-OP + @ OP-EXIT = IF
                R> IR-ARG1 + @ I3-XT@ X3-JMP-VADDR
                2 +
              ELSE
                R> IR-ARG1 + @ I3-XT@ X3-CALL-VADDR 1+
              THEN
            ELSE
              R> IR-ARG1 + @ I3-XT@ X3-JMP-VADDR
              R> DROP TRUE >R 1+
            THEN
          THEN
        ELSE
          R> DROP
        THEN
      ENDOF

      OP-RECURSE OF
        S3-FLUSH
        DUP 1+ OPT-LEN @ = IF
          R> DROP CUR-CODE-START @ X3-JMP-VADDR
          R> DROP TRUE >R 1+
        ELSE
          R> DROP CUR-CODE-START @ X3-CALL-VADDR 1+
        THEN
      ENDOF

      OP-EXIT OF
        R> DROP S3-FLUSH X3-RET 1+
      ENDOF

      OP-IF OF
        R> DROP
        I3-EMIT-JZ0 S3-CF-PUSH
        1+
      ENDOF

      OP-ELSE OF
        R> DROP
        S3-FLUSH
        $E9 B-C, B-HERE B-VADDR 0 B-D,
        S3-CF-POP B-HERE B-VADDR X3-PATCH-REL32
        S3-CF-PUSH
        1+
      ENDOF

      OP-THEN OF
        R> DROP
        S3-FLUSH
        S3-CF-POP B-HERE B-VADDR X3-PATCH-REL32
        1+
      ENDOF

      OP-BEGIN OF
        R> DROP
        S3-FLUSH
        B-HERE B-VADDR S3-CF-PUSH
        1+
      ENDOF

      OP-WHILE OF
        R> DROP
        I3-EMIT-JZ0
        S3-CF-POP SWAP S3-CF-PUSH S3-CF-PUSH
        1+
      ENDOF

      OP-REPEAT OF
        R> DROP
        S3-FLUSH
        S3-CF-POP X3-JMP-VADDR
        S3-CF-POP B-HERE B-VADDR X3-PATCH-REL32
        1+
      ENDOF

      OP-UNTIL OF
        R> DROP
        I3-EAX S3-POP-TO-REG
        S3-FLUSH
        I3-EAX X3-TEST-RR
        $84 S3-CF-POP X3-JCC-BACK32
        1+
      ENDOF

      OP-AGAIN OF
        R> DROP
        S3-FLUSH
        S3-CF-POP X3-JMP-VADDR
        1+
      ENDOF

      OP-DO OF
        R> DROP
        I3-ECX S3-POP-TO-REG
        I3-EAX S3-POP-TO-REG
        S3-FLUSH
        I3-EMIT-DO-FRAME
        B-HERE B-VADDR S3-CF-PUSH
        S3-LVSP @ S3-CF-PUSH
        1+
      ENDOF

      OP-QDO OF
        R> DROP
        S3-LVSP @ S3-CF-PUSH
        I3-ECX S3-POP-TO-REG
        I3-EAX S3-POP-TO-REG
        S3-FLUSH
        $39 B-C, $C8 B-C,
        $84 X3-JCC-FWD32 S3-LV-PUSH
        I3-EMIT-DO-FRAME
        B-HERE B-VADDR S3-CF-PUSH
        S3-CF-POP S3-CF-POP SWAP S3-CF-PUSH S3-CF-PUSH
        1+
      ENDOF

      OP-LEAVE OF
        R> DROP
        S3-FLUSH
        8 X3-RADD
        $E9 B-C, B-HERE B-VADDR S3-LV-PUSH 0 B-D,
        1+
      ENDOF

      OP-LOOP OF
        R> DROP
        S3-FLUSH
        S3-CF-POP >R
        S3-CF-POP
        $FF B-C, $46 B-C, 0 B-C,
        I3-EAX I3-ESI 0 X3-LOAD
        $3B B-C, $46 B-C, 4 B-C,
        $85 SWAP X3-JCC-BACK32
        8 X3-RADD
        R> S3-PATCH-LEAVES
        1+
      ENDOF

      OP-PLOOP OF
        R> DROP
        S3-CF-POP >R
        S3-CF-POP
        I3-ECX S3-POP-TO-REG
        S3-FLUSH
        I3-EAX I3-ESI 0 X3-LOAD
        $2B B-C, $46 B-C, 4 B-C,
        $0F B-C, $BA B-C, $F8 B-C, 31 B-C,
        $01 B-C, $4E B-C, 0 B-C,
        $01 B-C, $C8 B-C,
        $81 SWAP X3-JCC-BACK32
        8 X3-RADD
        R> S3-PATCH-LEAVES
        1+
      ENDOF

      OP-DOES OF
        S3-FLUSH
        X3-PUSH-TOS
        R> IR-ARG1 + @ I3-XT@
        PIE-MODE @ IF
          \ call $+5 ; pop ebx ; add ebx, body-code - pc
          $E8 B-C, 0 B-D, B-HERE B-VADDR
          $5B B-C, $81 B-C, $C3 B-C, B-HERE B-VADDR 0 B-D,
          ROT X3-CALL-VADDR X3-RET
          SWAP B-HERE B-VADDR SWAP - SWAP X3-PATCH32
        ELSE
          I3-EBX 0 X3-MOV-RI32 B-HERE B-VADDR 4 -
          SWAP X3-CALL-VADDR X3-RET
          B-HERE B-VADDR SWAP X3-PATCH32
        THEN
        S3-INIT-CANON
        1+
      ENDOF

      R> DROP 1+
    ENDCASE
  REPEAT DROP

  R> 0= IF S3-FLUSH X3-RET THEN
  0 CUR-WORD-SAFE-CHK !
  R> B-HERE B-VADDR OVER - ;

: I386-EMIT-DEFER-IMPL (: slot:addr -- xt:addr )
  B-HERE B-VADDR >R
  PIE-MODE @ IF
    I3-EAX SWAP X3-ADDR $FF B-C, $20 B-C,   \ jmp [eax]
  ELSE
    $FF B-C, 4 SWAP X3-ABS
  THEN
  R> ;

: I386-EMIT-CONST-IMPL (: val:any -- xt:addr )
  B-HERE B-VADDR >R
  X3-LIT X3-RET
  R> ;

: I386-EMIT-CREATE-IMPL (: body:addr -- xt:addr )
  B-HERE B-VADDR >R
  X3-PUSH-TOS I3-EBX SWAP X3-ADDR X3-RET
  R> ;

: I386-EMIT-VALUE-IMPL (: slot:addr -- xt:addr )
  B-HERE B-VADDR >R
  X3-PUSH-TOS I3-EBX SWAP I3-LDA
  X3-RET
  R> ;

: I386-EMIT-DOES-IMPL (: body:addr dxt:addr -- xt:addr )
  B-HERE B-VADDR >R
  SWAP X3-PUSH-TOS I3-EBX SWAP X3-ADDR
  X3-JMP-VADDR
  R> ;

\ ================================================================
\ i386 Startup Stub, Trap Runtime & Kernel Primitives
\ ================================================================

VARIABLE I3-ENTRY-PATCH
VARIABLE I3-REL-CNT-PATCH
VARIABLE I3-ARGC-SLOT
VARIABLE I3-ARGV-SLOT
VARIABLE I3-HANDLER-SLOT
VARIABLE I3-RSP0-SLOT
VARIABLE I3-SIGACT-SLOT
VARIABLE I3-LATEST-SLOT
VARIABLE I3-LATPTR-SLOT
VARIABLE I3-EXIT-SLOT
VARIABLE I3-HEXBUF-SLOT
\ Fault state captured by the signal handler / trap entry points
VARIABLE I3-F-SIG
VARIABLE I3-F-PC
VARIABLE I3-F-ADDR
VARIABLE I3-F-SP
VARIABLE I3-F-RP
VARIABLE I3-F-ESP
VARIABLE I3-F-CUR
VARIABLE I3-F-IDX

VARIABLE I3-SUB-WRITE-VA
VARIABLE I3-SUB-HEX-VA
VARIABLE I3-SUB-DEC-VA
VARIABLE I3-SUB-FIND-VA
VARIABLE I3-SUB-FRAME-VA
VARIABLE I3-REPORT-VA
VARIABLE I3-FAULT-HANDLER-VA
VARIABLE I3-RESTORER-VA
VARIABLE I3-TRAP-DIV0-VA
VARIABLE I3-TRAP-NULL-VA

CREATE I3-S-TBL 40 CELLS ALLOT

: I3-SP0 (: -- a:int ) OS-STACK-BASE $80000 + ;
: I3-RP0 (: -- a:int ) OS-STACK-BASE $FF000 + ;

: I386-NAME-STR (: -- a:addr u:int ) S" i386" ;

\ ----------------------------------------------------------------
\ Fault messages & runtime data slots
\ ----------------------------------------------------------------

: I3-D-STR (: a:addr u:int -- va:addr u:int )
  D-HERE D-VADDR >R
  DUP >R 0 ?DO DUP I + C@ D-C, LOOP DROP
  R> R> SWAP ;
: I3S! (: va:addr u:int idx:int -- ) 2* CELLS I3-S-TBL + >R R@ CELL+ ! R> ! ;
: I3S-DEF       (: a:addr u:int idx:int -- ) >R I3-D-STR R> I3S! ;
: I3S-DEF-S-LF  (: a:addr u:int idx:int -- ) >R I3-D-STR 10 D-C, 1+ R> I3S! ;
: I3S-DEF-LF-S (: a:addr u:int idx:int -- )
  >R D-HERE D-VADDR 10 D-C, -ROT I3-D-STR NIP 1+ R> I3S! ;
: I3S-DEF-LF-S-LF (: a:addr u:int idx:int -- )
  >R D-HERE D-VADDR 10 D-C, -ROT I3-D-STR NIP 10 D-C, 2 + R> I3S! ;

\ Data cell (4 bytes) whose VA is stored in var
: I3-SLOT (: var:addr -- ) D-HERE D-VADDR SWAP ! 0 D-, ;

: I386-EMIT-FAULT-DATA (: -- )
  D-ALIGN
  I3-ARGC-SLOT I3-SLOT  I3-ARGV-SLOT I3-SLOT  I3-HANDLER-SLOT I3-SLOT
  I3-RSP0-SLOT I3-SLOT  I3-LATEST-SLOT I3-SLOT  I3-LATPTR-SLOT I3-SLOT
  I3-EXIT-SLOT I3-SLOT
  I3-F-SIG I3-SLOT  I3-F-PC I3-SLOT  I3-F-ADDR I3-SLOT  I3-F-SP I3-SLOT
  I3-F-RP I3-SLOT  I3-F-ESP I3-SLOT  I3-F-CUR I3-SLOT  I3-F-IDX I3-SLOT
  \ kernel struct sigaction (i386): handler, flags, restorer, mask[2]
  \ flags = SA_RESETHAND | SA_RESTORER | SA_SIGINFO
  D-HERE D-VADDR I3-SIGACT-SLOT ! 0 D-, $84000004 D-, 0 D-, 0 D-, 0 D-,
  D-HERE D-VADDR I3-HEXBUF-SLOT ! 16 D-ALLOT
  S" VTForth fault: "                             0 I3S-DEF-LF-S
  S" data stack overflow"                          1 I3S-DEF-S-LF
  S" data stack underflow"                         2 I3S-DEF-S-LF
  S" return stack overflow"                        3 I3S-DEF-S-LF
  S" return stack underflow"                       4 I3S-DEF-S-LF
  S" SIGFPE (division by zero / arithmetic fault)" 5 I3S-DEF-S-LF
  S" SIGSEGV (invalid memory access)"              6 I3S-DEF-S-LF
  S" VTForth trap: division by zero"               7 I3S-DEF-LF-S-LF
  S" VTForth trap: null pointer dereference"       8 I3S-DEF-LF-S-LF
  S"   EIP="                                       9 I3S-DEF
  S"  Addr="                                      10 I3S-DEF
  S"  SP="                                        11 I3S-DEF
  S"  RP="                                        12 I3S-DEF
  S" "                                            13 I3S-DEF-S-LF
  S" Backtrace:"                                  14 I3S-DEF-S-LF
  S"   #"                                         15 I3S-DEF
  S" <stripped>"                                  16 I3S-DEF
  S" <unknown>"                                   17 I3S-DEF
  S"  ("                                          18 I3S-DEF
  S" )"                                           19 I3S-DEF-S-LF
  D-ALIGN ;

\ ecx = msg, edx = len ; call sub_write
: I3S-PRINT (: idx:int -- )
  2* CELLS I3-S-TBL + DUP @ SWAP CELL+ @
  I3-EDX SWAP X3-MOV-RI32
  I3-ECX SWAP X3-ADDR
  I3-SUB-WRITE-VA @ X3-CALL-VADDR ;

: I3-INC-SLOT (: var:addr -- )
  @ DUP I3-EAX SWAP I3-LDA I3-EAX X3-INC-R I3-EAX SWAP I3-ECX I3-STA ;

\ mprotect(va, 4096, PROT_NONE)
: I3-EMIT-GUARD (: va:any -- )
  I3-EAX 125 X3-MOV-RI32
  I3-EBX SWAP X3-ADDR
  I3-ECX 4096 X3-MOV-RI32
  I3-EDX 0 X3-MOV-RI
  X3-INT80 ;

\ rt_sigaction(sig, &sigact, NULL, 8)
: I3-EMIT-SIGACTION (: sig:int -- )
  I3-EAX 174 X3-MOV-RI32
  I3-EBX SWAP X3-MOV-RI32
  I3-ECX I3-SIGACT-SLOT @ X3-ADDR
  I3-EDX 0 X3-MOV-RI
  I3-ESI 8 X3-MOV-RI32
  X3-INT80 ;

\ ----------------------------------------------------------------
\ Fault runtime: subroutines, report, signal handler, safe traps.
\ The handler never returns; it reports on stderr and exits.
\ ----------------------------------------------------------------

: I3-HDR-OFF (: off:int -- off':int ) B-TFLD ;

: I386-EMIT-FAULT-RUNTIME (: -- )
  \ sa_restorer: rt_sigreturn (173)
  B-ALIGN B-HERE B-VADDR I3-RESTORER-VA !
  I3-EAX 173 X3-MOV-RI32 X3-INT80

  \ sub_write (ecx = buf, edx = len) -> write(2, buf, len)
  B-HERE B-VADDR I3-SUB-WRITE-VA !
  I3-EDX X3-TEST-RR
  $74 X3-JCC-FWD8
  I3-EBX 2 X3-MOV-RI32
  I3-EAX 4 X3-MOV-RI32
  X3-INT80
  X3-PATCH8
  X3-RET

  \ sub_hex (eax = value) -> "$XXXXXXXX"
  B-HERE B-VADDR I3-SUB-HEX-VA !
  I3-EBX I3-HEXBUF-SLOT @ X3-ADDR
  $C6 B-C, $03 B-C, [CHAR] $ B-C,          \ mov byte [ebx], '$'
  I3-ECX 8 X3-MOV-RI32
  B-HERE B-VADDR
  $C1 B-C, $C0 B-C, 4 B-C,                 \ rol eax, 4
  $89 B-C, $C2 B-C,                        \ mov edx, eax
  $83 B-C, $E2 B-C, 15 B-C,                \ and edx, 15
  $80 B-C, $FA B-C, 10 B-C,                \ cmp dl, 10
  $72 X3-JCC-FWD8
  $80 B-C, $C2 B-C, 7 B-C,                 \ add dl, 7
  X3-PATCH8
  $80 B-C, $C2 B-C, [CHAR] 0 B-C,          \ add dl, '0'
  I3-EBX X3-INC-R
  $88 B-C, $13 B-C,                        \ mov [ebx], dl
  I3-ECX X3-DEC-R
  $85 SWAP X3-JCC-BACK32
  I3-ECX I3-HEXBUF-SLOT @ X3-ADDR
  I3-EDX 9 X3-MOV-RI32
  I3-SUB-WRITE-VA @ X3-JMP-VADDR

  \ sub_dec (eax = 0..99) -> "NN "
  B-HERE B-VADDR I3-SUB-DEC-VA !
  I3-EBX I3-HEXBUF-SLOT @ X3-ADDR
  I3-EDX 0 X3-MOV-RI
  I3-ECX 10 X3-MOV-RI32
  $F7 B-C, $F1 B-C,                        \ div ecx
  I3-EAX X3-TEST-RR
  $74 X3-JCC-FWD8
  $04 B-C, [CHAR] 0 B-C,                   \ add al, '0'
  $88 B-C, $03 B-C,                        \ mov [ebx], al
  I3-EBX X3-INC-R
  X3-PATCH8
  $80 B-C, $C2 B-C, [CHAR] 0 B-C,          \ add dl, '0'
  $88 B-C, $13 B-C,                        \ mov [ebx], dl
  I3-EBX X3-INC-R
  $C6 B-C, $03 B-C, 32 B-C,                \ mov byte [ebx], ' '
  I3-EBX X3-INC-R
  I3-ECX I3-HEXBUF-SLOT @ X3-ADDR
  I3-EDX I3-EBX X3-MOV-RR
  5 I3-EDX I3-ECX X3-ALU-RR                \ sub edx, ecx
  I3-SUB-WRITE-VA @ X3-JMP-VADDR

  \ sub_find (eax = pc -> eax = header | 0): walk the dictionary
  B-HERE B-VADDR I3-SUB-FIND-VA !
  I3-EBX I3-LATPTR-SLOT @ I3-LDA
  I3-EBX X3-TEST-RR
  $84 X3-JCC-FWD32
  I3-EBX I3-EBX 0 X3-LOAD
  I3-EBX X3-TEST-RR
  $85 X3-JCC-FWD32 SWAP
  X3-RESOLVE
  I3-EBX I3-LATEST-SLOT @ I3-LDA
  X3-RESOLVE
  B-HERE B-VADDR                                   ( loop )
  I3-EBX X3-TEST-RR
  $84 X3-JCC-FWD32 >R                              ( not found )
  $F7 B-C, 0 I3-EBX HDR-FLAGS I3-HDR-OFF X3-MEM FLG-SMUDGE B-D,
  $85 X3-JCC-FWD32 >R
  I3-ECX I3-EBX HDR-XT I3-HDR-OFF X3-LOAD
  I3-ECX X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  I3-EDX I3-EBX HDR-CLEN I3-HDR-OFF X3-LOAD
  I3-EDX X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  7 I3-EAX I3-ECX X3-ALU-RR                        \ cmp eax, ecx
  $82 X3-JCC-FWD32 >R
  0 I3-ECX I3-EDX X3-ALU-RR                        \ add ecx, edx
  7 I3-EAX I3-ECX X3-ALU-RR
  $83 X3-JCC-FWD32 >R
  I3-EAX I3-EBX X3-MOV-RR
  X3-RET
  R> X3-RESOLVE R> X3-RESOLVE R> X3-RESOLVE R> X3-RESOLVE R> X3-RESOLVE
  I3-EBX I3-EBX HDR-LINK I3-HDR-OFF X3-LOAD
  X3-JMP-VADDR
  R> X3-RESOLVE
  I3-EAX 0 X3-MOV-RI
  X3-RET

  \ sub_frame: "  #N name ($pc)" for [F-CUR] / [F-IDX]
  B-HERE B-VADDR I3-SUB-FRAME-VA !
  15 I3S-PRINT
  I3-EAX I3-F-IDX @ I3-LDA
  I3-SUB-DEC-VA @ X3-CALL-VADDR
  I3-EAX I3-F-CUR @ I3-LDA
  I3-SUB-FIND-VA @ X3-CALL-VADDR
  I3-EAX X3-TEST-RR
  $84 X3-JCC-FWD32 >R                              ( unknown )
  I3-ECX I3-EAX HDR-NAMEPTR I3-HDR-OFF X3-LOAD
  I3-EDX I3-EAX HDR-NLEN I3-HDR-OFF X3-LOAD
  I3-ECX X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  I3-EDX X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  I3-SUB-WRITE-VA @ X3-CALL-VADDR
  X3-JMP>                                          ( t1 )
  R> X3-RESOLVE R> X3-RESOLVE                      \ stripped
  16 I3S-PRINT
  X3-JMP>                                          ( t1 t2 )
  R> X3-RESOLVE                                    \ unknown
  17 I3S-PRINT
  X3-RESOLVE X3-RESOLVE
  18 I3S-PRINT
  I3-EAX I3-F-CUR @ I3-LDA
  I3-SUB-HEX-VA @ X3-CALL-VADDR
  19 I3S-PRINT
  X3-RET

  \ report: registers, then a backtrace scanned from the hardware stack
  B-HERE B-VADDR I3-REPORT-VA !
  9  I3S-PRINT I3-EAX I3-F-PC   @ I3-LDA I3-SUB-HEX-VA @ X3-CALL-VADDR
  10 I3S-PRINT I3-EAX I3-F-ADDR @ I3-LDA I3-SUB-HEX-VA @ X3-CALL-VADDR
  11 I3S-PRINT I3-EAX I3-F-SP   @ I3-LDA I3-SUB-HEX-VA @ X3-CALL-VADDR
  12 I3S-PRINT I3-EAX I3-F-RP   @ I3-LDA I3-SUB-HEX-VA @ X3-CALL-VADDR
  13 I3S-PRINT
  14 I3S-PRINT
  I3-F-IDX @ 0 I3-ECX I3-STI
  I3-EAX I3-F-PC @ I3-LDA
  I3-EAX I3-F-CUR @ I3-ECX I3-STA
  I3-SUB-FRAME-VA @ X3-CALL-VADDR
  I3-F-IDX I3-INC-SLOT
  I3-EDI I3-F-ESP @ I3-LDA
  I3-ESI I3-RSP0-SLOT @ I3-LDA
  $81 B-C, $FF B-C, 4096 B-D,                      \ cmp edi, 4096
  $82 X3-JCC-FWD32 >R
  $F7 B-C, $C7 B-C, 3 B-D,                         \ test edi, 3
  $85 X3-JCC-FWD32 >R
  7 I3-EDI I3-ESI X3-ALU-RR                        \ cmp edi, esi
  $87 X3-JCC-FWD32 >R
  I3-EAX I3-ESI X3-MOV-RR
  5 I3-EAX I3-EDI X3-ALU-RR                        \ sub eax, edi
  $3D B-C, $800000 B-D,                            \ cmp eax, 8 MB
  $87 X3-JCC-FWD32 >R
  I3-EBP 128 X3-MOV-RI32
  B-HERE B-VADDR                                   ( loop )
  7 I3-EDI I3-ESI X3-ALU-RR
  $83 X3-JCC-FWD32 >R
  I3-EAX I3-F-IDX @ I3-LDA
  7 I3-EAX 16 X3-ALU-RI
  $83 X3-JCC-FWD32 >R
  I3-EBP X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  I3-EAX I3-EDI 0 X3-LOAD
  I3-EAX X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  I3-EAX X3-DEC-R
  I3-EAX I3-F-CUR @ I3-ECX I3-STA
  I3-SUB-FIND-VA @ X3-CALL-VADDR
  I3-EAX X3-TEST-RR
  $84 X3-JCC-FWD32 >R
  I3-SUB-FRAME-VA @ X3-CALL-VADDR
  I3-F-IDX I3-INC-SLOT
  R> X3-RESOLVE R> X3-RESOLVE                      ( skip )
  0 I3-EDI 4 X3-ALU-RI
  I3-EBP X3-DEC-R
  X3-JMP-VADDR
  R> X3-RESOLVE R> X3-RESOLVE R> X3-RESOLVE
  R> X3-RESOLVE R> X3-RESOLVE R> X3-RESOLVE R> X3-RESOLVE
  I3-EBX I3-EXIT-SLOT @ I3-LDA
  I3-EAX 1 X3-MOV-RI32
  X3-INT80

  \ fault_handler(sig, siginfo *, ucontext *): cdecl, arguments on the stack
  B-HERE B-VADDR I3-FAULT-HANDLER-VA !
  $8B B-C, $54 B-C, $24 B-C, 12 B-C,               \ mov edx, [esp+12] (ucontext)
  $8B B-C, $4C B-C, $24 B-C, 8 B-C,                \ mov ecx, [esp+8]  (siginfo)
  I3-EAX I3-ECX 12 X3-LOAD   I3-EAX I3-F-ADDR @ I3-EBX I3-STA   \ si_addr
  I3-EAX I3-EDX 76 X3-LOAD   I3-EAX I3-F-PC   @ I3-EBX I3-STA   \ EIP
  I3-EAX I3-EDX 48 X3-LOAD   I3-EAX I3-F-ESP  @ I3-EBX I3-STA   \ ESP
  I3-EAX I3-EDX 44 X3-LOAD   I3-EAX I3-F-SP   @ I3-EBX I3-STA   \ EBP (data stack)
  I3-EAX I3-EDX 40 X3-LOAD   I3-EAX I3-F-RP   @ I3-EBX I3-STA   \ ESI (return stack)
  $8B B-C, $44 B-C, $24 B-C, 4 B-C,                \ mov eax, [esp+4] (sig)
  I3-EAX I3-F-SIG @ I3-EBX I3-STA
  0 I3S-PRINT
  I3-EAX I3-F-SIG @ I3-LDA
  7 I3-EAX 8 X3-ALU-RI
  $85 X3-JCC-FWD32 >R
  I3-EXIT-SLOT @ 136 I3-EBX I3-STI
  5 I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR
  R> X3-RESOLVE
  I3-EXIT-SLOT @ 139 I3-EBX I3-STI
  I3-EAX I3-F-ADDR @ I3-LDA
  \ [stack base - 4K, stack base + 4K): data stack overflow (the page below
  \ catches hosts whose page size is too large to honour the 4K guard)
  I3-EDX OS-STACK-BASE $1000 - X3-ADDR
  $39 B-C, $D0 B-C,                                \ cmp eax, edx
  $82 X3-JCC-FWD32 >R
  0 I3-EDX $2000 X3-ALU-RI
  $39 B-C, $D0 B-C,
  $83 X3-JCC-FWD32 >R
  1 I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR
  R> X3-RESOLVE R> X3-RESOLVE
  \ [SP0, +4K): data stack underflow, or the return stack ran into it
  I3-EDX I3-SP0 X3-ADDR
  $39 B-C, $D0 B-C,
  $82 X3-JCC-FWD32 >R
  0 I3-EDX $1000 X3-ALU-RI
  $39 B-C, $D0 B-C,
  $83 X3-JCC-FWD32 >R
  I3-ECX I3-F-RP @ I3-LDA
  $39 B-C, $D1 B-C,                                \ cmp ecx, edx
  $82 X3-JCC-FWD32
  2 I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR
  X3-RESOLVE
  3 I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR
  R> X3-RESOLVE R> X3-RESOLVE
  \ [RP0, stack end): return stack underflow
  I3-EDX I3-RP0 X3-ADDR
  $39 B-C, $D0 B-C,
  $82 X3-JCC-FWD32 >R
  I3-EDX OS-STACK-BASE $100000 + X3-ADDR
  $39 B-C, $D0 B-C,
  $83 X3-JCC-FWD32 >R
  4 I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR
  R> X3-RESOLVE R> X3-RESOLVE
  6 I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR ;

\ --safe-runtime trap entry (called from code): [esp] = return address
: I3-EMIT-SAFE-TRAP (: msg-idx:int -- )
  $8B B-C, $04 B-C, $24 B-C,                       \ mov eax, [esp]
  I3-EAX X3-DEC-R
  I3-EAX I3-F-PC @ I3-EBX I3-STA
  $8D B-C, $44 B-C, $24 B-C, 4 B-C,                \ lea eax, [esp+4]
  I3-EAX I3-F-ESP @ I3-EBX I3-STA
  I3-F-ADDR @ 0 I3-EBX I3-STI
  I3-EBP I3-F-SP @ I3-EBX I3-STA
  I3-ESI I3-F-RP @ I3-EBX I3-STA
  I3-EXIT-SLOT @ 1 I3-EBX I3-STI
  I3S-PRINT
  I3-REPORT-VA @ X3-JMP-VADDR ;

\ Bodies of the simple primitives (canonical state: TOS in EBX, NOS at [EBP]).
: I3-SETCC-TOS (: cc:int -- ) I3-EBX X3-SETCC-R ;
: I3-CMP-NOS   (: cc:int -- ) $39 B-C, $5D B-C, 0 B-C, I3-SETCC-TOS 4 X3-ADD-EBP ;
: I3-ALU-NOS   (: opc:int -- ) B-C, $5D B-C, 0 B-C, 4 X3-ADD-EBP ;

: I3-PRIM-BODY (: na:addr nu:int -- )
  2DUP S" DUP"    ISTR= IF 2DROP X3-PUSH-TOS EXIT THEN
  2DUP S" DROP"   ISTR= IF 2DROP X3-POP-TOS EXIT THEN
  2DUP S" SWAP"   ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP 0 I3-EBX X3-STORE-EBP I3-EBX I3-EAX X3-MOV-RR EXIT THEN
  2DUP S" OVER"   ISTR= IF 2DROP X3-PUSH-TOS I3-EBX 4 X3-LOAD-EBP EXIT THEN
  2DUP S" ROT"    ISTR= IF 2DROP
    I3-EAX 4 X3-LOAD-EBP I3-ECX 0 X3-LOAD-EBP
    4 I3-ECX X3-STORE-EBP 0 I3-EBX X3-STORE-EBP
    I3-EBX I3-EAX X3-MOV-RR EXIT THEN
  2DUP S" 2DUP"   ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP 8 X3-SUB-EBP
    4 I3-EBX X3-STORE-EBP 0 I3-EAX X3-STORE-EBP EXIT THEN
  2DUP S" 2DROP"  ISTR= IF 2DROP I3-EBX 4 X3-LOAD-EBP 8 X3-ADD-EBP EXIT THEN
  2DUP S" NIP"    ISTR= IF 2DROP 4 X3-ADD-EBP EXIT THEN
  2DUP S" >R"     ISTR= IF 2DROP 4 X3-RSUB I3-EBX I3-ESI 0 X3-STORE X3-POP-TOS EXIT THEN
  2DUP S" R>"     ISTR= IF 2DROP X3-PUSH-TOS I3-EBX I3-ESI 0 X3-LOAD 4 X3-RADD EXIT THEN
  2DUP S" R@"     ISTR= IF 2DROP X3-PUSH-TOS I3-EBX I3-ESI 0 X3-LOAD EXIT THEN
  2DUP S" I"      ISTR= IF 2DROP X3-PUSH-TOS I3-EBX I3-ESI 0 X3-LOAD EXIT THEN
  2DUP S" J"      ISTR= IF 2DROP X3-PUSH-TOS I3-EBX I3-ESI 8 X3-LOAD EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP 8 X3-RADD EXIT THEN
  2DUP S" @"      ISTR= IF 2DROP $8B B-C, $1B B-C, EXIT THEN
  2DUP S" !"      ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP $89 B-C, $03 B-C,
    I3-EBX 4 X3-LOAD-EBP 8 X3-ADD-EBP EXIT THEN
  2DUP S" C@"     ISTR= IF 2DROP $0F B-C, $B6 B-C, $1B B-C, EXIT THEN
  2DUP S" C!"     ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP $88 B-C, $03 B-C,
    I3-EBX 4 X3-LOAD-EBP 8 X3-ADD-EBP EXIT THEN
  2DUP S" W@"     ISTR= IF 2DROP $0F B-C, $B7 B-C, $1B B-C, EXIT THEN
  2DUP S" W!"     ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP $66 B-C, $89 B-C, $03 B-C,
    I3-EBX 4 X3-LOAD-EBP 8 X3-ADD-EBP EXIT THEN
  2DUP S" L@"     ISTR= IF 2DROP $8B B-C, $1B B-C, EXIT THEN
  2DUP S" L!"     ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP $89 B-C, $03 B-C,
    I3-EBX 4 X3-LOAD-EBP 8 X3-ADD-EBP EXIT THEN
  2DUP S" +"      ISTR= IF 2DROP $03 I3-ALU-NOS EXIT THEN
  2DUP S" -"      ISTR= IF 2DROP
    I3-EAX 0 X3-LOAD-EBP 5 I3-EAX I3-EBX X3-ALU-RR I3-EBX I3-EAX X3-MOV-RR
    4 X3-ADD-EBP EXIT THEN
  2DUP S" *"      ISTR= IF 2DROP $0F B-C, $AF I3-ALU-NOS EXIT THEN
  2DUP S" 1+"     ISTR= IF 2DROP I3-EBX X3-INC-R EXIT THEN
  2DUP S" 1-"     ISTR= IF 2DROP I3-EBX X3-DEC-R EXIT THEN
  2DUP S" 2*"     ISTR= IF 2DROP 4 I3-EBX 1 X3-SHIFT-RI EXIT THEN
  2DUP S" 2/"     ISTR= IF 2DROP 7 I3-EBX 1 X3-SHIFT-RI EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP 3 I3-EBX X3-UNARY-R EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP 2 I3-EBX X3-UNARY-R EXIT THEN
  2DUP S" AND"    ISTR= IF 2DROP $23 I3-ALU-NOS EXIT THEN
  2DUP S" OR"     ISTR= IF 2DROP $0B I3-ALU-NOS EXIT THEN
  2DUP S" XOR"    ISTR= IF 2DROP $33 I3-ALU-NOS EXIT THEN
  2DUP S" ="      ISTR= IF 2DROP $94 I3-CMP-NOS EXIT THEN
  2DUP S" <>"     ISTR= IF 2DROP $95 I3-CMP-NOS EXIT THEN
  2DUP S" <"      ISTR= IF 2DROP $9C I3-CMP-NOS EXIT THEN
  2DUP S" >"      ISTR= IF 2DROP $9F I3-CMP-NOS EXIT THEN
  2DUP S" <="     ISTR= IF 2DROP $9E I3-CMP-NOS EXIT THEN
  2DUP S" >="     ISTR= IF 2DROP $9D I3-CMP-NOS EXIT THEN
  2DUP S" U<"     ISTR= IF 2DROP $92 I3-CMP-NOS EXIT THEN
  2DUP S" U>"     ISTR= IF 2DROP $97 I3-CMP-NOS EXIT THEN
  2DUP S" 0="     ISTR= IF 2DROP I3-EBX X3-TEST-RR $94 I3-SETCC-TOS EXIT THEN
  2DUP S" 0<>"    ISTR= IF 2DROP I3-EBX X3-TEST-RR $95 I3-SETCC-TOS EXIT THEN
  2DUP S" 0<"     ISTR= IF 2DROP 7 I3-EBX 31 X3-SHIFT-RI EXIT THEN
  2DUP S" 0>"     ISTR= IF 2DROP I3-EBX X3-TEST-RR $9F I3-SETCC-TOS EXIT THEN
  2DUP S" CELLS"  ISTR= IF 2DROP 4 I3-EBX 2 X3-SHIFT-RI EXIT THEN
  2DUP S" CELL+"  ISTR= IF 2DROP 0 I3-EBX 4 X3-ALU-RI EXIT THEN
  2DUP S" CHAR+"  ISTR= IF 2DROP I3-EBX X3-INC-R EXIT THEN
  2DROP ;

: I3-MK-SIMPLE (: na:addr nu:int -- ) 2DUP TGT-MK-PRIM I3-PRIM-BODY X3-RET ;

\ ( u -- ) mov ecx,ebx ; POP-TOS ; shl/shr ebx,cl ; clamp counts >= 32
: I3-EMIT-SHIFT-PRIM (: opext:int -- )
  I3-ECX I3-EBX X3-MOV-RR X3-POP-TOS
  I3-EBX X3-SHIFT-RCL
  I3-EBX X3-SHIFT-CLAMP X3-RET ;

\ ( n d -- ) eax = n ; cdq|xor edx,edx ; idiv|div ebx
: I3-EMIT-DIVIDE (: signed:bool -- )
  I3-EAX 0 X3-LOAD-EBP
  DUP IF $99 B-C, ELSE $31 B-C, $D2 B-C, THEN
  IF 7 ELSE 6 THEN I3-EBX X3-UNARY-R ;

: I386-EMIT-PRIMS-IMPL (: -- )
  0 CUR-WORD-SAFE-CHK !
  0 I3-REL-CNT-PATCH !
  I386-EMIT-FAULT-DATA

  \ _start
  PIE-MODE @ IF
    \ Static-PIE self-relocator: edi = load base, esi = &Elf32_Rel[0], ecx = count
    $E8 B-C, 0 B-D, B-HERE B-VADDR
    $5F B-C,                                 \ pop edi
    $81 B-C, $EF B-C, PIE-VA B-D,            \ sub edi, link-time pc
    $8D B-C, $B7 B-C, PIE-RELA-OFF B-D,      \ lea esi, [edi + rel]
    $B9 B-C, B-HERE B-VADDR I3-REL-CNT-PATCH ! 0 B-D,
    I3-ECX X3-TEST-RR
    $74 X3-JCC-FWD8
    B-HERE B-VADDR
    $8B B-C, $06 B-C,                        \ mov eax, [esi]   (r_offset)
    $01 B-C, $3C B-C, $38 B-C,               \ add [eax+edi], edi
    0 I3-ESI 8 X3-ALU-RI
    I3-ECX X3-DEC-R
    $85 SWAP X3-JCC-BACK32
    X3-PATCH8
  THEN
  \ [esp] = argc, esp+4 = argv
  $8B B-C, $04 B-C, $24 B-C,                 \ mov eax, [esp]
  $8D B-C, $54 B-C, $24 B-C, 4 B-C,          \ lea edx, [esp+4]
  I3-EAX I3-ARGC-SLOT @ I3-ECX I3-STA
  I3-EDX I3-ARGV-SLOT @ I3-ECX I3-STA
  I3-ESP I3-RSP0-SLOT @ I3-ECX I3-STA       \ backtrace scan limit
  \ Guard pages: below the data stack, data-stack underflow, return-stack underflow
  OS-STACK-BASE I3-EMIT-GUARD
  I3-SP0 I3-EMIT-GUARD
  I3-RP0 I3-EMIT-GUARD
  11 I3-EMIT-SIGACTION                       \ SIGSEGV
  8  I3-EMIT-SIGACTION                       \ SIGFPE
  I3-EBP I3-SP0 X3-ADDR
  I3-ESI I3-RP0 X3-ADDR
  I3-EBX 0 X3-MOV-RI
  $E8 B-C, B-HERE B-VADDR I3-ENTRY-PATCH ! 0 B-D,
  I3-EAX 1 X3-MOV-RI32
  I3-EBX 0 X3-MOV-RI
  X3-INT80

  I386-EMIT-FAULT-RUNTIME
  B-ALIGN B-HERE B-VADDR I3-TRAP-DIV0-VA ! 7 I3-EMIT-SAFE-TRAP
  B-ALIGN B-HERE B-VADDR I3-TRAP-NULL-VA ! 8 I3-EMIT-SAFE-TRAP
  I3-TRAP-DIV0-VA @ B-TRAP-DIV0 !
  I3-TRAP-NULL-VA @ B-TRAP-NULL !
  \ struct sigaction: handler & restorer are image pointers (relocated in --pie)
  I3-FAULT-HANDLER-VA @ I3-SIGACT-SLOT @ X3-PATCH32
  I3-RESTORER-VA @      I3-SIGACT-SLOT @ 8 + X3-PATCH32
  I3-SIGACT-SLOT @ B-REL-MARK
  I3-SIGACT-SLOT @ 8 + B-REL-MARK

  S" ARGC@" TGT-MK-PRIM
  X3-PUSH-TOS I3-EBX I3-ARGC-SLOT @ I3-LDA X3-RET

  S" ARGV@" TGT-MK-PRIM
  X3-PUSH-TOS I3-EBX I3-ARGV-SLOT @ I3-LDA X3-RET

  S" EXIT"   TGT-MK-PRIM X3-RET
  S" DUP"    I3-MK-SIMPLE
  S" DROP"   I3-MK-SIMPLE
  S" SWAP"   I3-MK-SIMPLE
  S" OVER"   I3-MK-SIMPLE
  S" ROT"    I3-MK-SIMPLE
  S" 2DUP"   I3-MK-SIMPLE
  S" 2DROP"  I3-MK-SIMPLE
  S" NIP"    I3-MK-SIMPLE
  S" >R"     I3-MK-SIMPLE
  S" R>"     I3-MK-SIMPLE
  S" R@"     I3-MK-SIMPLE
  S" I"      I3-MK-SIMPLE
  S" J"      I3-MK-SIMPLE
  S" UNLOOP" I3-MK-SIMPLE
  S" @"      I3-MK-SIMPLE
  S" !"      I3-MK-SIMPLE
  S" C@"     I3-MK-SIMPLE
  S" C!"     I3-MK-SIMPLE
  S" W@"     I3-MK-SIMPLE
  S" W!"     I3-MK-SIMPLE
  S" L@"     I3-MK-SIMPLE
  S" L!"     I3-MK-SIMPLE
  S" +"      I3-MK-SIMPLE
  S" -"      I3-MK-SIMPLE
  S" *"      I3-MK-SIMPLE
  S" 1+"     I3-MK-SIMPLE
  S" 1-"     I3-MK-SIMPLE
  S" 2*"     I3-MK-SIMPLE
  S" 2/"     I3-MK-SIMPLE
  S" NEGATE" I3-MK-SIMPLE
  S" INVERT" I3-MK-SIMPLE
  S" AND"    I3-MK-SIMPLE
  S" OR"     I3-MK-SIMPLE
  S" XOR"    I3-MK-SIMPLE
  S" ="      I3-MK-SIMPLE
  S" <>"     I3-MK-SIMPLE
  S" <"      I3-MK-SIMPLE
  S" >"      I3-MK-SIMPLE
  S" <="     I3-MK-SIMPLE
  S" >="     I3-MK-SIMPLE
  S" U<"     I3-MK-SIMPLE
  S" U>"     I3-MK-SIMPLE
  S" 0="     I3-MK-SIMPLE
  S" 0<>"    I3-MK-SIMPLE
  S" 0<"     I3-MK-SIMPLE
  S" 0>"     I3-MK-SIMPLE
  S" CELLS"  I3-MK-SIMPLE
  S" CELL+"  I3-MK-SIMPLE
  S" CHAR+"  I3-MK-SIMPLE
  S" CHARS"  TGT-MK-PRIM X3-RET

  S" PICK" TGT-MK-PRIM
  $8B B-C, $5C B-C, $9D B-C, 0 B-C, X3-RET   \ mov ebx, [ebp+ebx*4]

  S" DEPTH" TGT-MK-PRIM
  I3-EAX I3-SP0 X3-ADDR
  5 I3-EAX I3-EBP X3-ALU-RR
  7 I3-EAX 2 X3-SHIFT-RI
  X3-PUSH-TOS I3-EBX I3-EAX X3-MOV-RR X3-RET

  S" UM*" TGT-MK-PRIM
  I3-EAX I3-EBX X3-MOV-RR
  $F7 B-C, $65 B-C, 0 B-C,                   \ mul dword [ebp]
  0 I3-EAX X3-STORE-EBP I3-EBX I3-EDX X3-MOV-RR X3-RET

  S" M*" TGT-MK-PRIM
  I3-EAX I3-EBX X3-MOV-RR
  $F7 B-C, $6D B-C, 0 B-C,                   \ imul dword [ebp]
  0 I3-EAX X3-STORE-EBP I3-EBX I3-EDX X3-MOV-RR X3-RET

  S" UM/MOD" TGT-MK-PRIM
  I3-EDX 0 X3-LOAD-EBP I3-EAX 4 X3-LOAD-EBP
  6 I3-EBX X3-UNARY-R
  4 X3-ADD-EBP 0 I3-EDX X3-STORE-EBP I3-EBX I3-EAX X3-MOV-RR X3-RET

  S" SM/REM" TGT-MK-PRIM
  I3-EDX 0 X3-LOAD-EBP I3-EAX 4 X3-LOAD-EBP
  7 I3-EBX X3-UNARY-R
  4 X3-ADD-EBP 0 I3-EDX X3-STORE-EBP I3-EBX I3-EAX X3-MOV-RR X3-RET

  S" /MOD" TGT-MK-PRIM
  TRUE I3-EMIT-DIVIDE 0 I3-EDX X3-STORE-EBP I3-EBX I3-EAX X3-MOV-RR X3-RET

  S" U/MOD" TGT-MK-PRIM
  FALSE I3-EMIT-DIVIDE 0 I3-EDX X3-STORE-EBP I3-EBX I3-EAX X3-MOV-RR X3-RET

  S" /" TGT-MK-PRIM
  TRUE I3-EMIT-DIVIDE I3-EBX I3-EAX X3-MOV-RR 4 X3-ADD-EBP X3-RET

  S" MOD" TGT-MK-PRIM
  TRUE I3-EMIT-DIVIDE I3-EBX I3-EDX X3-MOV-RR 4 X3-ADD-EBP X3-RET

  S" LSHIFT" TGT-MK-PRIM 4 I3-EMIT-SHIFT-PRIM
  S" RSHIFT" TGT-MK-PRIM 5 I3-EMIT-SHIFT-PRIM

  \ ( src dst u -- ): ESI is the return stack pointer, so save it around movsb
  S" CMOVE" TGT-MK-PRIM
  I3-ECX I3-EBX X3-MOV-RR
  $56 B-C,
  I3-EDI 0 X3-LOAD-EBP
  I3-ESI 4 X3-LOAD-EBP
  I3-EBX 8 X3-LOAD-EBP
  12 X3-ADD-EBP
  $FC B-C, $F3 B-C, $A4 B-C,                 \ cld ; rep movsb
  $5E B-C, X3-RET

  \ CMOVE> as on amd64 (disjoint: rep movsb forwards; overlapping: 4 bytes
  \ at a time backwards while the source is at least 4 bytes away above or
  \ anywhere below; closer: byte by byte). ESI is saved as in CMOVE.
  S" CMOVE>" TGT-MK-PRIM
  I3-ECX I3-EBX X3-MOV-RR
  $56 B-C,
  I3-EDI 0 X3-LOAD-EBP
  I3-ESI 4 X3-LOAD-EBP
  I3-EBX 8 X3-LOAD-EBP
  12 X3-ADD-EBP
  $89 B-C, $F8 B-C, $29 B-C, $F0 B-C,        \ mov eax, edi ; sub eax, esi
  $39 B-C, $C8 B-C, $72 B-J8-FWD             \ cmp eax, ecx ; jb
  $89 B-C, $F0 B-C, $29 B-C, $F8 B-C,        \ mov eax, esi ; sub eax, edi
  $39 B-C, $C8 B-C, $72 B-J8-FWD             \ cmp eax, ecx ; jb
  $FC B-C, $F3 B-C, $A4 B-C, $5E B-C, X3-RET \ cld ; rep movsb ; pop esi
  B-J8-PATCH B-J8-PATCH
  $89 B-C, $F0 B-C, $29 B-C, $F8 B-C,        \ eax = src - dst
  $01 B-C, $CE B-C, $01 B-C, $CF B-C,        \ add esi, ecx ; add edi, ecx
  $83 B-C, $F8 B-C, 4 B-C, $72 B-J8-FWD      \ cmp eax, 4 ; jb
  B-HERE B-VADDR
  $83 B-C, $F9 B-C, 4 B-C, $72 B-J8-FWD      \ cmp ecx, 4 ; jb
  $83 B-C, $EE B-C, 4 B-C,                   \ sub esi, 4
  $83 B-C, $EF B-C, 4 B-C,                   \ sub edi, 4
  $8B B-C, $06 B-C, $89 B-C, $07 B-C,        \ mov eax, [esi] ; mov [edi], eax
  $83 B-C, $E9 B-C, 4 B-C,                   \ sub ecx, 4
  SWAP $EB SWAP B-J8-BACK
  B-J8-PATCH B-J8-PATCH
  $85 B-C, $C9 B-C, $74 B-J8-FWD             \ test ecx, ecx ; jz
  B-HERE B-VADDR
  $4E B-C, $4F B-C,                          \ dec esi ; dec edi
  $8A B-C, $06 B-C, $88 B-C, $07 B-C,        \ mov al, [esi] ; mov [edi], al
  $49 B-C, $75 SWAP B-J8-BACK                \ dec ecx ; jnz
  B-J8-PATCH
  $5E B-C, X3-RET

  \ ( addr u c -- )
  S" FILL" TGT-MK-PRIM
  I3-EAX I3-EBX X3-MOV-RR
  I3-ECX 0 X3-LOAD-EBP
  I3-EDI 4 X3-LOAD-EBP
  I3-EBX 8 X3-LOAD-EBP
  12 X3-ADD-EBP
  $FC B-C, $F3 B-C, $AA B-C, X3-RET          \ cld ; rep stosb

  S" EXECUTE" TGT-MK-PRIM
  I3-EAX I3-EBX X3-MOV-RR X3-POP-TOS $FF B-C, $E0 B-C,

  \ ( a1 a2 a3 a4 a5 a6 nr -- ret ): EBX ECX EDX ESI EDI EBP = a1..a6
  S" SYSCALL6" TGT-MK-PRIM
  I3-EAX I3-EBX X3-MOV-RR
  I3-EBX 20 X3-LOAD-EBP
  I3-ECX 16 X3-LOAD-EBP
  I3-EDX 12 X3-LOAD-EBP
  $56 B-C,
  I3-ESI 8 X3-LOAD-EBP
  I3-EDI 4 X3-LOAD-EBP
  $55 B-C,
  I3-EBP 0 X3-LOAD-EBP
  X3-INT80
  $5D B-C, $5E B-C,
  24 X3-ADD-EBP
  I3-EBX I3-EAX X3-MOV-RR X3-RET

  \ Exception frame on the return stack: [prev-handler, EBP, ESP]
  S" CATCH" TGT-MK-PRIM
  12 X3-RSUB
  I3-EAX I3-HANDLER-SLOT @ I3-LDA
  I3-EAX I3-ESI 0 X3-STORE
  I3-EBP I3-ESI 4 X3-STORE
  I3-ESP I3-ESI 8 X3-STORE
  I3-ESI I3-HANDLER-SLOT @ I3-EAX I3-STA
  I3-EAX I3-EBX X3-MOV-RR
  X3-POP-TOS
  $FF B-C, $D0 B-C,                          \ call eax
  I3-EAX I3-ESI 0 X3-LOAD
  I3-EAX I3-HANDLER-SLOT @ I3-ECX I3-STA
  12 X3-RADD
  X3-PUSH-TOS
  I3-EBX 0 X3-MOV-RI
  X3-RET

  S" THROW" TGT-MK-PRIM
  I3-EBX X3-TEST-RR
  $75 X3-JCC-FWD8 >R
  X3-POP-TOS X3-RET
  R> X3-PATCH8
  I3-ESI I3-HANDLER-SLOT @ I3-LDA
  I3-ESI X3-TEST-RR
  $75 X3-JCC-FWD8 >R
  I3-EAX 1 X3-MOV-RI32 I3-EBX 1 X3-MOV-RI32 X3-INT80
  R> X3-PATCH8
  I3-EAX I3-ESI 0 X3-LOAD
  I3-EAX I3-HANDLER-SLOT @ I3-ECX I3-STA
  I3-EBP I3-ESI 4 X3-LOAD
  I3-ESP I3-ESI 8 X3-LOAD
  12 X3-RADD
  X3-RET
  TGT-END-PRIM ;

: I386-PATCH-TARGET-IMPL (: entry-xt:addr latest-va:any latptr-va:any -- )
  \ Dictionary roots for the fault backtrace (pointers: relocated in --pie)
  I3-LATPTR-SLOT @ B-REL-MARK
  I3-LATEST-SLOT @ B-REL-MARK
  I3-LATPTR-SLOT @ X3-PATCH32
  I3-LATEST-SLOT @ X3-PATCH32
  I3-ENTRY-PATCH @ SWAP X3-PATCH-REL32 ;

\ B-REL-PATCH-CNT: store the R_386_RELATIVE count into the self-relocator
: I386-PATCH-REL-CNT (: buf:addr cnt:int -- )
  I3-REL-CNT-PATCH @ ?DUP IF
    OS-IMAGE-BASE - ROT + B-D!
  ELSE 2DROP THEN ;

: I386-WIRE-TARGET-IMPL (: -- )
  S" I386-COMPILE-IR-IMPL"  S" HOOK-COMPILE-IR"  TGT-WIRE-HOOK
  S" I386-EMIT-DEFER-IMPL"  S" HOOK-EMIT-DEFER"  TGT-WIRE-HOOK
  S" I386-EMIT-CONST-IMPL"  S" HOOK-EMIT-CONST"  TGT-WIRE-HOOK
  S" I386-EMIT-CREATE-IMPL" S" HOOK-EMIT-CREATE" TGT-WIRE-HOOK
  S" I386-EMIT-VALUE-IMPL"  S" HOOK-EMIT-VALUE"  TGT-WIRE-HOOK
  S" I386-EMIT-DOES-IMPL"   S" HOOK-EMIT-DOES"   TGT-WIRE-HOOK
  S" I386-NAME-STR"         S" HOOK-ARCH-NAME"   TGT-WIRE-HOOK
  I3-TRAP-DIV0-VA @ DUP S" INIT-TRAP-DIV0" TGT-SET-SLOT S" B-TRAP-DIV0" TGT-SET-SLOT
  I3-TRAP-NULL-VA @ DUP S" INIT-TRAP-NULL" TGT-SET-SLOT S" B-TRAP-NULL" TGT-SET-SLOT ;

\ ================================================================
\ Linux/i386 ELF32 OS Backend
\ ================================================================

[DEFINED] ELF32-LE-EMIT-HEADER-IMPL [IF]
: ELF32-I386-NAME-STR (: -- a:addr u:int ) S" linux" ;

: ELF32-I386-EMIT-HEADER-IMPL (: buf:addr -- )
  3 ELF-MACH ! 0 ELF-FLAGS ! 8 REL-RELA-TYPE ! \ EM_386, R_386_RELATIVE
  ['] I386-PATCH-REL-CNT IS B-REL-PATCH-CNT
  ELF32-LE-EMIT-HEADER-IMPL ;

\ DWARF i386 registers: ebp=5 (data stack), esi=6 (return stack), esp=4, eip=8
: ELF32-I386-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  8 ELF-DF-RA ! 4 ELF-DF-SP ! 1 ELF-DF-CALIGN ! -4 ELF-DF-DALIGN ! 4 ELF-DF-CFA-OFF !
  5 ELF-DF-R1 ! 6 ELF-DF-R2 !
  ELF32-LE-FINALIZE-IMPL ;

: ELF32-I386-WIRE-TARGET-IMPL (: -- )
  S" ELF32-I386-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;

: I386-EMIT-SYSCALLS-IMPL (: -- )
  3   S" SYS-READ"         TGT-MK-CONST
  4   S" SYS-WRITE"        TGT-MK-CONST
  5   S" SYS-OPEN"         TGT-MK-CONST
  6   S" SYS-CLOSE"        TGT-MK-CONST
  192 S" SYS-MMAP"         TGT-MK-CONST \ mmap2 (offset in pages; callers pass 0)
  125 S" SYS-MPROTECT"     TGT-MK-CONST
  91  S" SYS-MUNMAP"       TGT-MK-CONST
  1   S" SYS-EXIT"         TGT-MK-CONST
  93  S" SYS-FTRUNCATE"    TGT-MK-CONST
  295 S" SYS-OPENAT"       TGT-MK-CONST
  356 S" SYS-MEMFD-CREATE" TGT-MK-CONST
  120 S" SYS-CLONE"        TGT-MK-CONST
  11  S" SYS-EXECVE"       TGT-MK-CONST
  114 S" SYS-WAIT4"        TGT-MK-CONST
  330 S" SYS-DUP3"         TGT-MK-CONST
  331 S" SYS-PIPE2"        TGT-MK-CONST
  301 S" SYS-UNLINKAT"     TGT-MK-CONST ;
[THEN]

: REG-I386 (: -- )
  ['] I386-WIRE-TARGET-IMPL
  ['] I386-PATCH-TARGET-IMPL
  ['] I386-EMIT-PRIMS-IMPL
  ['] I386-EMIT-DOES-IMPL
  ['] I386-EMIT-VALUE-IMPL
  ['] I386-EMIT-CREATE-IMPL
  ['] I386-EMIT-CONST-IMPL
  ['] I386-EMIT-DEFER-IMPL
  ['] I386-COMPILE-IR-IMPL
  4 S" i386" REGISTER-ARCH DROP

[DEFINED] ELF32-LE-EMIT-HEADER-IMPL [IF]
  ['] ELF32-I386-WIRE-TARGET-IMPL
  ['] ELF64-SET-OUTBUF-IMPL
  ['] ELF64-SET-LAYOUT-IMPL
  ['] I386-EMIT-SYSCALLS-IMPL
  ['] B-WRITE-EXEC-IMPL
  ['] ELF32-I386-FINALIZE-IMPL
  ['] ELF32-I386-EMIT-HEADER-IMPL
  ELF-HDR-SZ ELF-STACK-BASE ELF-META-BASE ELF-DATA-BASE ELF-BASE
  S" i386" S" linux" REGISTER-OS DROP
[THEN] ;
