\ Stored dictionary IR is a byte stream, independent of target byte order.
\ The low five bits encode the opcode. Bits 5..7 select the three optional
\ operands (signed arg1, unsigned arg2, signed location delta).
VARIABLE IR-CURSOR
VARIABLE IR-BASE
VARIABLE IR-LAST-LOC
VARIABLE IR-TAG
VARIABLE IR-A1
VARIABLE IR-A2

DEFER IR-MAP-VA   (: va:any -- va':any )
DEFER IR-UNMAP-VA (: va:any -- va':any )
DEFER IR-WRAP     (: x:any -- x':any )
: IR-ID (: x:any -- x':any ) ;
' IR-ID IS IR-MAP-VA
' IR-ID IS IR-UNMAP-VA
' IR-ID IS IR-WRAP

: IR-BYTE, (: n:int -- ) IR-CURSOR @ C! 1 IR-CURSOR +! ;
: IR-U, (: n:any -- )
  BEGIN DUP 7 RSHIFT 0<> WHILE
    DUP 127 AND 128 OR IR-BYTE, 7 RSHIFT
  REPEAT IR-BYTE, ;

: IR-S, (: n:any -- )
  DUP 1 LSHIFT SWAP 0< IF INVERT THEN IR-U, ;

: IR-BYTE (: -- n:int ) IR-CURSOR @ C@ 1 IR-CURSOR +! ;
: IR-U (: -- n:int )
  0 0 BEGIN
    IR-BYTE DUP >R 127 AND OVER LSHIFT ROT OR SWAP
    7 + R> 128 AND 0=
  UNTIL DROP ;

: IR-S (: -- n:int )
  IR-U DUP 1 RSHIFT SWAP 1 AND 0<> IF INVERT THEN ;

\ References use offsets from the start of the stream. Sliding the whole
\ image leaves those offsets unchanged, including negative displacements.
: IR-REF? (: op:int -- flag:bool )
  DUP OP-LIT = IF DROP IR-A2 @ 0<> EXIT THEN
  DUP OP-CALL = OVER OP-RECURSE = OR OVER OP-DOES = OR
  OVER OP-SLIT = OR OVER OP-DOTS = OR
  OVER OP-ASSERT = OR OVER OP-INV = OR SWAP OP-VAR = OR ;

: IR-PACK-ONE (: src:addr -- )
  DUP IR-OP + @ IR-TAG !
  DUP IR-ARG2 + @ IR-A2 !
  DUP IR-ARG1 + @
  IR-TAG @ IR-REF? IF IR-MAP-VA IR-BASE @ - ELSE IR-WRAP THEN IR-A1 !
  IR-LOC + @ IR-LAST-LOC @ -
  IR-TAG @
  IR-A1 @ IF 32 OR THEN
  IR-A2 @ IF 64 OR THEN
  OVER 0<> IF 128 OR THEN IR-BYTE,
  IR-A1 @ ?DUP IF IR-S, THEN
  IR-A2 @ ?DUP IF IR-U, THEN
  ?DUP IF DUP IR-LAST-LOC +! IR-S, THEN ;

\ Each instruction needs at most one tag and three ten-byte integers.
: IR-PACK (: src:addr count:int va:any dst:addr -- bytes:int )
  DUP IR-CURSOR ! >R IR-MAP-VA IR-BASE ! 0 IR-LAST-LOC !
  0 ?DO DUP IR-PACK-ONE IR-SIZE + LOOP DROP
  IR-CURSOR @ R> - ;

: IR-UNPACK-ONE (: dst:addr -- )
  IR-BYTE IR-TAG !
  IR-TAG @ 32 AND 0<> IF IR-S ELSE 0 THEN IR-A1 !
  IR-TAG @ 64 AND 0<> IF IR-U ELSE 0 THEN IR-A2 !
  IR-TAG @ 128 AND 0<> IF IR-S IR-LAST-LOC +! THEN
  IR-TAG @ 31 AND 2DUP SWAP IR-OP + !
  IR-REF? IF IR-BASE @ IR-A1 +! IR-A1 @ IR-UNMAP-VA IR-A1 ! THEN
  IR-A1 @ OVER IR-ARG1 + !
  IR-A2 @ OVER IR-ARG2 + !
  IR-LAST-LOC @ SWAP IR-LOC + ! ;

\ Scratch lifetimes are separate for inlining, the current word and
\ the verifier's recursive callee walks (depth 0..11).
CREATE IR-BUFS 14 CELLS ALLOT
CREATE IR-CAPS 14 CELLS ALLOT
: IR-SPACE (: count:int slot:int -- buf:addr )
  CELLS >R
  DUP IR-CAPS R@ + @ > IF
    DUP IR-CAPS R@ + !
    IR-SIZE * IR-BUFS R@ + @ ?DUP IF SWAP VT-RESIZE ELSE VT-ALLOCATE THEN
    0<> IF ." IR allocation failed" CR ABORT THEN
    IR-BUFS R@ + !
  ELSE DROP THEN
  IR-BUFS R> + @ ;

\ 0 if the word has no IR, or if it was not kept
: IR-READ (: host-hdr:addr slot:int -- buf:any )
  >R DUP HDR-IRLEN FE-TFLD + FE-T@ DUP 0= IF 2DROP R> DROP 0 EXIT THEN
  OVER HDR-IR FE-TFLD + FE-T@ 0= IF 2DROP R> DROP 0 EXIT THEN
  SWAP HDR-IR FE-TFLD + FE-T@ DUP IR-MAP-VA IR-BASE ! FE-HDR-V>H IR-CURSOR !
  0 IR-LAST-LOC !
  DUP R> IR-SPACE DUP >R SWAP
  0 ?DO DUP IR-UNPACK-ONE IR-SIZE + LOOP DROP R> ;
