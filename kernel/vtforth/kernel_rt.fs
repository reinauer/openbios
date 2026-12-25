\ kernel_rt.fs - Minimal standalone runtime module (dictionary constants, stack/memory, syscalls, I/O, math, XT>HDR/>BODY)

0 CELLS CONSTANT HDR-LINK
1 CELLS CONSTANT HDR-FLAGS
2 CELLS CONSTANT HDR-XT
3 CELLS CONSTANT HDR-CLEN
4 CELLS CONSTANT HDR-IR
5 CELLS CONSTANT HDR-IRLEN
6 CELLS CONSTANT HDR-TYPE
7 CELLS CONSTANT HDR-SPEC
8 CELLS CONSTANT HDR-NLEN
9 CELLS CONSTANT HDR-NAMEPTR
10 CELLS CONSTANT HDR-BODY
11 CELLS CONSTANT HDR-SIZE

1   CONSTANT FLG-IMMED
2   CONSTANT FLG-PRIM
4   CONSTANT FLG-SMUDGE
8   CONSTANT FLG-TYPED
16  CONSTANT FLG-VERIF
32  CONSTANT FLG-DEFER
64  CONSTANT FLG-CONST
128 CONSTANT FLG-CREATE
256 CONSTANT FLG-DOES
\ 512 and 1024 are used by OpenBIOS
2048 CONSTANT FLG-ALIAS             \ a second name for the XT of another word

0 CELLS CONSTANT IR-OP
1 CELLS CONSTANT IR-ARG1
2 CELLS CONSTANT IR-ARG2
3 CELLS CONSTANT IR-LOC
4 CELLS CONSTANT IR-SIZE

0  CONSTANT OP-NOP
1  CONSTANT OP-LIT
2  CONSTANT OP-CALL
3  CONSTANT OP-SLIT
4  CONSTANT OP-DOTS
5  CONSTANT OP-IF
6  CONSTANT OP-ELSE
7  CONSTANT OP-THEN
8  CONSTANT OP-BEGIN
9  CONSTANT OP-WHILE
10 CONSTANT OP-REPEAT
11 CONSTANT OP-UNTIL
12 CONSTANT OP-AGAIN
13 CONSTANT OP-DO
14 CONSTANT OP-LOOP
15 CONSTANT OP-PLOOP
16 CONSTANT OP-LEAVE
17 CONSTANT OP-EXIT
18 CONSTANT OP-RECURSE
19 CONSTANT OP-ASSERT
20 CONSTANT OP-INV
21 CONSTANT OP-VAR
22 CONSTANT OP-QDO
23 CONSTANT OP-DOES

VARIABLE DP
VARIABLE META-DP
VARIABLE LATEST-VAR
VARIABLE STATE
CREATE BASE-VAR 10 ,
VARIABLE INIT-HERE-VAR
VARIABLE INIT-META-HERE-VAR
VARIABLE INIT-LATEST-VAR
\ Word lists made by WORDLIST, newest first: a wid is ( head next-wid ).
\ FORTH (LATEST-VAR) is not on this chain.
VARIABLE VOC-LINK
VARIABLE CUR-SRC-FILE
VARIABLE CUR-SRC-LINE

CREATE PAD-BUF 512 ALLOT

: +!      (: n:int a:addr -- ) DUP @ ROT + SWAP ! ;
: 2!      (: x1:any x2:any a:addr -- ) DUP >R ! R> CELL+ ! ;
: 2@      (: a:addr -- x1:any x2:any ) DUP CELL+ @ SWAP @ ;
: HERE    (: -- a:addr ) DP @ ;
: ALLOT   (: n:int -- )    DP +! ;
: C,      (: c:int -- )    HERE C! 1 ALLOT ;
: W,      (: w:int -- )    DUP 255 AND C, 8 RSHIFT 255 AND C, ;
: D,      (: d:int -- )    DUP W, 16 RSHIFT W, ;
: ,       (: x:any -- )    HERE ! 1 CELLS ALLOT ;
: ALIGNED (: a:int -- res:int )
  --# pre  0 <= a and a <= cell_max - 7
  --# post res >= a and res <= a + 7 and (mod res 8) = 0
  7 + -8 AND ;
\ ALIGN matches ALIGNED (8 bytes) on every cell size
: ALIGN   (: -- )          HERE 7 + -8 AND DP ! ;
: ?DUP    (: 'a -- 'a 'a | 0 ) DUP 0= IF DROP 0 EXIT THEN DUP ;
: TUCK    (: 'a 'b -- 'b 'a 'b ) SWAP OVER ;
: -ROT    (: 'a 'b 'c -- 'c 'a 'b ) ROT ROT ;
: 2SWAP   (: 'a 'b 'c 'd -- 'c 'd 'a 'b ) ROT >R ROT R> ;
: 2>R     (: 'a 'b -- R: -- 'a 'b ) SWAP >R >R ;
: 2R>     (: -- 'a 'b R: 'a 'b -- ) R> R> SWAP ;
: 2R@     (: -- 'a 'b R: 'a 'b -- 'a 'b ) R> R> 2DUP >R >R SWAP ;
: 2OVER   (: 'a 'b 'c 'd -- 'a 'b 'c 'd 'a 'b ) 2>R 2DUP 2R> 2SWAP ;
: 0<=     (: n:int -- flag:bool ) 0 <= ;
: 0>=     (: n:int -- flag:bool ) 0 >= ;
: ROLL    ( xu ... x0 u -- xu-1 ... x0 xu )
  DUP 0<= IF DROP EXIT THEN SWAP >R 1- RECURSE R> SWAP ;
: MIN     (: a:int b:int -- c:int )
  --# pre  true
  --# post c <= a and c <= b and (c = a or c = b)
  2DUP < IF DROP ELSE NIP THEN ;
: MAX     (: a:int b:int -- c:int )
  --# pre  true
  --# post c >= a and c >= b and (c = a or c = b)
  2DUP > IF DROP ELSE NIP THEN ;
: ABS     (: n:int -- u:int )
  --# pre  n > cell_min
  --# post u >= 0 and (u = n or u = cell_neg n)
  DUP 0< IF NEGATE THEN ;
: WITHIN  (: n:int lo:int hi:int -- flag:bool ) OVER - >R - R> U< ;
: COUNT   (: a:addr -- a':addr u:char ) DUP CHAR+ SWAP C@ ;
: /STRING (: a:addr u:int n:int -- a':addr u':int ) >R R@ - SWAP R> + SWAP ;
: ERASE   (: a:addr u:int -- ) 0 FILL ;
: BLANK   (: a:addr u:int -- ) 32 FILL ;
: MOVE    (: src:addr dst:addr u:int -- ) >R 2DUP U< IF R> CMOVE> ELSE R> CMOVE THEN ;

\ IEEE 1275 memory access beyond the W@ W! L@ L! primitives: a sign-extending
\ 16-bit fetch, and native-order access at any alignment (through an aligned
\ cell, so no target ever issues a misaligned load or store).
: <W@ (: a:addr -- n:int ) W@ DUP 32767 > IF 65536 - THEN ;
VARIABLE UA-TMP
: UNALIGNED-W@ (: a:addr -- u:int ) UA-TMP 2 CMOVE UA-TMP W@ ;
: UNALIGNED-W! (: u:int a:addr -- ) SWAP UA-TMP W! UA-TMP SWAP 2 CMOVE ;
\ Not on 16-bit-cell targets (z80), which have no L@ / L!.
1 CELLS 2 - 0<> [IF]
: UNALIGNED-L@ (: a:addr -- u:int ) UA-TMP 4 CMOVE UA-TMP L@ ;
: UNALIGNED-L! (: u:int a:addr -- ) SWAP UA-TMP L! UA-TMP SWAP 4 CMOVE ;
[THEN]
: PAD     (: -- a:addr ) PAD-BUF ;
: NOOP    (: -- ) ;
: >NUMINT ( n -- m ) ;
: NUMINT> ( n -- m ) ;
: 3DROP   (: 'a 'b 'c -- ) 2DROP DROP ;
: ZLEN    (: z:addr -- a:addr u:int )
  0 BEGIN 2DUP + C@ 0<> WHILE 1+ REPEAT ;

: DECIMAL (: -- ) 10 BASE-VAR ! ;
: HEX     (: -- ) 16 BASE-VAR ! ;
: BASE    (: -- a:addr ) BASE-VAR ;
: FALSE   (: -- flag:bool ) 0 0<> ;
: TRUE    (: -- flag:bool ) 0 0= ;
: BL      (: -- c:int ) 32 ;

DEFER EMIT      (: c:int -- )
DEFER TYPE      (: a:addr u:int -- )
DEFER OS-MMAP   (: sz:int -- a:any ior:int )
DEFER OS-MUNMAP (: a:addr sz:int -- ior:int )

: CR     (: -- ) 10 EMIT ;
: SPACE  (: -- ) 32 EMIT ;
: SPACES (: n:int -- ) 0 ?DO SPACE LOOP ;

: (ABORT-Q) (: flag:any a:addr u:int -- )
  ROT 0<> IF TYPE CR -2 THROW ELSE 2DROP THEN ;

1 CELLS 2 - 0= [IF]
1024 CONSTANT AL-CHUNK-SZ
508  CONSTANT AL-MAX-SMALL
512  CONSTANT AL-TOP-SZ
4    CONSTANT AL-TOP-BIN
4    CONSTANT AL-HDR-SZ
2    CONSTANT AL-BIN-OFF
63   CONSTANT AL-LG-ALIGN
-64  CONSTANT AL-LG-MASK
[ELSE]
65536 CONSTANT AL-CHUNK-SZ
32752 CONSTANT AL-MAX-SMALL
32768 CONSTANT AL-TOP-SZ
10    CONSTANT AL-TOP-BIN
16    CONSTANT AL-HDR-SZ
8     CONSTANT AL-BIN-OFF
4095  CONSTANT AL-LG-ALIGN
-4096 CONSTANT AL-LG-MASK
[THEN]
CREATE AL-BINS 11 CELLS ALLOT
VARIABLE AL-CHUNK-PTR
VARIABLE AL-CHUNK-REM
VARIABLE AL-FBIN

: AL-BIN-FOR (: u:int -- bin:int )
  >R 0 16
  BEGIN DUP R@ < WHILE
    16 + 2* 16 -
    SWAP 1+ SWAP
  REPEAT
  DROP R> DROP ;

: AL-PUSH-FREE (: p:addr bin:int -- )
  CELLS AL-BINS +
  OVER OVER @ SWAP !
  ! ;

: AL-MMAP (: sz:int -- a:any ior:int ) OS-MMAP ;

: AL-FLUSH-CHUNK (: -- )
  AL-TOP-BIN AL-FBIN ! AL-TOP-SZ
  BEGIN AL-FBIN @ 0>= WHILE
    AL-CHUNK-REM @ OVER >= IF
      DUP AL-HDR-SZ - AL-CHUNK-PTR @ !
      AL-FBIN @ AL-CHUNK-PTR @ AL-BIN-OFF + !
      AL-CHUNK-PTR @ AL-HDR-SZ + AL-FBIN @ AL-PUSH-FREE
      DUP AL-CHUNK-PTR +!
      DUP NEGATE AL-CHUNK-REM +!
    ELSE
      2/ -1 AL-FBIN +!
    THEN
  REPEAT DROP ;

: ALLOCATE (: u:int -- a:any ior:int )
  DUP 0< IF DROP 0 -1 EXIT THEN
  DUP AL-MAX-SMALL > IF
    AL-HDR-SZ + AL-LG-ALIGN + AL-LG-MASK AND DUP >R
    AL-MMAP ?DUP IF R> DROP EXIT THEN
    R> AL-HDR-SZ - OVER !
    -1 OVER AL-BIN-OFF + !
    AL-HDR-SZ + 0 EXIT
  THEN
  AL-BIN-FOR >R
  AL-BINS R@ CELLS + @ ?DUP IF
    DUP @ AL-BINS R> CELLS + !
    0 OVER !
    0 EXIT
  THEN
  16 R@ 1+ LSHIFT
  AL-CHUNK-REM @ OVER < IF
    AL-FLUSH-CHUNK
    AL-CHUNK-SZ AL-MMAP ?DUP IF R> DROP ROT DROP EXIT THEN
    AL-CHUNK-PTR !
    AL-CHUNK-SZ AL-CHUNK-REM !
  THEN
  AL-CHUNK-PTR @
  OVER AL-HDR-SZ - OVER !
  R> OVER AL-BIN-OFF + !
  SWAP DUP AL-CHUNK-PTR +!
  NEGATE AL-CHUNK-REM +!
  AL-HDR-SZ + 0 ;

: FREE (: a:addr -- ior:int )
  DUP 0= IF DROP 0 EXIT THEN
  DUP AL-HDR-SZ - AL-BIN-OFF + @
  DUP 0< IF
    DROP AL-HDR-SZ - DUP @ AL-HDR-SZ + OS-MUNMAP
  ELSE
    AL-PUSH-FREE 0
  THEN ;

: RESIZE (: a1:addr u:int -- a2:any ior:int )
  DUP 0< IF DROP -1 EXIT THEN
  OVER 0= IF NIP ALLOCATE EXIT THEN
  OVER AL-HDR-SZ - @ OVER >= IF
    OVER AL-HDR-SZ - AL-BIN-OFF + @ 0>= OVER AL-MAX-SMALL > OR IF
      DROP 0 EXIT
    THEN
  THEN
  DUP ALLOCATE ?DUP IF >R DROP NIP R> EXIT THEN
  >R
  OVER AL-HDR-SZ - @ MIN
  OVER R@ ROT CMOVE
  FREE DROP
  R> 0 ;

CREATE NUM-BUF 128 ALLOT
VARIABLE HLD
: <#   (: -- ) NUM-BUF 128 + HLD ! ;
: HOLD (: c:int -- ) -1 HLD +! HLD @ C! ;
: #    (: lo:int hi:int -- lo':int hi':int )
  \ Full double-cell division: hi first, then remainder:lo
  0 BASE-VAR @ UM/MOD >R BASE-VAR @ UM/MOD SWAP
  DUP 10 < IF [CHAR] 0 + ELSE 10 - [CHAR] A + THEN HOLD R> ;
: #S   (: lo:int hi:int -- lo':int hi':int ) BEGIN # 2DUP OR 0= UNTIL ;
: #>   (: lo:int hi:int -- a:addr u:int ) 2DROP HLD @ NUM-BUF 128 + OVER - ;
: SIGN (: n:int -- ) 0< IF [CHAR] - HOLD THEN ;
: S>D  (: n:int -- lo:int hi:int ) DUP 0< IF -1 ELSE 0 THEN ;
: D+   (: lo1:int hi1:int lo2:int hi2:int -- lo3:int hi3:int )
  >R SWAP >R OVER + DUP ROT U< IF 1 ELSE 0 THEN R> R> + + ;
: M+   (: lo:int hi:int n:int -- lo':int hi':int ) S>D D+ ;

\ Digit value of c in BASE, or -1
: >NUM-DIGIT (: c:int -- n:int )
  DUP [CHAR] a >= OVER [CHAR] z <= AND IF 32 - THEN
  DUP [CHAR] 0 >= OVER [CHAR] 9 <= AND IF [CHAR] 0 -
  ELSE DUP [CHAR] A >= OVER [CHAR] Z <= AND IF [CHAR] A - 10 +
  ELSE DROP -1 EXIT THEN THEN
  DUP BASE-VAR @ < 0= IF DROP -1 THEN ;

VARIABLE >NUM-DIG
\ ud' = ud * BASE + digit for each leading digit of the string
: >NUMBER (: lo:int hi:int a:addr u:int -- lo':int hi':int a':addr u':int )
  BEGIN DUP 0> WHILE
    OVER C@ >NUM-DIGIT DUP 0< IF DROP EXIT THEN
    >NUM-DIG ! 2SWAP
    BASE-VAR @ * SWAP BASE-VAR @ UM* ROT + >NUM-DIG @ 0 D+
    2SWAP 1 /STRING
  REPEAT ;
: */MOD (: n1:int n2:int n3:int -- rem:int quot:int ) >R M* R> SM/REM ;
: */    (: n1:int n2:int n3:int -- quot:int ) */MOD NIP ;
: FM/MOD (: lo:int hi:int div:int -- rem:int quot:int )
  DUP >R SM/REM
  OVER 0<> IF
    OVER 0< IF R@ 0>= ELSE R@ 0< THEN
    IF 1- SWAP R> + SWAP ELSE R> DROP THEN
  ELSE
    R> DROP
  THEN ;

: .  (: n:int -- )
  DUP 0< IF [CHAR] - EMIT NEGATE THEN
  0 <# #S #> TYPE SPACE ;
: U. (: u:int -- ) 0 <# #S #> TYPE SPACE ;
: .R (: n:int w:int -- )
  >R DUP 0< >R ABS 0 <# #S R> IF [CHAR] - HOLD THEN #>
  R> OVER - 0 MAX SPACES TYPE ;

: COMPARE (: a1:addr u1:int a2:addr u2:int -- n:int )
  >R SWAP >R 2R@ MIN
  0 ?DO
    OVER I + C@ OVER I + C@ -
    ?DUP IF NIP NIP UNLOOP R> DROP R> DROP EXIT THEN
  LOOP
  2DROP R> R> - DUP 0< IF DROP -1 ELSE 0> IF 1 ELSE 0 THEN THEN ;

: HDR-OF-XT (: fn:xt head:any -- hdr:addr | 0 )
  SWAP >R
  BEGIN ?DUP WHILE
    DUP HDR-XT + @ R@ = IF
      DUP HDR-FLAGS + @ FLG-ALIAS AND 0= IF R> DROP EXIT THEN
    THEN
    HDR-LINK + @
  REPEAT R> DROP 0 ;

\ Direct-mapped cache for XT>HDR (keeps COMPILE, O(1) during FCode loading).
1024 CONSTANT XT-CACHE-N
CREATE XT-CACHE-XT  XT-CACHE-N CELLS ALLOT
CREATE XT-CACHE-HDR XT-CACHE-N CELLS ALLOT

: XT-CACHE-RESET (: -- )
  XT-CACHE-XT XT-CACHE-N CELLS ERASE ;

: XT>HDR-SLOW (: fn:xt -- hdr:addr | 0 )
  LATEST-VAR @ DUP 0= IF DROP INIT-LATEST-VAR @ THEN
  OVER SWAP HDR-OF-XT ?DUP IF NIP EXIT THEN
  VOC-LINK @
  BEGIN ?DUP WHILE
    2DUP @ HDR-OF-XT ?DUP IF NIP NIP EXIT THEN
    CELL+ @
  REPEAT DROP 0 ;

\ Looks in FORTH, then in every word list on VOC-LINK.
: XT>HDR (: fn:any -- hdr:addr | 0 )
  DUP 0= IF EXIT THEN
  DUP 2 RSHIFT XT-CACHE-N 1- AND CELLS >R
  DUP XT-CACHE-XT R@ + @ = IF
    DROP XT-CACHE-HDR R> + @ EXIT
  THEN
  DUP XT>HDR-SLOW
  DUP 0<> IF
    DUP XT-CACHE-HDR R@ + !
    OVER XT-CACHE-XT R@ + !
  THEN
  R> DROP NIP ;

: >BODY (: fn:xt -- a:addr | 0 )
  XT>HDR DUP 0<> IF HDR-BODY + @ THEN ;
