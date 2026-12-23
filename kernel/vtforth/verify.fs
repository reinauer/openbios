\ verify.fs - SPARK annotations & Why3 Verification Condition generator
\ Supports 64-bit two's-complement / BV64 semantics, Map memory (@/!/+!/C@/C!),
\ modular callee pre/post contracts, division checks, and linear join-point merging.

4 CELLS CONSTANT SPEC-BYTES
0 CELLS CONSTANT SPEC-PRE-A
1 CELLS CONSTANT SPEC-PRE-L
2 CELLS CONSTANT SPEC-POST-A
3 CELLS CONSTANT SPEC-POST-L

: PARSE-LINE-REST (: -- a:addr u:int )
  10 PARSE
  BEGIN DUP 0> WHILE OVER C@ 32 <= WHILE 1 /STRING REPEAT THEN
  BEGIN DUP 0> WHILE 2DUP + 1- C@ 32 <= WHILE 1- REPEAT THEN ;

: ALLOC-SPEC-B (: -- spec:addr )
  M-ALIGN M-HERE M-VADDR DUP >R SPEC-BYTES FE-TFLD M-ALLOT
  R> B-V>H SPEC-BYTES FE-TFLD ERASE ;

8192 CONSTANT PSA-TMP-MAX
CREATE PSA-TMP PSA-TMP-MAX ALLOT
VARIABLE PSA-TLEN
: PSA-TMP-ADD (: a:addr u:int -- )
  DUP PSA-TLEN @ + PSA-TMP-MAX 4 - > IF 2DROP EXIT THEN
  DUP >R PSA-TMP PSA-TLEN @ + SWAP CMOVE R> PSA-TLEN +! ;

: PSA-COMBINE-STR (: new-a:addr new-u:int old-va:any old-u:int -- va:any len:int )
  DUP 0= IF 2DROP ALLOC-STR-IN-B EXIT THEN
  2OVER NIP 0= IF 2SWAP 2DROP EXIT THEN
  0 PSA-TLEN !
  S" (" PSA-TMP-ADD
  >R B-V>H R> PSA-TMP-ADD
  S" ) and (" PSA-TMP-ADD
  PSA-TMP-ADD
  S" )" PSA-TMP-ADD
  PSA-TMP PSA-TLEN @ ALLOC-STR-IN-B ;

VARIABLE PSA-SPEC
: PARSE-SPARK-ANN (: spec:addr -- kind:int va:any u:int )
  PSA-SPEC !
  PARSE-NAME
  2DUP S" pre" ISTR= IF
    2DROP PARSE-LINE-REST
    PSA-SPEC @ B-V>H SPEC-PRE-A FE-TFLD + FE-T@
    PSA-SPEC @ B-V>H SPEC-PRE-L FE-TFLD + FE-T@
    PSA-COMBINE-STR
    PSA-SPEC @ B-V>H SPEC-PRE-L FE-TFLD + FE-T!
    PSA-SPEC @ B-V>H SPEC-PRE-A FE-TFLD + FE-T!
    0 0 0 EXIT
  THEN
  2DUP S" post" ISTR= IF
    2DROP PARSE-LINE-REST
    PSA-SPEC @ B-V>H SPEC-POST-A FE-TFLD + FE-T@
    PSA-SPEC @ B-V>H SPEC-POST-L FE-TFLD + FE-T@
    PSA-COMBINE-STR
    PSA-SPEC @ B-V>H SPEC-POST-L FE-TFLD + FE-T!
    PSA-SPEC @ B-V>H SPEC-POST-A FE-TFLD + FE-T!
    0 0 0 EXIT
  THEN
  2DUP S" assert" ISTR= IF
    2DROP PARSE-LINE-REST ALLOC-STR-IN-B 1 ROT ROT EXIT
  THEN
  2DUP S" invariant" ISTR= IF
    2DROP PARSE-LINE-REST ALLOC-STR-IN-B 2 ROT ROT EXIT
  THEN
  2DUP S" variant" ISTR= IF
    2DROP PARSE-LINE-REST ALLOC-STR-IN-B 3 ROT ROT EXIT
  THEN
  2DROP PARSE-LINE-REST 2DROP 0 0 0 ;

: PRINT-SPARK-SPEC (: spec:addr -- )
  B-V>H >R
  R@ SPEC-PRE-L FE-TFLD + FE-T@ ?DUP IF
    ."   --# pre  " R@ SPEC-PRE-A FE-TFLD + FE-T@ B-V>H SWAP TYPE CR
  THEN
  R@ SPEC-POST-L FE-TFLD + FE-T@ ?DUP IF
    ."   --# post " R@ SPEC-POST-A FE-TFLD + FE-T@ B-V>H SWAP TYPE CR
  THEN
  R> DROP ;

\ ================================================================
\ Why3ML Output Helpers & Long String Buffers
\ ================================================================

VARIABLE WHY3-FD-VAR
VARIABLE VC-CTR
CREATE NL-CH 10 C,

: W3-OUT (: a:addr u:int -- ) WHY3-FD-VAR @ WRITE-FILE DROP ;
: W3-NL  (: -- ) NL-CH 1 W3-OUT ;
: W3-CH  (: c:int -- ) PAD C! PAD 1 W3-OUT ;
: W3-INT (: n:int -- )
  DUP DUP NEGATE = OVER 0<> AND IF
    DROP S" i64_min" W3-OUT EXIT
  THEN
  DUP 0< IF S" -" W3-OUT NEGATE THEN
  S>D <# #S #> W3-OUT ;

: W3-IDENT-OUT (: a:addr u:int -- )
  0 ?DO
    DUP I + C@
    DUP [CHAR] a >= OVER [CHAR] z <= AND >R
    DUP [CHAR] A >= OVER [CHAR] Z <= AND >R
    DUP [CHAR] 0 >= OVER [CHAR] 9 <= AND >R
    DUP [CHAR] _ = R> R> R> OR OR OR IF
      W3-CH
    ELSE
      CASE
        [CHAR] - OF S" _"      W3-OUT ENDOF
        [CHAR] + OF S" _plus_" W3-OUT ENDOF
        [CHAR] * OF S" _mul_"  W3-OUT ENDOF
        [CHAR] / OF S" _div_"  W3-OUT ENDOF
        [CHAR] < OF S" _lt_"   W3-OUT ENDOF
        [CHAR] > OF S" _gt_"   W3-OUT ENDOF
        [CHAR] = OF S" _eq_"   W3-OUT ENDOF
        [CHAR] ! OF S" _bang_" W3-OUT ENDOF
        [CHAR] @ OF S" _at_"   W3-OUT ENDOF
        [CHAR] ? OF S" _q_"    W3-OUT ENDOF
        S" _" W3-OUT
      ENDCASE
    THEN
  LOOP DROP ;

2048 CONSTANT SBUF-CAP
CREATE TMP-S1 SBUF-CAP ALLOT
CREATE TMP-S2 SBUF-CAP ALLOT
CREATE TMP-S3 SBUF-CAP ALLOT
CREATE TMP-S4 SBUF-CAP ALLOT
CREATE TMP-S5 SBUF-CAP ALLOT
CREATE VFY-GNAME-BUF SBUF-CAP ALLOT

: SBUF-RESET (: buf:addr -- ) 0 SWAP ! ;
: SBUF-ADD (: a:addr u:int buf:addr -- )
  >R DUP R@ @ + 2030 > IF 2DROP R> DROP EXIT THEN
  R@ 8 + R@ @ + SWAP DUP >R CMOVE
  R> R> +! ;
: SBUF-CH (: c:any buf:addr -- )
  >R R@ @ 2030 >= IF DROP R> DROP EXIT THEN
  R@ 8 + R@ @ + C! 1 R> +! ;
: SBUF-GET (: buf:addr -- a:addr u:int ) DUP 8 + SWAP @ ;
: SBUF-SET (: a:addr u:int buf:addr -- ) DUP SBUF-RESET SBUF-ADD ;
: SBUF-INT (: n:int buf:addr -- )
  >R
  DUP DUP NEGATE = OVER 0<> AND IF
    DROP S" i64_min" R> SBUF-ADD EXIT
  THEN
  DUP 0< IF
    S" (-" R@ SBUF-ADD NEGATE
    S>D <# #S #> R@ SBUF-ADD
    S" )" R> SBUF-ADD EXIT
  THEN
  S>D <# #S #> R> SBUF-ADD ;

VARIABLE VFY-CUR-LOC
VARIABLE VFY-WORD-LOC
VARIABLE VFY-VC-CAP
VARIABLE VFY-VC-LOCS
VARIABLE VFY-VC-GBUF
VARIABLE VFY-VC-GLEN

DEFER VFY-RUN-PIPE (: cmd:addr cu:int out:addr cap:int -- len:int status:int )
DEFER VFY-UNLINK   (: a:addr u:int -- )
: VFY-NO-PIPE   (: cmd:addr cu:int out:addr cap:int -- len:int status:int ) 2DROP 2DROP 0 -1 ;
: VFY-NO-UNLINK (: a:addr u:int -- ) 2DROP ;
' VFY-NO-PIPE   IS VFY-RUN-PIPE
' VFY-NO-UNLINK IS VFY-UNLINK

: VFY-ENSURE-VCCAP (: n:int -- )
  VFY-VC-LOCS @ 0= IF
    128 VFY-VC-CAP !
    VFY-VC-CAP @ CELLS VT-ALLOCATE DROP DUP VFY-VC-LOCS ! VFY-VC-CAP @ CELLS ERASE
    VFY-VC-CAP @ 96 *  VT-ALLOCATE DROP DUP VFY-VC-GBUF ! VFY-VC-CAP @ 96 * ERASE
    VFY-VC-CAP @ CELLS VT-ALLOCATE DROP DUP VFY-VC-GLEN ! VFY-VC-CAP @ CELLS ERASE
  THEN
  DUP VFY-VC-CAP @ <= IF DROP EXIT THEN
  VFY-VC-CAP @ BEGIN 2DUP > WHILE 2* REPEAT NIP
  DUP VFY-VC-CAP !
  DUP CELLS VFY-VC-LOCS @ SWAP VT-RESIZE DROP VFY-VC-LOCS !
  DUP 96 *  VFY-VC-GBUF @ SWAP VT-RESIZE DROP VFY-VC-GBUF !
      CELLS VFY-VC-GLEN @ SWAP VT-RESIZE DROP VFY-VC-GLEN ! ;

: VFY-REC-VC (: loc:any ga:addr gu:int -- )
  VC-CTR @ DUP 1- >R
  VFY-ENSURE-VCCAP
  95 MIN
  DUP VFY-VC-GLEN @ R@ CELLS + !
  VFY-VC-GBUF @ R@ 96 * + SWAP CMOVE
  VFY-VC-LOCS @ R> CELLS + ! ;

VARIABLE WIA-BUF
: W3-IDENT-ADD (: a:addr u:int buf:addr -- )
  WIA-BUF !
  0 ?DO
    DUP I + C@
    DUP [CHAR] a >= OVER [CHAR] z <= AND >R
    DUP [CHAR] A >= OVER [CHAR] Z <= AND >R
    DUP [CHAR] 0 >= OVER [CHAR] 9 <= AND >R
    DUP [CHAR] _ = R> R> R> OR OR OR IF
      WIA-BUF @ SBUF-CH
    ELSE
      CASE
        [CHAR] - OF S" _"      WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] + OF S" _plus_" WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] * OF S" _mul_"  WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] / OF S" _div_"  WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] < OF S" _lt_"   WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] > OF S" _gt_"   WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] = OF S" _eq_"   WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] ! OF S" _bang_" WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] @ OF S" _at_"   WIA-BUF @ SBUF-ADD ENDOF
        [CHAR] ? OF S" _q_"    WIA-BUF @ SBUF-ADD ENDOF
        S" _" WIA-BUF @ SBUF-ADD
      ENDCASE
    THEN
  LOOP DROP ;

\ ================================================================
\ Symbolic State Representation
\ ================================================================

1024 CONSTANT SYM-SLOT-SZ
512  CONSTANT SYM-RSLOT-SZ

0     CONSTANT SYM-DEPTH
8     CONSTANT SYM-RDEPTH
16    CONSTANT SYM-MEM-ID
24    CONSTANT SYM-CMEM-ID
32    CONSTANT SYM-PCLEN
40    CONSTANT SYM-EXITED
48    CONSTANT SYM-STK
16432 CONSTANT SYM-RSTK
20528 CONSTANT SYM-PCBUF
28720 CONSTANT SYM-STK-TY
28848 CONSTANT SYM-RSTK-TY
28912 CONSTANT SYM-STATE-SZ

CREATE CUR-SYM SYM-STATE-SZ ALLOT

: SYM-INIT (: -- ) CUR-SYM SYM-STATE-SZ ERASE ;
: SYM-SLOT     (: idx:int -- a:addr ) SYM-SLOT-SZ * CUR-SYM SYM-STK + + ;
: SYM-SLOT-TY  (: idx:int -- a:addr ) CELLS CUR-SYM SYM-STK-TY + + ;
: SYM-RSLOT    (: idx:int -- a:addr ) SYM-RSLOT-SZ * CUR-SYM SYM-RSTK + + ;
: SYM-RSLOT-TY (: idx:int -- a:addr ) CELLS CUR-SYM SYM-RSTK-TY + + ;

: SYM-PUSH-TY (: a:addr u:int ty:int -- )
  CUR-SYM SYM-DEPTH + @ DUP 16 >= IF ." Sym stack overflow" CR ABORT THEN
  DUP >R SYM-SLOT-TY ! R>
  SYM-SLOT >R 1010 MIN DUP R@ ! R> 8 + SWAP CMOVE
  1 CUR-SYM SYM-DEPTH + +! ;

: SYM-PUSH (: a:addr u:int -- )
  TY-INT SYM-PUSH-TY ;

: SYM-POP-TY (: buf:addr -- a:addr u:int ty:int )
  CUR-SYM SYM-DEPTH + @ 0= IF DUP S" _undef" ROT SBUF-SET SBUF-GET TY-INT EXIT THEN
  -1 CUR-SYM SYM-DEPTH + +!
  CUR-SYM SYM-DEPTH + @ DUP >R SYM-SLOT
  DUP @ 1010 MIN >R 8 + OVER 8 + R@ CMOVE
  R@ OVER ! 8 + R>
  R> SYM-SLOT-TY @ ;

: SYM-POP (: buf:addr -- a:addr u:int )
  SYM-POP-TY DROP ;

: SYM-PEEK-TY (: idx:int -- ty:int )
  CUR-SYM SYM-DEPTH + @ 1- SWAP - 0 MAX SYM-SLOT-TY @ ;

: SYM-PEEK (: idx:int -- a:addr u:int )
  CUR-SYM SYM-DEPTH + @ 1- SWAP - SYM-SLOT DUP @ SWAP 8 + SWAP ;

: SYM-RPUSH-TY (: a:addr u:int ty:int -- )
  CUR-SYM SYM-RDEPTH + @ DUP 8 >= IF 2DROP 2DROP EXIT THEN
  DUP >R SYM-RSLOT-TY ! R>
  SYM-RSLOT >R 500 MIN DUP R@ ! R> 8 + SWAP CMOVE
  1 CUR-SYM SYM-RDEPTH + +! ;

: SYM-RPUSH (: a:addr u:int -- )
  TY-INT SYM-RPUSH-TY ;

: SYM-RPOP-TY (: buf:addr -- a:addr u:int ty:int )
  CUR-SYM SYM-RDEPTH + @ 0= IF DUP S" _rundef" ROT SBUF-SET SBUF-GET TY-INT EXIT THEN
  -1 CUR-SYM SYM-RDEPTH + +!
  CUR-SYM SYM-RDEPTH + @ DUP >R SYM-RSLOT
  DUP @ 500 MIN >R 8 + OVER 8 + R@ CMOVE
  R@ OVER ! 8 + R>
  R> SYM-RSLOT-TY @ ;

: SYM-RPOP (: buf:addr -- a:addr u:int )
  SYM-RPOP-TY DROP ;

: SYM-RPEEK-TY (: idx:int -- ty:int )
  CUR-SYM SYM-RDEPTH + @ 1- SWAP - 0 MAX SYM-RSLOT-TY @ ;

: SYM-RPEEK (: idx:int -- a:addr u:int )
  CUR-SYM SYM-RDEPTH + @ 1- SWAP - 0 MAX SYM-RSLOT DUP @ SWAP 8 + SWAP ;

: SYM-JOIN-TY (: t1:int t2:int -- t':int )
  2DUP TY-NUMINT = SWAP TY-NUMINT = AND IF 2DROP TY-NUMINT EXIT THEN
  2DUP TY-NUMINT = SWAP TY-LIT = AND >R
  2DUP SWAP TY-NUMINT = SWAP TY-LIT = AND R> OR IF 2DROP TY-NUMINT EXIT THEN
  2DUP TY-LIT = SWAP TY-LIT = AND IF 2DROP TY-LIT EXIT THEN
  2DROP TY-INT ;

: SYM-ADD-PC (: a:addr u:int -- )
  DUP 0= IF 2DROP EXIT THEN
  CUR-SYM SYM-PCLEN + @ DUP 0> IF
    OVER + 8100 > IF 2DROP EXIT THEN
    S"  /\ "
    CUR-SYM SYM-PCBUF + CUR-SYM SYM-PCLEN + @ + SWAP CMOVE
    4 CUR-SYM SYM-PCLEN + +!
  ELSE
    DROP
    DUP 8100 > IF 2DROP EXIT THEN
  THEN
  CUR-SYM SYM-PCBUF + CUR-SYM SYM-PCLEN + @ + SWAP DUP >R CMOVE
  R> CUR-SYM SYM-PCLEN + +! ;

\ Global SSA let-bindings & quantified fresh variables for current word
16384 CONSTANT SYM-LET-MAX
CREATE SYM-LETBUF SYM-LET-MAX ALLOT
VARIABLE SYM-LETLEN

: SYM-ADD-LET (: na:addr nu:int ea:addr eu:int -- )
  SYM-LETLEN @ 15500 > IF 2DROP 2DROP EXIT THEN
  TMP-S5 SBUF-RESET
  S"       let " TMP-S5 SBUF-ADD
  2SWAP TMP-S5 SBUF-ADD
  S"  = " TMP-S5 SBUF-ADD
  TMP-S5 SBUF-ADD
  S"  in" TMP-S5 SBUF-ADD
  TMP-S5 SBUF-GET
  SYM-LETBUF SYM-LETLEN @ + SWAP DUP >R CMOVE
  R> SYM-LETLEN +!
  10 SYM-LETBUF SYM-LETLEN @ + C! 1 SYM-LETLEN +! ;

0 CONSTANT EXTK-I64
1 CONSTANT EXTK-CHAR
2 CONSTANT EXTK-BOOL
3 CONSTANT EXTK-MEM
4 CONSTANT EXTK-CMEM

256 CONSTANT EXT-MAX
40  CONSTANT EXT-ENT-SZ
CREATE EXT-VARS EXT-MAX EXT-ENT-SZ * ALLOT
VARIABLE EXT-CNT

: EXT-RESET (: -- ) 0 EXT-CNT ! ;
: EXT-ADD (: kind:int na:addr nu:int -- )
  EXT-CNT @ EXT-MAX >= IF 2DROP DROP EXIT THEN
  EXT-CNT @ EXT-ENT-SZ * EXT-VARS + >R
  30 MIN DUP R@ ! R@ 8 + SWAP CMOVE
  R> 32 + !
  1 EXT-CNT +! ;

: SYM-MNAME (: is-cmem:int id:int buf:addr -- a:addr u:int )
  DUP SBUF-RESET
  >R
  SWAP 0<> IF S" cmem" ELSE S" mem" THEN R@ SBUF-ADD
  DUP 0= IF
    DROP S" 0" R@ SBUF-ADD
  ELSE
    S" _" R@ SBUF-ADD
    R@ SBUF-INT
  THEN
  R> SBUF-GET ;

: SYM-CUR-MEM  (: buf:addr -- a:addr u:int ) 0 CUR-SYM SYM-MEM-ID  + @ ROT SYM-MNAME ;
: SYM-CUR-CMEM (: buf:addr -- a:addr u:int ) 1 CUR-SYM SYM-CMEM-ID + @ ROT SYM-MNAME ;

\ ================================================================
\ Word Metadata & Pre-scan (Memory Mask / Read-Write Analysis)
\ ================================================================

CREATE VFY-WORD 64 ALLOT
VARIABLE VFY-HDR
VARIABLE VFY-WORD-LEN
VARIABLE VFY-SIG
VARIABLE VFY-SPEC
VARIABLE VFY-IR
VARIABLE VFY-IRLEN
VARIABLE VFY-LIMIT
VARIABLE WORD-MEM-MASK
VARIABLE WORD-CALL-CTR
VARIABLE WORD-JID-CTR
VARIABLE WORD-MEMID-CTR
VARIABLE WORD-CMEMID-CTR
VARIABLE WORD-LOOP-CTR
VARIABLE WORD-VAR-A
VARIABLE WORD-VAR-L
VARIABLE DO-LOOP-DEPTH

: SYM-ALLOC-JID (: buf:addr -- a:addr u:int )
  >R
  R@ SBUF-RESET
  1 WORD-JID-CTR +!
  S" j_" R@ SBUF-ADD
  WORD-JID-CTR @ R@ SBUF-INT
  R> SBUF-GET ;

VARIABLE SC-SUB-A
VARIABLE SC-SUB-U

: STR-CONTAINS? (: ha:addr hu:int sa:addr su:int -- flag:bool )
  SC-SUB-U ! SC-SUB-A !
  DUP SC-SUB-U @ < IF 2DROP FALSE EXIT THEN
  SC-SUB-U @ - 1+ 0 ?DO
    DUP I + SC-SUB-U @ SC-SUB-A @ SC-SUB-U @ STR= IF DROP TRUE UNLOOP EXIT THEN
  LOOP
  DROP FALSE ;

: PRIM-MEM-READ-MASK (: a:addr u:int -- mask:int )
  2DUP S" @"      ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" 2@"     ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" !"      ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" +!"     ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" 2!"     ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" C@"     ISTR= IF 2DROP 2 EXIT THEN
  2DUP S" C!"     ISTR= IF 2DROP 2 EXIT THEN
  2DUP S" W@"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" L@"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" W!"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" L!"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" CMOVE"  ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" CMOVE>" ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" FILL"   ISTR= IF 2DROP 3 EXIT THEN
  2DROP 0 ;

: PRIM-MEM-WRITE-MASK (: a:addr u:int -- mask:int )
  2DUP S" !"      ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" +!"     ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" 2!"     ISTR= IF 2DROP 1 EXIT THEN
  2DUP S" C!"     ISTR= IF 2DROP 2 EXIT THEN
  2DUP S" W@"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" L@"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" W!"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" L!"     ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" CMOVE"  ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" CMOVE>" ISTR= IF 2DROP 3 EXIT THEN
  2DUP S" FILL"   ISTR= IF 2DROP 3 EXIT THEN
  2DROP 0 ;

DEFER CALLEE-USES-MEM   (: hdr:addr depth:int -- mask:int )
DEFER CALLEE-WRITES-MEM (: hdr:addr depth:int -- mask:int )

CREATE CUM-IRS 16 CELLS ALLOT

: CALLEE-USES-MEM-IMPL (: hdr:addr depth:int -- mask:int )
  DUP 12 >= IF 2DROP 0 EXIT THEN
  SWAP B-V>H >R
  0
  R@ HDR-SPEC FE-TFLD + FE-T@ ?DUP IF
    B-V>H >R
    R@ SPEC-PRE-L FE-TFLD + FE-T@ ?DUP IF
      R@ SPEC-PRE-A FE-TFLD + FE-T@ B-V>H SWAP
      2DUP S" cmem[" STR-CONTAINS? IF ROT 2 OR -ROT THEN
      S" mem[" STR-CONTAINS? IF 1 OR THEN
    THEN
    R@ SPEC-POST-L FE-TFLD + FE-T@ ?DUP IF
      R@ SPEC-POST-A FE-TFLD + FE-T@ B-V>H SWAP
      2DUP S" cmem[" STR-CONTAINS? IF ROT 2 OR -ROT THEN
      S" mem[" STR-CONTAINS? IF 1 OR THEN
    THEN
    R> DROP
  THEN
  R@ 2 PICK 2 + IR-READ 2 PICK CELLS CUM-IRS + !
  R> HDR-IRLEN FE-TFLD + FE-T@
  0 ?DO
    OVER CELLS CUM-IRS + @ I IR-SIZE * +
    DUP IR-OP + @
    DUP OP-CALL = IF
      DROP IR-ARG1 + @
      DUP B-HDR-NAME PRIM-MEM-READ-MASK >R
      2 PICK 1+ CALLEE-USES-MEM
      OR R> OR
    ELSE
      DUP OP-ASSERT = OVER OP-INV = ROT OP-VAR = OR OR IF
        DUP IR-ARG1 + @ B-V>H SWAP IR-ARG2 + @
        2DUP S" cmem[" STR-CONTAINS? IF >R >R 2 OR R> R> THEN
        S" mem[" STR-CONTAINS? IF 1 OR THEN
      ELSE DROP THEN
    THEN
  LOOP
  NIP ;

: CALLEE-WRITES-MEM-IMPL (: hdr:addr depth:int -- mask:int )
  DUP 12 >= IF 2DROP 0 EXIT THEN
  SWAP B-V>H >R
  0
  R@ 2 PICK 2 + IR-READ 2 PICK CELLS CUM-IRS + !
  R> HDR-IRLEN FE-TFLD + FE-T@
  0 ?DO
    OVER CELLS CUM-IRS + @ I IR-SIZE * +
    DUP IR-OP + @ OP-CALL = IF
      IR-ARG1 + @
      DUP B-HDR-NAME PRIM-MEM-WRITE-MASK >R
      2 PICK 1+ CALLEE-WRITES-MEM
      OR R> OR
    ELSE DROP THEN
  LOOP
  NIP ;

' CALLEE-USES-MEM-IMPL IS CALLEE-USES-MEM
' CALLEE-WRITES-MEM-IMPL IS CALLEE-WRITES-MEM

\ ================================================================
\ SPARK -> Why3ML Translator (with old(...), mem[...], cmem[...], $hex)
\ ================================================================

4096 CONSTANT EXPR-MAX
CREATE EXPR-OUT EXPR-MAX ALLOT
VARIABLE EXPR-LEN

: EO-CHAR (: c:int -- ) EXPR-LEN @ EXPR-MAX 4 - >= IF DROP EXIT THEN EXPR-OUT EXPR-LEN @ + C! 1 EXPR-LEN +! ;
: EO-STR  (: a:addr u:int -- )
  DUP EXPR-LEN @ + EXPR-MAX 4 - >= IF 2DROP EXIT THEN
  DUP >R EXPR-OUT EXPR-LEN @ + SWAP CMOVE R> EXPR-LEN +! ;

: IS-IDENT-CH? (: c:int -- flag:bool )
  DUP [CHAR] a >= OVER [CHAR] z <= AND >R
  DUP [CHAR] A >= OVER [CHAR] Z <= AND >R
  DUP [CHAR] 0 >= OVER [CHAR] 9 <= AND >R
  [CHAR] _ = R> R> R> OR OR OR ;

: CH-LOWER (: c:int -- c':int )
  DUP [CHAR] A >= OVER [CHAR] Z <= AND IF 32 + THEN ;

: IS-HEX-CH? (: c:int -- flag:bool )
  DUP [CHAR] 0 >= OVER [CHAR] 9 <= AND >R
  DUP [CHAR] a >= OVER [CHAR] f <= AND >R
  DUP [CHAR] A >= SWAP [CHAR] F <= AND R> R> OR OR ;

: W3-KW? (: a:addr u:int -- flag:bool )
  2DUP S" abstract"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" absurd"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" alias"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" and"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" any"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" as"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" assert"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" assume"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" at"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" axiom"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" begin"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" break"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" by"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" check"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" clone"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" coinductive" ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" constant"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" continue"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" diverges"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" do"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" done"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" downto"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" else"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" end"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" ensures"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" epsilon"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" exception"   ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" exists"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" export"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" false"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" float"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" for"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" forall"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" fun"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" function"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" ghost"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" goal"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" if"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" import"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" in"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" inductive"   ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" invariant"   ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" label"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" lemma"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" let"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" match"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" meta"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" model"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" module"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" mutable"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" not"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" of"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" old"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" or"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" partial"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" predicate"   ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" private"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" pure"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" raise"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" raises"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" range"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" reads"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" rec"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" ref"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" requires"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" return"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" returns"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" scope"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" so"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" then"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" theory"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" to"          ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" true"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" try"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" type"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" use"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" val"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" variant"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" while"       ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" with"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" writes"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" xor"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" div"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" mod"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" abs"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" int"         ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" bool"        ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" real"        ISTR= IF 2DROP TRUE EXIT THEN
  2DROP FALSE ;

: W3-EXPR-KW? (: a:addr u:int -- flag:bool )
  2DUP S" true"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" false"   ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" if"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" then"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" else"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" let"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" in"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" forall"  ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" exists"  ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" div"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" mod"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" abs"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" int"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" bool"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" real"    ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" as"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" at"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" by"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" so"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" not"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" and"     ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" or"      ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" old"     ISTR= IF 2DROP TRUE EXIT THEN
  2DROP FALSE ;

CREATE W3-RAW-BUF 256 ALLOT
CREATE W3-SAN-BUF 256 ALLOT
VARIABLE WSI-BUF
: W3-SANITIZE-ID (: a:addr u:int buf:addr -- a':addr u':int )
  DUP SBUF-RESET WSI-BUF !
  DUP 0= IF 2DROP S" arg" WSI-BUF @ SBUF-ADD WSI-BUF @ SBUF-GET EXIT THEN
  OVER C@ DUP [CHAR] 0 >= SWAP [CHAR] 9 <= AND IF
    S" v_" WSI-BUF @ SBUF-ADD
  THEN
  0 ?DO
    DUP I + C@ CH-LOWER
    DUP IS-IDENT-CH? IF
      WSI-BUF @ SBUF-CH
    ELSE
      CASE
        [CHAR] - OF S" _"      WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] + OF S" _plus_" WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] * OF S" _mul_"  WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] / OF S" _div_"  WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] < OF S" _lt_"   WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] > OF S" _gt_"   WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] = OF S" _eq_"   WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] ! OF S" _bang_" WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] @ OF S" _at_"   WSI-BUF @ SBUF-ADD ENDOF
        [CHAR] ? OF S" _q_"    WSI-BUF @ SBUF-ADD ENDOF
        S" _" WSI-BUF @ SBUF-ADD
      ENDCASE
    THEN
  LOOP DROP
  WSI-BUF @ SBUF-GET W3-KW? IF
    S" _v" WSI-BUF @ SBUF-ADD
  THEN
  WSI-BUF @ SBUF-GET ;

64 CONSTANT SUB-MAX
CREATE SUB-NAMES 64 32 * ALLOT
CREATE SUB-VALS  64 SYM-SLOT-SZ * ALLOT
VARIABLE SUB-CNT

: SUB-RESET (: -- ) 0 SUB-CNT ! ;
: SUB-ADD (: na:addr nu:int va:addr vu:int -- )
  SUB-CNT @ SUB-MAX >= IF 2DROP 2DROP EXIT THEN
  SUB-CNT @ SYM-SLOT-SZ * SUB-VALS + >R 1010 MIN DUP R@ ! R> 8 + SWAP CMOVE
  SUB-CNT @ 32 * SUB-NAMES + >R 30 MIN DUP R@ C! R> 1+ SWAP CMOVE
  1 SUB-CNT +! ;

: SUB-LOOKUP (: a:addr u:int -- va:addr vu:int true | false )
  SUB-CNT @ 1- BEGIN DUP 0>= WHILE
    >R R@ 32 * SUB-NAMES + DUP C@ SWAP 1+ SWAP 2OVER ISTR= IF
      2DROP R> SYM-SLOT-SZ * SUB-VALS + DUP @ SWAP 8 + SWAP TRUE EXIT
    THEN
    R> 1-
  REPEAT DROP 2DROP FALSE ;

: SUB-HAS-HYPHEN? (: a:addr u:int -- flag:bool )
  0 ?DO
    DUP I + C@ [CHAR] - = IF DROP TRUE UNLOOP EXIT THEN
  LOOP DROP FALSE ;

CREATE XL-MEM-CUR  64 ALLOT
CREATE XL-MEM-OLD  64 ALLOT
CREATE XL-CMEM-CUR 64 ALLOT
CREATE XL-CMEM-OLD 64 ALLOT

: XL-SET-MEM (: ca:addr cu:int oa:addr ou:int -- )
  XL-MEM-OLD SBUF-SET XL-MEM-CUR SBUF-SET ;
: XL-SET-CMEM (: ca:addr cu:int oa:addr ou:int -- )
  XL-CMEM-OLD SBUF-SET XL-CMEM-CUR SBUF-SET ;

VARIABLE XL-CUR
VARIABLE XL-END
VARIABLE XL-IN-OLD
VARIABLE XL-OLD-DEPTH

DEFER XLATE-SPAN (: a:addr u:int -- )

: XLATE-BRACKET-MEM (: is-cmem:int -- )
  1 XL-CUR +!
  XL-CUR @ 1 >R
  BEGIN DUP XL-END @ < R@ 0> AND WHILE
    DUP C@ CASE
      [CHAR] [ OF R> 1+ >R ENDOF
      [CHAR] ] OF R> 1- >R ENDOF
    ENDCASE
    1+
  REPEAT R> DROP
  1-
  S" (Map.get " EO-STR
  SWAP 0<> IF
    XL-IN-OLD @ IF XL-CMEM-OLD ELSE XL-CMEM-CUR THEN
  ELSE
    XL-IN-OLD @ IF XL-MEM-OLD ELSE XL-MEM-CUR THEN
  THEN
  SBUF-GET EO-STR S"  (" EO-STR
  XL-CUR @ OVER XL-CUR @ -
  XL-END @ >R XL-CUR @ >R XL-IN-OLD @ >R XL-OLD-DEPTH @ >R
  0 XL-IN-OLD ! 0 XL-OLD-DEPTH !
  XLATE-SPAN
  R> XL-OLD-DEPTH ! R> XL-IN-OLD ! R> DROP R> XL-END !
  1+ XL-CUR !
  S" ))" EO-STR ;

: SUB-NAME-GET (: idx:int -- a:addr u:int )
  32 * SUB-NAMES + DUP C@ SWAP 1+ SWAP ;

: SUB-MATCH-HYPHEN (: -- matched:bool )
  SUB-CNT @ 1- BEGIN DUP 0>= WHILE
    >R R@ SUB-NAME-GET
    2DUP SUB-HAS-HYPHEN? IF
      DUP XL-END @ XL-CUR @ - <= IF
        2DUP XL-CUR @ OVER ISTR= IF
          DUP XL-CUR @ + DUP XL-END @ = IF
            DROP TRUE
          ELSE
            C@ DUP IS-IDENT-CH? SWAP [CHAR] - = OR 0=
          THEN
          IF
            NIP XL-CUR +!
            R> SYM-SLOT-SZ * SUB-VALS + DUP @ SWAP 8 + SWAP EO-STR
            TRUE EXIT
          THEN
        THEN
      THEN
    THEN
    2DROP
    R> 1-
  REPEAT DROP FALSE ;

: XLATE-IDENT (: -- )
  SUB-MATCH-HYPHEN IF EXIT THEN
  XL-CUR @ DUP
  BEGIN DUP XL-END @ < WHILE DUP C@ IS-IDENT-CH? WHILE 1+ REPEAT THEN
  DUP XL-CUR !
  OVER -
  2DUP S" and"     ISTR= IF 2DROP S" /\" EO-STR EXIT THEN
  2DUP S" or"      ISTR= IF 2DROP S" \/" EO-STR EXIT THEN
  2DUP S" implies" ISTR= IF 2DROP S" ->" EO-STR EXIT THEN
  2DUP S" not"     ISTR= IF 2DROP S" not" EO-STR EXIT THEN
  2DUP S" old"     ISTR= IF
    2DROP
    XL-CUR @ XL-END @ < IF
      XL-CUR @ C@ [CHAR] ( = IF
        1 XL-IN-OLD ! 1 XL-OLD-DEPTH !
        [CHAR] ( EO-CHAR 1 XL-CUR +!
      THEN
    THEN
    EXIT
  THEN
  2DUP S" mem" ISTR= IF
    XL-CUR @ XL-END @ < IF
      XL-CUR @ C@ [CHAR] [ = IF
        2DROP 0 XLATE-BRACKET-MEM EXIT
      THEN
    THEN
    2DROP XL-IN-OLD @ IF XL-MEM-OLD ELSE XL-MEM-CUR THEN SBUF-GET EO-STR EXIT
  THEN
  2DUP S" cmem" ISTR= IF
    XL-CUR @ XL-END @ < IF
      XL-CUR @ C@ [CHAR] [ = IF
        2DROP 1 XLATE-BRACKET-MEM EXIT
      THEN
    THEN
    2DROP XL-IN-OLD @ IF XL-CMEM-OLD ELSE XL-CMEM-CUR THEN SBUF-GET EO-STR EXIT
  THEN
  2DUP SUB-LOOKUP IF 2SWAP 2DROP EO-STR EXIT THEN
  2DUP W3-EXPR-KW? 0= IF
    2DUP W3-KW? IF
      W3-SAN-BUF W3-SANITIZE-ID EO-STR EXIT
    THEN
  THEN
  EO-STR ;

: XLATE-SPAN-IMPL (: a:addr u:int -- )
  OVER + XL-END ! XL-CUR !
  BEGIN XL-CUR @ XL-END @ < WHILE
    XL-CUR @ C@
    DUP IS-IDENT-CH? IF
      DROP XLATE-IDENT
    ELSE DUP [CHAR] $ = IF
      DROP S" 0x" EO-STR 1 XL-CUR +!
      BEGIN XL-CUR @ XL-END @ < WHILE
        XL-CUR @ C@ DUP IS-HEX-CH? WHILE
        EO-CHAR 1 XL-CUR +!
      REPEAT DROP THEN
    ELSE DUP [CHAR] / = XL-CUR @ 1+ XL-END @ < AND IF
      XL-CUR @ 1+ C@ [CHAR] = = IF
        DROP S" <>" EO-STR 2 XL-CUR +!
      ELSE
        EO-CHAR 1 XL-CUR +!
      THEN
    ELSE DUP [CHAR] ( = IF
      XL-IN-OLD @ IF 1 XL-OLD-DEPTH +! THEN
      EO-CHAR 1 XL-CUR +!
    ELSE DUP [CHAR] ) = IF
      XL-IN-OLD @ IF
        -1 XL-OLD-DEPTH +!
        XL-OLD-DEPTH @ 0<= IF 0 XL-IN-OLD ! 0 XL-OLD-DEPTH ! THEN
      THEN
      EO-CHAR 1 XL-CUR +!
    ELSE
      EO-CHAR 1 XL-CUR +!
    THEN THEN THEN THEN THEN
  REPEAT ;

' XLATE-SPAN-IMPL IS XLATE-SPAN

: SPARK-TO-WHY3 (: a:addr u:int -- oa:addr ou:int )
  0 EXPR-LEN ! 0 XL-IN-OLD ! 0 XL-OLD-DEPTH !
  XLATE-SPAN
  EXPR-OUT EXPR-LEN @ ;

\ ================================================================
\ Prelude & VC Emission
\ ================================================================

VARIABLE W3BV-NA
VARIABLE W3BV-NU
VARIABLE W3BV-BA
VARIABLE W3BV-BU
VARIABLE W3BV-HA
VARIABLE W3BV-HU

: W3-BV-MOD (: -- ) W3BV-NA @ W3BV-NU @ W3-OUT ;

: W3-BV-BINOP (: fn:addr fnu:int op:addr opu:int -- )
  2SWAP
  S"   function " W3-OUT W3-OUT S"  (a b : int) : int = wrap_cell (" W3-OUT
  W3-BV-MOD S" .t'int (" W3-OUT W3-BV-MOD S" ." W3-OUT W3-OUT
  S"  (" W3-OUT W3-BV-MOD S" .of_int (wrap_ucell a)) (" W3-OUT
  W3-BV-MOD S" .of_int (wrap_ucell b))))" W3-OUT W3-NL ;

: W3-BV-SHIFTOP (: fn:addr fnu:int op:addr opu:int -- )
  2SWAP
  S"   function " W3-OUT W3-OUT S"  (a n : int) : int = if 0 <= n /\ n < " W3-OUT
  W3BV-BA @ W3BV-BU @ W3-OUT S"  then wrap_cell (" W3-OUT
  W3-BV-MOD S" .t'int (" W3-OUT W3-BV-MOD S" ." W3-OUT W3-OUT
  S"  (" W3-OUT W3-BV-MOD S" .of_int (wrap_ucell a)) n)) else 0" W3-OUT W3-NL ;

: W3-BV-PRELUDE (: na:addr nu:int ba:addr bu:int ha:addr hu:int -- )
  W3BV-HU ! W3BV-HA ! W3BV-BU ! W3BV-BA ! W3BV-NU ! W3BV-NA !
  S" bv_and" S" bw_and" W3-BV-BINOP
  S" bv_or " S" bw_or"  W3-BV-BINOP
  S" bv_xor" S" bw_xor" W3-BV-BINOP
  S"   function bv_not (a : int) : int = wrap_cell (" W3-OUT
  W3-BV-MOD S" .t'int (" W3-OUT W3-BV-MOD S" .bw_not (" W3-OUT
  W3-BV-MOD S" .of_int (wrap_ucell a))))" W3-OUT W3-NL
  S" bv_shl" S" lsl" W3-BV-SHIFTOP
  S" bv_shr" S" lsr" W3-BV-SHIFTOP
  S"   function bv_asr1 (a : int) : int = wrap_cell (" W3-OUT
  W3-BV-MOD S" .t'int (" W3-OUT W3-BV-MOD S" .asr (" W3-OUT
  W3-BV-MOD S" .of_int (wrap_ucell a)) 1))" W3-OUT W3-NL
  S"   predicate ploop_cont (idx lim step : int) =" W3-OUT W3-NL
  S"     let d = (wrap_ucell (idx - lim)) - " W3-OUT
  W3BV-HA @ W3BV-HU @ W3-OUT S"  in" W3-OUT W3-NL
  S"     in_cell (d + step)" W3-OUT W3-NL ;

: EMIT-WHY3-PRELUDE (: -- )
  S" module ForthVCs" W3-OUT W3-NL
  S"   use int.Int" W3-OUT W3-NL
  S"   use int.Abs" W3-OUT W3-NL
  S"   use int.ComputerDivision" W3-OUT W3-NL
  ARCH-CELL-SIZE 2 = IF
    S"   use bv.BV16" W3-OUT W3-NL
  ELSE ARCH-CELL-SIZE 4 = IF
    S"   use bv.BV32" W3-OUT W3-NL
  ELSE
    S"   use bv.BV64" W3-OUT W3-NL
  THEN THEN
  S"   use map.Map" W3-OUT W3-NL W3-NL
  ARCH-CELL-SIZE 2 = IF
    S"   constant cell_min : int = -32768" W3-OUT W3-NL
    S"   constant cell_max : int = 32767" W3-OUT W3-NL
    S"   constant u_cell_mod : int = 65536" W3-OUT W3-NL
  ELSE ARCH-CELL-SIZE 4 = IF
    S"   constant cell_min : int = -2147483648" W3-OUT W3-NL
    S"   constant cell_max : int = 2147483647" W3-OUT W3-NL
    S"   constant u_cell_mod : int = 4294967296" W3-OUT W3-NL
  ELSE
    S"   constant cell_min : int = -9223372036854775808" W3-OUT W3-NL
    S"   constant cell_max : int = 9223372036854775807" W3-OUT W3-NL
    S"   constant u_cell_mod : int = 18446744073709551616" W3-OUT W3-NL
  THEN THEN
  S"   predicate in_cell (x : int) = cell_min <= x /\ x <= cell_max" W3-OUT W3-NL
  S"   function wrap_ucell (x : int) : int =" W3-OUT W3-NL
  S"     if 0 <= x /\ x < u_cell_mod then x" W3-OUT W3-NL
  S"     else let r = ComputerDivision.mod x u_cell_mod in" W3-OUT W3-NL
  S"          if r < 0 then r + u_cell_mod else r" W3-OUT W3-NL
  S"   function wrap_cell (x : int) : int =" W3-OUT W3-NL
  S"     if in_cell x then x" W3-OUT W3-NL
  S"     else let u = wrap_ucell x in" W3-OUT W3-NL
  S"          if u <= cell_max then u else u - u_cell_mod" W3-OUT W3-NL
  S"   function wrap_u8 (x : int) : int =" W3-OUT W3-NL
  S"     let r = ComputerDivision.mod x 256 in if r < 0 then r + 256 else r" W3-OUT W3-NL
  S"   function cell_add (a b : int) : int = wrap_cell (a + b)" W3-OUT W3-NL
  S"   function cell_sub (a b : int) : int = wrap_cell (a - b)" W3-OUT W3-NL
  S"   function cell_mul (a b : int) : int = wrap_cell (a * b)" W3-OUT W3-NL
  S"   function cell_neg (a : int) : int = wrap_cell (- a)" W3-OUT W3-NL
  S"   function cell_div (a b : int) : int = wrap_cell (ComputerDivision.div a b)" W3-OUT W3-NL
  S"   function cell_mod (a b : int) : int = ComputerDivision.mod a b" W3-OUT W3-NL
  S"   function ucell_div (a b : int) : int = wrap_cell (ComputerDivision.div (wrap_ucell a) (wrap_ucell b))" W3-OUT W3-NL
  S"   function ucell_mod_op (a b : int) : int = wrap_cell (ComputerDivision.mod (wrap_ucell a) (wrap_ucell b))" W3-OUT W3-NL
  ARCH-CELL-SIZE 2 = IF
    S" BV16" S" 16" S" 32768" W3-BV-PRELUDE
  ELSE ARCH-CELL-SIZE 4 = IF
    S" BV32" S" 32" S" 2147483648" W3-BV-PRELUDE
  ELSE
    S" BV64" S" 64" S" 9223372036854775808" W3-BV-PRELUDE
  THEN THEN
  S"   constant i64_min : int = -9223372036854775808" W3-OUT W3-NL
  S"   constant i64_max : int = 9223372036854775807" W3-OUT W3-NL
  S"   constant u64_mod : int = 18446744073709551616" W3-OUT W3-NL
  S"   predicate in_i64 (x : int) = i64_min <= x /\ x <= i64_max" W3-OUT W3-NL
  S"   function wrap_u64 (x : int) : int =" W3-OUT W3-NL
  S"     if 0 <= x /\ x < u64_mod then x" W3-OUT W3-NL
  S"     else let r = ComputerDivision.mod x u64_mod in" W3-OUT W3-NL
  S"          if r < 0 then r + u64_mod else r" W3-OUT W3-NL
  S"   function wrap_i64 (x : int) : int =" W3-OUT W3-NL
  S"     if in_i64 x then x" W3-OUT W3-NL
  S"     else let u = wrap_u64 x in" W3-OUT W3-NL
  S"          if u <= i64_max then u else u - u64_mod" W3-OUT W3-NL
  S"   function i64_add (a b : int) : int = wrap_i64 (a + b)" W3-OUT W3-NL
  S"   function i64_sub (a b : int) : int = wrap_i64 (a - b)" W3-OUT W3-NL
  S"   function i64_mul (a b : int) : int = wrap_i64 (a * b)" W3-OUT W3-NL
  S"   function i64_neg (a : int) : int = wrap_i64 (- a)" W3-OUT W3-NL
  S"   function i64_div (a b : int) : int = wrap_i64 (ComputerDivision.div a b)" W3-OUT W3-NL
  S"   function i64_mod (a b : int) : int = ComputerDivision.mod a b" W3-OUT W3-NL
  S"   function u64_div (a b : int) : int = wrap_i64 (ComputerDivision.div (wrap_u64 a) (wrap_u64 b))" W3-OUT W3-NL
  S"   function u64_mod_op (a b : int) : int = wrap_i64 (ComputerDivision.mod (wrap_u64 a) (wrap_u64 b))" W3-OUT W3-NL W3-NL ;

VARIABLE EPNS-IDX
VARIABLE EPNS-BUF
: RAW-PARAM-NAME-STR (: idx:int sig:addr buf:addr -- a:addr u:int )
  EPNS-BUF ! SWAP DUP EPNS-IDX ! SWAP
  B-V>H TSIG-ENTRY DUP 2 TSIG-CELL * + FE-T@ ?DUP IF
    SWAP TSIG-CELL + FE-T@ B-V>H SWAP EPNS-BUF @ SBUF-SET EPNS-BUF @ SBUF-GET
  ELSE
    DROP EPNS-BUF @ SBUF-RESET S" arg" EPNS-BUF @ SBUF-ADD
    EPNS-IDX @ EPNS-BUF @ SBUF-INT EPNS-BUF @ SBUF-GET
  THEN ;

: EMIT-PARAM-NAME-STR (: idx:int sig:addr buf:addr -- a:addr u:int )
  >R W3-RAW-BUF RAW-PARAM-NAME-STR
  R> W3-SANITIZE-ID ;

: EMIT-PARAM-NAME (: idx:int sig:addr -- )
  W3-SAN-BUF EMIT-PARAM-NAME-STR W3-OUT ;

VARIABLE EVH-SIG
VARIABLE EVH-HAS-INT
VARIABLE EA-SIG
VARIABLE EA-FIRST

: EMIT-ANT-SEP (: -- )
  EA-FIRST @ IF 0 EA-FIRST ! ELSE S"  /\ " W3-OUT THEN ;

: EMIT-VC-HEADER (: wa:addr wu:int ka:addr ku:int sig:addr -- )
  EVH-SIG ! 2>R
  1 VC-CTR +!
  S" VC_" VFY-GNAME-BUF SBUF-SET
  VFY-GNAME-BUF W3-IDENT-ADD
  S" _" VFY-GNAME-BUF SBUF-ADD
  2R> VFY-GNAME-BUF SBUF-ADD
  S" _" VFY-GNAME-BUF SBUF-ADD
  VC-CTR @ VFY-GNAME-BUF SBUF-INT
  VFY-CUR-LOC @ DUP 0= IF DROP VFY-WORD-LOC @ THEN
  DUP VFY-GNAME-BUF SBUF-GET VFY-REC-VC
  DUP 0<> IF
    S"   (* src: " W3-OUT
    DUP 20 RSHIFT DBG-FILE-NAME W3-OUT
    S" :" W3-OUT
    $FFFFF AND W3-INT
    S"  *)" W3-OUT W3-NL
  ELSE DROP THEN
  S"   goal " W3-OUT VFY-GNAME-BUF SBUF-GET W3-OUT S"  :" W3-OUT W3-NL

  0 EVH-HAS-INT !
  EVH-SIG @ B-V>H TSIG-NIN FE-T@ 0> IF 1 EVH-HAS-INT ! THEN
  EXT-CNT @ 0 ?DO
    I EXT-ENT-SZ * EXT-VARS + 32 + @
    DUP EXTK-MEM <> SWAP EXTK-CMEM <> AND IF 1 EVH-HAS-INT ! THEN
  LOOP

  EVH-HAS-INT @ IF
    S"     forall " W3-OUT
    EVH-SIG @ B-V>H TSIG-NIN FE-T@ 0 ?DO
      I EVH-SIG @ EMIT-PARAM-NAME S"  " W3-OUT
    LOOP
    EXT-CNT @ 0 ?DO
      I EXT-ENT-SZ * EXT-VARS + DUP 32 + @
      DUP EXTK-MEM <> SWAP EXTK-CMEM <> AND IF
        DUP @ SWAP 8 + SWAP W3-OUT S"  " W3-OUT
      ELSE DROP THEN
    LOOP
    S" : int." W3-OUT W3-NL
  THEN

  WORD-MEM-MASK @ 1 AND 0<> IF
    S"     forall mem0" W3-OUT
    EXT-CNT @ 0 ?DO
      I EXT-ENT-SZ * EXT-VARS + DUP 32 + @ EXTK-MEM = IF
        S"  " W3-OUT DUP @ SWAP 8 + SWAP W3-OUT
      ELSE DROP THEN
    LOOP
    S"  : map int int." W3-OUT W3-NL
  THEN

  WORD-MEM-MASK @ 2 AND 0<> IF
    S"     forall cmem0" W3-OUT
    EXT-CNT @ 0 ?DO
      I EXT-ENT-SZ * EXT-VARS + DUP 32 + @ EXTK-CMEM = IF
        S"  " W3-OUT DUP @ SWAP 8 + SWAP W3-OUT
      ELSE DROP THEN
    LOOP
    S"  : map int int." W3-OUT W3-NL
  THEN

  EVH-HAS-INT @ IF
    1 EA-FIRST !
    S"       (" W3-OUT
    EVH-SIG @ B-V>H EA-SIG !
    EA-SIG @ TSIG-NIN FE-T@ 0 ?DO
      EMIT-ANT-SEP
      I EA-SIG @ TSIG-ENTRY FE-T@
      CASE
        TY-CHAR OF
          S" (0 <= " W3-OUT I EVH-SIG @ EMIT-PARAM-NAME
          S"  /\ " W3-OUT I EVH-SIG @ EMIT-PARAM-NAME S"  <= 255)" W3-OUT
        ENDOF
        TY-BOOL OF
          S" (" W3-OUT I EVH-SIG @ EMIT-PARAM-NAME
          S"  = 0 \/ " W3-OUT I EVH-SIG @ EMIT-PARAM-NAME S"  = -1)" W3-OUT
        ENDOF
        S" in_cell " W3-OUT I EVH-SIG @ EMIT-PARAM-NAME
      ENDCASE
    LOOP
    EXT-CNT @ 0 ?DO
      I EXT-ENT-SZ * EXT-VARS +
      DUP 32 + @
      CASE
        EXTK-I64  OF EMIT-ANT-SEP S" in_cell " W3-OUT DUP @ SWAP 8 + SWAP W3-OUT ENDOF
        EXTK-CHAR OF
          EMIT-ANT-SEP DUP @ SWAP 8 + SWAP
          S" (0 <= " W3-OUT 2DUP W3-OUT S"  /\ " W3-OUT W3-OUT S"  <= 255)" W3-OUT
        ENDOF
        EXTK-BOOL OF
          EMIT-ANT-SEP DUP @ SWAP 8 + SWAP
          S" (" W3-OUT 2DUP W3-OUT S"  = 0 \/ " W3-OUT W3-OUT S"  = -1)" W3-OUT
        ENDOF
        EXTK-MEM  OF DROP ENDOF
        EXTK-CMEM OF DROP ENDOF
        NIP
      ENDCASE
    LOOP
    S" ) ->" W3-OUT W3-NL
  THEN

  SYM-LETLEN @ 0> IF
    SYM-LETBUF SYM-LETLEN @ W3-OUT
  THEN ;

VARIABLE SIS-SIG
: SETUP-IN-SUBS (: sig:addr -- )
  SUB-RESET
  B-V>H SIS-SIG !
  SIS-SIG @ TSIG-NIN FE-T@ 0 ?DO
    I SIS-SIG @ W3-RAW-BUF RAW-PARAM-NAME-STR
    2DUP TMP-S1 W3-SANITIZE-ID
    SUB-ADD
  LOOP ;

VARIABLE EPV-SIG
VARIABLE EPV-SPEC

: SYM-EMIT-PC-GUARD (: -- )
  CUR-SYM SYM-PCLEN + @ 0> IF
    S"       (" W3-OUT
    CUR-SYM SYM-PCBUF + CUR-SYM SYM-PCLEN + @ W3-OUT
    S" ) ->" W3-OUT W3-NL
  THEN ;

: EMIT-POST-VC (: wa:addr wu:int sig:addr spec:addr -- )
  EPV-SPEC ! EPV-SIG !
  EPV-SPEC @ 0= IF 2DROP EXIT THEN
  EPV-SPEC @ B-V>H SPEC-POST-L FE-TFLD + FE-T@ 0= IF 2DROP EXIT THEN
  S" post" EPV-SIG @ EMIT-VC-HEADER
  EPV-SIG @ SETUP-IN-SUBS
  TMP-S2 SYM-CUR-MEM  S" mem0"  XL-SET-MEM
  TMP-S3 SYM-CUR-CMEM S" cmem0" XL-SET-CMEM
  SYM-EMIT-PC-GUARD
  EPV-SIG @ B-V>H TSIG-NOUT FE-T@ 0 ?DO
    S"       let " W3-OUT
    I EPV-SIG @ B-V>H TSIG-NIN FE-T@ + EPV-SIG @ B-V>H TSIG-ENTRY
    DUP 2 TSIG-CELL * + FE-T@ ?DUP IF
      SWAP TSIG-CELL + FE-T@ B-V>H SWAP
    ELSE
      DROP S" out" TMP-S1 SBUF-SET
      I TMP-S1 SBUF-INT TMP-S1 SBUF-GET
    THEN
    W3-RAW-BUF SBUF-SET
    W3-RAW-BUF SBUF-GET TMP-S1 W3-SANITIZE-ID
    2DUP W3-RAW-BUF SBUF-GET 2SWAP SUB-ADD
    W3-OUT S"  = " W3-OUT
    EPV-SIG @ B-V>H TSIG-NOUT FE-T@ 1- I - SYM-PEEK W3-OUT
    S"  in" W3-OUT W3-NL
  LOOP
  S"       (" W3-OUT
  EPV-SPEC @ B-V>H DUP SPEC-POST-A FE-TFLD + FE-T@ B-V>H SWAP SPEC-POST-L FE-TFLD + FE-T@
  SPARK-TO-WHY3 W3-OUT
  S" )" W3-OUT W3-NL W3-NL ;

: EMIT-ASSERT-VC (: wa:addr wu:int sig:addr eva:addr eu:int -- )
  2>R >R
  S" assert" R@ EMIT-VC-HEADER
  SYM-EMIT-PC-GUARD
  R> SETUP-IN-SUBS
  TMP-S2 SYM-CUR-MEM  S" mem0"  XL-SET-MEM
  TMP-S3 SYM-CUR-CMEM S" cmem0" XL-SET-CMEM
  S"       (" W3-OUT 2R> SWAP B-V>H SWAP SPARK-TO-WHY3 W3-OUT S" )" W3-OUT W3-NL W3-NL ;

VARIABLE ICN-NZ
: IS-CONST-NONZERO? (: a:addr u:int -- flag:bool )
  DUP 2 >= IF
    OVER C@ [CHAR] ( = IF
      2DUP + 1- C@ [CHAR] ) = IF
        2 - SWAP 1+ SWAP
      THEN
    THEN
  THEN
  DUP 0= IF 2DROP FALSE EXIT THEN
  OVER C@ [CHAR] - = IF 1 /STRING THEN
  DUP 0= IF 2DROP FALSE EXIT THEN
  0 ICN-NZ !
  0 ?DO
    DUP I + C@
    DUP [CHAR] 0 < OVER [CHAR] 9 > OR IF 2DROP FALSE UNLOOP EXIT THEN
    [CHAR] 0 <> IF 1 ICN-NZ ! THEN
  LOOP DROP ICN-NZ @ 0<> ;

: EMIT-DIV-NONZERO-VC (: ba:addr bu:int -- )
  2DUP IS-CONST-NONZERO? IF 2DROP EXIT THEN
  2>R
  VFY-WORD VFY-WORD-LEN @ S" div_nonzero" VFY-SIG @ EMIT-VC-HEADER
  SYM-EMIT-PC-GUARD
  S"       (" W3-OUT 2R> W3-OUT S"  <> 0)" W3-OUT W3-NL W3-NL ;

: EMIT-NUM-OVF-VC (: ka:addr ku:int ba:addr bu:int -- )
  2>R
  VFY-WORD VFY-WORD-LEN @ 2SWAP VFY-SIG @ EMIT-VC-HEADER
  SYM-EMIT-PC-GUARD
  S"       (" W3-OUT 2R> W3-OUT S" )" W3-OUT W3-NL W3-NL ;

\ ================================================================
\ Symbolic Operations & Primitives
\ ================================================================

: SYM-UNFN (: fa:addr fu:int -- )
  TMP-S4 SBUF-SET
  TMP-S1 SYM-POP 2DROP
  TMP-S3 SBUF-RESET
  S" (" TMP-S3 SBUF-ADD
  TMP-S4 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S" )" TMP-S3 SBUF-ADD
  TMP-S3 SBUF-GET SYM-PUSH ;

: SYM-UNFN-TY (: fa:addr fu:int ty:int -- )
  >R SYM-UNFN
  CUR-SYM SYM-DEPTH + @ 1- SYM-SLOT-TY R> SWAP ! ;

: SYM-BINFN-TY (: fa:addr fu:int ty:int -- )
  >R TMP-S4 SBUF-SET
  TMP-S2 SYM-POP 2DROP
  TMP-S1 SYM-POP 2DROP
  TMP-S3 SBUF-RESET
  S" (" TMP-S3 SBUF-ADD
  TMP-S4 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
  S" )" TMP-S3 SBUF-ADD
  TMP-S3 SBUF-GET R> SYM-PUSH-TY ;

: SYM-BINFN (: fa:addr fu:int -- )
  TY-INT SYM-BINFN-TY ;

: SYM-MINMAX (: opa:addr opu:int -- )
  TMP-S4 SBUF-SET
  TMP-S2 SYM-POP-TY >R 2DROP TMP-S1 SYM-POP-TY R>
  TY-NUMINT = SWAP TY-NUMINT = OR IF TY-NUMINT ELSE TY-INT THEN >R
  2DROP
  TMP-S3 SBUF-RESET
  S" (if (" TMP-S3 SBUF-ADD TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD TMP-S4 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
  S" ) then " TMP-S3 SBUF-ADD TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S"  else " TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
  S" )" TMP-S3 SBUF-ADD TMP-S3 SBUF-GET R> SYM-PUSH-TY ;

: SYM-UPDATE-MEM (: ea:addr eu:int -- )
  1 WORD-MEMID-CTR +! WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
  0 WORD-MEMID-CTR @ TMP-S4 SYM-MNAME 2SWAP SYM-ADD-LET ;

: SYM-UPDATE-CMEM (: ea:addr eu:int -- )
  1 WORD-CMEMID-CTR +! WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
  1 WORD-CMEMID-CTR @ TMP-S4 SYM-MNAME 2SWAP SYM-ADD-LET ;

: SYM-CMP (: oa:addr ou:int -- )
  TMP-S4 SBUF-SET
  TMP-S2 SYM-POP 2DROP
  TMP-S1 SYM-POP 2DROP
  TMP-S3 SBUF-RESET
  S" (if (" TMP-S3 SBUF-ADD
  TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S4 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
  S" ) then -1 else 0)" TMP-S3 SBUF-ADD
  TMP-S3 SBUF-GET SYM-PUSH ;

: SYM-UCMP (: oa:addr ou:int -- )
  TMP-S4 SBUF-SET
  TMP-S2 SYM-POP 2DROP
  TMP-S1 SYM-POP 2DROP
  TMP-S3 SBUF-RESET
  S" (if ((wrap_ucell " TMP-S3 SBUF-ADD
  TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S" ) " TMP-S3 SBUF-ADD
  TMP-S4 SBUF-GET TMP-S3 SBUF-ADD
  S"  (wrap_ucell " TMP-S3 SBUF-ADD
  TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
  S" )) then -1 else 0)" TMP-S3 SBUF-ADD
  TMP-S3 SBUF-GET SYM-PUSH ;

: SYM-TO-COND (: a:addr u:int buf:addr -- ca:addr cu:int )
  >R
  DUP 22 > IF
    OVER 5 S" (if (" STR= IF
      2DUP + 17 - 17 S" ) then -1 else 0)" STR= IF
        20 - SWAP 4 + SWAP R@ SBUF-SET R> SBUF-GET EXIT
      THEN
    THEN
  THEN
  R@ SBUF-RESET
  S" (" R@ SBUF-ADD
  R@ SBUF-ADD
  S"  <> 0)" R@ SBUF-ADD
  R> SBUF-GET ;

\ Clean binary arithmetic helper for +, -, * with optional numint overflow VC
VARIABLE SNA-ISNUM
VARIABLE SNA-WFA
VARIABLE SNA-WFU
VARIABLE SNA-KA
VARIABLE SNA-KU
: SYM-BIN-ARITH (: opa:addr opu:int wfa:addr wfu:int ka:addr ku:int -- )
  SNA-KU ! SNA-KA ! SNA-WFU ! SNA-WFA !
  TMP-S4 SBUF-SET
  TMP-S2 SYM-POP-TY >R 2DROP TMP-S1 SYM-POP-TY R>
  TY-NUMINT = SWAP TY-NUMINT = OR SNA-ISNUM !
  2DROP
  SNA-ISNUM @ IF
    TMP-S3 SBUF-RESET
    S" in_cell (" TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD
    TMP-S4 SBUF-GET TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
    S" )" TMP-S3 SBUF-ADD
    SNA-KA @ SNA-KU @ TMP-S3 SBUF-GET EMIT-NUM-OVF-VC
  THEN
  TMP-S3 SBUF-RESET
  S" (" TMP-S3 SBUF-ADD
  SNA-WFA @ SNA-WFU @ TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
  S"  " TMP-S3 SBUF-ADD
  TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
  S" )" TMP-S3 SBUF-ADD
  TMP-S3 SBUF-GET SNA-ISNUM @ IF TY-NUMINT ELSE TY-INT THEN SYM-PUSH-TY ;

VARIABLE SCP-T1
VARIABLE SCP-T2
VARIABLE SCP-T3
VARIABLE SCP-T4

: SYM-DIV-POP-CHK (: -- )
  0 SYM-PEEK EMIT-DIV-NONZERO-VC
  TMP-S2 SYM-POP-TY >R 2DROP TMP-S1 SYM-POP-TY R>
  TY-NUMINT = SWAP TY-NUMINT = OR SNA-ISNUM ! 2DROP
  SNA-ISNUM @ IF
    TMP-S3 SBUF-RESET
    S" (" TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD
    S"  <> 0) -> in_cell (ComputerDivision.div " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    S" no_div_ovf" TMP-S3 SBUF-GET EMIT-NUM-OVF-VC
  THEN ;

\ W@ L@ W! L! straddle the cell and byte memory models, so they are not
\ modelled through them: a fetch yields an unconstrained value and a store
\ starts fresh versions of both memories, like a call that writes memory.
: SYM-FRESH-INT (: -- )
  1 WORD-CALL-CTR +!
  TMP-S1 SBUF-RESET S" c_" TMP-S1 SBUF-ADD
  WORD-CALL-CTR @ TMP-S1 SBUF-INT S" _0" TMP-S1 SBUF-ADD
  EXTK-I64 TMP-S1 SBUF-GET EXT-ADD
  TMP-S1 SBUF-GET TY-INT SYM-PUSH-TY ;
: SYM-HAVOC-MEMS (: -- )
  1 WORD-MEMID-CTR +! WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
  EXTK-MEM 0 CUR-SYM SYM-MEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  1 WORD-CMEMID-CTR +! WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
  EXTK-CMEM 1 CUR-SYM SYM-CMEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD ;

: SYM-CALL-PRIM? (: na:addr nu:int -- flag:bool )
  2DUP S" >NUMINT" ISTR= IF
    2DROP TMP-S1 SYM-POP TY-NUMINT SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" NUMINT>" ISTR= IF
    2DROP TMP-S1 SYM-POP TY-INT SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" +"   ISTR= IF 2DROP S" +" S" cell_add" S" no_add_ovf" SYM-BIN-ARITH TRUE EXIT THEN
  2DUP S" -"   ISTR= IF 2DROP S" -" S" cell_sub" S" no_sub_ovf" SYM-BIN-ARITH TRUE EXIT THEN
  2DUP S" *"   ISTR= IF 2DROP S" *" S" cell_mul" S" no_mul_ovf" SYM-BIN-ARITH TRUE EXIT THEN
  2DUP S" /"   ISTR= IF
    2DROP SYM-DIV-POP-CHK
    TMP-S3 SBUF-RESET S" (cell_div " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SNA-ISNUM @ IF TY-NUMINT ELSE TY-INT THEN SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" MOD" ISTR= IF
    2DROP 0 SYM-PEEK EMIT-DIV-NONZERO-VC
    0 SYM-PEEK-TY 1 SYM-PEEK-TY
    TY-NUMINT = SWAP TY-NUMINT = OR IF TY-NUMINT ELSE TY-INT THEN
    >R S" cell_mod" R> SYM-BINFN-TY TRUE EXIT THEN
  2DUP S" /MOD" ISTR= IF
    2DROP SYM-DIV-POP-CHK
    SNA-ISNUM @ IF TY-NUMINT ELSE TY-INT THEN >R
    TMP-S3 SBUF-RESET S" (cell_mod " TMP-S3 SBUF-ADD TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET R@ SYM-PUSH-TY
    TMP-S3 SBUF-RESET S" (cell_div " TMP-S3 SBUF-ADD TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET R> SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" U/MOD" ISTR= IF
    2DROP 0 SYM-PEEK EMIT-DIV-NONZERO-VC
    TMP-S2 SYM-POP 2DROP TMP-S1 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (ucell_mod_op " TMP-S3 SBUF-ADD TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-PUSH
    TMP-S3 SBUF-RESET S" (ucell_div " TMP-S3 SBUF-ADD TMP-S1 SBUF-GET TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-PUSH TRUE EXIT THEN
  2DUP S" AND"    ISTR= IF 2DROP S" bv_and" SYM-BINFN TRUE EXIT THEN
  2DUP S" OR"     ISTR= IF 2DROP S" bv_or"  SYM-BINFN TRUE EXIT THEN
  2DUP S" XOR"    ISTR= IF 2DROP S" bv_xor" SYM-BINFN TRUE EXIT THEN
  2DUP S" LSHIFT" ISTR= IF 2DROP S" bv_shl" SYM-BINFN TRUE EXIT THEN
  2DUP S" RSHIFT" ISTR= IF 2DROP S" bv_shr" SYM-BINFN TRUE EXIT THEN
  2DUP S" INVERT" ISTR= IF 2DROP S" bv_not"  SYM-UNFN TRUE EXIT THEN
  2DUP S" 2/"     ISTR= IF
    2DROP 0 SYM-PEEK-TY TY-NUMINT = IF TY-NUMINT ELSE TY-INT THEN
    >R S" bv_asr1" R> SYM-UNFN-TY TRUE EXIT THEN
  2DUP S" ="   ISTR= IF 2DROP S" ="  SYM-CMP  TRUE EXIT THEN
  2DUP S" <>"  ISTR= IF 2DROP S" <>" SYM-CMP  TRUE EXIT THEN
  2DUP S" <"   ISTR= IF 2DROP S" <"  SYM-CMP  TRUE EXIT THEN
  2DUP S" >"   ISTR= IF 2DROP S" >"  SYM-CMP  TRUE EXIT THEN
  2DUP S" <="  ISTR= IF 2DROP S" <=" SYM-CMP  TRUE EXIT THEN
  2DUP S" >="  ISTR= IF 2DROP S" >=" SYM-CMP  TRUE EXIT THEN
  2DUP S" U<"  ISTR= IF 2DROP S" <"  SYM-UCMP TRUE EXIT THEN
  2DUP S" U>"  ISTR= IF 2DROP S" >"  SYM-UCMP TRUE EXIT THEN
  2DUP S" 1+"  ISTR= IF
    2DROP S" 1" TY-LIT SYM-PUSH-TY S" +" S" cell_add" S" no_add_ovf" SYM-BIN-ARITH TRUE EXIT THEN
  2DUP S" 1-"  ISTR= IF
    2DROP S" 1" TY-LIT SYM-PUSH-TY S" -" S" cell_sub" S" no_sub_ovf" SYM-BIN-ARITH TRUE EXIT THEN
  2DUP S" 2*"  ISTR= IF
    2DROP S" 2" TY-LIT SYM-PUSH-TY S" *" S" cell_mul" S" no_mul_ovf" SYM-BIN-ARITH TRUE EXIT THEN
  2DUP S" CELLS" ISTR= IF
    2DROP TMP-S1 SBUF-RESET ARCH-CELL-SIZE TMP-S1 SBUF-INT
    TMP-S1 SBUF-GET SYM-PUSH S" cell_mul" SYM-BINFN TRUE EXIT THEN
  2DUP S" CELL+" ISTR= IF
    2DROP TMP-S1 SBUF-RESET ARCH-CELL-SIZE TMP-S1 SBUF-INT
    TMP-S1 SBUF-GET SYM-PUSH S" cell_add" SYM-BINFN TRUE EXIT THEN
  2DUP S" CHAR+" ISTR= IF 2DROP S" 1" SYM-PUSH S" cell_add" SYM-BINFN TRUE EXIT THEN
  2DUP S" CHARS" ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" NOOP"  ISTR= IF 2DROP TRUE EXIT THEN
  2DUP S" NEGATE" ISTR= IF
    2DROP TMP-S1 SYM-POP-TY >R 2DROP
    R@ TY-NUMINT = IF
      TMP-S3 SBUF-RESET S" in_cell (- " TMP-S3 SBUF-ADD
      TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
      S" no_neg_ovf" TMP-S3 SBUF-GET EMIT-NUM-OVF-VC
    THEN
    TMP-S3 SBUF-RESET S" (cell_neg " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET R> TY-NUMINT = IF TY-NUMINT ELSE TY-INT THEN SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" 0="  ISTR= IF 2DROP S" 0" SYM-PUSH S" ="  SYM-CMP TRUE EXIT THEN
  2DUP S" 0<>" ISTR= IF 2DROP S" 0" SYM-PUSH S" <>" SYM-CMP TRUE EXIT THEN
  2DUP S" 0<"  ISTR= IF 2DROP S" 0" SYM-PUSH S" <"  SYM-CMP TRUE EXIT THEN
  2DUP S" 0>"  ISTR= IF 2DROP S" 0" SYM-PUSH S" >"  SYM-CMP TRUE EXIT THEN
  2DUP S" 0<=" ISTR= IF 2DROP S" 0" SYM-PUSH S" <=" SYM-CMP TRUE EXIT THEN
  2DUP S" 0>=" ISTR= IF 2DROP S" 0" SYM-PUSH S" >=" SYM-CMP TRUE EXIT THEN
  2DUP S" ABS" ISTR= IF
    2DROP TMP-S1 SYM-POP-TY >R 2DROP
    R@ TY-NUMINT = IF
      TMP-S3 SBUF-RESET S" in_cell (abs " TMP-S3 SBUF-ADD
      TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
      S" no_neg_ovf" TMP-S3 SBUF-GET EMIT-NUM-OVF-VC
    THEN
    TMP-S2 SBUF-RESET
    S" (if (" TMP-S2 SBUF-ADD TMP-S1 SBUF-GET TMP-S2 SBUF-ADD
    S"  < 0) then (cell_neg " TMP-S2 SBUF-ADD TMP-S1 SBUF-GET TMP-S2 SBUF-ADD
    S" ) else " TMP-S2 SBUF-ADD TMP-S1 SBUF-GET TMP-S2 SBUF-ADD
    S" )" TMP-S2 SBUF-ADD TMP-S2 SBUF-GET
    R> TY-NUMINT = IF TY-NUMINT ELSE TY-INT THEN SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" MIN" ISTR= IF 2DROP S" <" SYM-MINMAX TRUE EXIT THEN
  2DUP S" MAX" ISTR= IF 2DROP S" >" SYM-MINMAX TRUE EXIT THEN
  2DUP S" @" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (Map.get " TMP-S3 SBUF-ADD
    TMP-S2 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-PUSH TRUE EXIT THEN
  2DUP S" !" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP TMP-S2 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (Map.set " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-UPDATE-MEM TRUE EXIT THEN
  2DUP S" +!" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP TMP-S2 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (Map.set " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  (cell_add (Map.get " TMP-S3 SBUF-ADD
    TMP-S4 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" ) " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" ))" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-UPDATE-MEM TRUE EXIT THEN
  2DUP S" 2@" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (Map.get " TMP-S3 SBUF-ADD
    TMP-S2 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  (cell_add " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    ARCH-CELL-SIZE TMP-S3 SBUF-INT S" ))" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-PUSH
    TMP-S3 SBUF-RESET S" (Map.get " TMP-S3 SBUF-ADD
    TMP-S2 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-PUSH TRUE EXIT THEN
  2DUP S" 2!" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP TMP-S2 SYM-POP 2DROP TMP-S5 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (Map.set " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-UPDATE-MEM
    TMP-S3 SBUF-RESET S" (Map.set " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-MEM TMP-S3 SBUF-ADD S"  (cell_add " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    ARCH-CELL-SIZE TMP-S3 SBUF-INT S" ) " TMP-S3 SBUF-ADD
    TMP-S5 SBUF-GET TMP-S3 SBUF-ADD S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-UPDATE-MEM TRUE EXIT THEN
  2DUP S" C@" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (wrap_u8 (Map.get " TMP-S3 SBUF-ADD
    TMP-S2 SYM-CUR-CMEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S" ))" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-PUSH TRUE EXIT THEN
  2DUP S" C!" ISTR= IF
    2DROP TMP-S1 SYM-POP 2DROP TMP-S2 SYM-POP 2DROP
    TMP-S3 SBUF-RESET S" (Map.set " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-CMEM TMP-S3 SBUF-ADD S"  " TMP-S3 SBUF-ADD
    TMP-S1 SBUF-GET TMP-S3 SBUF-ADD S"  (wrap_u8 " TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-ADD S" ))" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-UPDATE-CMEM TRUE EXIT THEN
  2DUP S" W@" ISTR= >R 2DUP S" L@" ISTR= R> OR IF
    2DROP TMP-S1 SYM-POP 2DROP SYM-FRESH-INT TRUE EXIT THEN
  2DUP S" W!" ISTR= >R 2DUP S" L!" ISTR= R> OR IF
    2DROP TMP-S1 SYM-POP 2DROP TMP-S2 SYM-POP 2DROP SYM-HAVOC-MEMS TRUE EXIT THEN
  2DUP S" DUP"   ISTR= IF 2DROP 0 SYM-PEEK 0 SYM-PEEK-TY SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" DROP"  ISTR= IF 2DROP TMP-S1 SYM-POP 2DROP TRUE EXIT THEN
  2DUP S" NIP"   ISTR= IF
    2DROP TMP-S1 SYM-POP-TY >R TMP-S2 SYM-POP 2DROP R> SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" TUCK"  ISTR= IF
    2DROP
    TMP-S1 SYM-POP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-POP-TY SCP-T2 ! 2DROP
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY
    TMP-S2 SBUF-GET SCP-T2 @ SYM-PUSH-TY
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" SWAP"  ISTR= IF
    2DROP
    TMP-S1 SYM-POP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-POP-TY SCP-T2 ! 2DROP
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY
    TMP-S2 SBUF-GET SCP-T2 @ SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" OVER"  ISTR= IF 2DROP 1 SYM-PEEK 1 SYM-PEEK-TY SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" ROT"   ISTR= IF
    2DROP
    TMP-S1 SYM-POP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-POP-TY SCP-T2 ! 2DROP
    TMP-S3 SYM-POP-TY SCP-T3 ! 2DROP
    TMP-S2 SBUF-GET SCP-T2 @ SYM-PUSH-TY
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY
    TMP-S3 SBUF-GET SCP-T3 @ SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" -ROT"  ISTR= IF
    2DROP
    TMP-S1 SYM-POP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-POP-TY SCP-T2 ! 2DROP
    TMP-S3 SYM-POP-TY SCP-T3 ! 2DROP
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY
    TMP-S3 SBUF-GET SCP-T3 @ SYM-PUSH-TY
    TMP-S2 SBUF-GET SCP-T2 @ SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" 2DUP"  ISTR= IF
    2DROP
    1 SYM-PEEK 1 SYM-PEEK-TY SYM-PUSH-TY
    1 SYM-PEEK 1 SYM-PEEK-TY SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" 2DROP" ISTR= IF 2DROP TMP-S1 SYM-POP 2DROP TMP-S1 SYM-POP 2DROP TRUE EXIT THEN
  2DUP S" 3DROP" ISTR= IF 2DROP TMP-S1 SYM-POP 2DROP TMP-S1 SYM-POP 2DROP TMP-S1 SYM-POP 2DROP TRUE EXIT THEN
  2DUP S" 2SWAP" ISTR= IF
    2DROP
    TMP-S1 SYM-POP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-POP-TY SCP-T2 ! 2DROP
    TMP-S3 SYM-POP-TY SCP-T3 ! 2DROP
    TMP-S4 SYM-POP-TY SCP-T4 ! 2DROP
    TMP-S2 SBUF-GET SCP-T2 @ SYM-PUSH-TY
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY
    TMP-S4 SBUF-GET SCP-T4 @ SYM-PUSH-TY
    TMP-S3 SBUF-GET SCP-T3 @ SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" 2OVER" ISTR= IF
    2DROP
    3 SYM-PEEK 3 SYM-PEEK-TY SYM-PUSH-TY
    3 SYM-PEEK 3 SYM-PEEK-TY SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" >R"    ISTR= IF 2DROP TMP-S1 SYM-POP-TY SYM-RPUSH-TY TRUE EXIT THEN
  2DUP S" R>"    ISTR= IF 2DROP TMP-S1 SYM-RPOP-TY SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" R@"    ISTR= >R 2DUP S" I" ISTR= R> OR IF
    2DROP
    CUR-SYM SYM-RDEPTH + @ 0= IF
      S" _rundef" SYM-PUSH
    ELSE
      0 SYM-RPEEK 0 SYM-RPEEK-TY SYM-PUSH-TY
    THEN
    TRUE EXIT THEN
  2DUP S" 2>R"   ISTR= IF
    2DROP
    TMP-S1 SYM-POP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-POP-TY SCP-T2 ! 2DROP
    TMP-S2 SBUF-GET SCP-T2 @ SYM-RPUSH-TY
    TMP-S1 SBUF-GET SCP-T1 @ SYM-RPUSH-TY TRUE EXIT THEN
  2DUP S" 2R>"   ISTR= IF
    2DROP
    TMP-S1 SYM-RPOP-TY SCP-T1 ! 2DROP
    TMP-S2 SYM-RPOP-TY SCP-T2 ! 2DROP
    TMP-S2 SBUF-GET SCP-T2 @ SYM-PUSH-TY
    TMP-S1 SBUF-GET SCP-T1 @ SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" 2R@"   ISTR= IF
    2DROP
    1 SYM-RPEEK 1 SYM-RPEEK-TY SYM-PUSH-TY
    0 SYM-RPEEK 0 SYM-RPEEK-TY SYM-PUSH-TY TRUE EXIT THEN
  2DUP S" J" ISTR= IF
    2DROP
    CUR-SYM SYM-RDEPTH + @ 3 < IF
      S" _rundef" SYM-PUSH
    ELSE
      2 SYM-RPEEK 2 SYM-RPEEK-TY SYM-PUSH-TY
    THEN
    TRUE EXIT THEN
  2DUP S" UNLOOP" ISTR= IF
    2DROP TMP-S1 SYM-RPOP 2DROP TMP-S1 SYM-RPOP 2DROP TRUE EXIT THEN
  2DROP FALSE ;

\ ================================================================
\ Modular Callee Contract Instantiation
\ ================================================================

CREATE SCC-ARG-MEM 16 SYM-SLOT-SZ * ALLOT
CREATE SCC-ARG-TY  16 CELLS ALLOT
VARIABLE SCC-CALLEE
VARIABLE SCC-SIG
VARIABLE SCC-SPEC
VARIABLE SCC-CID
VARIABLE SCC-OLD-M
VARIABLE SCC-OLD-CM

: SCC-OUT-TY (: out-tid:int sig:addr -- ty:int )
  SWAP
  DUP TY-NUMINT = IF 2DROP TY-NUMINT EXIT THEN
  DUP TY-VAR-BASE >= OVER TY-FRESH-BASE < AND IF
    SWAP B-V>H DUP TSIG-NIN FE-T@ 0 ?DO
      OVER I 2 PICK TSIG-ENTRY FE-T@ = IF
        2DROP I CELLS SCC-ARG-TY + @ UNLOOP EXIT
      THEN
    LOOP
    2DROP TY-INT EXIT
  THEN
  2DROP TY-INT ;

: SYM-CALL-COLON (: hdr:addr -- )
  DUP B-V>H SCC-CALLEE !
  SCC-CALLEE @ HDR-FLAGS FE-TFLD + FE-T@ FLG-CONST AND 0<> IF
    SCC-CALLEE @ HDR-IR FE-TFLD + FE-TS@ TMP-S1 SBUF-RESET TMP-S1 SBUF-INT
    TMP-S1 SBUF-GET TY-LIT SYM-PUSH-TY DROP EXIT
  THEN
  SCC-CALLEE @ HDR-FLAGS FE-TFLD + FE-T@ FLG-CREATE AND 0<> IF
    SCC-CALLEE @ HDR-BODY FE-TFLD + FE-T@ TMP-S1 SBUF-RESET TMP-S1 SBUF-INT
    TMP-S1 SBUF-GET SYM-PUSH DROP EXIT
  THEN
  SCC-CALLEE @ HDR-TYPE FE-TFLD + FE-T@ ?DUP 0= IF DROP EXIT THEN
  SCC-SIG !
  SCC-CALLEE @ HDR-SPEC FE-TFLD + FE-T@ SCC-SPEC !
  1 WORD-CALL-CTR +! WORD-CALL-CTR @ SCC-CID !
  CUR-SYM SYM-MEM-ID  + @ SCC-OLD-M !
  CUR-SYM SYM-CMEM-ID + @ SCC-OLD-CM !

  \ 1. Pop callee arguments from symbolic stack in reverse order
  SCC-SIG @ B-V>H TSIG-NIN FE-T@ 1- BEGIN DUP 0>= WHILE
    DUP SYM-SLOT-SZ * SCC-ARG-MEM + SYM-POP-TY
    3 PICK CELLS SCC-ARG-TY + ! 2DROP
    1-
  REPEAT DROP

  \ 2. Setup substitutions for callee pre/post and check callee pre VC
  SUB-RESET
  SCC-SIG @ B-V>H TSIG-NIN FE-T@ 0 ?DO
    I SCC-SIG @ TMP-S1 RAW-PARAM-NAME-STR
    I SYM-SLOT-SZ * SCC-ARG-MEM + SBUF-GET SUB-ADD
  LOOP

  0 SCC-OLD-M @ TMP-S1 SYM-MNAME
  0 SCC-OLD-M @ TMP-S2 SYM-MNAME XL-SET-MEM
  1 SCC-OLD-CM @ TMP-S1 SYM-MNAME
  1 SCC-OLD-CM @ TMP-S2 SYM-MNAME XL-SET-CMEM

  SCC-SPEC @ ?DUP IF
    B-V>H SPEC-PRE-L FE-TFLD + FE-T@ ?DUP IF
      VFY-WORD VFY-WORD-LEN @ S" call_pre" VFY-SIG @ EMIT-VC-HEADER
      SYM-EMIT-PC-GUARD
      S"       (" W3-OUT
      SCC-SPEC @ B-V>H SPEC-PRE-A FE-TFLD + FE-T@ B-V>H SWAP SPARK-TO-WHY3 W3-OUT
      S" )" W3-OUT W3-NL W3-NL
    THEN
  THEN

  \ 3. Havoc cell/byte memory if callee writes memory
  DUP 0 CALLEE-WRITES-MEM
  DUP 1 AND 0<> IF
    1 WORD-MEMID-CTR +! WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
    EXTK-MEM 0 CUR-SYM SYM-MEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  THEN
  2 AND 0<> IF
    1 WORD-CMEMID-CTR +! WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
    EXTK-CMEM 1 CUR-SYM SYM-CMEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  THEN
  DROP

  \ 4. Allocate fresh outputs and add out->fresh substitutions
  SCC-SIG @ B-V>H TSIG-NOUT FE-T@ 0 ?DO
    TMP-S1 SBUF-RESET
    S" c_" TMP-S1 SBUF-ADD
    SCC-CID @ TMP-S1 SBUF-INT
    S" _" TMP-S1 SBUF-ADD
    I TMP-S1 SBUF-INT

    I SCC-SIG @ B-V>H TSIG-NIN FE-T@ + SCC-SIG @ B-V>H TSIG-ENTRY FE-T@
    DUP TY-CHAR = IF
      DROP EXTK-CHAR TY-INT
    ELSE DUP TY-BOOL = IF
      DROP EXTK-BOOL TY-INT
    ELSE
      SCC-SIG @ SCC-OUT-TY EXTK-I64 SWAP
    THEN THEN
    >R
    TMP-S1 SBUF-GET EXT-ADD
    TMP-S1 SBUF-GET R> SYM-PUSH-TY

    I SCC-SIG @ B-V>H TSIG-NIN FE-T@ + SCC-SIG @ B-V>H TSIG-ENTRY
    DUP 2 TSIG-CELL * + FE-T@ ?DUP IF
      SWAP TSIG-CELL + FE-T@ B-V>H SWAP
    ELSE
      DROP S" out" TMP-S2 SBUF-SET I TMP-S2 SBUF-INT TMP-S2 SBUF-GET
    THEN
    TMP-S1 SBUF-GET SUB-ADD
  LOOP

  \ 5. Conjoin callee postcondition to current path condition
  SCC-SPEC @ ?DUP IF
    B-V>H SPEC-POST-L FE-TFLD + FE-T@ ?DUP IF
      0 CUR-SYM SYM-MEM-ID  + @ TMP-S1 SYM-MNAME
      0 SCC-OLD-M @             TMP-S2 SYM-MNAME XL-SET-MEM
      1 CUR-SYM SYM-CMEM-ID + @ TMP-S3 SYM-MNAME
      1 SCC-OLD-CM @            TMP-S4 SYM-MNAME XL-SET-CMEM
      SCC-SPEC @ B-V>H SPEC-POST-A FE-TFLD + FE-T@ B-V>H SWAP SPARK-TO-WHY3 SYM-ADD-PC
    THEN
  THEN ;

: SYM-CALL-RECURSE (: -- )
  1 WORD-CALL-CTR +! WORD-CALL-CTR @ SCC-CID !
  CUR-SYM SYM-MEM-ID  + @ SCC-OLD-M !
  CUR-SYM SYM-CMEM-ID + @ SCC-OLD-CM !

  \ 1. Pop arguments for recursive call
  VFY-SIG @ B-V>H TSIG-NIN FE-T@ 1- BEGIN DUP 0>= WHILE
    DUP SYM-SLOT-SZ * SCC-ARG-MEM + SYM-POP 2DROP
    1-
  REPEAT DROP

  \ 2. Setup substitutions for recursive call
  SUB-RESET
  VFY-SIG @ B-V>H TSIG-NIN FE-T@ 0 ?DO
    I VFY-SIG @ TMP-S1 RAW-PARAM-NAME-STR
    I SYM-SLOT-SZ * SCC-ARG-MEM + SBUF-GET SUB-ADD
  LOOP
  0 SCC-OLD-M @  TMP-S1 SYM-MNAME
  0 SCC-OLD-M @  TMP-S2 SYM-MNAME XL-SET-MEM
  1 SCC-OLD-CM @ TMP-S1 SYM-MNAME
  1 SCC-OLD-CM @ TMP-S2 SYM-MNAME XL-SET-CMEM

  \ 3. Check recursive call precondition
  VFY-SPEC @ ?DUP IF
    B-V>H SPEC-PRE-L FE-TFLD + FE-T@ ?DUP IF
      VFY-WORD VFY-WORD-LEN @ S" rec_pre" VFY-SIG @ EMIT-VC-HEADER
      SYM-EMIT-PC-GUARD
      S"       (" W3-OUT
      VFY-SPEC @ B-V>H SPEC-PRE-A FE-TFLD + FE-T@ B-V>H SWAP SPARK-TO-WHY3 W3-OUT
      S" )" W3-OUT W3-NL W3-NL
    THEN
  THEN

  \ 4. Check recursion variant termination if --# variant was given
  WORD-VAR-L @ 0> IF
    WORD-VAR-A @ B-V>H WORD-VAR-L @ SPARK-TO-WHY3
    DUP 8 + VT-ALLOCATE DROP >R
    DUP R@ ! R@ 8 + SWAP CMOVE

    VFY-SIG @ SETUP-IN-SUBS
    S" mem0"  S" mem0"  XL-SET-MEM
    S" cmem0" S" cmem0" XL-SET-CMEM
    VFY-WORD VFY-WORD-LEN @ S" rec_var" VFY-SIG @ EMIT-VC-HEADER
    SYM-EMIT-PC-GUARD
    S"       ((0 <= " W3-OUT
    R@ 8 + R@ @ W3-OUT
    S" ) /\ (" W3-OUT
    R@ 8 + R@ @ W3-OUT
    S"  < (" W3-OUT
    WORD-VAR-A @ B-V>H WORD-VAR-L @ SPARK-TO-WHY3 W3-OUT
    S" )))" W3-OUT W3-NL W3-NL
    R> VT-FREE DROP
  THEN

  \ 5. Havoc cell/byte memory if word writes memory
  VFY-HDR @ 0 CALLEE-WRITES-MEM
  DUP 1 AND 0<> IF
    1 WORD-MEMID-CTR +! WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
    EXTK-MEM 0 CUR-SYM SYM-MEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  THEN
  2 AND 0<> IF
    1 WORD-CMEMID-CTR +! WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
    EXTK-CMEM 1 CUR-SYM SYM-CMEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  THEN

  \ 6. Allocate fresh outputs and conjoin postcondition
  SUB-RESET
  VFY-SIG @ B-V>H TSIG-NIN FE-T@ 0 ?DO
    I VFY-SIG @ TMP-S1 RAW-PARAM-NAME-STR
    I SYM-SLOT-SZ * SCC-ARG-MEM + SBUF-GET SUB-ADD
  LOOP
  VFY-SIG @ B-V>H TSIG-NOUT FE-T@ 0 ?DO
    TMP-S1 SBUF-RESET
    S" c_" TMP-S1 SBUF-ADD
    SCC-CID @ TMP-S1 SBUF-INT
    S" _" TMP-S1 SBUF-ADD
    I TMP-S1 SBUF-INT

    I VFY-SIG @ B-V>H TSIG-NIN FE-T@ + VFY-SIG @ B-V>H TSIG-ENTRY FE-T@
    DUP TY-CHAR = IF
      DROP EXTK-CHAR TY-INT
    ELSE DUP TY-BOOL = IF
      DROP EXTK-BOOL TY-INT
    ELSE DUP TY-NUMINT = IF
      DROP EXTK-I64 TY-NUMINT
    ELSE
      DROP EXTK-I64 TY-INT
    THEN THEN THEN
    >R
    TMP-S1 SBUF-GET EXT-ADD
    TMP-S1 SBUF-GET R> SYM-PUSH-TY

    I VFY-SIG @ B-V>H TSIG-NIN FE-T@ + VFY-SIG @ B-V>H TSIG-ENTRY
    DUP 2 TSIG-CELL * + FE-T@ ?DUP IF
      SWAP TSIG-CELL + FE-T@ B-V>H SWAP
    ELSE
      DROP S" out" TMP-S2 SBUF-SET I TMP-S2 SBUF-INT TMP-S2 SBUF-GET
    THEN
    TMP-S1 SBUF-GET SUB-ADD
  LOOP
  VFY-SPEC @ ?DUP IF
    B-V>H SPEC-POST-L FE-TFLD + FE-T@ ?DUP IF
      0 CUR-SYM SYM-MEM-ID  + @ TMP-S1 SYM-MNAME
      0 SCC-OLD-M @             TMP-S2 SYM-MNAME XL-SET-MEM
      1 CUR-SYM SYM-CMEM-ID + @ TMP-S3 SYM-MNAME
      1 SCC-OLD-CM @            TMP-S4 SYM-MNAME XL-SET-CMEM
      VFY-SPEC @ B-V>H SPEC-POST-A FE-TFLD + FE-T@ B-V>H SWAP SPARK-TO-WHY3 SYM-ADD-PC
    THEN
  THEN ;

\ ================================================================
\ Linear Join-Point Symbolic Control Flow (OP-IF..OP-ELSE..OP-THEN)
\ ================================================================

: FIND-MATCH-END (: ifidx:int -- elseidx:int thenidx:int )
  0 >R 1 >R
  1+ BEGIN DUP VFY-IRLEN @ < WHILE
    DUP IR-SIZE * VFY-IR @ + IR-OP + @
    CASE
      OP-IF   OF R> 1+ >R ENDOF
      OP-ELSE OF R@ 1 = IF R> R> DROP OVER >R >R THEN ENDOF
      OP-THEN OF R> 1- DUP 0= IF DROP R> SWAP EXIT THEN >R ENDOF
    ENDCASE
    1+
  REPEAT R> DROP R> SWAP ;

CREATE VFY-IF-STK 32 CELLS ALLOT
VARIABLE VFY-IF-SP

: VFY-IF-PUSH (: f:addr -- ) VFY-IF-STK VFY-IF-SP @ CELLS + ! 1 VFY-IF-SP +! ;
: VFY-IF-TOP  (: -- f:addr )   VFY-IF-STK VFY-IF-SP @ 1- CELLS + @ ;
: VFY-IF-POP  (: -- f:addr )   -1 VFY-IF-SP +! VFY-IF-STK VFY-IF-SP @ CELLS + @ ;

\ IF-FRAME struct (56 bytes):
\   0: else-idx
\   8: then-idx
\  16: cond-buf (addr: len + bytes)
\  24: true-sym-copy
\  32: base-sym-copy
\  40: cond-pc-len
\  48: not-cond-pc-len

VARIABLE SJB-COND
VARIABLE SJB-TSYM
VARIABLE SJB-PC0
VARIABLE SJB-CNT

: SYM-JOIN-BRANCHES (: cond:addr tsym:addr -- )
  SJB-TSYM ! SJB-COND !
  \ Depth = min(true, false)
  SJB-TSYM @ SYM-DEPTH + @ CUR-SYM SYM-DEPTH + @ MIN SJB-CNT !
  SJB-CNT @ 0 ?DO
    I CELLS SJB-TSYM @ SYM-STK-TY + + @
    I SYM-SLOT-TY @
    SYM-JOIN-TY I SYM-SLOT-TY !
    I SYM-SLOT-SZ * SJB-TSYM @ SYM-STK + + DUP @ SWAP 8 + SWAP
    I SYM-SLOT DUP @ SWAP 8 + SWAP
    2OVER 2OVER STR= IF
      2DROP 2DROP
    ELSE
      TMP-S2 SYM-ALLOC-JID 2DROP
      TMP-S3 SBUF-RESET
      S" (if " TMP-S3 SBUF-ADD
      SJB-COND @ SBUF-GET TMP-S3 SBUF-ADD
      S"  then " TMP-S3 SBUF-ADD
      2SWAP TMP-S3 SBUF-ADD
      S"  else " TMP-S3 SBUF-ADD
      TMP-S3 SBUF-ADD
      S" )" TMP-S3 SBUF-ADD
      TMP-S2 SBUF-GET TMP-S3 SBUF-GET SYM-ADD-LET
      TMP-S2 SBUF-GET
      I SYM-SLOT >R 1010 MIN DUP R@ ! R> 8 + SWAP CMOVE
    THEN
  LOOP
  SJB-CNT @ CUR-SYM SYM-DEPTH + !

  \ Merge cell memory if either branch modified it
  SJB-TSYM @ SYM-MEM-ID + @ CUR-SYM SYM-MEM-ID + @ <> IF
    1 WORD-MEMID-CTR +!
    0 WORD-MEMID-CTR @ TMP-S2 SYM-MNAME 2DROP
    TMP-S3 SBUF-RESET
    S" (if " TMP-S3 SBUF-ADD
    SJB-COND @ SBUF-GET TMP-S3 SBUF-ADD
    S"  then " TMP-S3 SBUF-ADD
    0 SJB-TSYM @ SYM-MEM-ID + @ TMP-S4 SYM-MNAME TMP-S3 SBUF-ADD
    S"  else " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-MEM TMP-S3 SBUF-ADD
    S" )" TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-GET SYM-ADD-LET
    WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
  THEN

  \ Merge byte memory if either branch modified it
  SJB-TSYM @ SYM-CMEM-ID + @ CUR-SYM SYM-CMEM-ID + @ <> IF
    1 WORD-CMEMID-CTR +!
    1 WORD-CMEMID-CTR @ TMP-S2 SYM-MNAME 2DROP
    TMP-S3 SBUF-RESET
    S" (if " TMP-S3 SBUF-ADD
    SJB-COND @ SBUF-GET TMP-S3 SBUF-ADD
    S"  then " TMP-S3 SBUF-ADD
    1 SJB-TSYM @ SYM-CMEM-ID + @ TMP-S4 SYM-MNAME TMP-S3 SBUF-ADD
    S"  else " TMP-S3 SBUF-ADD
    TMP-S4 SYM-CUR-CMEM TMP-S3 SBUF-ADD
    S" )" TMP-S3 SBUF-ADD
    TMP-S2 SBUF-GET TMP-S3 SBUF-GET SYM-ADD-LET
    WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
  THEN ;

: STRIP-AND-PREFIX (: a:addr u:int -- a':addr u':int )
  DUP 4 >= IF
    OVER 4 S"  /\ " STR= IF 4 /STRING THEN
  THEN ;

VARIABLE SRB-IR
DEFER SYM-RUN-BLOCK (: idx:int stop:bool -- end:int )
DEFER SYM-RECORD-LEAVE (: -- )

: SYM-ADD-NOT-COND-PC (: cond:addr -- )
  TMP-S3 SBUF-RESET S" not (" TMP-S3 SBUF-ADD
  DUP 8 + SWAP @ TMP-S3 SBUF-ADD
  S" )" TMP-S3 SBUF-ADD TMP-S3 SBUF-GET SYM-ADD-PC ;

: VFY-IF-FREE-TOP (: -- )
  VFY-IF-TOP 16 + @ VT-FREE DROP
  VFY-IF-TOP 24 + @ VT-FREE DROP
  VFY-IF-TOP 32 + @ VT-FREE DROP
  VFY-IF-POP VT-FREE DROP ;

: RUN-IF-BRANCHES (: ifidx:int -- next:int stop:bool )
  56 VT-ALLOCATE DROP DUP VFY-IF-PUSH
  OVER FIND-MATCH-END
  VFY-IF-TOP 8 + !
  VFY-IF-TOP !
  DROP
  TMP-S1 SYM-POP
  TMP-S2 SYM-TO-COND
  DUP 8 + VT-ALLOCATE DROP DUP VFY-IF-TOP 16 + !
  2DUP ! 8 + SWAP CMOVE
  SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-IF-TOP 32 + !
  CUR-SYM SWAP SYM-STATE-SZ CMOVE
  SYM-STATE-SZ VT-ALLOCATE DROP VFY-IF-TOP 24 + !

  \ 1. Execute True branch with cond in PC
  VFY-IF-TOP 16 + @ DUP 8 + SWAP @ SYM-ADD-PC
  CUR-SYM SYM-PCLEN + @ VFY-IF-TOP 40 + !
  1+ TRUE SYM-RUN-BLOCK DROP
  CUR-SYM VFY-IF-TOP 24 + @ SYM-STATE-SZ CMOVE

  \ 2. Restore base state and execute False branch with not(cond) in PC
  VFY-IF-TOP 32 + @ CUR-SYM SYM-STATE-SZ CMOVE
  VFY-IF-TOP 16 + @ SYM-ADD-NOT-COND-PC
  CUR-SYM SYM-PCLEN + @ VFY-IF-TOP 48 + !
  VFY-IF-TOP @ ?DUP IF
    1+ TRUE SYM-RUN-BLOCK DROP
  ELSE
    0 CUR-SYM SYM-EXITED + !
  THEN

  \ Case A: True exited (EXIT=-1, ABORT/DEAD=-2, LEAVE=-3)
  VFY-IF-TOP 24 + @ SYM-EXITED + @ IF
    VFY-IF-TOP 24 + @ SYM-EXITED + @ DUP -1 = SWAP -3 = OR IF
      SYM-STATE-SZ VT-ALLOCATE DROP >R
      CUR-SYM R@ SYM-STATE-SZ CMOVE
      VFY-IF-TOP 24 + @ CUR-SYM SYM-STATE-SZ CMOVE
      CUR-SYM SYM-EXITED + @ -1 = IF
        VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
      ELSE
        SYM-RECORD-LEAVE
      THEN
      R@ CUR-SYM SYM-STATE-SZ CMOVE
      R> VT-FREE DROP
    THEN

    CUR-SYM SYM-EXITED + @ IF
      CUR-SYM SYM-EXITED + @ -1 = IF
        VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
      ELSE CUR-SYM SYM-EXITED + @ -3 = IF
        SYM-RECORD-LEAVE
      THEN THEN
      -2 CUR-SYM SYM-EXITED + !
      VFY-IF-FREE-TOP
      VFY-IRLEN @ TRUE EXIT
    ELSE
      \ Only True exited; False continues (already has not(cond) in PC)
      VFY-IF-TOP 8 + @ 1+
      VFY-IF-FREE-TOP
      FALSE EXIT
    THEN
  THEN

  \ Case B: Only False exited; True continues (already has cond in PC)
  CUR-SYM SYM-EXITED + @ IF
    CUR-SYM SYM-EXITED + @ -1 = IF
      VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
    ELSE CUR-SYM SYM-EXITED + @ -3 = IF
      SYM-RECORD-LEAVE
    THEN THEN
    VFY-IF-TOP 24 + @ CUR-SYM SYM-STATE-SZ CMOVE
    0 CUR-SYM SYM-EXITED + !
    VFY-IF-TOP 8 + @ 1+
    VFY-IF-FREE-TOP
    FALSE EXIT
  THEN

  \ Case C: Neither exited -> merge True and False states at THEN
  VFY-IF-TOP 48 + @ SJB-PC0 !

  \ Copy False extra delta PC (beyond not(cond)) to allocated temp buffer if any
  CUR-SYM SYM-PCLEN + @ SJB-PC0 @ > IF
    CUR-SYM SYM-PCBUF + SJB-PC0 @ +
    CUR-SYM SYM-PCLEN + @ SJB-PC0 @ -
    STRIP-AND-PREFIX
  ELSE
    S" "
  THEN
  DUP 8 + VT-ALLOCATE DROP >R
  DUP R@ ! R@ 8 + SWAP CMOVE

  \ Merge symbolic stack slots & memory maps
  VFY-IF-TOP 16 + @ VFY-IF-TOP 24 + @ SYM-JOIN-BRANCHES

  \ Restore base PC from base-sym-copy, then add branch-guarded extra delta PCs
  VFY-IF-TOP 32 + @ SYM-PCLEN + @ DUP CUR-SYM SYM-PCLEN + !
  VFY-IF-TOP 32 + @ SYM-PCBUF + CUR-SYM SYM-PCBUF + ROT CMOVE

  \ True extra delta PC (beyond cond)
  VFY-IF-TOP 40 + @ SJB-PC0 !
  VFY-IF-TOP 24 + @ SYM-PCLEN + @ SJB-PC0 @ > IF
    TMP-S3 SBUF-RESET
    S" ((" TMP-S3 SBUF-ADD
    VFY-IF-TOP 16 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S" ) -> (" TMP-S3 SBUF-ADD
    VFY-IF-TOP 24 + @ SYM-PCBUF + SJB-PC0 @ +
    VFY-IF-TOP 24 + @ SYM-PCLEN + @ SJB-PC0 @ -
    STRIP-AND-PREFIX TMP-S3 SBUF-ADD
    S" ))" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-ADD-PC
  THEN

  \ False extra delta PC (beyond not(cond))
  R@ @ 0> IF
    TMP-S3 SBUF-RESET
    S" ((not (" TMP-S3 SBUF-ADD
    VFY-IF-TOP 16 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S" )) -> (" TMP-S3 SBUF-ADD
    R@ 8 + R@ @ TMP-S3 SBUF-ADD
    S" ))" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-ADD-PC
  THEN
  R> VT-FREE DROP

  VFY-IF-TOP 8 + @ 1+
  VFY-IF-FREE-TOP
  FALSE ;

\ ================================================================
\ Hoare-Style Loop Invariants, Variants & LEAVE/DO/?DO Support
\ ================================================================

\ LOOP-FRAME struct (320 bytes):
\   0: kind (0=begin-while-repeat, 1=begin-until, 2=begin-again, 3=do, 4=qdo)
\   8: start-idx
\  16: mid-idx
\  24: end-idx
\  32: is-ploop
\  40: lid
\  48: entry-sym
\  56: qdo-skip-sym
\  64: leave-sym
\  72: leave-cnt
\  80: pc0
\  88: inv-cnt (max 8)
\  96: inv-a[0..7] (8 cells)
\ 160: inv-l[0..7] (8 cells)
\ 224: var-a
\ 232: var-l
\ 240: var-before-buf (1024-byte SBUF)
\ 248: entry-rdepth
\ 256: tmp-cond
\ 264: tmp-sym
\ 272: tmp-idx-entry
\ 280: tmp-lim-entry
\ 288: tmp-step
\ 296: tmp-idx-cur
\ 304: tmp-lim-cur
\ 312: tmp-idx-next

CREATE VFY-LOOP-STK 16 CELLS ALLOT
VARIABLE VFY-LOOP-SP

: VFY-LOOP-PUSH (: f:addr -- ) VFY-LOOP-STK VFY-LOOP-SP @ CELLS + ! 1 VFY-LOOP-SP +! ;
: VFY-LOOP-TOP  (: -- f:addr )   VFY-LOOP-STK VFY-LOOP-SP @ 1- CELLS + @ ;
: VFY-LOOP-POP  (: -- f:addr )   -1 VFY-LOOP-SP +! VFY-LOOP-STK VFY-LOOP-SP @ CELLS + @ ;

: VFY-FIND-DO-FRAME (: -- f:addr | 0 )
  VFY-LOOP-SP @ 1- BEGIN DUP 0>= WHILE
    DUP CELLS VFY-LOOP-STK + @
    DUP @ 3 >= IF NIP EXIT THEN
    DROP 1-
  REPEAT DROP 0 ;

16384 CONSTANT LBUF-MAX
CREATE LBUF-TMP1 LBUF-MAX ALLOT
VARIABLE LBUF-LEN1
CREATE LBUF-TMP2 LBUF-MAX ALLOT
VARIABLE LBUF-LEN2
CREATE LBUF-TMP3 LBUF-MAX ALLOT
VARIABLE LBUF-LEN3

: LB1-RESET (: -- ) 0 LBUF-LEN1 ! ;
: LB1-ADD (: a:addr u:int -- )
  DUP LBUF-LEN1 @ + LBUF-MAX 4 - >= IF 2DROP EXIT THEN
  DUP >R LBUF-TMP1 LBUF-LEN1 @ + SWAP CMOVE R> LBUF-LEN1 +! ;
: LB2-RESET (: -- ) 0 LBUF-LEN2 ! ;
: LB2-ADD (: a:addr u:int -- )
  DUP LBUF-LEN2 @ + LBUF-MAX 4 - >= IF 2DROP EXIT THEN
  DUP >R LBUF-TMP2 LBUF-LEN2 @ + SWAP CMOVE R> LBUF-LEN2 +! ;
: LB3-RESET (: -- ) 0 LBUF-LEN3 ! ;
: LB3-ADD (: a:addr u:int -- )
  DUP LBUF-LEN3 @ + LBUF-MAX 4 - >= IF 2DROP EXIT THEN
  DUP >R LBUF-TMP3 LBUF-LEN3 @ + SWAP CMOVE R> LBUF-LEN3 +! ;

VARIABLE MJD-S1
VARIABLE MJD-S2
VARIABLE MJD-PC0
VARIABLE MJD-CNT

: SYM-MERGE-DISJOINT (: s1:addr s2:addr pc0:int -- )
  MJD-PC0 ! MJD-S2 ! MJD-S1 !
  MJD-S1 @ CUR-SYM SYM-STATE-SZ CMOVE
  LB1-RESET LB2-RESET
  MJD-S1 @ SYM-DEPTH + @ MJD-S2 @ SYM-DEPTH + @ MIN MJD-CNT !
  MJD-CNT @ 0 ?DO
    I CELLS MJD-S1 @ SYM-STK-TY + + @
    I CELLS MJD-S2 @ SYM-STK-TY + + @
    SYM-JOIN-TY I SYM-SLOT-TY !
    I SYM-SLOT-SZ * MJD-S1 @ SYM-STK + + DUP @ SWAP 8 + SWAP
    I SYM-SLOT-SZ * MJD-S2 @ SYM-STK + + DUP @ SWAP 8 + SWAP
    2OVER 2OVER STR= IF
      2DROP 2DROP
    ELSE
      TMP-S2 SYM-ALLOC-JID 2DROP
      EXTK-I64 TMP-S2 SBUF-GET EXT-ADD
      TMP-S2 SBUF-GET I SYM-SLOT >R 1010 MIN DUP R@ ! R> 8 + SWAP CMOVE
      S"  /\ (" LB1-ADD TMP-S2 SBUF-GET LB1-ADD S"  = " LB1-ADD 2SWAP LB1-ADD S" )" LB1-ADD
      S"  /\ (" LB2-ADD TMP-S2 SBUF-GET LB2-ADD S"  = " LB2-ADD LB2-ADD S" )" LB2-ADD
    THEN
  LOOP
  MJD-CNT @ CUR-SYM SYM-DEPTH + !

  MJD-S1 @ SYM-MEM-ID + @ MJD-S2 @ SYM-MEM-ID + @ <> IF
    1 WORD-MEMID-CTR +!
    EXTK-MEM 0 WORD-MEMID-CTR @ TMP-S2 SYM-MNAME EXT-ADD
    S"  /\ (" LB1-ADD TMP-S2 SBUF-GET LB1-ADD S"  = " LB1-ADD
    0 MJD-S1 @ SYM-MEM-ID + @ TMP-S3 SYM-MNAME LB1-ADD S" )" LB1-ADD
    S"  /\ (" LB2-ADD TMP-S2 SBUF-GET LB2-ADD S"  = " LB2-ADD
    0 MJD-S2 @ SYM-MEM-ID + @ TMP-S3 SYM-MNAME LB2-ADD S" )" LB2-ADD
    WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
  THEN

  MJD-S1 @ SYM-CMEM-ID + @ MJD-S2 @ SYM-CMEM-ID + @ <> IF
    1 WORD-CMEMID-CTR +!
    EXTK-CMEM 1 WORD-CMEMID-CTR @ TMP-S2 SYM-MNAME EXT-ADD
    S"  /\ (" LB1-ADD TMP-S2 SBUF-GET LB1-ADD S"  = " LB1-ADD
    1 MJD-S1 @ SYM-CMEM-ID + @ TMP-S3 SYM-MNAME LB1-ADD S" )" LB1-ADD
    S"  /\ (" LB2-ADD TMP-S2 SBUF-GET LB2-ADD S"  = " LB2-ADD
    1 MJD-S2 @ SYM-CMEM-ID + @ TMP-S3 SYM-MNAME LB2-ADD S" )" LB2-ADD
    WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
  THEN

  MJD-PC0 @ CUR-SYM SYM-PCLEN + !
  LB3-RESET
  S" (((" LB3-ADD
  MJD-S1 @ SYM-PCLEN + @ MJD-PC0 @ > IF
    MJD-S1 @ SYM-PCBUF + MJD-PC0 @ +
    MJD-S1 @ SYM-PCLEN + @ MJD-PC0 @ -
    STRIP-AND-PREFIX
  ELSE S" true" THEN LB3-ADD
  S" )" LB3-ADD
  LBUF-TMP1 LBUF-LEN1 @ LB3-ADD
  S" ) \/ ((" LB3-ADD
  MJD-S2 @ SYM-PCLEN + @ MJD-PC0 @ > IF
    MJD-S2 @ SYM-PCBUF + MJD-PC0 @ +
    MJD-S2 @ SYM-PCLEN + @ MJD-PC0 @ -
    STRIP-AND-PREFIX
  ELSE S" true" THEN LB3-ADD
  S" )" LB3-ADD
  LBUF-TMP2 LBUF-LEN2 @ LB3-ADD
  S" ))" LB3-ADD
  LBUF-TMP3 LBUF-LEN3 @ SYM-ADD-PC ;

VARIABLE SRL-FRAME
VARIABLE SRL-TMP

: MK-LOOP-SLOT-NAME (: lid:int k:int buf:addr -- a:addr u:int )
  >R SWAP
  R@ SBUF-RESET
  S" l_" R@ SBUF-ADD
  R@ SBUF-INT
  S" _s" R@ SBUF-ADD
  R@ SBUF-INT
  R> SBUF-GET ;

: MK-LOOP-IDX-NAME (: lid:int buf:addr -- a:addr u:int )
  >R
  R@ SBUF-RESET
  S" l_" R@ SBUF-ADD
  R@ SBUF-INT
  S" _i" R@ SBUF-ADD
  R> SBUF-GET ;

VARIABLE FUS-FRAME
: FRAME-UNTOUCHED-SLOTS (: frame:addr -- )
  FUS-FRAME !
  FUS-FRAME @ 48 + @ SYM-DEPTH + @ 0 ?DO
    FUS-FRAME @ 40 + @ I TMP-S1 MK-LOOP-SLOT-NAME
    I SYM-SLOT DUP @ SWAP 8 + SWAP
    STR= IF
      TMP-S2 SBUF-RESET
      S" (" TMP-S2 SBUF-ADD
      TMP-S1 SBUF-GET TMP-S2 SBUF-ADD
      S"  = " TMP-S2 SBUF-ADD
      I SYM-SLOT-SZ * FUS-FRAME @ 48 + @ SYM-STK + + DUP @ SWAP 8 + SWAP TMP-S2 SBUF-ADD
      S" )" TMP-S2 SBUF-ADD
      TMP-S2 SBUF-GET SYM-ADD-PC
    THEN
  LOOP ;

VARIABLE FUST-REF
VARIABLE FUST-OK
: FRAME-UNTOUCHED-SLOTS-TWO (: refsym:addr frame:addr -- )
  FUS-FRAME ! FUST-REF !
  FUS-FRAME @ 48 + @ SYM-DEPTH + @ 0 ?DO
    FUS-FRAME @ 40 + @ I TMP-S1 MK-LOOP-SLOT-NAME
    I SYM-SLOT DUP @ SWAP 8 + SWAP 2OVER STR= FUST-OK !
    I SYM-SLOT-SZ * FUST-REF @ SYM-STK + + DUP @ SWAP 8 + SWAP 2SWAP STR=
    FUST-OK @ AND IF
      TMP-S2 SBUF-RESET
      S" (" TMP-S2 SBUF-ADD
      TMP-S1 SBUF-GET TMP-S2 SBUF-ADD
      S"  = " TMP-S2 SBUF-ADD
      I SYM-SLOT-SZ * FUS-FRAME @ 48 + @ SYM-STK + + DUP @ SWAP 8 + SWAP TMP-S2 SBUF-ADD
      S" )" TMP-S2 SBUF-ADD
      TMP-S2 SBUF-GET SYM-ADD-PC
    THEN
  LOOP ;

: SYM-RECORD-LEAVE-IMPL (: -- )
  VFY-FIND-DO-FRAME ?DUP 0= IF EXIT THEN
  SRL-FRAME !
  SRL-FRAME @ FRAME-UNTOUCHED-SLOTS
  SRL-FRAME @ 72 + @ 0= IF
    SYM-STATE-SZ VT-ALLOCATE DROP DUP SRL-FRAME @ 64 + !
    CUR-SYM SWAP SYM-STATE-SZ CMOVE
    0 SRL-FRAME @ 64 + @ SYM-EXITED + !
    1 SRL-FRAME @ 72 + !
  ELSE
    SYM-STATE-SZ VT-ALLOCATE DROP SRL-TMP !
    CUR-SYM SRL-TMP @ SYM-STATE-SZ CMOVE
    SRL-FRAME @ 64 + @ SRL-TMP @ SRL-FRAME @ 80 + @ SYM-MERGE-DISJOINT
    CUR-SYM SRL-FRAME @ 64 + @ SYM-STATE-SZ CMOVE
    0 SRL-FRAME @ 64 + @ SYM-EXITED + !
    1 SRL-FRAME @ 72 + +!
    SRL-TMP @ CUR-SYM SYM-STATE-SZ CMOVE
    SRL-TMP @ VT-FREE DROP
  THEN ;
' SYM-RECORD-LEAVE-IMPL IS SYM-RECORD-LEAVE

: IR-RANGE-WRITES-MEM (: start:int end:int -- mask:int )
  SWAP 0 -ROT ?DO
    I IR-SIZE * VFY-IR @ + DUP IR-OP + @
    DUP OP-CALL = IF
      DROP IR-ARG1 + @
      DUP B-HDR-NAME PRIM-MEM-WRITE-MASK >R
      0 CALLEE-WRITES-MEM R> OR OR
    ELSE OP-RECURSE = IF
      DROP VFY-HDR @ 0 CALLEE-WRITES-MEM OR
    ELSE
      DROP
    THEN THEN
  LOOP ;

: SETUP-LOOP-SUBS (: is-do:int -- )
  >R
  VFY-SIG @ SETUP-IN-SUBS
  CUR-SYM SYM-DEPTH + @ 0 ?DO
    TMP-S1 SBUF-RESET S" stk" TMP-S1 SBUF-ADD I TMP-S1 SBUF-INT
    TMP-S1 SBUF-GET I SYM-SLOT DUP @ SWAP 8 + SWAP SUB-ADD
    TMP-S1 SBUF-RESET S" top" TMP-S1 SBUF-ADD I TMP-S1 SBUF-INT
    TMP-S1 SBUF-GET I SYM-PEEK SUB-ADD
  LOOP
  CUR-SYM SYM-DEPTH + @ 1 >= IF
    S" tos" 0 SYM-PEEK SUB-ADD
  THEN
  CUR-SYM SYM-DEPTH + @ 2 >= IF
    S" nos" 1 SYM-PEEK SUB-ADD
  THEN
  R> 0<> IF
    CUR-SYM SYM-RDEPTH + @ 2 >= IF
      S" i"     0 SYM-RPEEK SUB-ADD
      S" limit" 1 SYM-RPEEK SUB-ADD
    THEN
    DO-LOOP-DEPTH @ 2 >= CUR-SYM SYM-RDEPTH + @ 4 >= AND IF
      S" j" 2 SYM-RPEEK SUB-ADD
    THEN
  THEN
  TMP-S2 SYM-CUR-MEM  S" mem0"  XL-SET-MEM
  TMP-S3 SYM-CUR-CMEM S" cmem0" XL-SET-CMEM ;

VARIABLE BCI-FRAME
: BUILD-COMBINED-INV (: frame:addr -- a:addr u:int )
  BCI-FRAME ! LB1-RESET
  BCI-FRAME @ 88 + @ 0 ?DO
    I 0> IF S"  /\ " LB1-ADD THEN
    S" (" LB1-ADD
    BCI-FRAME @ 96 + I CELLS + @ B-V>H
    BCI-FRAME @ 160 + I CELLS + @
    SPARK-TO-WHY3 LB1-ADD
    S" )" LB1-ADD
  LOOP
  LBUF-TMP1 LBUF-LEN1 @ ;

: EMIT-LOOP-INV-VC (: ka:addr ku:int is-do:int frame:addr -- )
  DUP 88 + @ 0= IF 2DROP 2DROP EXIT THEN
  >R SETUP-LOOP-SUBS
  VFY-WORD VFY-WORD-LEN @ 2SWAP VFY-SIG @ EMIT-VC-HEADER
  SYM-EMIT-PC-GUARD
  S"       (" W3-OUT R> BUILD-COMBINED-INV W3-OUT S" )" W3-OUT W3-NL W3-NL ;

: ADD-LOOP-INV-PC (: is-do:int frame:addr -- )
  DUP 88 + @ 0= IF 2DROP EXIT THEN
  >R SETUP-LOOP-SUBS
  R> BUILD-COMBINED-INV SYM-ADD-PC ;

: EVAL-LOOP-VAR (: is-do:int frame:addr buf:addr -- a:addr u:int )
  >R >R SETUP-LOOP-SUBS
  R@ 224 + @ B-V>H R> 232 + @ SPARK-TO-WHY3
  R@ SBUF-SET R> SBUF-GET ;

: EMIT-LOOP-VAR-VC (: is-do:int frame:addr -- )
  DUP 232 + @ 0= IF 2DROP EXIT THEN
  DUP >R TMP-S4 EVAL-LOOP-VAR 2DROP
  VFY-WORD VFY-WORD-LEN @ S" loop_var" VFY-SIG @ EMIT-VC-HEADER
  SYM-EMIT-PC-GUARD
  S"       ((" W3-OUT
  R@ 240 + @ SBUF-GET W3-OUT
  S"  >= 0) /\ ((" W3-OUT
  TMP-S4 SBUF-GET W3-OUT
  S" ) < (" W3-OUT
  R> 240 + @ SBUF-GET W3-OUT
  S" )))" W3-OUT W3-NL W3-NL ;

: FIND-BEGIN-END (: bidx:int -- midx:int endidx:int kind:int )
  -1 >R 1 >R
  1+ BEGIN DUP VFY-IRLEN @ < WHILE
    DUP IR-SIZE * VFY-IR @ + IR-OP + @
    CASE
      OP-BEGIN OF R> 1+ >R ENDOF
      OP-DO    OF R> 1+ >R ENDOF
      OP-QDO   OF R> 1+ >R ENDOF
      OP-WHILE OF
        R@ 1 = IF
          R> R> DUP -1 = IF DROP OVER THEN >R >R
        THEN
      ENDOF
      OP-REPEAT OF
        R> 1- DUP 0= IF DROP R> SWAP 0 EXIT THEN >R
      ENDOF
      OP-UNTIL OF
        R> 1- DUP 0= IF DROP R> SWAP 1 EXIT THEN >R
      ENDOF
      OP-AGAIN OF
        R> 1- DUP 0= IF DROP R> SWAP 2 EXIT THEN >R
      ENDOF
      OP-LOOP  OF R> 1- >R ENDOF
      OP-PLOOP OF R> 1- >R ENDOF
    ENDCASE
    1+
  REPEAT DROP R> DROP R> VFY-IRLEN @ 0 ;

: FIND-DO-END (: doidx:int -- endidx:int is-ploop:int )
  1 >R
  1+ BEGIN DUP VFY-IRLEN @ < WHILE
    DUP IR-SIZE * VFY-IR @ + IR-OP + @
    CASE
      OP-BEGIN  OF R> 1+ >R ENDOF
      OP-DO     OF R> 1+ >R ENDOF
      OP-QDO    OF R> 1+ >R ENDOF
      OP-REPEAT OF R> 1- >R ENDOF
      OP-UNTIL  OF R> 1- >R ENDOF
      OP-AGAIN  OF R> 1- >R ENDOF
      OP-LOOP   OF R> 1- DUP 0= IF DROP 0 EXIT THEN >R ENDOF
      OP-PLOOP  OF R> 1- DUP 0= IF DROP 1 EXIT THEN >R ENDOF
    ENDCASE
    1+
  REPEAT DROP R> DROP VFY-IRLEN @ 0 ;

VARIABLE CLA-FRAME
: COLLECT-LOOP-ANNS (: start:int limit:int frame:addr -- )
  CLA-FRAME !
  1 >R
  SWAP BEGIN 2DUP > WHILE
    DUP IR-SIZE * VFY-IR @ +
    DUP IR-OP + @
    CASE
      OP-BEGIN  OF DROP R> 1+ >R ENDOF
      OP-DO     OF DROP R> 1+ >R ENDOF
      OP-QDO    OF DROP R> 1+ >R ENDOF
      OP-REPEAT OF DROP R> 1- >R ENDOF
      OP-UNTIL  OF DROP R> 1- >R ENDOF
      OP-AGAIN  OF DROP R> 1- >R ENDOF
      OP-LOOP   OF DROP R> 1- >R ENDOF
      OP-PLOOP  OF DROP R> 1- >R ENDOF
      OP-INV OF
        R@ 1 = IF
          CLA-FRAME @ 88 + @ DUP 8 < IF
            OVER IR-ARG1 + @ OVER CELLS CLA-FRAME @ 96 + + !
            OVER IR-ARG2 + @ OVER CELLS CLA-FRAME @ 160 + + !
            1+ CLA-FRAME @ 88 + !
          ELSE DROP THEN
        THEN
        DROP
      ENDOF
      OP-VAR OF
        R@ 1 = IF
          DUP IR-ARG1 + @ CLA-FRAME @ 224 + !
          DUP IR-ARG2 + @ CLA-FRAME @ 232 + !
        THEN
        DROP
      ENDOF
      NIP
    ENDCASE
    1+
  REPEAT 2DROP R> DROP ;

: ALLOC-LOOP-FRAME (: kind:int start:int mid:int end:int -- frame:addr )
  320 VT-ALLOCATE DROP >R
  R@ 320 ERASE
  R@ 24 + !
  R@ 16 + !
  R@ 8 + !
  R@ !
  1024 VT-ALLOCATE DROP R@ 240 + !
  R> ;

: FREE-LOOP-FRAME (: frame:addr -- )
  >R
  R@ 48  + @ ?DUP IF VT-FREE DROP THEN
  R@ 56  + @ ?DUP IF VT-FREE DROP THEN
  R@ 64  + @ ?DUP IF VT-FREE DROP THEN
  R@ 240 + @ ?DUP IF VT-FREE DROP THEN
  R@ 256 + @ ?DUP IF VT-FREE DROP THEN
  R@ 264 + @ ?DUP IF VT-FREE DROP THEN
  R@ 272 + @ ?DUP IF VT-FREE DROP THEN
  R@ 280 + @ ?DUP IF VT-FREE DROP THEN
  R@ 288 + @ ?DUP IF VT-FREE DROP THEN
  R@ 296 + @ ?DUP IF VT-FREE DROP THEN
  R@ 304 + @ ?DUP IF VT-FREE DROP THEN
  R@ 312 + @ ?DUP IF VT-FREE DROP THEN
  R> VT-FREE DROP ;

VARIABLE HLH-FRAME
VARIABLE HLH-ISDO
: HAVOC-LOOP-HEAD (: start:int end:int is-do:int frame:addr -- )
  HLH-FRAME ! HLH-ISDO !
  IR-RANGE-WRITES-MEM >R
  1 WORD-LOOP-CTR +! WORD-LOOP-CTR @ HLH-FRAME @ 40 + !
  CUR-SYM SYM-DEPTH + @ 0 ?DO
    HLH-FRAME @ 40 + @ I TMP-S1 MK-LOOP-SLOT-NAME
    2DUP EXTK-I64 -ROT EXT-ADD
    I SYM-SLOT >R 1010 MIN DUP R@ ! R> 8 + SWAP CMOVE
  LOOP
  R>
  DUP 1 AND 0<> IF
    1 WORD-MEMID-CTR +! WORD-MEMID-CTR @ CUR-SYM SYM-MEM-ID + !
    EXTK-MEM 0 CUR-SYM SYM-MEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  THEN
  2 AND 0<> IF
    1 WORD-CMEMID-CTR +! WORD-CMEMID-CTR @ CUR-SYM SYM-CMEM-ID + !
    EXTK-CMEM 1 CUR-SYM SYM-CMEM-ID + @ TMP-S1 SYM-MNAME EXT-ADD
  THEN
  HLH-ISDO @ HLH-FRAME @ ADD-LOOP-INV-PC
  HLH-FRAME @ 232 + @ 0> IF
    HLH-ISDO @ HLH-FRAME @ DUP 240 + @ EVAL-LOOP-VAR 2DROP
  THEN ;

: ALLOC-SBUF-COPY (: a:addr u:int -- buf:addr )
  DUP 8 + VT-ALLOCATE DROP >R DUP R@ ! R@ 8 + SWAP CMOVE R> ;

VARIABLE RBL-KIND
VARIABLE RBL-END
VARIABLE RBL-MID
VARIABLE RBL-BIDX

: RUN-BEGIN-LOOP-CLEAN (: bidx:int -- next:int stop:bool )
  DUP RBL-BIDX !
  FIND-BEGIN-END RBL-KIND ! RBL-END ! RBL-MID !
  RBL-KIND @ RBL-BIDX @ RBL-MID @ RBL-END @ ALLOC-LOOP-FRAME
  VFY-LOOP-PUSH

  SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-LOOP-TOP 48 + !
  CUR-SYM SWAP SYM-STATE-SZ CMOVE
  CUR-SYM SYM-PCLEN + @ VFY-LOOP-TOP 80 + !

  RBL-BIDX @ 1+
  RBL-KIND @ 0= RBL-MID @ -1 <> AND IF RBL-MID @ ELSE RBL-END @ THEN
  VFY-LOOP-TOP COLLECT-LOOP-ANNS

  S" loop_inv_entry" 0 VFY-LOOP-TOP EMIT-LOOP-INV-VC

  RBL-BIDX @ 1+ RBL-END @ 0 VFY-LOOP-TOP HAVOC-LOOP-HEAD

  RBL-KIND @ 0= RBL-MID @ -1 <> AND IF
    \ --- BEGIN .. WHILE .. REPEAT ---
    VFY-LIMIT @ >R
    RBL-MID @ VFY-LIMIT !
    RBL-BIDX @ 1+ FALSE SYM-RUN-BLOCK DROP
    R> VFY-LIMIT !

    CUR-SYM SYM-EXITED + @ 0<> IF
      CUR-SYM SYM-EXITED + @ -1 = IF
        VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
      ELSE CUR-SYM SYM-EXITED + @ -3 = IF
        SYM-RECORD-LEAVE
      THEN THEN
      -2 CUR-SYM SYM-EXITED + !
      VFY-LOOP-POP FREE-LOOP-FRAME
      VFY-IRLEN @ TRUE EXIT
    THEN

    TMP-S1 SYM-POP TMP-S2 SYM-TO-COND ALLOC-SBUF-COPY VFY-LOOP-TOP 256 + !
    SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-LOOP-TOP 264 + !
    CUR-SYM SWAP SYM-STATE-SZ CMOVE

    VFY-LOOP-TOP 256 + @ DUP 8 + SWAP @ SYM-ADD-PC
    VFY-LIMIT @ >R
    VFY-LOOP-TOP 24 + @ VFY-LIMIT !
    VFY-LOOP-TOP 16 + @ 1+ FALSE SYM-RUN-BLOCK DROP
    R> VFY-LIMIT !

    CUR-SYM SYM-EXITED + @ 0= IF
      S" loop_inv_step" 0 VFY-LOOP-TOP EMIT-LOOP-INV-VC
      0 VFY-LOOP-TOP EMIT-LOOP-VAR-VC
      SYM-STATE-SZ VT-ALLOCATE DROP >R
      CUR-SYM R@ SYM-STATE-SZ CMOVE
      VFY-LOOP-TOP 264 + @ CUR-SYM SYM-STATE-SZ CMOVE
      R@ VFY-LOOP-TOP FRAME-UNTOUCHED-SLOTS-TWO
      R> VT-FREE DROP
    ELSE
      CUR-SYM SYM-EXITED + @ -1 = IF
        VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
      ELSE CUR-SYM SYM-EXITED + @ -3 = IF
        SYM-RECORD-LEAVE
      THEN THEN
      VFY-LOOP-TOP 264 + @ CUR-SYM SYM-STATE-SZ CMOVE
    THEN

    VFY-LOOP-TOP 256 + @ SYM-ADD-NOT-COND-PC
    0 CUR-SYM SYM-EXITED + !
    VFY-LOOP-TOP 24 + @ 1+
    VFY-LOOP-POP FREE-LOOP-FRAME
    FALSE EXIT
  THEN

  RBL-KIND @ 1 = IF
    \ --- BEGIN .. UNTIL ---
    VFY-LIMIT @ >R
    RBL-END @ VFY-LIMIT !
    RBL-BIDX @ 1+ FALSE SYM-RUN-BLOCK DROP
    R> VFY-LIMIT !

    CUR-SYM SYM-EXITED + @ 0<> IF
      CUR-SYM SYM-EXITED + @ -1 = IF
        VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
      ELSE CUR-SYM SYM-EXITED + @ -3 = IF
        SYM-RECORD-LEAVE
      THEN THEN
      -2 CUR-SYM SYM-EXITED + !
      VFY-LOOP-POP FREE-LOOP-FRAME
      VFY-IRLEN @ TRUE EXIT
    THEN

    TMP-S1 SYM-POP TMP-S2 SYM-TO-COND ALLOC-SBUF-COPY VFY-LOOP-TOP 256 + !
    SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-LOOP-TOP 264 + !
    CUR-SYM SWAP SYM-STATE-SZ CMOVE

    VFY-LOOP-TOP 256 + @ SYM-ADD-NOT-COND-PC
    S" loop_inv_step" 0 VFY-LOOP-TOP EMIT-LOOP-INV-VC
    0 VFY-LOOP-TOP EMIT-LOOP-VAR-VC

    VFY-LOOP-TOP 264 + @ CUR-SYM SYM-STATE-SZ CMOVE
    VFY-LOOP-TOP 256 + @ DUP 8 + SWAP @ SYM-ADD-PC
    VFY-LOOP-TOP FRAME-UNTOUCHED-SLOTS
    0 CUR-SYM SYM-EXITED + !
    VFY-LOOP-TOP 24 + @ 1+
    VFY-LOOP-POP FREE-LOOP-FRAME
    FALSE EXIT
  THEN

  \ --- BEGIN .. AGAIN ---
  VFY-LIMIT @ >R
  RBL-END @ VFY-LIMIT !
  RBL-BIDX @ 1+ FALSE SYM-RUN-BLOCK DROP
  R> VFY-LIMIT !
  CUR-SYM SYM-EXITED + @ 0= IF
    S" loop_inv_step" 0 VFY-LOOP-TOP EMIT-LOOP-INV-VC
  ELSE CUR-SYM SYM-EXITED + @ -1 = IF
    VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
  ELSE CUR-SYM SYM-EXITED + @ -3 = IF
    SYM-RECORD-LEAVE
  THEN THEN THEN
  -2 CUR-SYM SYM-EXITED + !
  VFY-LOOP-POP FREE-LOOP-FRAME
  VFY-IRLEN @ TRUE ;

VARIABLE RDL-DIDX
VARIABLE RDL-QDO
VARIABLE RDL-END
VARIABLE RDL-PLOOP
VARIABLE RDL-OUT

: RUN-DO-LOOP-CLEAN (: doidx:int is-qdo:int -- next:int stop:bool )
  RDL-QDO ! DUP RDL-DIDX !
  FIND-DO-END RDL-PLOOP ! RDL-END !

  RDL-QDO @ IF 4 ELSE 3 THEN RDL-DIDX @ -1 RDL-END @ ALLOC-LOOP-FRAME
  RDL-PLOOP @ OVER 32 + !
  VFY-LOOP-PUSH
  1 DO-LOOP-DEPTH +!

  TMP-S1 SYM-POP-TY >R ALLOC-SBUF-COPY VFY-LOOP-TOP 272 + !
  TMP-S1 SYM-POP-TY >R ALLOC-SBUF-COPY VFY-LOOP-TOP 280 + !
  R> R> SYM-JOIN-TY >R

  CUR-SYM SYM-PCLEN + @ VFY-LOOP-TOP 80 + !

  RDL-QDO @ IF
    SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-LOOP-TOP 56 + !
    CUR-SYM SWAP SYM-STATE-SZ CMOVE

    TMP-S3 SBUF-RESET
    S" (" TMP-S3 SBUF-ADD
    VFY-LOOP-TOP 272 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S"  = " TMP-S3 SBUF-ADD
    VFY-LOOP-TOP 280 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S" )" TMP-S3 SBUF-ADD
    SYM-STATE-SZ VT-ALLOCATE DROP >R
    CUR-SYM R@ SYM-STATE-SZ CMOVE
    VFY-LOOP-TOP 56 + @ CUR-SYM SYM-STATE-SZ CMOVE
    TMP-S3 SBUF-GET SYM-ADD-PC
    CUR-SYM VFY-LOOP-TOP 56 + @ SYM-STATE-SZ CMOVE
    R@ CUR-SYM SYM-STATE-SZ CMOVE
    R> VT-FREE DROP

    TMP-S3 SBUF-RESET
    S" (" TMP-S3 SBUF-ADD
    VFY-LOOP-TOP 272 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S"  <> " TMP-S3 SBUF-ADD
    VFY-LOOP-TOP 280 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET SYM-ADD-PC
  THEN

  SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-LOOP-TOP 48 + !
  CUR-SYM SWAP SYM-STATE-SZ CMOVE

  RDL-DIDX @ 1+ RDL-END @ VFY-LOOP-TOP COLLECT-LOOP-ANNS

  VFY-LOOP-TOP 280 + @ DUP 8 + SWAP @ R@ SYM-RPUSH-TY
  VFY-LOOP-TOP 272 + @ DUP 8 + SWAP @ R@ SYM-RPUSH-TY
  S" loop_inv_entry" 1 VFY-LOOP-TOP EMIT-LOOP-INV-VC
  TMP-S1 SYM-RPOP 2DROP TMP-S1 SYM-RPOP 2DROP

  VFY-LOOP-TOP 280 + @ DUP 8 + SWAP @ R@ SYM-RPUSH-TY
  WORD-LOOP-CTR @ 1+ TMP-S1 MK-LOOP-IDX-NAME
  2DUP EXTK-I64 -ROT EXT-ADD
  R> SYM-RPUSH-TY

  RDL-DIDX @ 1+ RDL-END @ 1 VFY-LOOP-TOP HAVOC-LOOP-HEAD

  VFY-LIMIT @ >R
  VFY-LOOP-TOP 24 + @ VFY-LIMIT !
  VFY-LOOP-TOP 8 + @ 1+ FALSE SYM-RUN-BLOCK DROP
  R> VFY-LIMIT !

  CUR-SYM SYM-EXITED + @ -1 = IF
    VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
  ELSE CUR-SYM SYM-EXITED + @ -3 = IF
    SYM-RECORD-LEAVE
  ELSE CUR-SYM SYM-EXITED + @ 0= IF
    VFY-LOOP-TOP 32 + @ IF
      TMP-S1 SYM-POP ALLOC-SBUF-COPY
    ELSE
      S" 1" ALLOC-SBUF-COPY
    THEN VFY-LOOP-TOP 288 + !
    TMP-S1 SYM-RPOP ALLOC-SBUF-COPY VFY-LOOP-TOP 296 + !
    TMP-S1 SYM-RPOP ALLOC-SBUF-COPY VFY-LOOP-TOP 304 + !

    TMP-S3 SBUF-RESET
    S" (cell_add " TMP-S3 SBUF-ADD
    VFY-LOOP-TOP 296 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S"  " TMP-S3 SBUF-ADD
    VFY-LOOP-TOP 288 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
    S" )" TMP-S3 SBUF-ADD
    TMP-S3 SBUF-GET ALLOC-SBUF-COPY VFY-LOOP-TOP 312 + !

    TMP-S3 SBUF-RESET
    VFY-LOOP-TOP 32 + @ IF
      S" (ploop_cont " TMP-S3 SBUF-ADD
      VFY-LOOP-TOP 296 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
      S"  " TMP-S3 SBUF-ADD
      VFY-LOOP-TOP 304 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
      S"  " TMP-S3 SBUF-ADD
      VFY-LOOP-TOP 288 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
      S" )" TMP-S3 SBUF-ADD
    ELSE
      S" (" TMP-S3 SBUF-ADD
      VFY-LOOP-TOP 312 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
      S"  <> " TMP-S3 SBUF-ADD
      VFY-LOOP-TOP 304 + @ DUP 8 + SWAP @ TMP-S3 SBUF-ADD
      S" )" TMP-S3 SBUF-ADD
    THEN
    TMP-S3 SBUF-GET ALLOC-SBUF-COPY VFY-LOOP-TOP 256 + !

    SYM-STATE-SZ VT-ALLOCATE DROP DUP VFY-LOOP-TOP 264 + !
    CUR-SYM SWAP SYM-STATE-SZ CMOVE

    VFY-LOOP-TOP 304 + @ DUP 8 + SWAP @ SYM-RPUSH
    VFY-LOOP-TOP 312 + @ DUP 8 + SWAP @ SYM-RPUSH
    VFY-LOOP-TOP 256 + @ DUP 8 + SWAP @ SYM-ADD-PC
    S" loop_inv_step" 1 VFY-LOOP-TOP EMIT-LOOP-INV-VC
    1 VFY-LOOP-TOP EMIT-LOOP-VAR-VC

    VFY-LOOP-TOP 264 + @ CUR-SYM SYM-STATE-SZ CMOVE
    VFY-LOOP-TOP 256 + @ SYM-ADD-NOT-COND-PC
    0 CUR-SYM SYM-EXITED + !
  THEN THEN THEN

  0 RDL-OUT !
  CUR-SYM SYM-EXITED + @ 0= IF
    VFY-LOOP-TOP FRAME-UNTOUCHED-SLOTS
    SYM-STATE-SZ VT-ALLOCATE DROP DUP RDL-OUT !
    CUR-SYM SWAP SYM-STATE-SZ CMOVE
  THEN

  VFY-LOOP-TOP 72 + @ 0> IF
    RDL-OUT @ 0= IF
      SYM-STATE-SZ VT-ALLOCATE DROP DUP RDL-OUT !
      VFY-LOOP-TOP 64 + @ SWAP SYM-STATE-SZ CMOVE
    ELSE
      RDL-OUT @ VFY-LOOP-TOP 64 + @ VFY-LOOP-TOP 80 + @ SYM-MERGE-DISJOINT
      CUR-SYM RDL-OUT @ SYM-STATE-SZ CMOVE
    THEN
  THEN

  VFY-LOOP-TOP 56 + @ 0<> IF
    RDL-OUT @ 0= IF
      SYM-STATE-SZ VT-ALLOCATE DROP DUP RDL-OUT !
      VFY-LOOP-TOP 56 + @ SWAP SYM-STATE-SZ CMOVE
    ELSE
      RDL-OUT @ VFY-LOOP-TOP 56 + @ VFY-LOOP-TOP 80 + @ SYM-MERGE-DISJOINT
      CUR-SYM RDL-OUT @ SYM-STATE-SZ CMOVE
    THEN
  THEN

  -1 DO-LOOP-DEPTH +!
  VFY-LOOP-TOP 24 + @ 1+
  VFY-LOOP-POP FREE-LOOP-FRAME
  RDL-OUT @ 0= IF
    DROP -2 CUR-SYM SYM-EXITED + !
    VFY-IRLEN @ TRUE EXIT
  THEN
  RDL-OUT @ CUR-SYM SYM-STATE-SZ CMOVE
  RDL-OUT @ VT-FREE DROP
  0 CUR-SYM SYM-EXITED + !
  FALSE ;

: SYM-RUN-BLOCK-CLEAN (: idx:int stop:bool -- end:int )
  >R
  0 CUR-SYM SYM-EXITED + !
  BEGIN
    DUP VFY-LIMIT @ < WHILE
    DUP IR-SIZE * VFY-IR @ + DUP SRB-IR !
    DUP IR-LOC + @ ?DUP IF VFY-CUR-LOC ! THEN
    IR-OP + @
    R@ IF
      DUP OP-ELSE = OVER OP-THEN = OR IF
        DROP R> DROP EXIT
      THEN
    THEN
    CASE
      OP-LIT OF
        SRB-IR @ IR-ARG1 + @
        TMP-S1 SBUF-RESET TMP-S1 SBUF-INT
        TMP-S1 SBUF-GET
        SRB-IR @ IR-ARG2 + @ 0= IF TY-LIT ELSE TY-INT THEN
        SYM-PUSH-TY
        1+
      ENDOF
      OP-SLIT OF
        SRB-IR @ IR-ARG1 + @ TMP-S1 SBUF-RESET TMP-S1 SBUF-INT TMP-S1 SBUF-GET SYM-PUSH
        SRB-IR @ IR-ARG2 + @ TMP-S1 SBUF-RESET TMP-S1 SBUF-INT TMP-S1 SBUF-GET TY-LIT SYM-PUSH-TY
        1+
      ENDOF
      OP-CALL OF
        SRB-IR @ IR-ARG1 + @ B-HDR-NAME SYM-CALL-PRIM? 0= IF
          SRB-IR @ IR-ARG1 + @ SYM-CALL-COLON
        THEN
        1+
      ENDOF
      OP-RECURSE OF
        SYM-CALL-RECURSE
        1+
      ENDOF
      OP-ASSERT OF
        VFY-WORD VFY-WORD-LEN @ VFY-SIG @
        SRB-IR @ IR-ARG1 + @ SRB-IR @ IR-ARG2 + @ EMIT-ASSERT-VC
        SRB-IR @ IR-ARG1 + @ B-V>H SRB-IR @ IR-ARG2 + @ SPARK-TO-WHY3 SYM-ADD-PC
        1+
      ENDOF
      OP-VAR OF
        VFY-LOOP-SP @ 0= IF
          SRB-IR @ IR-ARG1 + @ WORD-VAR-A !
          SRB-IR @ IR-ARG2 + @ WORD-VAR-L !
        THEN
        1+
      ENDOF
      OP-INV OF 1+ ENDOF
      OP-EXIT OF
        -1 CUR-SYM SYM-EXITED + !
        1+ R> DROP EXIT
      ENDOF
      OP-LEAVE OF
        TMP-S1 SYM-RPOP 2DROP TMP-S1 SYM-RPOP 2DROP
        -3 CUR-SYM SYM-EXITED + !
        1+ R> DROP EXIT
      ENDOF
      OP-IF OF
        RUN-IF-BRANCHES IF R> DROP EXIT THEN
      ENDOF
      OP-BEGIN OF
        RUN-BEGIN-LOOP-CLEAN IF R> DROP EXIT THEN
      ENDOF
      OP-DO OF
        0 RUN-DO-LOOP-CLEAN IF R> DROP EXIT THEN
      ENDOF
      OP-QDO OF
        1 RUN-DO-LOOP-CLEAN IF R> DROP EXIT THEN
      ENDOF
      SWAP 1+ SWAP
    ENDCASE
  REPEAT
  R> DROP ;

' SYM-RUN-BLOCK-CLEAN IS SYM-RUN-BLOCK

DEFER VFY-BOOT-LATEST (: -- any )
: VFY-NO-BOOT (: -- any ) 0 ;
' VFY-NO-BOOT IS VFY-BOOT-LATEST
VARIABLE VFY-BOOT-HDR
VARIABLE VFY-IN-BOOT

: SYM-RUN-WORD (: hdr:addr -- )
  DUP VFY-HDR !
  DUP >R
  B-V>H >R
  R@ HDR-TYPE FE-TFLD + FE-T@ 0= IF R> DROP R> DROP EXIT THEN
  R@ HDR-SPEC FE-TFLD + FE-T@ 0= VFY-IN-BOOT @ 0<> AND IF R> DROP R> DROP EXIT THEN
  R@ HDR-TYPE FE-TFLD + FE-T@ B-V>H DUP TSIG-NARMS FE-T@ 1 <> SWAP
  DUP TSIG-RNIN FE-T@ SWAP TSIG-RNOUT FE-T@ + 0<> OR IF
    R> DROP R> DROP EXIT
  THEN
  R@ HDR-NLEN FE-TFLD + FE-T@ 63 MIN DUP VFY-WORD-LEN !
  R@ HDR-NAMEPTR FE-TFLD + FE-T@ B-V>H VFY-WORD ROT CMOVE
  R@ HDR-TYPE FE-TFLD + FE-T@ VFY-SIG !
  R@ HDR-SPEC FE-TFLD + FE-T@ VFY-SPEC !
  R@ 1 IR-READ VFY-IR !
  R> HDR-IRLEN FE-TFLD + FE-T@ DUP VFY-IRLEN ! VFY-LIMIT !
  R> 0 CALLEE-USES-MEM WORD-MEM-MASK !
  0 VFY-WORD-LOC ! 0 VFY-CUR-LOC !
  VFY-IRLEN @ 0 ?DO
    VFY-IR @ I IR-SIZE * + IR-LOC + @ ?DUP IF
      VFY-WORD-LOC ! LEAVE
    THEN
  LOOP

  SYM-INIT EXT-RESET
  0 SYM-LETLEN ! 0 WORD-CALL-CTR ! 0 WORD-JID-CTR !
  0 WORD-MEMID-CTR ! 0 WORD-CMEMID-CTR ! 0 WORD-LOOP-CTR !
  0 WORD-VAR-A ! 0 WORD-VAR-L ! 0 DO-LOOP-DEPTH !
  0 VFY-IF-SP ! 0 VFY-LOOP-SP !

  VFY-SIG @ SETUP-IN-SUBS
  VFY-SIG @ B-V>H TSIG-NIN FE-T@ 0 ?DO
    I VFY-SIG @ TMP-S1 EMIT-PARAM-NAME-STR
    I VFY-SIG @ B-V>H TSIG-ENTRY FE-T@
    TY-NUMINT = IF TY-NUMINT ELSE TY-INT THEN
    SYM-PUSH-TY
  LOOP
  S" mem0"  S" mem0"  XL-SET-MEM
  S" cmem0" S" cmem0" XL-SET-CMEM
  VFY-SPEC @ ?DUP IF
    B-V>H DUP SPEC-PRE-L FE-TFLD + FE-T@ ?DUP IF
      SWAP SPEC-PRE-A FE-TFLD + FE-T@ B-V>H SWAP SPARK-TO-WHY3 SYM-ADD-PC
    ELSE DROP THEN
  THEN

  0 FALSE SYM-RUN-BLOCK DROP
  CUR-SYM SYM-EXITED + @ 0>= IF
    VFY-WORD-LOC @ VFY-CUR-LOC !
    VFY-WORD VFY-WORD-LEN @ VFY-SIG @ VFY-SPEC @ EMIT-POST-VC
  THEN ;

: GEN-WHY3-DICT (: latest:any oa:addr ou:int -- )
  W/O CREATE-FILE ?DUP IF ." Cannot create Why3 file" CR ABORT THEN
  WHY3-FD-VAR !
  0 VC-CTR !
  VFY-BOOT-LATEST VFY-BOOT-HDR !
  0 VFY-IN-BOOT !
  EMIT-WHY3-PRELUDE

  BEGIN ?DUP WHILE
    DUP VFY-BOOT-HDR @ = IF 1 VFY-IN-BOOT ! THEN
    DUP SYM-RUN-WORD
    B-V>H HDR-LINK FE-TFLD + FE-T@
  REPEAT

  S" end" W3-OUT W3-NL
  WHY3-FD-VAR @ CLOSE-FILE DROP
  ." Generated " VC-CTR @ . ." Why3 verification conditions." CR ;

VARIABLE VFS-HA  VARIABLE VFS-NA  VARIABLE VFS-NU
: VFY-FIND-SUBSTR (: ha:addr hu:int na:addr nu:int -- idx:int true | false )
  DUP 0<= IF 2DROP 2DROP 0 TRUE EXIT THEN
  VFS-NU ! VFS-NA !
  DUP VFS-NU @ < IF 2DROP FALSE EXIT THEN
  SWAP VFS-HA !
  VFS-NU @ - 1+ 0 ?DO
    VFS-HA @ I + VFS-NU @ VFS-NA @ VFS-NU @ COMPARE 0= IF
      I TRUE UNLOOP EXIT
    THEN
  LOOP FALSE ;

VARIABLE VFL-GA  VARIABLE VFL-GU
: VFY-LOOKUP-VC (: ga:addr gu:int -- loc:any true | false )
  VFL-GU ! VFL-GA !
  VC-CTR @ 0 ?DO
    VFY-VC-GBUF @ I 96 * + VFY-VC-GLEN @ I CELLS + @
    VFL-GA @ VFL-GU @ COMPARE 0= IF
      VFY-VC-LOCS @ I CELLS + @ TRUE UNLOOP EXIT
    THEN
  LOOP FALSE ;

VARIABLE VEC-A  VARIABLE VEC-U
: VFY-EXTRACT-VCNAME (: a:addr u:int -- ga:addr gu:int )
  VEC-U ! VEC-A ! 0
  BEGIN DUP VEC-U @ < WHILE
    VEC-A @ OVER + C@ DUP [CHAR] : <> SWAP 32 > AND WHILE
    1+
  REPEAT THEN
  VEC-A @ SWAP ;

VARIABLE VCL-A  VARIABLE VCL-U
VARIABLE VFY-PASS-CNT  VARIABLE VFY-FAIL-CNT
: VFY-CHECK-LINE (: la:addr lu:int -- )
  DUP 0<= IF 2DROP EXIT THEN
  VCL-U ! VCL-A !
  VCL-A @ VCL-U @ S" VC_" VFY-FIND-SUBSTR IF
    VCL-A @ OVER + VCL-U @ ROT - VFY-EXTRACT-VCNAME
    VCL-A @ VCL-U @ S" : Valid" VFY-FIND-SUBSTR IF
      DROP 2DROP 1 VFY-PASS-CNT +!
    ELSE
      1 VFY-FAIL-CNT +!
      2DUP VFY-LOOKUP-VC IF
        DUP 0<> IF
          ." FAIL " ROT ROT TYPE ."  ("
          DUP 20 RSHIFT DBG-FILE-NAME TYPE
          [CHAR] : EMIT $FFFFF AND S>D <# #S #> TYPE
          ." ): " VCL-A @ VCL-U @ TYPE CR
        ELSE
          DROP ." FAIL " TYPE ." : " VCL-A @ VCL-U @ TYPE CR
        THEN
      ELSE
        ." FAIL " TYPE ." : " VCL-A @ VCL-U @ TYPE CR
      THEN
    THEN
  THEN ;

VARIABLE VFY-POUT-BUF  VARIABLE VFY-POUT-LEN  VARIABLE VFY-PROVE-STAT
VARIABLE VSP-CUR  VARIABLE VSP-END
: PROVE-WHY3-DICT (: latest:any -- )
  S" /tmp/vtforth_verify.mlw" GEN-WHY3-DICT
  VC-CTR @ 0= IF
    S" /tmp/vtforth_verify.mlw" VFY-UNLINK
    ." No verification conditions to prove." CR EXIT
  THEN
  65536 VT-ALLOCATE DROP VFY-POUT-BUF !
  S" why3 prove -P z3 /tmp/vtforth_verify.mlw" VFY-POUT-BUF @ 65535 VFY-RUN-PIPE
  VFY-PROVE-STAT ! VFY-POUT-LEN !
  S" /tmp/vtforth_verify.mlw" VFY-UNLINK
  VFY-PROVE-STAT @ 127 = IF
    ." Error: 'why3' prover not found in PATH." CR
    VFY-POUT-BUF @ VT-FREE DROP ABORT
  THEN
  VFY-PROVE-STAT @ 0< IF
    ." Error: unable to execute 'why3' prover." CR
    VFY-POUT-BUF @ VT-FREE DROP ABORT
  THEN
  0 VFY-PASS-CNT ! 0 VFY-FAIL-CNT !
  VFY-POUT-BUF @ VSP-CUR !
  VFY-POUT-BUF @ VFY-POUT-LEN @ + VSP-END !
  BEGIN VSP-CUR @ VSP-END @ < WHILE
    VSP-CUR @
    BEGIN DUP VSP-END @ < WHILE DUP C@ 10 <> WHILE 1+ REPEAT THEN
    DUP VSP-CUR @ - VSP-CUR @ SWAP VFY-CHECK-LINE
    1+ VSP-CUR !
  REPEAT
  VFY-FAIL-CNT @ 0> VFY-PROVE-STAT @ 0<> OR IF
    VFY-FAIL-CNT @ 0= IF
      VFY-POUT-BUF @ VFY-POUT-LEN @ TYPE CR
    THEN
    VFY-POUT-BUF @ VT-FREE DROP
    ." Verification failed (" VFY-FAIL-CNT @ . ." failed, " VFY-PASS-CNT @ . ." passed)." CR
    ABORT
  THEN
  VFY-POUT-BUF @ VT-FREE DROP
  ." PASS: " VFY-PASS-CNT @ . ." verification conditions proved via why3/z3." CR ;
