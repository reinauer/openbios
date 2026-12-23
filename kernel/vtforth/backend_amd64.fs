\ backend_amd64.fs - AMD64 Assembler, Optimizing Compiler & Linux ELF64 Registration

\ ================================================================
\ AMD64 Assembler & Optimizing Compiler
\ ================================================================

0  CONSTANT R-RAX   1  CONSTANT R-RCX   2  CONSTANT R-RDX   3  CONSTANT R-RBX
4  CONSTANT R-RSP   5  CONSTANT R-RBP   6  CONSTANT R-RSI   7  CONSTANT R-RDI
8  CONSTANT R-R8    9  CONSTANT R-R9    10 CONSTANT R-R10   11 CONSTANT R-R11
12 CONSTANT R-R12   13 CONSTANT R-R13   14 CONSTANT R-R14   15 CONSTANT R-R15

: X-REX (: w:int r:int x:int b:int -- )
  >R >R >R 3 LSHIFT R> 3 RSHIFT 2 LSHIFT OR
  R> 3 RSHIFT 1 LSHIFT OR R> 3 RSHIFT OR
  64 OR DUP 64 <> IF B-C, ELSE DROP THEN ;

: X-MODRM (: mod:int reg:int rm:int -- )
  7 AND SWAP 7 AND 3 LSHIFT OR SWAP 3 AND 6 LSHIFT OR B-C, ;

VARIABLE XMV-D
VARIABLE XMV-S
: X-MOV-RR (: dst:int src:int -- )
  2DUP = IF 2DROP EXIT THEN
  XMV-S ! XMV-D !
  1 XMV-S @ 0 XMV-D @ X-REX $89 B-C, 3 XMV-S @ XMV-D @ X-MODRM ;

: X-MOV-RI64 (: dst:int imm:any -- )
  SWAP DUP >R >R 1 0 0 R> X-REX
  R> 7 AND $B8 + B-C, B-, ;

: X-LEA-RIP (: dst:int target-va:any -- )
  SWAP DUP >R 1 R> 0 0 X-REX
  $8D B-C,
  0 SWAP 5 X-MODRM
  B-HERE 4 + B-VADDR B-REL-DISP B-D, ;

: X-ADDR-RI64 (: dst:int target-va:any -- )
  PIE-MODE @ IF X-LEA-RIP ELSE X-MOV-RI64 THEN ;

: X-SUB-RBP8  (: -- ) $48 B-C, $83 B-C, $ED B-C, 8 B-C, ;
: X-ADD-RBP8  (: -- ) $48 B-C, $83 B-C, $C5 B-C, 8 B-C, ;
: X-SUB-RBP16 (: -- ) $48 B-C, $83 B-C, $ED B-C, 16 B-C, ;
: X-ADD-RBP16 (: -- ) $48 B-C, $83 B-C, $C5 B-C, 16 B-C, ;

: X-PUSH-TOS (: -- )
  X-SUB-RBP8
  $48 B-C, $89 B-C, $5D B-C, 0 B-C, ;

: X-POP-TOS (: -- )
  $48 B-C, $8B B-C, $5D B-C, 0 B-C,
  X-ADD-RBP8 ;

: X-LIT (: n:any -- )
  X-PUSH-TOS
  DUP 0= IF DROP $31 B-C, $DB B-C, EXIT THEN
  DUP -2147483648 >= OVER 2147483647 <= AND IF
    $48 B-C, $C7 B-C, $C3 B-C, B-D,
  ELSE
    R-RBX SWAP X-MOV-RI64
  THEN ;

: X-RET (: -- ) $C3 B-C, ;

: X-REL32? (: disp:int -- flag:bool )
  DUP -2147483648 >= SWAP $7FFFFFFF <= AND ;

: X-CALL-VADDR (: target:addr -- )
  DUP B-HERE 5 + B-VADDR - X-REL32? IF
    $E8 B-C,
    B-HERE 4 + B-VADDR - B-D,
  ELSE
    $49 B-C, $BB B-C, B-,
    $41 B-C, $FF B-C, $D3 B-C,
  THEN ;

: X-JMP-VADDR (: target:addr -- )
  DUP B-HERE 5 + B-VADDR - X-REL32? IF
    $E9 B-C,
    B-HERE 4 + B-VADDR - B-D,
  ELSE
    $49 B-C, $BB B-C, B-,
    $41 B-C, $FF B-C, $E3 B-C,
  THEN ;

: X-PATCH-REL32 (: patch-va:addr target-va:addr -- )
  OVER 4 + - SWAP B-V>H B-D! ;

: X-SETCC-RBX (: cc:int -- )
  $0F B-C, B-C, $C0 B-C,
  $48 B-C, $0F B-C, $B6 B-C, $D8 B-C,
  $48 B-C, $F7 B-C, $DB B-C, ;

: X-CMP-TOS-IMM32 (: imm:int -- )
  DUP -128 >= OVER 127 <= AND IF
    $48 B-C, $83 B-C, $FB B-C, B-C,
  ELSE
    $48 B-C, $81 B-C, $FB B-C, B-D,
  THEN ;

: X-ALU-TOS-IMM32 (: op:int imm:int -- )
  DUP -128 >= OVER 127 <= AND IF
    $48 B-C, $83 B-C, SWAP 3 LSHIFT $C3 OR B-C, B-C,
  ELSE
    $48 B-C, $81 B-C, SWAP 3 LSHIFT $C3 OR B-C, B-D,
  THEN ;

: AMD64-EMIT-INLINE? (: na:addr nu:int -- flag:bool )
  2DUP S" +" ISTR= IF 2DROP
    $48 B-C, $03 B-C, $5D B-C, 0 B-C, X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" -" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    $48 B-C, $29 B-C, $D8 B-C,
    $48 B-C, $89 B-C, $C3 B-C,
    X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" *" ISTR= IF 2DROP
    $48 B-C, $0F B-C, $AF B-C, $5D B-C, 0 B-C, X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" 1+" ISTR= IF 2DROP $48 B-C, $FF B-C, $C3 B-C, TRUE EXIT THEN
  2DUP S" 1-" ISTR= IF 2DROP $48 B-C, $FF B-C, $CB B-C, TRUE EXIT THEN
  2DUP S" 2*" ISTR= IF 2DROP $48 B-C, $D1 B-C, $E3 B-C, TRUE EXIT THEN
  2DUP S" 2/" ISTR= IF 2DROP $48 B-C, $D1 B-C, $FB B-C, TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP $48 B-C, $F7 B-C, $DB B-C, TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP $48 B-C, $F7 B-C, $D3 B-C, TRUE EXIT THEN
  2DUP S" AND" ISTR= IF 2DROP $48 B-C, $23 B-C, $5D B-C, 0 B-C, X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" OR"  ISTR= IF 2DROP $48 B-C, $0B B-C, $5D B-C, 0 B-C, X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" XOR" ISTR= IF 2DROP $48 B-C, $33 B-C, $5D B-C, 0 B-C, X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" DUP" ISTR= IF 2DROP X-PUSH-TOS TRUE EXIT THEN
  2DUP S" DROP" ISTR= IF 2DROP X-POP-TOS TRUE EXIT THEN
  2DUP S" SWAP" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    $48 B-C, $89 B-C, $5D B-C, 0 B-C,
    $48 B-C, $89 B-C, $C3 B-C, TRUE EXIT THEN
  2DUP S" OVER" ISTR= IF 2DROP
    X-PUSH-TOS $48 B-C, $8B B-C, $5D B-C, 8 B-C, TRUE EXIT THEN
  2DUP S" ROT" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 8 B-C,
    $48 B-C, $8B B-C, $4D B-C, 0 B-C,
    $48 B-C, $89 B-C, $4D B-C, 8 B-C,
    $48 B-C, $89 B-C, $5D B-C, 0 B-C,
    $48 B-C, $89 B-C, $C3 B-C, TRUE EXIT THEN
  2DUP S" 2DUP" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    X-SUB-RBP16
    $48 B-C, $89 B-C, $5D B-C, 8 B-C,
    $48 B-C, $89 B-C, $45 B-C, 0 B-C, TRUE EXIT THEN
  2DUP S" 2DROP" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $5D B-C, 8 B-C, X-ADD-RBP16 TRUE EXIT THEN
  2DUP S" NIP" ISTR= IF 2DROP X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" @" ISTR= IF 2DROP $48 B-C, $8B B-C, $1B B-C, TRUE EXIT THEN
  2DUP S" !" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    $48 B-C, $89 B-C, $03 B-C,
    $48 B-C, $8B B-C, $5D B-C, 8 B-C, X-ADD-RBP16 TRUE EXIT THEN
  2DUP S" C@" ISTR= IF 2DROP $48 B-C, $0F B-C, $B6 B-C, $1B B-C, TRUE EXIT THEN
  2DUP S" C!" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    $88 B-C, $03 B-C,
    $48 B-C, $8B B-C, $5D B-C, 8 B-C, X-ADD-RBP16 TRUE EXIT THEN
  2DUP S" W@" ISTR= IF 2DROP $48 B-C, $0F B-C, $B7 B-C, $1B B-C, TRUE EXIT THEN
  2DUP S" W!" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    $66 B-C, $89 B-C, $03 B-C,
    $48 B-C, $8B B-C, $5D B-C, 8 B-C, X-ADD-RBP16 TRUE EXIT THEN
  2DUP S" L@" ISTR= IF 2DROP $8B B-C, $1B B-C, TRUE EXIT THEN
  2DUP S" L!" ISTR= IF 2DROP
    $48 B-C, $8B B-C, $45 B-C, 0 B-C,
    $89 B-C, $03 B-C,
    $48 B-C, $8B B-C, $5D B-C, 8 B-C, X-ADD-RBP16 TRUE EXIT THEN
  2DUP S" CELL+" ISTR= IF 2DROP $48 B-C, $83 B-C, $C3 B-C, 8 B-C, TRUE EXIT THEN
  2DUP S" CELLS" ISTR= IF 2DROP $48 B-C, $C1 B-C, $E3 B-C, 3 B-C, TRUE EXIT THEN
  2DUP S" CHAR+" ISTR= IF 2DROP $48 B-C, $FF B-C, $C3 B-C, TRUE EXIT THEN
  2DUP S" CHARS" ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" >R" ISTR= IF 2DROP
    $49 B-C, $83 B-C, $ED B-C, 8 B-C,
    $49 B-C, $89 B-C, $5D B-C, 0 B-C, X-POP-TOS TRUE EXIT THEN
  2DUP S" R>" ISTR= IF 2DROP
    X-PUSH-TOS $49 B-C, $8B B-C, $5D B-C, 0 B-C,
    $49 B-C, $83 B-C, $C5 B-C, 8 B-C, TRUE EXIT THEN
  2DUP S" R@" ISTR= IF 2DROP X-PUSH-TOS $49 B-C, $8B B-C, $5D B-C, 0 B-C, TRUE EXIT THEN
  2DUP S" I"  ISTR= IF 2DROP X-PUSH-TOS $49 B-C, $8B B-C, $5D B-C, 0 B-C, TRUE EXIT THEN
  2DUP S" J"  ISTR= IF 2DROP X-PUSH-TOS $49 B-C, $8B B-C, $5D B-C, 16 B-C, TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP $49 B-C, $83 B-C, $C5 B-C, 16 B-C, TRUE EXIT THEN
  2DUP S" 0="  ISTR= IF 2DROP $48 B-C, $85 B-C, $DB B-C, $94 X-SETCC-RBX TRUE EXIT THEN
  2DUP S" 0<>" ISTR= IF 2DROP $48 B-C, $85 B-C, $DB B-C, $95 X-SETCC-RBX TRUE EXIT THEN
  2DUP S" 0<"  ISTR= IF 2DROP $48 B-C, $C1 B-C, $FB B-C, 63 B-C, TRUE EXIT THEN
  2DUP S" 0>"  ISTR= IF 2DROP $48 B-C, $85 B-C, $DB B-C, $9F X-SETCC-RBX TRUE EXIT THEN
  2DUP S" ="  ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $94 X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" <>" ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $95 X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" <"  ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $9C X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" >"  ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $9F X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" <=" ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $9E X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" >=" ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $9D X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" U<" ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $92 X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DUP S" U>" ISTR= IF 2DROP $48 B-C, $39 B-C, $5D B-C, 0 B-C, $97 X-SETCC-RBX X-ADD-RBP8 TRUE EXIT THEN
  2DROP FALSE ;


\ ================================================================
\ General Register-Parameterized AMD64 Emitters & Stack Cache
\ ================================================================

VARIABLE XR-OP
VARIABLE XR-DST
VARIABLE XR-SRC
VARIABLE XR-IMM
VARIABLE XSD-DST
VARIABLE XSD-K

: X-MOV-RI (: dst:int imm:any -- )
  XR-IMM ! XR-DST !
  XR-IMM @ 0= IF
    XR-DST @ 8 >= IF 0 XR-DST @ 0 XR-DST @ X-REX THEN
    $31 B-C, 3 XR-DST @ XR-DST @ X-MODRM EXIT
  THEN
  XR-IMM @ DUP -2147483648 >= SWAP 2147483647 <= AND IF
    1 0 0 XR-DST @ X-REX $C7 B-C, 3 0 XR-DST @ X-MODRM XR-IMM @ B-D,
  ELSE
    XR-DST @ XR-IMM @ X-MOV-RI64
  THEN ;

: X-ALU-RR (: op:int dst:int src:int -- )
  XR-SRC ! XR-DST ! XR-OP !
  1 XR-SRC @ 0 XR-DST @ X-REX
  XR-OP @ 3 LSHIFT 1 OR B-C,
  3 XR-SRC @ XR-DST @ X-MODRM ;

: X-ALU-RI32 (: op:int dst:int imm:int -- )
  XR-IMM ! XR-DST ! XR-OP !
  1 0 0 XR-DST @ X-REX
  XR-IMM @ DUP -128 >= SWAP 127 <= AND IF
    $83 B-C, 3 XR-OP @ XR-DST @ X-MODRM XR-IMM @ B-C,
  ELSE
    $81 B-C, 3 XR-OP @ XR-DST @ X-MODRM XR-IMM @ B-D,
  THEN ;

: X-IMUL-RR (: dst:int src:int -- )
  XR-SRC ! XR-DST !
  1 XR-DST @ 0 XR-SRC @ X-REX
  $0F B-C, $AF B-C,
  3 XR-DST @ XR-SRC @ X-MODRM ;

: X-IMUL-RI32 (: dst:int imm:int -- )
  XR-IMM ! XR-DST !
  1 XR-DST @ 0 XR-DST @ X-REX
  XR-IMM @ DUP -128 >= SWAP 127 <= AND IF
    $6B B-C, 3 XR-DST @ XR-DST @ X-MODRM XR-IMM @ B-C,
  ELSE
    $69 B-C, 3 XR-DST @ XR-DST @ X-MODRM XR-IMM @ B-D,
  THEN ;

: X-UNARY-R (: opext:int dst:int -- )
  >R 1 0 0 R@ X-REX $F7 B-C, 3 SWAP R> X-MODRM ;

: X-INC-R (: dst:int -- )
  >R 1 0 0 R@ X-REX $FF B-C, 3 0 R> X-MODRM ;

: X-DEC-R (: dst:int -- )
  >R 1 0 0 R@ X-REX $FF B-C, 3 1 R> X-MODRM ;

: X-SHIFT-R1 (: opext:int dst:int -- )
  >R 1 0 0 R@ X-REX $D1 B-C, 3 SWAP R> X-MODRM ;

: X-SHIFT-RI (: opext:int dst:int cnt:int -- )
  DUP 1 = IF DROP X-SHIFT-R1 EXIT THEN
  >R >R 1 0 0 R@ X-REX $C1 B-C, 3 SWAP R> X-MODRM R> B-C, ;

: X-SHIFT-RCL (: opext:int dst:int -- )
  >R 1 0 0 R@ X-REX $D3 B-C, 3 SWAP R> X-MODRM ;

: X-SETCC-R (: cc:int dst:int -- )
  XR-DST !
  $0F B-C, B-C, $C0 B-C,
  1 XR-DST @ 0 0 X-REX $0F B-C, $B6 B-C, 3 XR-DST @ 0 X-MODRM
  3 XR-DST @ X-UNARY-R ;

: X-LOAD-RBP (: reg:int disp:int -- )
  XR-IMM ! XR-DST !
  1 XR-DST @ 0 R-RBP X-REX $8B B-C,
  XR-IMM @ DUP -128 >= SWAP 127 <= AND IF
    1 XR-DST @ R-RBP X-MODRM XR-IMM @ B-C,
  ELSE
    2 XR-DST @ R-RBP X-MODRM XR-IMM @ B-D,
  THEN ;

: X-STORE-RBP (: disp:int reg:int -- )
  XR-SRC ! XR-IMM !
  1 XR-SRC @ 0 R-RBP X-REX $89 B-C,
  XR-IMM @ DUP -128 >= SWAP 127 <= AND IF
    1 XR-SRC @ R-RBP X-MODRM XR-IMM @ B-C,
  ELSE
    2 XR-SRC @ R-RBP X-MODRM XR-IMM @ B-D,
  THEN ;

: X-SUB-RBP (: n:int -- )
  DUP 0= IF DROP EXIT THEN
  5 R-RBP ROT X-ALU-RI32 ;

: X-ADD-RBP (: n:int -- )
  DUP 0= IF DROP EXIT THEN
  0 R-RBP ROT X-ALU-RI32 ;

: X-SAR-DIV (: dst:int k:int -- )
  XSD-K ! XSD-DST !
  R-RAX XSD-DST @ X-MOV-RR
  XSD-K @ 1 = IF
    5 R-RAX 63 X-SHIFT-RI
    0 XSD-DST @ R-RAX X-ALU-RR
    7 XSD-DST @ X-SHIFT-R1 EXIT
  THEN
  7 R-RAX 63 X-SHIFT-RI
  5 R-RAX 64 XSD-K @ - X-SHIFT-RI
  0 XSD-DST @ R-RAX X-ALU-RR
  7 XSD-DST @ XSD-K @ X-SHIFT-RI ;

: X-EMIT-NULL-CHK (: reg:int -- )
  B-TRAP-NULL @ 0= IF DROP EXIT THEN
  >R
  1 0 0 R@ X-REX $81 B-C, 3 7 R> X-MODRM 4096 B-D,
  $73 B-C, 5 B-C,
  B-TRAP-NULL @ X-CALL-VADDR ;

: X-EMIT-DIV0-CHK (: reg:int -- )
  B-TRAP-DIV0 @ 0= IF DROP EXIT THEN
  >R
  1 R@ 0 R@ X-REX $85 B-C, 3 R@ R> X-MODRM
  $75 B-C, 5 B-C,
  B-TRAP-DIV0 @ X-CALL-VADDR ;

16 CONSTANT SC-MAX
CREATE SC-KIND SC-MAX CELLS ALLOT
CREATE SC-VAL  SC-MAX CELLS ALLOT
VARIABLE SC-SP
VARIABLE SC-PIN1
VARIABLE SC-PIN2

: SC-INIT-CANON (: -- )
  1 SC-SP ! 0 SC-KIND ! R-RBX SC-VAL !
  -1 SC-PIN1 ! -1 SC-PIN2 ! ;

: SC-REG-AT (: i:int -- reg:int )
  DUP SC-KIND SWAP CELLS + @ 0= IF SC-VAL SWAP CELLS + @ ELSE DROP -1 THEN ;

: SC-REG-USES (: reg:int -- cnt:int )
  0 SWAP
  SC-SP @ 0 ?DO
    I SC-REG-AT OVER = IF SWAP 1+ SWAP THEN
  LOOP DROP ;

: SC-SPILL-BOTTOM (: -- )
  8 X-SUB-RBP
  SC-KIND @ 0= IF
    0 SC-VAL @ X-STORE-RBP
  ELSE
    SC-VAL @ DUP -2147483648 >= OVER 2147483647 <= AND IF
      $48 B-C, $C7 B-C, $45 B-C, 0 B-C, B-D,
    ELSE
      R-RDX SWAP X-MOV-RI64
      0 R-RDX X-STORE-RBP
    THEN
  THEN
  -1 SC-SP +!
  SC-SP @ 0 ?DO
    SC-KIND I 1+ CELLS + @ SC-KIND I CELLS + !
    SC-VAL  I 1+ CELLS + @ SC-VAL  I CELLS + !
  LOOP ;

: SC-REG-POOL (: idx:int -- reg:int )
  CASE
    0 OF R-RBX ENDOF
    1 OF R-RSI ENDOF
    2 OF R-RDI ENDOF
    3 OF R-R14 ENDOF
    4 OF R-R15 ENDOF
    R-RBX SWAP
  ENDCASE ;

: SC-FREE-REG? (: -- reg:int true | false )
  5 0 ?DO
    I SC-REG-POOL
    DUP SC-PIN1 @ <> OVER SC-PIN2 @ <> AND IF
      DUP SC-REG-USES 0= IF TRUE UNLOOP EXIT THEN
    THEN DROP
  LOOP FALSE ;

: SC-ALLOC-REG (: -- reg:int )
  BEGIN
    SC-FREE-REG? IF EXIT THEN
    SC-SP @ 0= IF R-RBX EXIT THEN
    SC-SPILL-BOTTOM
  AGAIN ;

: SC-PUSH (: kind:int val:any -- )
  SC-SP @ SC-MAX >= IF SC-SPILL-BOTTOM THEN
  SC-VAL  SC-SP @ CELLS + !
  SC-KIND SC-SP @ CELLS + !
  1 SC-SP +! ;

: SC-PUSH-IMM (: v:any -- ) 1 SWAP SC-PUSH ;
: SC-PUSH-REG (: r:int -- ) 0 SWAP SC-PUSH ;
: SC-PUSH-ADDR (: va:any -- )
  PIE-MODE @ IF
    -1 SC-PIN1 ! -1 SC-PIN2 !
    SC-ALLOC-REG DUP ROT X-LEA-RIP
    SC-PUSH-REG
  ELSE
    SC-PUSH-IMM
  THEN ;

: SC-POP (: -- kind:int val:any )
  -1 SC-SP +!
  SC-KIND SC-SP @ CELLS + @
  SC-VAL  SC-SP @ CELLS + @ ;

VARIABLE SCE-NEED
VARIABLE SCE-I
: SC-ENSURE (: n:int -- )
  DUP SC-SP @ <= IF DROP EXIT THEN
  SC-SP @ - SCE-NEED !
  SC-SP @ 0> IF
    SC-SP @ 1- BEGIN DUP 0>= WHILE
      DUP SC-KIND SWAP CELLS + @ OVER SCE-NEED @ + CELLS SC-KIND + !
      DUP SC-VAL  SWAP CELLS + @ OVER SCE-NEED @ + CELLS SC-VAL  + !
      1-
    REPEAT DROP
  THEN
  SCE-NEED @ 0 ?DO 1 SC-KIND I CELLS + ! LOOP
  SCE-NEED @ SC-SP +!
  -1 SC-PIN1 ! -1 SC-PIN2 !
  SCE-NEED @ 1- SCE-I !
  BEGIN SCE-I @ 0>= WHILE
    SC-ALLOC-REG
    DUP SCE-NEED @ SCE-I @ - 1- CELLS X-LOAD-RBP
    0 SC-KIND SCE-I @ CELLS + !
    SC-VAL SCE-I @ CELLS + !
    -1 SCE-I +!
  REPEAT
  SCE-NEED @ CELLS X-ADD-RBP ;

: SC-FLUSH (: -- )
  SC-SP @ 0= IF
    R-RBX 0 X-LOAD-RBP
    8 X-ADD-RBP
    SC-INIT-CANON EXIT
  THEN
  SC-SP @ 1 = IF
    SC-KIND @ 0= IF
      SC-VAL @ R-RBX <> IF R-RBX SC-VAL @ X-MOV-RR THEN
    ELSE
      R-RBX SC-VAL @ X-MOV-RI
    THEN
    SC-INIT-CANON EXIT
  THEN
  SC-SP @ 1- CELLS X-SUB-RBP
  SC-SP @ 1- 0 ?DO
    SC-SP @ 2 - I -
    DUP SC-KIND SWAP CELLS + @ 0= IF
      I CELLS SWAP SC-VAL SWAP CELLS + @ X-STORE-RBP
    ELSE
      SC-VAL SWAP CELLS + @
      DUP -2147483648 >= OVER 2147483647 <= AND IF
        $48 B-C, $C7 B-C,
        I CELLS DUP -128 >= OVER 127 <= AND IF
          $45 B-C, B-C,
        ELSE
          $85 B-C, B-D,
        THEN
        B-D,
      ELSE
        R-RDX SWAP X-MOV-RI64
        I CELLS R-RDX X-STORE-RBP
      THEN
    THEN
  LOOP
  SC-SP @ 1- DUP SC-KIND SWAP CELLS + @ 0= IF
    SC-VAL SWAP CELLS + @ R-RBX SWAP X-MOV-RR
  ELSE
    SC-VAL SWAP CELLS + @ R-RBX SWAP X-MOV-RI
  THEN
  SC-INIT-CANON ;

: SC-POP-TO-REG (: dst:int -- )
  SC-SP @ 0= IF
    0 X-LOAD-RBP 8 X-ADD-RBP EXIT
  THEN
  SC-POP SWAP 0= IF X-MOV-RR ELSE X-MOV-RI THEN ;

: SC-WRITE-REG (: k:int v:any -- dst:int )
  SWAP 0= IF
    DUP SC-REG-USES 0= IF EXIT THEN
    DUP SC-PIN1 ! SC-ALLOC-REG -1 SC-PIN1 !
    DUP ROT X-MOV-RR EXIT
  THEN
  SC-ALLOC-REG DUP ROT X-MOV-RI ;

: SC-MAT-REG (: k:int v:any -- reg:int )
  SWAP 0= IF EXIT THEN
  SC-ALLOC-REG DUP ROT X-MOV-RI ;

: SC-DUP (: -- )
  1 SC-ENSURE
  SC-KIND SC-SP @ 1- CELLS + @
  SC-VAL  SC-SP @ 1- CELLS + @
  SC-PUSH ;

: SC-DROP (: -- )
  SC-SP @ 0> IF -1 SC-SP +! ELSE 8 X-ADD-RBP THEN ;

: SC-2DROP (: -- )
  SC-SP @ 2 >= IF -2 SC-SP +! EXIT THEN
  2 SC-SP @ - CELLS X-ADD-RBP 0 SC-SP ! ;

: SC-NIP (: -- )
  SC-SP @ 2 >= IF
    SC-KIND SC-SP @ 1- CELLS + @ SC-KIND SC-SP @ 2 - CELLS + !
    SC-VAL  SC-SP @ 1- CELLS + @ SC-VAL  SC-SP @ 2 - CELLS + !
    -1 SC-SP +! EXIT
  THEN
  1 SC-ENSURE 8 X-ADD-RBP ;

: SC-SWAP (: -- )
  2 SC-ENSURE
  SC-KIND SC-SP @ 2 - CELLS + @
  SC-KIND SC-SP @ 1- CELLS + @
  SC-KIND SC-SP @ 2 - CELLS + !
  SC-KIND SC-SP @ 1- CELLS + !
  SC-VAL  SC-SP @ 2 - CELLS + @
  SC-VAL  SC-SP @ 1- CELLS + @
  SC-VAL  SC-SP @ 2 - CELLS + !
  SC-VAL  SC-SP @ 1- CELLS + ! ;

: SC-OVER (: -- )
  2 SC-ENSURE
  SC-KIND SC-SP @ 2 - CELLS + @
  SC-VAL  SC-SP @ 2 - CELLS + @
  SC-PUSH ;

: SC-TUCK (: -- ) SC-SWAP SC-OVER ;

: SC-ROT (: -- )
  3 SC-ENSURE
  SC-KIND SC-SP @ 3 - CELLS + @ >R
  SC-KIND SC-SP @ 2 - CELLS + @ SC-KIND SC-SP @ 3 - CELLS + !
  SC-KIND SC-SP @ 1- CELLS + @ SC-KIND SC-SP @ 2 - CELLS + !
  R> SC-KIND SC-SP @ 1- CELLS + !
  SC-VAL  SC-SP @ 3 - CELLS + @ >R
  SC-VAL  SC-SP @ 2 - CELLS + @ SC-VAL  SC-SP @ 3 - CELLS + !
  SC-VAL  SC-SP @ 1- CELLS + @ SC-VAL  SC-SP @ 2 - CELLS + !
  R> SC-VAL  SC-SP @ 1- CELLS + ! ;

: SC-MROT (: -- ) SC-ROT SC-ROT ;

: SC-2DUP (: -- )
  2 SC-ENSURE
  SC-OVER SC-OVER ;

: SC-BOOL>INT (: f:bool -- n:int ) IF -1 ELSE 0 THEN ;

VARIABLE SCU-K
VARIABLE SCU-V
: SC-UNARY (: ukind:int -- )
  1 SC-ENSURE
  SC-POP SCU-V ! SCU-K !
  SCU-K @ 0<> IF
    SCU-V @ SWAP CASE
      0 OF 1+ ENDOF
      1 OF 1- ENDOF
      2 OF 2* ENDOF
      3 OF 2/ ENDOF
      4 OF NEGATE ENDOF
      5 OF INVERT ENDOF
      6 OF CELLS ENDOF
      7 OF 8 + ENDOF
      8 OF 1+ ENDOF
      9  OF 0=  SC-BOOL>INT ENDOF
      10 OF 0<> SC-BOOL>INT ENDOF
      11 OF 0<  SC-BOOL>INT ENDOF
      12 OF 0>  SC-BOOL>INT ENDOF
      NIP 0 SWAP
    ENDCASE
    SC-PUSH-IMM EXIT
  THEN
  DUP 9 >= OVER 11 <> AND IF
    SCU-V @ SC-REG-USES 0= IF SCU-V @ ELSE
      SCU-V @ SC-PIN1 ! SC-ALLOC-REG -1 SC-PIN1 !
    THEN
    1 SCU-V @ 0 SCU-V @ X-REX $85 B-C, 3 SCU-V @ SCU-V @ X-MODRM
    SWAP CASE
      9  OF $94 ENDOF
      10 OF $95 ENDOF
      12 OF $9F ENDOF
      $94 SWAP
    ENDCASE
    OVER X-SETCC-R
    SC-PUSH-REG EXIT
  THEN
  SCU-K @ SCU-V @ SC-WRITE-REG SWAP
  CASE
    0  OF DUP X-INC-R ENDOF
    1  OF DUP X-DEC-R ENDOF
    2  OF 4 OVER X-SHIFT-R1 ENDOF
    3  OF 7 OVER X-SHIFT-R1 ENDOF
    4  OF 3 OVER X-UNARY-R ENDOF
    5  OF 2 OVER X-UNARY-R ENDOF
    6  OF 4 OVER 3 X-SHIFT-RI ENDOF
    7  OF 0 OVER 8 X-ALU-RI32 ENDOF
    8  OF DUP X-INC-R ENDOF
    11 OF 7 OVER 63 X-SHIFT-RI ENDOF
  ENDCASE
  SC-PUSH-REG ;

: SC-CMP-CC (: bkind:int -- cc:int )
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

: SC-FLIP-CMP (: bkind:int -- bkind':int )
  CASE
    12 OF 13 ENDOF
    13 OF 12 ENDOF
    14 OF 15 ENDOF
    15 OF 14 ENDOF
    16 OF 17 ENDOF
    17 OF 16 ENDOF
    DUP
  ENDCASE ;

: SC-COMM-CMP? (: bkind:int -- flag:bool )
  DUP 0= OVER 2 = OR OVER 3 = OR OVER 4 = OR OVER 5 = OR
  OVER 10 >= ROT 17 <= AND OR ;

VARIABLE SCB-OP
VARIABLE SCB-K1
VARIABLE SCB-V1
VARIABLE SCB-K2
VARIABLE SCB-V2
VARIABLE SCB-DST

: SC-ALLOC-DST-BIN (: -- dst:int )
  SCB-K1 @ 0= IF
    SCB-V1 @ SC-REG-USES 0= IF SCB-V1 @ EXIT THEN
  THEN
  SCB-K1 @ 0= IF SCB-V1 @ ELSE -1 THEN SC-PIN1 !
  SCB-K2 @ 0= IF SCB-V2 @ ELSE -1 THEN SC-PIN2 !
  SC-ALLOC-REG
  -1 SC-PIN1 ! -1 SC-PIN2 !
  DUP SCB-K1 @ 0= IF SCB-V1 @ X-MOV-RR ELSE SCB-V1 @ X-MOV-RI THEN ;

: SC-ALLOC-CMP-DST (: -- dst:int )
  SCB-K1 @ 0= IF
    SCB-V1 @ SC-REG-USES 0= IF SCB-V1 @ EXIT THEN
  THEN
  SCB-K1 @ 0= IF SCB-V1 @ ELSE -1 THEN SC-PIN1 !
  SCB-K2 @ 0= IF SCB-V2 @ ELSE -1 THEN SC-PIN2 !
  SC-ALLOC-REG
  -1 SC-PIN1 ! -1 SC-PIN2 ! ;

: SC-SWAP-OPS (: -- )
  SCB-K1 @ SCB-K2 @ SCB-K1 ! SCB-K2 !
  SCB-V1 @ SCB-V2 @ SCB-V1 ! SCB-V2 !
  SCB-OP @ SC-FLIP-CMP SCB-OP ! ;

: SC-BINOP (: bkind:int -- )
  SCB-OP !
  2 SC-ENSURE
  SC-POP SCB-V2 ! SCB-K2 !
  SC-POP SCB-V1 ! SCB-K1 !
  SCB-K1 @ 0<> SCB-K2 @ 0<> AND IF
    SCB-V1 @ SCB-V2 @ SCB-OP @ CASE
      0  OF + ENDOF
      1  OF - ENDOF
      2  OF * ENDOF
      3  OF AND ENDOF
      4  OF OR ENDOF
      5  OF XOR ENDOF
      6  OF LSHIFT ENDOF
      7  OF RSHIFT ENDOF
      10 OF =  SC-BOOL>INT ENDOF
      11 OF <> SC-BOOL>INT ENDOF
      12 OF <  SC-BOOL>INT ENDOF
      13 OF >  SC-BOOL>INT ENDOF
      14 OF <= SC-BOOL>INT ENDOF
      15 OF >= SC-BOOL>INT ENDOF
      16 OF U< SC-BOOL>INT ENDOF
      17 OF U> SC-BOOL>INT ENDOF
      NIP NIP 0 SWAP
    ENDCASE
    SC-PUSH-IMM EXIT
  THEN
  SCB-K1 @ 0<> SCB-K2 @ 0= AND IF
    SCB-OP @ SC-COMM-CMP? IF
      SC-SWAP-OPS
    ELSE SCB-OP @ 1 = SCB-V1 @ 0= AND IF
      SCB-K2 @ SCB-V2 @ SC-WRITE-REG
      3 OVER X-UNARY-R SC-PUSH-REG EXIT
    THEN THEN
  THEN
  SCB-K1 @ 0= SCB-K2 @ 0= AND IF
    SCB-OP @ SC-COMM-CMP? IF
      SCB-V1 @ SC-REG-USES 0> SCB-V2 @ SC-REG-USES 0= AND IF
        SC-SWAP-OPS
      THEN
    THEN
  THEN
  SCB-K2 @ 0<> IF
    SCB-OP @ 2 = SCB-V2 @ 0= AND IF 0 SC-PUSH-IMM EXIT THEN
    SCB-OP @ 3 = SCB-V2 @ 0= AND IF 0 SC-PUSH-IMM EXIT THEN
    SCB-OP @ 6 = SCB-OP @ 7 = OR IF
      SCB-V2 @ DUP 0< SWAP 64 >= OR IF 0 SC-PUSH-IMM EXIT THEN
    THEN
    SCB-OP @ 0= SCB-OP @ 1 = OR SCB-OP @ 4 = OR SCB-OP @ 5 = OR
    SCB-OP @ 6 = OR SCB-OP @ 7 = OR SCB-V2 @ 0= AND IF
      SCB-K1 @ SCB-V1 @ SC-PUSH EXIT
    THEN
    SCB-OP @ 2 = SCB-V2 @ 1 = AND IF SCB-K1 @ SCB-V1 @ SC-PUSH EXIT THEN
    SCB-OP @ 3 = SCB-V2 @ -1 = AND IF SCB-K1 @ SCB-V1 @ SC-PUSH EXIT THEN
    SCB-OP @ 2 = IF
      SCB-V2 @ POW2-SHIFT? IF
        >R SCB-K1 @ SCB-V1 @ SC-WRITE-REG
        DUP 4 SWAP R> X-SHIFT-RI SC-PUSH-REG EXIT
      THEN
    THEN
    SCB-OP @ 6 = IF
      SCB-K1 @ SCB-V1 @ SC-WRITE-REG
      4 OVER SCB-V2 @ X-SHIFT-RI SC-PUSH-REG EXIT
    THEN
    SCB-OP @ 7 = IF
      SCB-K1 @ SCB-V1 @ SC-WRITE-REG
      5 OVER SCB-V2 @ X-SHIFT-RI SC-PUSH-REG EXIT
    THEN
    SCB-V2 @ -2147483648 >= SCB-V2 @ 2147483647 <= AND IF
      SCB-OP @ 10 >= IF
        SC-ALLOC-CMP-DST SCB-DST !
        7 SCB-V1 @ SCB-V2 @ X-ALU-RI32
        SCB-OP @ SC-CMP-CC SCB-DST @ X-SETCC-R
        SCB-DST @ SC-PUSH-REG EXIT
      THEN
      SC-ALLOC-DST-BIN SCB-DST !
      SCB-OP @ CASE
        0 OF 0 SCB-DST @ SCB-V2 @ X-ALU-RI32 ENDOF
        1 OF 5 SCB-DST @ SCB-V2 @ X-ALU-RI32 ENDOF
        2 OF SCB-DST @ SCB-V2 @ X-IMUL-RI32 ENDOF
        3 OF 4 SCB-DST @ SCB-V2 @ X-ALU-RI32 ENDOF
        4 OF 1 SCB-DST @ SCB-V2 @ X-ALU-RI32 ENDOF
        5 OF 6 SCB-DST @ SCB-V2 @ X-ALU-RI32 ENDOF
      ENDCASE
      SCB-DST @ SC-PUSH-REG EXIT
    THEN
    R-RAX SCB-V2 @ X-MOV-RI64
    0 SCB-K2 ! R-RAX SCB-V2 !
  THEN
  SCB-OP @ 10 >= IF
    SC-ALLOC-CMP-DST SCB-DST !
    SCB-K1 @ 0<> IF
      R-RAX SCB-V1 @ X-MOV-RI
      7 R-RAX SCB-V2 @ X-ALU-RR
    ELSE
      7 SCB-V1 @ SCB-V2 @ X-ALU-RR
    THEN
    SCB-OP @ SC-CMP-CC SCB-DST @ X-SETCC-R
    SCB-DST @ SC-PUSH-REG EXIT
  THEN
  SCB-OP @ 6 = SCB-OP @ 7 = OR IF
    SCB-K1 @ 0= IF SCB-V1 @ ELSE -1 THEN SC-PIN1 !
    SCB-K2 @ 0= IF SCB-V2 @ ELSE -1 THEN SC-PIN2 !
    SCB-K1 @ 0= SCB-V1 @ SC-REG-USES 0= AND IF
      SCB-V1 @
    ELSE
      SC-ALLOC-REG DUP SCB-K1 @ 0= IF SCB-V1 @ X-MOV-RR ELSE SCB-V1 @ X-MOV-RI THEN
    THEN
    -1 SC-PIN1 ! -1 SC-PIN2 !
    R-RCX SCB-V2 @ X-MOV-RR
    SCB-OP @ 6 = IF 4 ELSE 5 THEN OVER X-SHIFT-RCL
    SC-PUSH-REG EXIT
  THEN
  SC-ALLOC-DST-BIN SCB-DST !
  SCB-OP @ CASE
    0 OF 0 SCB-DST @ SCB-V2 @ X-ALU-RR ENDOF
    1 OF 5 SCB-DST @ SCB-V2 @ X-ALU-RR ENDOF
    2 OF SCB-DST @ SCB-V2 @ X-IMUL-RR ENDOF
    3 OF 4 SCB-DST @ SCB-V2 @ X-ALU-RR ENDOF
    4 OF 1 SCB-DST @ SCB-V2 @ X-ALU-RR ENDOF
    5 OF 6 SCB-DST @ SCB-V2 @ X-ALU-RR ENDOF
  ENDCASE
  SCB-DST @ SC-PUSH-REG ;

\ Fetches and stores take the access size in bytes: 1, 2, 4 or 8. Narrow
\ fetches zero-extend (movzx; a 32-bit mov clears the upper half).
VARIABLE SCF-SZ
: SC-FETCH (: size:int -- )
  SCF-SZ ! 1 SC-ENSURE
  SC-POP SC-WRITE-REG
  CUR-WORD-SAFE-CHK @ 0<> IF DUP X-EMIT-NULL-CHK THEN
  >R SCF-SZ @ 4 = IF 0 ELSE 1 THEN R@ 0 R@ X-REX
  SCF-SZ @ 1 = IF $0F B-C, $B6 B-C, ELSE
  SCF-SZ @ 2 = IF $0F B-C, $B7 B-C, ELSE $8B B-C, THEN THEN
  0 R@ R@ X-MODRM R>
  SC-PUSH-REG ;

VARIABLE SCS-A
VARIABLE SCS-SZ
: SC-STORE (: size:int -- )
  DUP SCS-SZ ! 1 = >R 2 SC-ENSURE
  SC-POP SWAP 0= IF
    SCS-A !
  ELSE
    R-RAX SWAP X-MOV-RI R-RAX SCS-A !
  THEN
  CUR-WORD-SAFE-CHK @ 0<> IF SCS-A @ X-EMIT-NULL-CHK THEN
  SC-POP
  R> IF
    SWAP 0= IF
      R-RCX SWAP X-MOV-RR
      0 0 0 SCS-A @ X-REX $88 B-C, 0 R-RCX SCS-A @ X-MODRM
    ELSE
      0 0 0 SCS-A @ X-REX $C6 B-C, 0 0 SCS-A @ X-MODRM 255 AND B-C,
    THEN
  ELSE SCS-SZ @ 8 <> IF
    \ 16 bits: operand-size prefix; 32 bits: no REX.W.
    SCS-SZ @ 2 = IF $66 B-C, THEN
    SWAP 0= IF
      >R 0 R@ 0 SCS-A @ X-REX $89 B-C, 0 R> SCS-A @ X-MODRM
    ELSE
      0 0 0 SCS-A @ X-REX $C7 B-C, 0 0 SCS-A @ X-MODRM
      SCS-SZ @ 2 = IF B-W, ELSE B-D, THEN
    THEN
  ELSE
    SWAP 0= IF
      >R 1 R@ 0 SCS-A @ X-REX $89 B-C, 0 R> SCS-A @ X-MODRM
    ELSE
      DUP -2147483648 >= OVER 2147483647 <= AND IF
        1 0 0 SCS-A @ X-REX $C7 B-C, 0 0 SCS-A @ X-MODRM B-D,
      ELSE
        R-RCX SWAP X-MOV-RI64
        1 R-RCX 0 SCS-A @ X-REX $89 B-C, 0 R-RCX SCS-A @ X-MODRM
      THEN
    THEN
  THEN THEN ;

: SC-TOR (: -- )
  1 SC-ENSURE
  $49 B-C, $83 B-C, $ED B-C, 8 B-C,
  SC-POP SWAP 0= IF
    >R 1 R@ 0 R-R13 X-REX $89 B-C, 1 R> R-R13 X-MODRM 0 B-C,
  ELSE
    DUP -2147483648 >= OVER 2147483647 <= AND IF
      $49 B-C, $C7 B-C, $45 B-C, 0 B-C, B-D,
    ELSE
      R-RCX SWAP X-MOV-RI64
      $49 B-C, $89 B-C, $4D B-C, 0 B-C,
    THEN
  THEN ;

: SC-RLOAD (: disp:int -- )
  -1 SC-PIN1 ! -1 SC-PIN2 !
  SC-ALLOC-REG
  DUP >R 1 R@ 0 R-R13 X-REX $8B B-C, 1 R> R-R13 X-MODRM SWAP B-C,
  SC-PUSH-REG ;

: SC-RFROM (: -- )
  0 SC-RLOAD
  $49 B-C, $83 B-C, $C5 B-C, 8 B-C, ;

: SC-DIV-POW2? (: -- flag:bool )
  SC-SP @ 0= IF FALSE EXIT THEN
  SC-KIND SC-SP @ 1- CELLS + @ 0= IF FALSE EXIT THEN
  SC-VAL  SC-SP @ 1- CELLS + @ POW2-SHIFT? 0= IF FALSE EXIT THEN
  -1 SC-SP +!
  >R
  1 SC-ENSURE
  SC-POP SC-WRITE-REG
  DUP R> X-SAR-DIV
  SC-PUSH-REG TRUE ;

: SC-EMIT-INLINE? (: na:addr nu:int -- flag:bool )
  2DUP S" +"      ISTR= IF 2DROP 0 SC-BINOP TRUE EXIT THEN
  2DUP S" -"      ISTR= IF 2DROP 1 SC-BINOP TRUE EXIT THEN
  2DUP S" *"      ISTR= IF 2DROP 2 SC-BINOP TRUE EXIT THEN
  2DUP S" AND"    ISTR= IF 2DROP 3 SC-BINOP TRUE EXIT THEN
  2DUP S" OR"     ISTR= IF 2DROP 4 SC-BINOP TRUE EXIT THEN
  2DUP S" XOR"    ISTR= IF 2DROP 5 SC-BINOP TRUE EXIT THEN
  2DUP S" LSHIFT" ISTR= IF 2DROP 6 SC-BINOP TRUE EXIT THEN
  2DUP S" RSHIFT" ISTR= IF 2DROP 7 SC-BINOP TRUE EXIT THEN
  2DUP S" ="      ISTR= IF 2DROP 10 SC-BINOP TRUE EXIT THEN
  2DUP S" <>"     ISTR= IF 2DROP 11 SC-BINOP TRUE EXIT THEN
  2DUP S" <"      ISTR= IF 2DROP 12 SC-BINOP TRUE EXIT THEN
  2DUP S" >"      ISTR= IF 2DROP 13 SC-BINOP TRUE EXIT THEN
  2DUP S" <="     ISTR= IF 2DROP 14 SC-BINOP TRUE EXIT THEN
  2DUP S" >="     ISTR= IF 2DROP 15 SC-BINOP TRUE EXIT THEN
  2DUP S" U<"     ISTR= IF 2DROP 16 SC-BINOP TRUE EXIT THEN
  2DUP S" U>"     ISTR= IF 2DROP 17 SC-BINOP TRUE EXIT THEN
  2DUP S" /"      ISTR= IF 2DROP SC-DIV-POW2? EXIT THEN
  2DUP S" 1+"     ISTR= IF 2DROP 0 SC-UNARY TRUE EXIT THEN
  2DUP S" 1-"     ISTR= IF 2DROP 1 SC-UNARY TRUE EXIT THEN
  2DUP S" 2*"     ISTR= IF 2DROP 2 SC-UNARY TRUE EXIT THEN
  2DUP S" 2/"     ISTR= IF 2DROP 3 SC-UNARY TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF 2DROP 4 SC-UNARY TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP 5 SC-UNARY TRUE EXIT THEN
  2DUP S" CELLS"  ISTR= IF 2DROP 6 SC-UNARY TRUE EXIT THEN
  2DUP S" CELL+"  ISTR= IF 2DROP 7 SC-UNARY TRUE EXIT THEN
  2DUP S" CHAR+"  ISTR= IF 2DROP 8 SC-UNARY TRUE EXIT THEN
  2DUP S" CHARS"  ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" 0="     ISTR= IF 2DROP 9 SC-UNARY TRUE EXIT THEN
  2DUP S" 0<>"    ISTR= IF 2DROP 10 SC-UNARY TRUE EXIT THEN
  2DUP S" 0<"     ISTR= IF 2DROP 11 SC-UNARY TRUE EXIT THEN
  2DUP S" 0>"     ISTR= IF 2DROP 12 SC-UNARY TRUE EXIT THEN
  2DUP S" DUP"    ISTR= IF 2DROP SC-DUP TRUE EXIT THEN
  2DUP S" DROP"   ISTR= IF 2DROP SC-DROP TRUE EXIT THEN
  2DUP S" 2DROP"  ISTR= IF 2DROP SC-2DROP TRUE EXIT THEN
  2DUP S" NIP"    ISTR= IF 2DROP SC-NIP TRUE EXIT THEN
  2DUP S" SWAP"   ISTR= IF 2DROP SC-SWAP TRUE EXIT THEN
  2DUP S" OVER"   ISTR= IF 2DROP SC-OVER TRUE EXIT THEN
  2DUP S" TUCK"   ISTR= IF 2DROP SC-TUCK TRUE EXIT THEN
  2DUP S" ROT"    ISTR= IF 2DROP SC-ROT TRUE EXIT THEN
  2DUP S" -ROT"   ISTR= IF 2DROP SC-MROT TRUE EXIT THEN
  2DUP S" 2DUP"   ISTR= IF 2DROP SC-2DUP TRUE EXIT THEN
  2DUP S" @"      ISTR= IF 2DROP 8 SC-FETCH TRUE EXIT THEN
  2DUP S" C@"     ISTR= IF 2DROP 1 SC-FETCH TRUE EXIT THEN
  2DUP S" W@"     ISTR= IF 2DROP 2 SC-FETCH TRUE EXIT THEN
  2DUP S" L@"     ISTR= IF 2DROP 4 SC-FETCH TRUE EXIT THEN
  2DUP S" !"      ISTR= IF 2DROP 8 SC-STORE TRUE EXIT THEN
  2DUP S" C!"     ISTR= IF 2DROP 1 SC-STORE TRUE EXIT THEN
  2DUP S" W!"     ISTR= IF 2DROP 2 SC-STORE TRUE EXIT THEN
  2DUP S" L!"     ISTR= IF 2DROP 4 SC-STORE TRUE EXIT THEN
  2DUP S" >R"     ISTR= IF 2DROP SC-TOR TRUE EXIT THEN
  2DUP S" R>"     ISTR= IF 2DROP SC-RFROM TRUE EXIT THEN
  2DUP S" R@"     ISTR= IF 2DROP 0 SC-RLOAD TRUE EXIT THEN
  2DUP S" I"      ISTR= IF 2DROP 0 SC-RLOAD TRUE EXIT THEN
  2DUP S" J"      ISTR= IF 2DROP 16 SC-RLOAD TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF 2DROP $49 B-C, $83 B-C, $C5 B-C, 16 B-C, TRUE EXIT THEN
  2DROP FALSE ;

CREATE CF-STK 256 CELLS ALLOT
VARIABLE CF-SP
: CF-PUSH (: x:any -- ) CF-STK CF-SP @ CELLS + ! 1 CF-SP +! ;
: CF-POP  (: -- x:any ) -1 CF-SP +! CF-STK CF-SP @ CELLS + @ ;

CREATE LVE-STK 64 CELLS ALLOT
VARIABLE LVE-SP

: AMD64-EMIT-JZ0-SC (: -- patch:addr )
  R-RAX SC-POP-TO-REG
  SC-FLUSH
  $48 B-C, $85 B-C, $C0 B-C,
  $0F B-C, $84 B-C, B-HERE B-VADDR 0 B-D, ;

: AMD64-PATCH-LEAVES (: base:int -- )
  >R
  BEGIN LVE-SP @ R@ > WHILE
    -1 LVE-SP +!
    LVE-STK LVE-SP @ CELLS + @ B-HERE B-VADDR X-PATCH-REL32
  REPEAT R> DROP ;

: AMD64-COMPILE-IR-IMPL (: ir:addr len:int wva:addr -- xt:addr clen:int )
  B-PREP-SAFE-CHK
  OPT-COPY OPT-SIMPLIFY
  0 CF-SP ! 0 LVE-SP !
  SC-INIT-CANON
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
          R> IR-ARG1 + @ SC-PUSH-ADDR
        ELSE
          R> IR-ARG1 + @ SC-PUSH-IMM
        THEN
        1+
      ENDOF

      OP-SLIT OF
        R@ IR-ARG1 + @ SC-PUSH-ADDR
        R> IR-ARG2 + @ SC-PUSH-IMM
        1+
      ENDOF

      OP-DOTS OF
        SC-FLUSH
        PIE-MODE @ IF
          X-PUSH-TOS R-RBX R@ IR-ARG1 + @ X-LEA-RIP
        ELSE
          R@ IR-ARG1 + @ X-LIT
        THEN
        R> IR-ARG2 + @ X-LIT
        CUR-DOTS-HDR @ ?DUP IF
          B-V>H HDR-XT + @ X-CALL-VADDR
        THEN
        1+
      ENDOF

      OP-CALL OF
        SC-SP @ 1 = IF
          SC-KIND @ 0= SC-VAL @ R-RBX = AND IF
            DUP 1+ OPT-LEN @ < IF
              DUP S" OVER" CALL-NAME? OVER 1+ S" +" CALL-NAME? AND IF
                $48 B-C, $03 B-C, $5D B-C, 0 B-C, 2 + FALSE
              ELSE TRUE THEN
            ELSE TRUE THEN
          ELSE TRUE THEN
        ELSE TRUE THEN
        IF
          R@ IR-ARG1 + @ B-HDR-NAME SC-EMIT-INLINE? IF
            R> DROP 1+
          ELSE
            SC-FLUSH
            CUR-WORD-SAFE-CHK @ 0<> IF
              R@ IR-ARG1 + @ B-HDR-NAME B-DIV-NAME? IF
                R-RBX X-EMIT-DIV0-CHK
              THEN
            THEN
            DUP 1+ OPT-LEN @ < IF
              DUP 1+ OPT-IR@ IR-OP + @ OP-EXIT = IF
                R> IR-ARG1 + @ B-V>H HDR-XT + @ X-JMP-VADDR
                2 +
              ELSE
                R> IR-ARG1 + @ B-V>H HDR-XT + @ X-CALL-VADDR 1+
              THEN
            ELSE
              R> IR-ARG1 + @ B-V>H HDR-XT + @ X-JMP-VADDR
              R> DROP TRUE >R 1+
            THEN
          THEN
        ELSE
          R> DROP
        THEN
      ENDOF

      OP-RECURSE OF
        SC-FLUSH
        DUP 1+ OPT-LEN @ = IF
          R> DROP CUR-CODE-START @ X-JMP-VADDR
          R> DROP TRUE >R 1+
        ELSE
          R> DROP CUR-CODE-START @ X-CALL-VADDR 1+
        THEN
      ENDOF

      OP-EXIT OF
        R> DROP SC-FLUSH X-RET 1+
      ENDOF

      OP-IF OF
        R> DROP
        AMD64-EMIT-JZ0-SC
        CF-PUSH
        1+
      ENDOF

      OP-ELSE OF
        R> DROP
        SC-FLUSH
        $E9 B-C, B-HERE B-VADDR 0 B-D,
        CF-POP B-HERE B-VADDR X-PATCH-REL32
        CF-PUSH
        1+
      ENDOF

      OP-THEN OF
        R> DROP
        SC-FLUSH
        CF-POP B-HERE B-VADDR X-PATCH-REL32
        1+
      ENDOF

      OP-BEGIN OF
        R> DROP
        SC-FLUSH
        B-HERE B-VADDR CF-PUSH
        1+
      ENDOF

      OP-WHILE OF
        R> DROP
        AMD64-EMIT-JZ0-SC
        CF-POP SWAP CF-PUSH CF-PUSH
        1+
      ENDOF

      OP-REPEAT OF
        R> DROP
        SC-FLUSH
        CF-POP X-JMP-VADDR
        CF-POP B-HERE B-VADDR X-PATCH-REL32
        1+
      ENDOF

      OP-UNTIL OF
        R> DROP
        R-RAX SC-POP-TO-REG
        SC-FLUSH
        $48 B-C, $85 B-C, $C0 B-C,
        $0F B-C, $84 B-C,
        CF-POP B-HERE 4 + B-VADDR - B-D,
        1+
      ENDOF

      OP-AGAIN OF
        R> DROP
        SC-FLUSH
        CF-POP X-JMP-VADDR
        1+
      ENDOF

      OP-DO OF
        R> DROP
        R-RCX SC-POP-TO-REG
        R-RAX SC-POP-TO-REG
        SC-FLUSH
        $49 B-C, $83 B-C, $ED B-C, 16 B-C,
        $49 B-C, $89 B-C, $45 B-C, 8 B-C,
        $49 B-C, $89 B-C, $4D B-C, 0 B-C,
        B-HERE B-VADDR CF-PUSH
        LVE-SP @ CF-PUSH
        1+
      ENDOF

      OP-QDO OF
        R> DROP
        LVE-SP @ CF-PUSH
        R-RCX SC-POP-TO-REG
        R-RAX SC-POP-TO-REG
        SC-FLUSH
        $48 B-C, $39 B-C, $C8 B-C,
        $0F B-C, $84 B-C, B-HERE B-VADDR
        LVE-STK LVE-SP @ CELLS + ! 1 LVE-SP +!
        0 B-D,
        $49 B-C, $83 B-C, $ED B-C, 16 B-C,
        $49 B-C, $89 B-C, $45 B-C, 8 B-C,
        $49 B-C, $89 B-C, $4D B-C, 0 B-C,
        B-HERE B-VADDR CF-PUSH
        CF-POP CF-POP SWAP CF-PUSH CF-PUSH
        1+
      ENDOF

      OP-LEAVE OF
        R> DROP
        SC-FLUSH
        $49 B-C, $83 B-C, $C5 B-C, 16 B-C,
        $E9 B-C, B-HERE B-VADDR
        LVE-STK LVE-SP @ CELLS + ! 1 LVE-SP +!
        0 B-D,
        1+
      ENDOF

      OP-LOOP OF
        R> DROP
        SC-FLUSH
        CF-POP >R
        CF-POP
        $49 B-C, $FF B-C, $45 B-C, 0 B-C,
        $49 B-C, $8B B-C, $45 B-C, 0 B-C,
        $49 B-C, $3B B-C, $45 B-C, 8 B-C,
        $0F B-C, $85 B-C,
        B-HERE 4 + B-VADDR - B-D,
        $49 B-C, $83 B-C, $C5 B-C, 16 B-C,
        R> AMD64-PATCH-LEAVES
        1+
      ENDOF

      OP-PLOOP OF
        R> DROP
        CF-POP >R
        CF-POP
        R-RCX SC-POP-TO-REG
        SC-FLUSH
        $49 B-C, $8B B-C, $45 B-C, 0 B-C,
        $49 B-C, $2B B-C, $45 B-C, 8 B-C,
        $48 B-C, $0F B-C, $BA B-C, $F8 B-C, 63 B-C,
        $49 B-C, $01 B-C, $4D B-C, 0 B-C,
        $48 B-C, $01 B-C, $C8 B-C,
        $0F B-C, $81 B-C,
        B-HERE 4 + B-VADDR - B-D,
        $49 B-C, $83 B-C, $C5 B-C, 16 B-C,
        R> AMD64-PATCH-LEAVES
        1+
      ENDOF

      OP-DOES OF
        SC-FLUSH
        X-PUSH-TOS
        PIE-MODE @ IF
          R-RBX 0 X-LEA-RIP
          B-HERE B-VADDR 4 -
          R> IR-ARG1 + @ B-V>H HDR-XT + @ X-CALL-VADDR
          X-RET
          B-HERE B-VADDR X-PATCH-REL32
        ELSE
          R-RBX 0 X-MOV-RI64
          B-HERE B-VADDR 8 -
          R> IR-ARG1 + @ B-V>H HDR-XT + @ X-CALL-VADDR
          X-RET
          B-HERE B-VADDR SWAP B-V>H B-!
        THEN
        SC-INIT-CANON
        1+
      ENDOF

      R> DROP 1+
    ENDCASE
  REPEAT DROP

  R> 0= IF SC-FLUSH X-RET THEN
  0 CUR-WORD-SAFE-CHK !
  R> B-HERE B-VADDR OVER - ;

: AMD64-EMIT-DEFER-IMPL (: slot:addr -- xt:addr )
  B-HERE B-VADDR >R
  R-RAX SWAP X-ADDR-RI64
  $48 B-C, $8B B-C, $00 B-C,
  $FF B-C, $E0 B-C,
  R> ;

: AMD64-EMIT-CONST-IMPL (: val:any -- xt:addr )
  B-HERE B-VADDR >R
  X-LIT X-RET
  R> ;

: AMD64-EMIT-CREATE-IMPL (: body:addr -- xt:addr )
  B-HERE B-VADDR >R
  X-PUSH-TOS R-RBX SWAP X-ADDR-RI64 X-RET
  R> ;

: AMD64-EMIT-VALUE-IMPL (: slot:addr -- xt:addr )
  B-HERE B-VADDR >R
  X-PUSH-TOS R-RAX SWAP X-ADDR-RI64
  $48 B-C, $8B B-C, $18 B-C,
  X-RET
  R> ;

: AMD64-EMIT-DOES-IMPL (: body:addr dxt:addr -- xt:addr )
  B-HERE B-VADDR >R
  SWAP X-PUSH-TOS R-RBX SWAP X-ADDR-RI64
  X-JMP-VADDR
  R> ;

\ --- AMD64 Startup Stub, Fault Handler Runtime & Kernel Primitives ---
VARIABLE A64-ENTRY-PATCH
VARIABLE A64-RELA-CNT-PATCH
VARIABLE A64-ARGC-SLOT
VARIABLE A64-ARGV-SLOT
VARIABLE A64-HANDLER-SLOT
VARIABLE A64-RSP0-SLOT
VARIABLE A64-SIGACT-SLOT
VARIABLE A64-FAULT-LATEST-SLOT
VARIABLE A64-FAULT-LATPTR-SLOT
VARIABLE A64-FAULT-EXIT-SLOT
VARIABLE A64-HEXBUF-SLOT

VARIABLE A64-SUB-WRITE-VA
VARIABLE A64-SUB-HEX64-VA
VARIABLE A64-SUB-DEC-VA
VARIABLE A64-SUB-FIND-VA
VARIABLE A64-SUB-FRAME-VA
VARIABLE A64-REPORT-VA
VARIABLE A64-FAULT-HANDLER-VA
VARIABLE A64-RESTORER-VA
VARIABLE A64-TRAP-DIV0-VA
VARIABLE A64-TRAP-NULL-VA

CREATE A64-S-TBL 44 CELLS ALLOT

: A64-SP0 (: -- a:int ) OS-STACK-BASE $80000 + ;
: A64-RP0 (: -- a:int ) OS-STACK-BASE $FF000 + ;

: A64-D-STR (: a:addr u:int -- va:addr u:int )
  D-HERE D-VADDR >R
  DUP >R 0 ?DO DUP I + C@ D-C, LOOP DROP
  R> R> SWAP ;
: A64S-DEF (: a:addr u:int idx:int -- )
  2* CELLS A64-S-TBL + >R A64-D-STR R@ CELL+ ! R> ! ;
: A64S-DEF-S-LF (: a:addr u:int idx:int -- )
  2* CELLS A64-S-TBL + >R A64-D-STR 10 D-C, 1+ R@ CELL+ ! R> ! ;
: A64S-DEF-LF-S-LF (: a:addr u:int idx:int -- )
  2* CELLS A64-S-TBL + >R
  D-HERE D-VADDR R@ !
  10 D-C,
  A64-D-STR NIP 10 D-C, 2 + R> CELL+ ! ;
: A64-EMIT-MSG (: va:addr u:int write-va:addr -- )
  >R R-RDX SWAP X-MOV-RI R-RSI SWAP X-ADDR-RI64 R> X-CALL-VADDR ;
: A64S-PRINT (: idx:int -- )
  2* CELLS A64-S-TBL + DUP @ SWAP CELL+ @ A64-SUB-WRITE-VA @ A64-EMIT-MSG ;

: A64-JCC-FWD8  (: cc:int -- patch:addr ) B-C, B-HERE B-VADDR 0 B-C, ;
: A64-JMP-FWD8  (: -- patch:addr )        $EB B-C, B-HERE B-VADDR 0 B-C, ;
: A64-PATCH8    (: patch:addr -- )        B-HERE B-VADDR OVER - 1- SWAP B-V>H C! ;
: A64-JCC-BACK8 (: cc:int dst-va:addr -- )
  SWAP B-C, B-HERE 1+ B-VADDR - B-C, ;
: A64-JCC-FWD32 (: cc:int -- patch:addr ) $0F B-C, B-C, B-HERE B-VADDR 0 B-D, ;
: A64-PATCH32   (: patch:addr -- )        B-HERE B-VADDR X-PATCH-REL32 ;

VARIABLE AP-A  VARIABLE AP-B  VARIABLE AP-C  VARIABLE AP-D
VARIABLE AP-E  VARIABLE AP-F  VARIABLE AP-G

: AMD64-EMIT-FAULT-MSGS (: -- )
  D-ALIGN
  D-HERE D-VADDR A64-ARGC-SLOT ! 0 D-,
  D-HERE D-VADDR A64-ARGV-SLOT ! 0 D-,
  D-HERE D-VADDR A64-HANDLER-SLOT ! 0 D-,
  D-HERE D-VADDR A64-RSP0-SLOT ! 0 D-,
  D-HERE D-VADDR A64-SIGACT-SLOT ! 0 D-, $84000004 D-, 0 D-, 0 D-,
  D-HERE D-VADDR A64-FAULT-LATEST-SLOT ! 0 D-,
  D-HERE D-VADDR A64-FAULT-LATPTR-SLOT ! 0 D-,
  D-HERE D-VADDR A64-FAULT-EXIT-SLOT ! 0 D-,
  D-HERE D-VADDR A64-HEXBUF-SLOT ! 32 D-ALLOT
  D-HERE D-VADDR >R 10 D-C, S" VTForth fault: " A64-D-STR NIP 1+
  R> 0 CELLS A64-S-TBL + ! 0 CELLS A64-S-TBL + CELL+ !
  S" data stack overflow"                         1 A64S-DEF-S-LF
  S" data stack underflow"                        2 A64S-DEF-S-LF
  S" return stack overflow"                       3 A64S-DEF-S-LF
  S" return stack underflow"                      4 A64S-DEF-S-LF
  S" SIGFPE (division by zero / arithmetic fault)" 5 A64S-DEF-S-LF
  S" SIGSEGV (invalid memory access)"             6 A64S-DEF-S-LF
  S" VTForth trap: division by zero"              7 A64S-DEF-LF-S-LF
  S" VTForth trap: null pointer dereference"      8 A64S-DEF-LF-S-LF
  S"   RIP="                                      9 A64S-DEF
  S"  Addr="                                     10 A64S-DEF
  S"  SP="                                       11 A64S-DEF
  S"  RP="                                       12 A64S-DEF
  S" "                                           13 A64S-DEF-S-LF
  S" Backtrace:"                                 14 A64S-DEF-S-LF
  S"   #"                                        15 A64S-DEF
  S" <stripped>"                                 16 A64S-DEF
  S" <unknown>"                                  17 A64S-DEF
  S"  ("                                         18 A64S-DEF
  S" )"                                          19 A64S-DEF-S-LF ;

: AMD64-EMIT-FAULT-RUNTIME (: -- )
  \ sa_restorer: rt_sigreturn (rax=15)
  B-ALIGN B-HERE B-VADDR A64-RESTORER-VA !
  $B8 B-C, 15 B-D, $0F B-C, $05 B-C,

  \ sub_write (rsi=buf, rdx=len) -> write(2, buf, len)
  B-HERE B-VADDR A64-SUB-WRITE-VA !
  $48 B-C, $85 B-C, $D2 B-C,
  $74 A64-JCC-FWD8 AP-A !
  $BF B-C, 2 B-D,
  $B8 B-C, 1 B-D,
  $0F B-C, $05 B-C,
  AP-A @ A64-PATCH8
  X-RET

  \ sub_hex64 (rax=val)
  B-HERE B-VADDR A64-SUB-HEX64-VA !
  R-RDI A64-HEXBUF-SLOT @ X-ADDR-RI64
  $C6 B-C, $07 B-C, [CHAR] $ B-C,
  $B9 B-C, 16 B-D,
  B-HERE B-VADDR
  $48 B-C, $C1 B-C, $C0 B-C, 4 B-C,
  $89 B-C, $C2 B-C,
  $83 B-C, $E2 B-C, 15 B-C,
  $80 B-C, $FA B-C, 10 B-C,
  $72 A64-JCC-FWD8 AP-A !
  $80 B-C, $C2 B-C, 7 B-C,
  AP-A @ A64-PATCH8
  $80 B-C, $C2 B-C, [CHAR] 0 B-C,
  $48 B-C, $FF B-C, $C7 B-C,
  $88 B-C, $17 B-C,
  $FF B-C, $C9 B-C,
  $75 SWAP A64-JCC-BACK8
  R-RSI A64-HEXBUF-SLOT @ X-ADDR-RI64
  $BA B-C, 17 B-D,
  A64-SUB-WRITE-VA @ X-JMP-VADDR

  \ sub_dec (eax=0..99)
  B-HERE B-VADDR A64-SUB-DEC-VA !
  R-RDI A64-HEXBUF-SLOT @ X-ADDR-RI64
  $31 B-C, $D2 B-C,
  $B9 B-C, 10 B-D,
  $F7 B-C, $F1 B-C,
  $85 B-C, $C0 B-C,
  $74 A64-JCC-FWD8 AP-A !
  $04 B-C, [CHAR] 0 B-C,
  $88 B-C, $07 B-C,
  $48 B-C, $FF B-C, $C7 B-C,
  AP-A @ A64-PATCH8
  $80 B-C, $C2 B-C, [CHAR] 0 B-C,
  $88 B-C, $17 B-C,
  $48 B-C, $FF B-C, $C7 B-C,
  $C6 B-C, $07 B-C, 32 B-C,
  $48 B-C, $FF B-C, $C7 B-C,
  R-RSI A64-HEXBUF-SLOT @ X-ADDR-RI64
  $48 B-C, $89 B-C, $FA B-C,
  $48 B-C, $29 B-C, $F2 B-C,
  A64-SUB-WRITE-VA @ X-JMP-VADDR

  \ sub_find_word (rax=pc -> rax=hdr|0)
  B-HERE B-VADDR A64-SUB-FIND-VA !
  R-R8 A64-FAULT-LATPTR-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $00 B-C,
  $4D B-C, $85 B-C, $C0 B-C,
  $74 A64-JCC-FWD8 AP-A !
  $4D B-C, $8B B-C, $00 B-C,
  $4D B-C, $85 B-C, $C0 B-C,
  $75 A64-JCC-FWD8 AP-B !
  AP-A @ A64-PATCH8
  R-R8 A64-FAULT-LATEST-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $00 B-C,
  AP-B @ A64-PATCH8
  B-HERE B-VADDR
  $4D B-C, $85 B-C, $C0 B-C,
  $74 A64-JCC-FWD8 AP-A !
  $4D B-C, $8B B-C, $48 B-C, 8 B-C,
  $49 B-C, $F7 B-C, $C1 B-C, 4 B-D,
  $75 A64-JCC-FWD8 AP-B !
  $49 B-C, $8B B-C, $48 B-C, 16 B-C,
  $48 B-C, $85 B-C, $C9 B-C,
  $74 A64-JCC-FWD8 AP-C !
  $49 B-C, $8B B-C, $50 B-C, 24 B-C,
  $48 B-C, $85 B-C, $D2 B-C,
  $74 A64-JCC-FWD8 AP-D !
  $48 B-C, $39 B-C, $C8 B-C,
  $72 A64-JCC-FWD8 AP-E !
  $48 B-C, $01 B-C, $D1 B-C,
  $48 B-C, $39 B-C, $C8 B-C,
  $73 A64-JCC-FWD8 AP-F !
  $4C B-C, $89 B-C, $C0 B-C,
  X-RET
  AP-B @ A64-PATCH8 AP-C @ A64-PATCH8 AP-D @ A64-PATCH8 AP-E @ A64-PATCH8 AP-F @ A64-PATCH8
  $4D B-C, $8B B-C, $00 B-C,
  $EB SWAP A64-JCC-BACK8
  AP-A @ A64-PATCH8
  $31 B-C, $C0 B-C,
  X-RET

  \ sub_print_frame (r12=pc, r14=frame_idx)
  B-HERE B-VADDR A64-SUB-FRAME-VA !
  15 A64S-PRINT
  $44 B-C, $89 B-C, $F0 B-C,
  A64-SUB-DEC-VA @ X-CALL-VADDR
  $4C B-C, $89 B-C, $E0 B-C,
  A64-SUB-FIND-VA @ X-CALL-VADDR
  $48 B-C, $85 B-C, $C0 B-C,
  $74 A64-JCC-FWD8 AP-A !
  $48 B-C, $8B B-C, $70 B-C, 72 B-C,
  $48 B-C, $8B B-C, $50 B-C, 64 B-C,
  $48 B-C, $85 B-C, $F6 B-C,
  $74 A64-JCC-FWD8 AP-B !
  $48 B-C, $85 B-C, $D2 B-C,
  $74 A64-JCC-FWD8 AP-C !
  A64-SUB-WRITE-VA @ X-CALL-VADDR
  A64-JMP-FWD8 AP-D !
  AP-B @ A64-PATCH8 AP-C @ A64-PATCH8
  16 A64S-PRINT
  A64-JMP-FWD8 AP-E !
  AP-A @ A64-PATCH8
  17 A64S-PRINT
  AP-D @ A64-PATCH8 AP-E @ A64-PATCH8
  18 A64S-PRINT
  $4C B-C, $89 B-C, $E0 B-C,
  A64-SUB-HEX64-VA @ X-CALL-VADDR
  19 A64S-PRINT
  X-RET

  \ report_and_exit (r12=rip, r15=rsp, rbx=addr, rbp=sp, r13=rp)
  B-HERE B-VADDR A64-REPORT-VA !
  9 A64S-PRINT  $4C B-C, $89 B-C, $E0 B-C, A64-SUB-HEX64-VA @ X-CALL-VADDR
  10 A64S-PRINT $48 B-C, $89 B-C, $D8 B-C, A64-SUB-HEX64-VA @ X-CALL-VADDR
  11 A64S-PRINT $48 B-C, $89 B-C, $E8 B-C, A64-SUB-HEX64-VA @ X-CALL-VADDR
  12 A64S-PRINT $4C B-C, $89 B-C, $E8 B-C, A64-SUB-HEX64-VA @ X-CALL-VADDR
  13 A64S-PRINT
  14 A64S-PRINT
  $45 B-C, $31 B-C, $F6 B-C,
  A64-SUB-FRAME-VA @ X-CALL-VADDR
  $41 B-C, $FF B-C, $C6 B-C,
  R-R13 A64-RSP0-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $6D B-C, 0 B-C,
  $49 B-C, $81 B-C, $FF B-C, 4096 B-D,
  $82 A64-JCC-FWD32 AP-A !
  $41 B-C, $F6 B-C, $C7 B-C, 7 B-C,
  $85 A64-JCC-FWD32 AP-B !
  $4D B-C, $39 B-C, $EF B-C,
  $83 A64-JCC-FWD32 AP-C !
  $4C B-C, $89 B-C, $E8 B-C,
  $4C B-C, $29 B-C, $F8 B-C,
  $48 B-C, $3D B-C, $800000 B-D,
  $87 A64-JCC-FWD32 AP-D !
  $BB B-C, 128 B-D,
  B-HERE B-VADDR
  $4D B-C, $39 B-C, $EF B-C,
  $73 A64-JCC-FWD8 AP-E !
  $41 B-C, $83 B-C, $FE B-C, 16 B-C,
  $73 A64-JCC-FWD8 AP-F !
  $85 B-C, $DB B-C,
  $74 A64-JCC-FWD8 AP-G !
  $49 B-C, $8B B-C, $07 B-C,
  $48 B-C, $85 B-C, $C0 B-C,
  $74 A64-JCC-FWD8 >R
  $48 B-C, $FF B-C, $C8 B-C,
  $49 B-C, $89 B-C, $C4 B-C,
  A64-SUB-FIND-VA @ X-CALL-VADDR
  $48 B-C, $85 B-C, $C0 B-C,
  $74 A64-JCC-FWD8 >R
  A64-SUB-FRAME-VA @ X-CALL-VADDR
  $41 B-C, $FF B-C, $C6 B-C,
  R> A64-PATCH8 R> A64-PATCH8
  $49 B-C, $83 B-C, $C7 B-C, 8 B-C,
  $FF B-C, $CB B-C,
  $EB SWAP A64-JCC-BACK8
  AP-E @ A64-PATCH8 AP-F @ A64-PATCH8 AP-G @ A64-PATCH8
  AP-A @ A64-PATCH32 AP-B @ A64-PATCH32 AP-C @ A64-PATCH32 AP-D @ A64-PATCH32
  R-RAX A64-FAULT-EXIT-SLOT @ X-ADDR-RI64
  $48 B-C, $8B B-C, $38 B-C,
  $B8 B-C, 60 B-D, $0F B-C, $05 B-C,

  \ fault_handler (rdi=sig, rsi=siginfo*, rdx=ucontext*)
  B-HERE B-VADDR A64-FAULT-HANDLER-VA !
  $41 B-C, $89 B-C, $FE B-C,
  $48 B-C, $8B B-C, $5E B-C, 16 B-C,
  $4C B-C, $8B B-C, $A2 B-C, 168 B-D,
  $4C B-C, $8B B-C, $BA B-C, 160 B-D,
  $48 B-C, $8B B-C, $6A B-C, 120 B-C,
  $4C B-C, $8B B-C, $6A B-C, 80 B-C,
  0 A64S-PRINT
  $41 B-C, $83 B-C, $FE B-C, 8 B-C,
  $85 A64-JCC-FWD32 AP-A !
  R-RAX A64-FAULT-EXIT-SLOT @ X-ADDR-RI64
  $48 B-C, $C7 B-C, $00 B-C, 136 B-D,
  5 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR
  AP-A @ A64-PATCH32
  R-RAX A64-FAULT-EXIT-SLOT @ X-ADDR-RI64
  $48 B-C, $C7 B-C, $00 B-C, 139 B-D,
  R-R8 OS-STACK-BASE X-ADDR-RI64
  $4C B-C, $39 B-C, $C3 B-C,
  $82 A64-JCC-FWD32 AP-A !
  R-R8 OS-STACK-BASE $1000 + X-ADDR-RI64
  $4C B-C, $39 B-C, $C3 B-C,
  $83 A64-JCC-FWD32 AP-B !
  1 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR
  AP-A @ A64-PATCH32 AP-B @ A64-PATCH32
  R-R8 A64-SP0 X-ADDR-RI64
  $4C B-C, $39 B-C, $C3 B-C,
  $82 A64-JCC-FWD32 AP-A !
  R-R8 A64-SP0 $1000 + X-ADDR-RI64
  $4C B-C, $39 B-C, $C3 B-C,
  $83 A64-JCC-FWD32 AP-B !
  $4D B-C, $39 B-C, $C5 B-C,
  $82 A64-JCC-FWD32 AP-C !
  2 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR
  AP-C @ A64-PATCH32
  3 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR
  AP-A @ A64-PATCH32 AP-B @ A64-PATCH32
  R-R8 A64-RP0 X-ADDR-RI64
  $4C B-C, $39 B-C, $C3 B-C,
  $82 A64-JCC-FWD32 AP-A !
  R-R8 OS-STACK-BASE $100000 + X-ADDR-RI64
  $4C B-C, $39 B-C, $C3 B-C,
  $83 A64-JCC-FWD32 AP-B !
  4 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR
  AP-A @ A64-PATCH32 AP-B @ A64-PATCH32
  6 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR

  \ trap_div0 (--safe-runtime)
  B-HERE B-VADDR A64-TRAP-DIV0-VA !
  $4C B-C, $8B B-C, $24 B-C, $24 B-C,
  $49 B-C, $FF B-C, $CC B-C,
  $4C B-C, $8D B-C, $7C B-C, $24 B-C, 8 B-C,
  $31 B-C, $DB B-C,
  R-RAX A64-FAULT-EXIT-SLOT @ X-ADDR-RI64
  $48 B-C, $C7 B-C, $00 B-C, 1 B-D,
  7 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR

  \ trap_null (--safe-runtime)
  B-HERE B-VADDR A64-TRAP-NULL-VA !
  $4C B-C, $8B B-C, $24 B-C, $24 B-C,
  $49 B-C, $FF B-C, $CC B-C,
  $4C B-C, $8D B-C, $7C B-C, $24 B-C, 8 B-C,
  $31 B-C, $DB B-C,
  R-RAX A64-FAULT-EXIT-SLOT @ X-ADDR-RI64
  $48 B-C, $C7 B-C, $00 B-C, 1 B-D,
  8 A64S-PRINT
  A64-REPORT-VA @ X-JMP-VADDR

  \ Patch A64-SIGACT-SLOT [sa_sigaction, $84000004, sa_restorer, 0]
  A64-FAULT-HANDLER-VA @ A64-SIGACT-SLOT @ B-V>H B-!
  A64-RESTORER-VA      @ A64-SIGACT-SLOT @ 16 + B-V>H B-!
  A64-SIGACT-SLOT @ B-REL-MARK
  A64-SIGACT-SLOT @ 16 + B-REL-MARK
  A64-TRAP-DIV0-VA @ B-TRAP-DIV0 !
  A64-TRAP-NULL-VA @ B-TRAP-NULL ! ;

: AMD64-PATCH-RELA-CNT (: buf:addr cnt:int -- )
  A64-RELA-CNT-PATCH @ ?DUP IF
    OS-IMAGE-BASE - ROT + B-D!
  ELSE 2DROP THEN ;

: AMD64-EMIT-PRIMS-IMPL (: -- )
  0 CUR-WORD-SAFE-CHK !
  0 A64-RELA-CNT-PATCH !
  AMD64-EMIT-FAULT-MSGS
  PIE-MODE @ IF
    \ Self-relocator for static-PIE: r14=load_base, rsi=&rela[0], ecx=count
    $4C B-C, $8D B-C, $35 B-C,
    OS-IMAGE-BASE B-HERE 4 + B-VADDR B-REL-DISP B-D,
    $48 B-C, $8D B-C, $35 B-C,
    PIE-RELA-OFF B-HERE 4 + B-VADDR PIE-VA - B-D,
    $B9 B-C, B-HERE B-VADDR A64-RELA-CNT-PATCH ! 0 B-D,
    $85 B-C, $C9 B-C,
    $74 A64-JCC-FWD8 AP-A !
    B-HERE B-VADDR
    $48 B-C, $8B B-C, $06 B-C,
    $48 B-C, $8B B-C, $56 B-C, 16 B-C,
    $4C B-C, $01 B-C, $F2 B-C,
    $49 B-C, $89 B-C, $14 B-C, $06 B-C,
    $48 B-C, $83 B-C, $C6 B-C, 24 B-C,
    $FF B-C, $C9 B-C,
    $75 SWAP A64-JCC-BACK8
    AP-A @ A64-PATCH8
  THEN
  $48 B-C, $8B B-C, $04 B-C, $24 B-C,
  $48 B-C, $8D B-C, $54 B-C, $24 B-C, 8 B-C,
  R-RCX A64-ARGC-SLOT @ X-ADDR-RI64
  $48 B-C, $89 B-C, $01 B-C,
  R-RCX A64-ARGV-SLOT @ X-ADDR-RI64
  $48 B-C, $89 B-C, $11 B-C,
  R-RCX A64-RSP0-SLOT @ X-ADDR-RI64
  $48 B-C, $89 B-C, $21 B-C,
  $BE B-C, 4096 B-D,
  $31 B-C, $D2 B-C,
  R-RDI OS-STACK-BASE X-ADDR-RI64
  $B8 B-C, 10 B-D, $0F B-C, $05 B-C,
  R-RDI A64-SP0 X-ADDR-RI64
  $B8 B-C, 10 B-D, $0F B-C, $05 B-C,
  R-RDI A64-RP0 X-ADDR-RI64
  $B8 B-C, 10 B-D, $0F B-C, $05 B-C,
  $41 B-C, $BA B-C, 8 B-D,
  $31 B-C, $D2 B-C,
  R-RSI A64-SIGACT-SLOT @ X-ADDR-RI64
  $BF B-C, 11 B-D, $B8 B-C, 13 B-D, $0F B-C, $05 B-C,
  $BF B-C, 8 B-D,  $B8 B-C, 13 B-D, $0F B-C, $05 B-C,
  R-RBP A64-SP0 X-ADDR-RI64
  R-R13 A64-RP0 X-ADDR-RI64
  $31 B-C, $DB B-C,
  $E8 B-C, B-HERE B-VADDR A64-ENTRY-PATCH ! 0 B-D,
  $31 B-C, $FF B-C,
  $B8 B-C, 60 B-D,
  $0F B-C, $05 B-C,

  AMD64-EMIT-FAULT-RUNTIME

  S" ARGC@" TGT-MK-PRIM
  X-PUSH-TOS R-RAX A64-ARGC-SLOT @ X-ADDR-RI64 $48 B-C, $8B B-C, $18 B-C, X-RET

  S" ARGV@" TGT-MK-PRIM
  X-PUSH-TOS R-RAX A64-ARGV-SLOT @ X-ADDR-RI64 $48 B-C, $8B B-C, $18 B-C, X-RET

  S" EXIT"   TGT-MK-PRIM X-RET
  S" DUP"    TGT-MK-PRIM S" DUP"    AMD64-EMIT-INLINE? DROP X-RET
  S" DROP"   TGT-MK-PRIM S" DROP"   AMD64-EMIT-INLINE? DROP X-RET
  S" SWAP"   TGT-MK-PRIM S" SWAP"   AMD64-EMIT-INLINE? DROP X-RET
  S" OVER"   TGT-MK-PRIM S" OVER"   AMD64-EMIT-INLINE? DROP X-RET
  S" ROT"    TGT-MK-PRIM S" ROT"    AMD64-EMIT-INLINE? DROP X-RET
  S" 2DUP"   TGT-MK-PRIM S" 2DUP"   AMD64-EMIT-INLINE? DROP X-RET
  S" 2DROP"  TGT-MK-PRIM S" 2DROP"  AMD64-EMIT-INLINE? DROP X-RET
  S" NIP"    TGT-MK-PRIM S" NIP"    AMD64-EMIT-INLINE? DROP X-RET
  S" >R"     TGT-MK-PRIM S" >R"     AMD64-EMIT-INLINE? DROP X-RET
  S" R>"     TGT-MK-PRIM S" R>"     AMD64-EMIT-INLINE? DROP X-RET
  S" R@"     TGT-MK-PRIM S" R@"     AMD64-EMIT-INLINE? DROP X-RET
  S" I"      TGT-MK-PRIM S" I"      AMD64-EMIT-INLINE? DROP X-RET
  S" J"      TGT-MK-PRIM S" J"      AMD64-EMIT-INLINE? DROP X-RET
  S" UNLOOP" TGT-MK-PRIM S" UNLOOP" AMD64-EMIT-INLINE? DROP X-RET
  S" @"      TGT-MK-PRIM S" @"      AMD64-EMIT-INLINE? DROP X-RET
  S" !"      TGT-MK-PRIM S" !"      AMD64-EMIT-INLINE? DROP X-RET
  S" C@"     TGT-MK-PRIM S" C@"     AMD64-EMIT-INLINE? DROP X-RET
  S" C!"     TGT-MK-PRIM S" C!"     AMD64-EMIT-INLINE? DROP X-RET
  S" W@"     TGT-MK-PRIM S" W@"     AMD64-EMIT-INLINE? DROP X-RET
  S" W!"     TGT-MK-PRIM S" W!"     AMD64-EMIT-INLINE? DROP X-RET
  S" L@"     TGT-MK-PRIM S" L@"     AMD64-EMIT-INLINE? DROP X-RET
  S" L!"     TGT-MK-PRIM S" L!"     AMD64-EMIT-INLINE? DROP X-RET
  S" +"      TGT-MK-PRIM S" +"      AMD64-EMIT-INLINE? DROP X-RET
  S" -"      TGT-MK-PRIM S" -"      AMD64-EMIT-INLINE? DROP X-RET
  S" *"      TGT-MK-PRIM S" *"      AMD64-EMIT-INLINE? DROP X-RET
  S" 1+"     TGT-MK-PRIM S" 1+"     AMD64-EMIT-INLINE? DROP X-RET
  S" 1-"     TGT-MK-PRIM S" 1-"     AMD64-EMIT-INLINE? DROP X-RET
  S" 2*"     TGT-MK-PRIM S" 2*"     AMD64-EMIT-INLINE? DROP X-RET
  S" 2/"     TGT-MK-PRIM S" 2/"     AMD64-EMIT-INLINE? DROP X-RET
  S" NEGATE" TGT-MK-PRIM S" NEGATE" AMD64-EMIT-INLINE? DROP X-RET
  S" INVERT" TGT-MK-PRIM S" INVERT" AMD64-EMIT-INLINE? DROP X-RET
  S" AND"    TGT-MK-PRIM S" AND"    AMD64-EMIT-INLINE? DROP X-RET
  S" OR"     TGT-MK-PRIM S" OR"     AMD64-EMIT-INLINE? DROP X-RET
  S" XOR"    TGT-MK-PRIM S" XOR"    AMD64-EMIT-INLINE? DROP X-RET
  S" ="      TGT-MK-PRIM S" ="      AMD64-EMIT-INLINE? DROP X-RET
  S" <>"     TGT-MK-PRIM S" <>"     AMD64-EMIT-INLINE? DROP X-RET
  S" <"      TGT-MK-PRIM S" <"      AMD64-EMIT-INLINE? DROP X-RET
  S" >"      TGT-MK-PRIM S" >"      AMD64-EMIT-INLINE? DROP X-RET
  S" <="     TGT-MK-PRIM S" <="     AMD64-EMIT-INLINE? DROP X-RET
  S" >="     TGT-MK-PRIM S" >="     AMD64-EMIT-INLINE? DROP X-RET
  S" U<"     TGT-MK-PRIM S" U<"     AMD64-EMIT-INLINE? DROP X-RET
  S" U>"     TGT-MK-PRIM S" U>"     AMD64-EMIT-INLINE? DROP X-RET
  S" 0="     TGT-MK-PRIM S" 0="     AMD64-EMIT-INLINE? DROP X-RET
  S" 0<>"    TGT-MK-PRIM S" 0<>"    AMD64-EMIT-INLINE? DROP X-RET
  S" 0<"     TGT-MK-PRIM S" 0<"     AMD64-EMIT-INLINE? DROP X-RET
  S" 0>"     TGT-MK-PRIM S" 0>"     AMD64-EMIT-INLINE? DROP X-RET
  S" CELLS"  TGT-MK-PRIM S" CELLS"  AMD64-EMIT-INLINE? DROP X-RET
  S" CELL+"  TGT-MK-PRIM S" CELL+"  AMD64-EMIT-INLINE? DROP X-RET
  S" CHAR+"  TGT-MK-PRIM S" CHAR+"  AMD64-EMIT-INLINE? DROP X-RET
  S" CHARS"  TGT-MK-PRIM X-RET

  S" PICK" TGT-MK-PRIM
  $48 B-C, $8B B-C, $5C B-C, $DD B-C, 0 B-C, X-RET

  S" DEPTH" TGT-MK-PRIM
  R-RAX A64-SP0 X-ADDR-RI64
  $48 B-C, $29 B-C, $E8 B-C,
  $48 B-C, $C1 B-C, $F8 B-C, 3 B-C,
  X-PUSH-TOS
  $48 B-C, $89 B-C, $C3 B-C, X-RET

  S" UM*" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D8 B-C,
  $48 B-C, $F7 B-C, $65 B-C, 0 B-C,
  $48 B-C, $89 B-C, $45 B-C, 0 B-C,
  $48 B-C, $89 B-C, $D3 B-C, X-RET

  S" M*" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D8 B-C,
  $48 B-C, $F7 B-C, $6D B-C, 0 B-C,
  $48 B-C, $89 B-C, $45 B-C, 0 B-C,
  $48 B-C, $89 B-C, $D3 B-C, X-RET

  S" UM/MOD" TGT-MK-PRIM
  $48 B-C, $8B B-C, $55 B-C, 0 B-C,
  $48 B-C, $8B B-C, $45 B-C, 8 B-C,
  $48 B-C, $F7 B-C, $F3 B-C,
  X-ADD-RBP8
  $48 B-C, $89 B-C, $55 B-C, 0 B-C,
  $48 B-C, $89 B-C, $C3 B-C, X-RET

  S" SM/REM" TGT-MK-PRIM
  $48 B-C, $8B B-C, $55 B-C, 0 B-C,
  $48 B-C, $8B B-C, $45 B-C, 8 B-C,
  $48 B-C, $F7 B-C, $FB B-C,
  X-ADD-RBP8
  $48 B-C, $89 B-C, $55 B-C, 0 B-C,
  $48 B-C, $89 B-C, $C3 B-C, X-RET

  S" /MOD" TGT-MK-PRIM
  $48 B-C, $8B B-C, $45 B-C, 0 B-C,
  $48 B-C, $99 B-C,
  $48 B-C, $F7 B-C, $FB B-C,
  $48 B-C, $89 B-C, $55 B-C, 0 B-C,
  $48 B-C, $89 B-C, $C3 B-C, X-RET

  S" U/MOD" TGT-MK-PRIM
  $48 B-C, $8B B-C, $45 B-C, 0 B-C,
  $48 B-C, $31 B-C, $D2 B-C,
  $48 B-C, $F7 B-C, $F3 B-C,
  $48 B-C, $89 B-C, $55 B-C, 0 B-C,
  $48 B-C, $89 B-C, $C3 B-C, X-RET

  S" /" TGT-MK-PRIM
  $48 B-C, $8B B-C, $45 B-C, 0 B-C, $48 B-C, $99 B-C, $48 B-C, $F7 B-C, $FB B-C,
  $48 B-C, $89 B-C, $C3 B-C, X-ADD-RBP8 X-RET

  S" MOD" TGT-MK-PRIM
  $48 B-C, $8B B-C, $45 B-C, 0 B-C, $48 B-C, $99 B-C, $48 B-C, $F7 B-C, $FB B-C,
  $48 B-C, $89 B-C, $D3 B-C, X-ADD-RBP8 X-RET

  S" LSHIFT" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D9 B-C, X-POP-TOS $48 B-C, $D3 B-C, $E3 B-C, X-RET

  S" RSHIFT" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D9 B-C, X-POP-TOS $48 B-C, $D3 B-C, $EB B-C, X-RET

  S" CMOVE" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D9 B-C,
  $48 B-C, $8B B-C, $7D B-C, 0 B-C,
  $48 B-C, $8B B-C, $75 B-C, 8 B-C,
  $48 B-C, $8B B-C, $5D B-C, 16 B-C,
  $48 B-C, $83 B-C, $C5 B-C, 24 B-C,
  $FC B-C, $F3 B-C, $A4 B-C, X-RET

  \ CMOVE> ( src dst u -- ). Disjoint regions copy forwards with rep movsb,
  \ which is fast; backwards string moves are not. Overlapping regions
  \ copy backwards 8 bytes at a time while the source is at least 8 bytes
  \ above the destination (or below it), so every byte read is final, as
  \ in the byte-by-byte definition; closer overlaps go byte by byte.
  S" CMOVE>" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D9 B-C,              \ mov rcx, rbx       u
  $48 B-C, $8B B-C, $7D B-C, 0 B-C,       \ mov rdi, [rbp]     dst
  $48 B-C, $8B B-C, $75 B-C, 8 B-C,       \ mov rsi, [rbp+8]   src
  $48 B-C, $8B B-C, $5D B-C, 16 B-C,      \ mov rbx, [rbp+16]
  $48 B-C, $83 B-C, $C5 B-C, 24 B-C,      \ add rbp, 24
  $48 B-C, $89 B-C, $F8 B-C,              \ mov rax, rdi
  $48 B-C, $29 B-C, $F0 B-C,              \ sub rax, rsi
  $48 B-C, $39 B-C, $C8 B-C,              \ cmp rax, rcx
  $72 B-J8-FWD
  $48 B-C, $89 B-C, $F0 B-C,              \ mov rax, rsi
  $48 B-C, $29 B-C, $F8 B-C,              \ sub rax, rdi
  $48 B-C, $39 B-C, $C8 B-C,              \ cmp rax, rcx
  $72 B-J8-FWD
  $FC B-C, $F3 B-C, $A4 B-C, X-RET        \ cld ; rep movsb
  B-J8-PATCH B-J8-PATCH
  $48 B-C, $89 B-C, $F0 B-C,              \ mov rax, rsi
  $48 B-C, $29 B-C, $F8 B-C,              \ sub rax, rdi       src-dst
  $48 B-C, $01 B-C, $CE B-C,              \ add rsi, rcx
  $48 B-C, $01 B-C, $CF B-C,              \ add rdi, rcx
  $48 B-C, $83 B-C, $F8 B-C, 8 B-C,       \ cmp rax, 8
  $72 B-J8-FWD
  B-HERE B-VADDR
  $48 B-C, $83 B-C, $F9 B-C, 8 B-C,       \ cmp rcx, 8
  $72 B-J8-FWD
  $48 B-C, $83 B-C, $EE B-C, 8 B-C,       \ sub rsi, 8
  $48 B-C, $83 B-C, $EF B-C, 8 B-C,       \ sub rdi, 8
  $48 B-C, $8B B-C, $06 B-C,              \ mov rax, [rsi]
  $48 B-C, $89 B-C, $07 B-C,              \ mov [rdi], rax
  $48 B-C, $83 B-C, $E9 B-C, 8 B-C,       \ sub rcx, 8
  SWAP $EB SWAP B-J8-BACK
  B-J8-PATCH B-J8-PATCH
  $48 B-C, $85 B-C, $C9 B-C,              \ test rcx, rcx
  $74 B-J8-FWD
  B-HERE B-VADDR
  $48 B-C, $FF B-C, $CE B-C,              \ dec rsi
  $48 B-C, $FF B-C, $CF B-C,              \ dec rdi
  $8A B-C, $06 B-C,                       \ mov al, [rsi]
  $88 B-C, $07 B-C,                       \ mov [rdi], al
  $48 B-C, $FF B-C, $C9 B-C,              \ dec rcx
  $75 SWAP B-J8-BACK
  B-J8-PATCH X-RET

  S" FILL" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D8 B-C,
  $48 B-C, $8B B-C, $4D B-C, 0 B-C,
  $48 B-C, $8B B-C, $7D B-C, 8 B-C,
  $48 B-C, $8B B-C, $5D B-C, 16 B-C,
  $48 B-C, $83 B-C, $C5 B-C, 24 B-C,
  $FC B-C, $F3 B-C, $AA B-C, X-RET

  S" EXECUTE" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D8 B-C, X-POP-TOS $FF B-C, $E0 B-C,

  S" SYSCALL6" TGT-MK-PRIM
  $48 B-C, $89 B-C, $D8 B-C,
  $4C B-C, $8B B-C, $4D B-C, 0 B-C,
  $4C B-C, $8B B-C, $45 B-C, 8 B-C,
  $4C B-C, $8B B-C, $55 B-C, 16 B-C,
  $48 B-C, $8B B-C, $55 B-C, 24 B-C,
  $48 B-C, $8B B-C, $75 B-C, 32 B-C,
  $48 B-C, $8B B-C, $7D B-C, 40 B-C,
  $48 B-C, $83 B-C, $C5 B-C, 48 B-C,
  $0F B-C, $05 B-C,
  $48 B-C, $89 B-C, $C3 B-C, X-RET

  S" CATCH" TGT-MK-PRIM
  $49 B-C, $83 B-C, $ED B-C, 24 B-C,
  R-RCX A64-HANDLER-SLOT @ X-ADDR-RI64
  $48 B-C, $8B B-C, $01 B-C,
  $49 B-C, $89 B-C, $45 B-C, 0 B-C,
  $49 B-C, $89 B-C, $6D B-C, 8 B-C,
  $49 B-C, $89 B-C, $65 B-C, 16 B-C,
  $4C B-C, $89 B-C, $29 B-C,
  $48 B-C, $89 B-C, $D8 B-C,
  X-POP-TOS
  $FF B-C, $D0 B-C,
  R-RCX A64-HANDLER-SLOT @ X-ADDR-RI64
  $49 B-C, $8B B-C, $45 B-C, 0 B-C,
  $48 B-C, $89 B-C, $01 B-C,
  $49 B-C, $83 B-C, $C5 B-C, 24 B-C,
  X-PUSH-TOS
  $31 B-C, $DB B-C,
  X-RET

  S" THROW" TGT-MK-PRIM
  $48 B-C, $85 B-C, $DB B-C,
  $75 B-C, 0 B-C, B-HERE B-VADDR 1- >R
  X-POP-TOS X-RET
  R> A64-PATCH8
  R-RCX A64-HANDLER-SLOT @ X-ADDR-RI64
  $4C B-C, $8B B-C, $29 B-C,
  $4D B-C, $85 B-C, $ED B-C,
  $75 B-C, 12 B-C,
  $BF B-C, 1 B-D,
  $B8 B-C, 60 B-D,
  $0F B-C, $05 B-C,
  $49 B-C, $8B B-C, $45 B-C, 0 B-C,
  $48 B-C, $89 B-C, $01 B-C,
  $49 B-C, $8B B-C, $6D B-C, 8 B-C,
  $49 B-C, $8B B-C, $65 B-C, 16 B-C,
  $49 B-C, $83 B-C, $C5 B-C, 24 B-C,
  X-RET
  TGT-END-PRIM ;

: AMD64-PATCH-TARGET-IMPL (: entry-xt:addr latest-va:any latptr-va:any -- )
  A64-FAULT-LATPTR-SLOT @ B-REL-MARK
  A64-FAULT-LATEST-SLOT @ B-REL-MARK
  A64-FAULT-LATPTR-SLOT @ B-V>H B-!
  A64-FAULT-LATEST-SLOT @ B-V>H B-!
  A64-ENTRY-PATCH @ SWAP X-PATCH-REL32 ;

: AMD64-WIRE-TARGET-IMPL (: -- )
  S" AMD64-COMPILE-IR-IMPL"  S" HOOK-COMPILE-IR"  TGT-WIRE-HOOK
  S" AMD64-EMIT-DEFER-IMPL"  S" HOOK-EMIT-DEFER"  TGT-WIRE-HOOK
  S" AMD64-EMIT-CONST-IMPL"  S" HOOK-EMIT-CONST"  TGT-WIRE-HOOK
  S" AMD64-EMIT-CREATE-IMPL" S" HOOK-EMIT-CREATE" TGT-WIRE-HOOK
  S" AMD64-EMIT-VALUE-IMPL"  S" HOOK-EMIT-VALUE"  TGT-WIRE-HOOK
  S" AMD64-EMIT-DOES-IMPL"   S" HOOK-EMIT-DOES"   TGT-WIRE-HOOK
  S" AMD64-NAME-STR"         S" HOOK-ARCH-NAME"   TGT-WIRE-HOOK
  A64-TRAP-DIV0-VA @ DUP S" INIT-TRAP-DIV0" TGT-SET-SLOT S" B-TRAP-DIV0" TGT-SET-SLOT
  A64-TRAP-NULL-VA @ DUP S" INIT-TRAP-NULL" TGT-SET-SLOT S" B-TRAP-NULL" TGT-SET-SLOT ;


: AMD64-NAME-STR (: -- a:addr u:int ) S" amd64" ;

[DEFINED] ELF64-EMIT-HEADER-IMPL [IF]
: ELF64-AMD64-EMIT-HEADER-IMPL (: buf:addr -- )
  62 ELF-MACH ! 0 ELF-FLAGS ! 8 REL-RELA-TYPE !
  ['] AMD64-PATCH-RELA-CNT IS B-REL-PATCH-CNT
  ELF64-EMIT-HEADER-IMPL ;

: ELF64-AMD64-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  16 ELF-DF-RA ! 7 ELF-DF-SP ! 1 ELF-DF-CALIGN ! -8 ELF-DF-DALIGN ! 8 ELF-DF-CFA-OFF !
  6 ELF-DF-R1 ! 13 ELF-DF-R2 !
  ELF64-FINALIZE-IMPL ;

[THEN]

: REG-AMD64 (: -- )
  ['] AMD64-WIRE-TARGET-IMPL
  ['] AMD64-PATCH-TARGET-IMPL
  ['] AMD64-EMIT-PRIMS-IMPL
  ['] AMD64-EMIT-DOES-IMPL
  ['] AMD64-EMIT-VALUE-IMPL
  ['] AMD64-EMIT-CREATE-IMPL
  ['] AMD64-EMIT-CONST-IMPL
  ['] AMD64-EMIT-DEFER-IMPL
  ['] AMD64-COMPILE-IR-IMPL
  8 S" amd64" REGISTER-ARCH DROP
[DEFINED] ELF64-EMIT-HEADER-IMPL [IF]
  ['] ELF64-WIRE-TARGET-IMPL
  ['] ELF64-SET-OUTBUF-IMPL
  ['] ELF64-SET-LAYOUT-IMPL
  ['] ELF64-EMIT-SYSCALLS-IMPL
  ['] B-WRITE-EXEC-IMPL
  ['] ELF64-AMD64-FINALIZE-IMPL
  ['] ELF64-AMD64-EMIT-HEADER-IMPL
  ELF-HDR-SZ ELF-STACK-BASE ELF-META-BASE ELF-DATA-BASE ELF-BASE
  S" amd64" S" linux" REGISTER-OS DROP
[THEN] ;
