\ math_soft.fs - Cell-width-independent pure-Forth mul/div fallback routines
\ Uses only bitwise/add/sub/compare primitives (no *, /, MOD, UM*, UM/MOD, SM/REM),
\ so it works cleanly on 16-bit (e.g. Z80), 32-bit (e.g. 68000, SPARC v7), and 64-bit targets.

: SM-BITS (: -- n:int ) 1 CELLS 3 LSHIFT ;

VARIABLE SMU-A
VARIABLE SMU-B
VARIABLE SMU-AHI
VARIABLE SMU-LO
VARIABLE SMU-HI
: SOFT-UM* (: u1:int u2:int -- lo:int hi:int )
  SMU-B ! SMU-A ! 0 SMU-AHI ! 0 SMU-LO ! 0 SMU-HI !
  SM-BITS 0 ?DO
    SMU-B @ 1 AND 0<> IF
      SMU-LO @ SMU-A @ +
      DUP SMU-LO @ U< IF 1 ELSE 0 THEN >R
      SMU-LO !
      SMU-HI @ SMU-AHI @ + R> + SMU-HI !
    THEN
    SMU-AHI @ 1 LSHIFT
    SMU-A @ SM-BITS 1- RSHIFT OR SMU-AHI !
    SMU-A @ 1 LSHIFT SMU-A !
    SMU-B @ 1 RSHIFT SMU-B !
  LOOP
  SMU-LO @ SMU-HI @ ;

VARIABLE SMM-SIGN
: SOFT-M* (: n1:int n2:int -- lo:int hi:int )
  OVER 0< OVER 0< XOR SMM-SIGN !
  DUP 0< IF NEGATE THEN
  SWAP DUP 0< IF NEGATE THEN
  SWAP SOFT-UM*
  SMM-SIGN @ 0<> IF
    INVERT SWAP INVERT 1+ DUP 0= IF SWAP 1+ SWAP THEN SWAP
  THEN ;

VARIABLE SMD-LO
VARIABLE SMD-HI
VARIABLE SMD-DIV
VARIABLE SMD-CAR
: SOFT-UM/MOD (: lo:int hi:int div:int -- rem:int quot:int )
  SMD-DIV ! SMD-HI ! SMD-LO !
  SMD-DIV @ 0= IF 0 0 EXIT THEN
  SM-BITS 0 ?DO
    SMD-HI @ SM-BITS 1- RSHIFT SMD-CAR !
    SMD-HI @ 1 LSHIFT SMD-LO @ SM-BITS 1- RSHIFT OR SMD-HI !
    SMD-LO @ 1 LSHIFT SMD-LO !
    SMD-CAR @ 0<> SMD-HI @ SMD-DIV @ U< 0= OR IF
      SMD-HI @ SMD-DIV @ - SMD-HI !
      SMD-LO @ 1 OR SMD-LO !
    THEN
  LOOP
  SMD-HI @ SMD-LO @ ;

VARIABLE SMS-DSIGN
VARIABLE SMS-NSIGN
: SOFT-SM/REM (: lo:int hi:int div:int -- rem:int quot:int )
  DUP 0= IF 2DROP DROP 0 0 EXIT THEN
  DUP 0< SMS-DSIGN !
  DUP 0< IF NEGATE THEN >R
  DUP 0< SMS-NSIGN !
  DUP 0< IF
    INVERT SWAP INVERT 1+ DUP 0= IF SWAP 1+ SWAP THEN SWAP
  THEN
  R> SOFT-UM/MOD
  SMS-NSIGN @ SMS-DSIGN @ XOR 0<> IF NEGATE THEN
  SWAP SMS-NSIGN @ 0<> IF NEGATE THEN
  SWAP ;

: SOFT-U/MOD (: u1:int u2:int -- rem:int quot:int ) 0 SWAP SOFT-UM/MOD ;
: SOFT-/MOD  (: n1:int n2:int -- rem:int quot:int ) >R S>D R> SOFT-SM/REM ;
: SOFT-*     (: n1:int n2:int -- prod:int ) SOFT-UM* DROP ;
: SOFT-/     (: n1:int n2:int -- quot:int ) SOFT-/MOD NIP ;
: SOFT-MOD   (: n1:int n2:int -- rem:int ) SOFT-/MOD DROP ;
