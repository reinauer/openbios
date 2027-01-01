\ kernel_core.fs - Interactive compiler, dual IR/native JIT, dictionary, SEE, REPL

VARIABLE CUR-HDR

VARIABLE JIT-RW-BASE
VARIABLE JIT-RX-BASE
VARIABLE JIT-DP
VARIABLE JIT-FD
$400000   CONSTANT JIT-SIZE
$14000000 CONSTANT JIT-RX-FIXED

CREATE TIB 4096 ALLOT
VARIABLE #TIB
VARIABLE >IN-VAR
VARIABLE SRC-ADDR
VARIABLE SRC-LEN
VARIABLE CUR-FD

VARIABLE CUR-IR-BUF
VARIABLE CUR-IR-CAP
VARIABLE CUR-IRLEN

: CUR-IR-ENSURE (: ops:int -- )
  CUR-IR-BUF @ 0= IF
    256 CUR-IR-CAP !
    CUR-IR-CAP @ IR-SIZE * ALLOCATE DROP CUR-IR-BUF !
  THEN
  DUP CUR-IR-CAP @ <= IF DROP EXIT THEN
  CUR-IR-CAP @ BEGIN 2DUP > WHILE 2* REPEAT NIP
  DUP CUR-IR-CAP !
  IR-SIZE * CUR-IR-BUF @ SWAP RESIZE DROP CUR-IR-BUF ! ;

: CUR-IR (: -- a:addr )
  CUR-IR-BUF @ 0= IF 256 CUR-IR-ENSURE THEN
  CUR-IR-BUF @ ;

: >IN (: -- a:addr ) >IN-VAR ;

DEFER B-HERE  (: -- a:addr )
DEFER B-ALLOT (: n:int -- )
DEFER B-C,    (: c:int -- )
DEFER B-VADDR (: rw:addr -- rx:addr )
DEFER B-V>H   (: va:addr -- ha:addr )

DEFER D-HERE  (: -- a:addr )
DEFER D-ALLOT (: n:int -- )
DEFER D-C,    (: c:int -- )
DEFER D-VADDR (: a:addr -- a':addr )

DEFER M-HERE  (: -- a:addr )
DEFER M-ALLOT (: n:int -- )
DEFER M-C,    (: c:int -- )
DEFER M-VADDR (: a:addr -- a':addr )

\ The code of a word starts at a multiple of 8, unless B-PACKED is set for a
\ jump in the middle of machine code.
VARIABLE B-PACKED
: B-ALIGN (: -- )
  BEGIN B-HERE B-VADDR B-PACKED @ IF 3 ELSE 7 THEN AND 0<> WHILE 0 B-C, REPEAT ;
\ Target data/meta align to 8 regardless of the host cell size, so a 32-bit
\ host (e.g. the i386 build) emits the same image as a 64-bit host.
: D-ALIGN (: -- ) BEGIN D-HERE D-VADDR 7 AND 0<> WHILE 0 D-C, REPEAT ;
: M-ALIGN (: -- ) BEGIN M-HERE M-VADDR 7 AND 0<> WHILE 0 M-C, REPEAT ;

: LIVE-C-HERE  (: -- a:addr ) JIT-DP @ ;
: LIVE-C-ALLOT (: n:int -- )  JIT-DP +! ;
: LIVE-C-C,    (: c:int -- )  JIT-DP @ C! 1 JIT-DP +! ;
: LIVE-C-VADDR (: rw:addr -- rx:addr ) JIT-RW-BASE @ - JIT-RX-BASE @ + ;

: LIVE-D-HERE  (: -- a:addr ) DP @ ;
: LIVE-D-ALLOT (: n:int -- )  DP +! ;
: LIVE-D-C,    (: c:int -- )  DP @ C! 1 DP +! ;
: LIVE-ID      (: 'a -- 'a )  ;

: LIVE-M-HERE  (: -- a:addr ) META-DP @ ;
: LIVE-M-ALLOT (: n:int -- )  META-DP +! ;
: LIVE-M-C,    (: c:int -- )  META-DP @ C! 1 META-DP +! ;

: LIVE-ANY-V>H (: va:addr -- ha:addr )
  DUP JIT-RX-BASE @ >= OVER JIT-RX-BASE @ JIT-SIZE + < AND IF
    JIT-RX-BASE @ - JIT-RW-BASE @ +
  THEN ;

: SOURCE (: -- a:addr u:int ) SRC-ADDR @ SRC-LEN @ ;

\ Each INCLUDED frame owns a read-ahead page and a separate line buffer.
\ Keep READ-LINE unbuffered for the terminal and arbitrary file handles.
VARIABLE SOURCE-PAGE
VARIABLE SOURCE-POS
VARIABLE SOURCE-END
: SOURCE-LINE (: line:addr -- n:int flag:bool )
  >R 0
  BEGIN DUP 4095 < WHILE
    SOURCE-POS @ SOURCE-END @ = IF
      SOURCE-PAGE @ 8192 CUR-FD @ READ-FILE 0<> IF
        ." Source read failed" CR ABORT
      THEN
      DUP 0= IF DROP R> DROP DUP 0<> EXIT THEN
      SOURCE-END ! 0 SOURCE-POS !
    THEN
    SOURCE-PAGE @ SOURCE-POS @ + C@ 1 SOURCE-POS +!
    DUP 10 = IF DROP R> DROP TRUE EXIT THEN
    OVER R@ + C! 1+
  REPEAT R> DROP TRUE ;

: REFILL (: -- flag:bool )
  SOURCE-PAGE @ IF
    SOURCE-PAGE @ 8192 + DUP SRC-ADDR ! SOURCE-LINE
  ELSE
    TIB DUP SRC-ADDR ! 4095 CUR-FD @ READ-LINE DROP
  THEN
  0= IF DROP FALSE EXIT THEN
  1 CUR-SRC-LINE +!
  #TIB ! #TIB @ SRC-LEN ! 0 >IN-VAR ! TRUE ;

: EXECUTE-PARSING (: a:addr u:int fn:any -- )
  SRC-ADDR @ >R SRC-LEN @ >R >IN-VAR @ >R
  -ROT SRC-LEN ! SRC-ADDR ! 0 >IN-VAR !
  EXECUTE
  R> >IN-VAR ! R> SRC-LEN ! R> SRC-ADDR ! ;

VARIABLE PARSE-DELIM
VARIABLE PARSE-START
VARIABLE PARSE-CNT

: PARSE (: delim:int -- a:addr u:int )
  PARSE-DELIM !
  SOURCE >IN-VAR @ /STRING
  OVER PARSE-START ! 0 PARSE-CNT !
  BEGIN DUP 0> WHILE
    OVER C@ PARSE-DELIM @ = IF
      2DROP PARSE-START @ PARSE-CNT @ DUP 1+ >IN-VAR +! EXIT
    THEN
    1 /STRING 1 PARSE-CNT +!
  REPEAT
  2DROP PARSE-START @ PARSE-CNT @ DUP >IN-VAR +! ;

: PARSE-NAME (: -- a:addr u:int )
  SOURCE >IN-VAR @ /STRING
  BEGIN DUP 0> WHILE OVER C@ 32 <= WHILE 1 /STRING 1 >IN-VAR +! REPEAT THEN
  OVER PARSE-START ! 0 PARSE-CNT !
  BEGIN DUP 0> WHILE OVER C@ 32 > WHILE
    1 /STRING 1 PARSE-CNT +! 1 >IN-VAR +!
  REPEAT THEN
  0> IF 1 >IN-VAR +! THEN DROP
  PARSE-START @ PARSE-CNT @ ;

CREATE NAME-INDEX 4 CELLS ALLOT

\ Search order (Forth-94 SEARCH, laid out as in OpenBIOS). A word-list id
\ (wid) is the address of a cell holding the list's newest header. FORTH's
\ wid is LATEST-VAR, which has the hash index NAME-INDEX; other word lists
\ are searched linearly. CONTEXT holds the search order, CONTEXT @ first.
VARIABLE CURRENT                  \ wid that receives new definitions
16 CONSTANT #VOCS
CREATE CONTEXT #VOCS CELLS ALLOT
VARIABLE #ORDER
VARIABLE LAST-HDR                 \ newest header in any word list

: FORTH-WORDLIST (: -- wid:addr ) LATEST-VAR ;

: WL-FIND-HDR (: a:addr u:int wid:addr -- hdr:addr | 0 )
  DUP LATEST-VAR = IF @ NAME-INDEX INDEX-FIND EXIT THEN
  @
  BEGIN ?DUP WHILE
    DUP HDR-FLAGS + @ FLG-SMUDGE AND 0= IF
      >R 2DUP R@ HDR-NAMEPTR + @ R@ HDR-NLEN + @ ISTR= IF 2DROP R> EXIT THEN
      R>
    THEN
    HDR-LINK + @
  REPEAT 2DROP 0 ;

\ The kernel's own words, found whatever the search order.
: SYS-FIND-HDR (: a:addr u:int -- hdr:addr | 0 ) LATEST-VAR WL-FIND-HDR ;

: FIND-HDR (: a:addr u:int -- hdr:addr | 0 )
  #ORDER @ 0 ?DO
    2DUP I CELLS CONTEXT + @ WL-FIND-HDR ?DUP IF NIP NIP UNLOOP EXIT THEN
  LOOP 2DROP 0 ;

: FIND-WORDLIST ( a u wid -- xt true | a u false )
  >R 2DUP R> WL-FIND-HDR ?DUP IF NIP NIP HDR-XT + @ TRUE ELSE FALSE THEN ;

: WORDLIST (: -- wid:addr )
  ALIGN HERE 0 , VOC-LINK @ , DUP VOC-LINK ! ;

\ The ends of the regions for data, meta and code. 0: not known, no check.
VARIABLE D-END
VARIABLE M-END
VARIABLE C-END

\ Keep some room, for one more definition and for strings behind HERE.
: ROOM? (: a:addr end:addr -- flag:bool )
  DUP 0= IF 2DROP TRUE EXIT THEN SMALL-MODE @ IF $2000 ELSE $4000 THEN - U< ;

: CHECK-ROOM (: -- )
  HERE D-END @ ROOM?  META-DP @ M-END @ ROOM? AND  JIT-DP @ C-END @ ROOM? AND
  0= IF -8 THROW THEN ;

: MK-HDR (: a:addr u:int flags:int -- hdr:addr )
  CHECK-ROOM
  ALIGN HERE >R
  CURRENT @ @ , , 0 , 0 , 0 , 0 , 0 , 0 ,
  DUP ,
  M-ALIGN M-HERE M-VADDR >R
  DUP >R M-HERE SWAP CMOVE R> M-ALLOT M-ALIGN
  R> ,
  0 ,
  R@ CURRENT @ !
  R@ LAST-HDR !
  CURRENT @ LATEST-VAR = IF R@ NAME-INDEX INDEX-ADD THEN
  R> ;

: IMMEDIATE (: -- )
  LAST-HDR @ HDR-FLAGS + DUP @ FLG-IMMED OR SWAP ! ;

: EMIT-IR (: arg2:any arg1:any op:int -- )
  CUR-IRLEN @ 1+ CUR-IR-ENSURE
  CUR-IRLEN @ IR-SIZE * CUR-IR-BUF @ + >R
  R@ IR-OP + ! R@ IR-ARG1 + ! R@ IR-ARG2 + !
  CUR-SRC-FILE @ 20 LSHIFT CUR-SRC-LINE @ $FFFFF AND OR R> IR-LOC + !
  1 CUR-IRLEN +! ;

: EMIT-IR-CALL (: hdr:addr -- )
  DUP CUR-HDR @ = IF 0 SWAP OP-RECURSE EMIT-IR ELSE 0 SWAP OP-CALL EMIT-IR THEN ;

\ The word being compiled has no XT yet
: COMPILE, (: fn:xt -- )
  DUP 0= IF DROP FE-DO-RECURSE EXIT THEN
  DUP XT>HDR ?DUP IF NIP EMIT-IR-CALL EXIT THEN
  0 SWAP OP-LIT EMIT-IR
  S" EXECUTE" SYS-FIND-HDR EMIT-IR-CALL ;

: ' (: -- fn:xt )
  PARSE-NAME FIND-HDR ?DUP 0= IF ." Word not found" CR ABORT THEN
  HDR-XT + @ ;

: ['] (: -- ) FE-DO-BTICK ; IMMEDIATE

: [CHAR] (: -- ) FE-DO-BCHAR ; IMMEDIATE

: CHAR (: -- c:int )
  PARSE-NAME 0= IF DROP 0 EXIT THEN C@ ;

\ ANS WORD: skip leading delimiters (any whitespace for BL), parse up to
\ the delimiter, return a counted string in a transient buffer.
CREATE WORD-BUF 258 ALLOT
VARIABLE WORD-DELIM
: WORD-SKIP? (: c:int -- flag:bool )
  DUP WORD-DELIM @ = SWAP 32 <= WORD-DELIM @ 32 = AND OR ;
: WORD (: delim:int -- a:addr )
  WORD-DELIM !
  SOURCE >IN-VAR @ /STRING
  BEGIN DUP 0> WHILE OVER C@ WORD-SKIP? WHILE 1 /STRING 1 >IN-VAR +! REPEAT THEN
  2DROP WORD-DELIM @ PARSE
  255 MIN DUP WORD-BUF C! WORD-BUF 1+ SWAP CMOVE WORD-BUF ;

\ ANS FIND: ( c-addr -- c-addr 0 | xt 1 | xt -1 ), 1 for immediate words
: FIND (: a:addr -- x:any flag:int )
  DUP COUNT FIND-HDR ?DUP 0= IF 0 EXIT THEN
  NIP DUP HDR-XT + @ SWAP HDR-FLAGS + @ FLG-IMMED AND 0<> IF 1 ELSE -1 THEN ;

: KC-NO-FILE       (: a:addr u:int -- id:int ) 2DROP 0 ;
: KC-NO-TARGET     (: aa:addr au:int oa:addr ou:int -- ) 2DROP 2DROP ." Error: --arch/--os not available (no cross-compiler in this image)" CR ABORT ;
: KC-NO-COMP       (: sa:addr su:int ea:addr eu:int oa:addr ou:int -- ) 2DROP 2DROP 2DROP ." Error: -o not available (no cross-compiler in this image)" CR ABORT ;
: KC-NO-BUILD      (: oa:addr ou:int -- ) 2DROP ." Error: BUILD-SELF not available" CR ABORT ;
: KC-NO-SPEC       (: spec:addr -- kind:int va:any u:int ) DROP 10 PARSE 2DROP 0 0 0 ;
\ Without types.fs a (: ... ) signature is skipped like PARSE-TYPE-SIG reads it.
: KC-NO-TYPE       (: -- sig:any )
  BEGIN PARSE-NAME DUP 0= IF 2DROP REFILL 0= ELSE S" )" STR= THEN UNTIL 0 ;
: KC-JIT-NOOP      (: rx:addr len:int -- ) 2DROP ;

DEFER HOOK-PARSE-TYPE  (: -- sig:addr )
DEFER HOOK-PARSE-SPEC  (: spec:addr -- kind:int va:addr u:int )
DEFER HOOK-TYPE-CHECK  (: ir:addr len:int hdr:addr -- )
DEFER HOOK-COMPILE-IR  (: ir:addr len:int hdr:addr -- fn:xt clen:int )
DEFER HOOK-EMIT-DEFER  (: body:addr -- fn:xt )
DEFER HOOK-EMIT-CONST  (: val:any -- fn:xt )
DEFER HOOK-EMIT-CREATE (: body:addr -- fn:xt )
DEFER HOOK-EMIT-VALUE  (: body:addr -- fn:xt )
DEFER HOOK-EMIT-DOES   (: body:addr does-xt:xt -- fn:xt )
DEFER HOOK-SEE-TYPE    (: sig:addr -- )
DEFER HOOK-SEE-SPEC    (: spec:addr -- )
DEFER HOOK-WHY3        (: latest:addr out-a:addr out-u:int -- )
DEFER HOOK-ARCH-NAME   (: -- a:addr u:int )
DEFER HOOK-OS-NAME     (: -- a:addr u:int )
DEFER HOOK-INIT-BACKEND (: -- )
DEFER HOOK-INIT-DOTS   (: type-hdr:addr -- )
DEFER HOOK-SET-STRIP   (: flag:int -- )
DEFER HOOK-SET-FULL    (: flag:int -- )
DEFER HOOK-SET-SAFE    (: flag:int -- )
DEFER HOOK-SET-PIE     (: flag:int -- )
DEFER HOOK-INTERN-FILE (: a:addr u:int -- id:int )
DEFER HOOK-SET-TARGET  (: aa:addr au:int oa:addr ou:int -- )
DEFER HOOK-TARGET-COMP (: sa:addr su:int ea:addr eu:int oa:addr ou:int -- )
DEFER HOOK-BUILD-SELF  (: oa:addr ou:int -- )
DEFER HOOK-SET-STRICT  (: flag:int -- )
DEFER HOOK-PROVE-WHY3  (: latest:addr -- )
DEFER HOOK-DEF-TYPE    (: -- )
DEFER HOOK-DEF-MULTI   (: -- )
DEFER HOOK-JIT-FLUSH   (: rx:addr len:int -- )
DEFER HOOK-JIT-PROTECT (: exec?:int -- )
DEFER HOOK-SET-NOVERIFY (: flag:int -- )
DEFER HOOK-SET-FW       (: flag:int -- )
DEFER HOOK-SET-NATIVE   (: flag:int -- )
DEFER HOOK-SET-NOPOSIX  (: flag:int -- )
DEFER HOOK-SET-PROFILE  (: a:addr u:int -- )
DEFER HOOK-SET-INLINE   (: tiers:int -- )
DEFER HOOK-SET-SMALL    (: flag:int -- )
DEFER HOOK-PRINT-ARCHS  (: -- )
DEFER HOOK-PRINT-OSES   (: -- )

: KC-JIT-FLUSH-FROM (: rw-start:addr -- )
  B-HERE OVER - DUP 0> IF
    SWAP B-VADDR SWAP HOOK-JIT-FLUSH
  ELSE 2DROP THEN ;

: : (: -- )
  PARSE-NAME FLG-SMUDGE MK-HDR CUR-HDR !
  0 CUR-IRLEN !
  1 STATE ! ;

: ; (: -- )
  CUR-IR CUR-IRLEN @ CUR-HDR @ HOOK-TYPE-CHECK
  M-ALIGN M-HERE M-VADDR >R
  CUR-IR CUR-IRLEN @ R@ M-HERE IR-PACK M-ALLOT M-ALIGN
  R> CUR-HDR @ HDR-IR + !
  CUR-IRLEN @ CUR-HDR @ HDR-IRLEN + !
  0 HOOK-JIT-PROTECT
  B-HERE >R
  CUR-IR CUR-IRLEN @ CUR-HDR @ HOOK-COMPILE-IR
  R> KC-JIT-FLUSH-FROM
  1 HOOK-JIT-PROTECT
  CUR-HDR @ HDR-CLEN + !
  CUR-HDR @ HDR-XT + !
  CUR-HDR @ HDR-FLAGS + DUP @ FLG-SMUDGE INVERT AND SWAP !
  0 CUR-HDR !
  0 STATE ! ; IMMEDIATE

: RECURSE (: -- ) FE-DO-RECURSE ; IMMEDIATE
: EXIT    (: -- ) 0 0 OP-EXIT EMIT-IR ; IMMEDIATE

: (: (: -- ) FE-DO-TYPE-SIG ; IMMEDIATE

: KC-ALLOC-SPEC (: -- spec:addr )
  M-ALIGN M-HERE M-VADDR DUP 4 CELLS M-ALLOT B-V>H 4 CELLS ERASE ;

: --# (: -- ) FE-DO-SPARK ; IMMEDIATE

: IF     (: -- ) 0 0 OP-IF     EMIT-IR ; IMMEDIATE
: ELSE   (: -- ) 0 0 OP-ELSE   EMIT-IR ; IMMEDIATE
: THEN   (: -- ) 0 0 OP-THEN   EMIT-IR ; IMMEDIATE
: BEGIN  (: -- ) 0 0 OP-BEGIN  EMIT-IR ; IMMEDIATE
: WHILE  (: -- ) 0 0 OP-WHILE  EMIT-IR ; IMMEDIATE
: REPEAT (: -- ) 0 0 OP-REPEAT EMIT-IR ; IMMEDIATE
: UNTIL  (: -- ) 0 0 OP-UNTIL  EMIT-IR ; IMMEDIATE
: AGAIN  (: -- ) 0 0 OP-AGAIN  EMIT-IR ; IMMEDIATE
: DO     (: -- ) 0 0 OP-DO     EMIT-IR ; IMMEDIATE
: ?DO    (: -- ) 0 0 OP-QDO    EMIT-IR ; IMMEDIATE
: LOOP   (: -- ) 0 0 OP-LOOP   EMIT-IR ; IMMEDIATE
: +LOOP  (: -- ) 0 0 OP-PLOOP  EMIT-IR ; IMMEDIATE
: LEAVE  (: -- ) 0 0 OP-LEAVE  EMIT-IR ; IMMEDIATE

: CASE    (: -- ) FE-CASE ; IMMEDIATE
: OF      (: -- ) FE-OF ; IMMEDIATE
: ENDOF   (: -- ) FE-ENDOF ; IMMEDIATE
: ENDCASE (: -- ) FE-ENDCASE ; IMMEDIATE

: \ (: -- ) 10 PARSE 2DROP ; IMMEDIATE
: ( (: -- ) [CHAR] ) PARSE 2DROP ; IMMEDIATE

: LITERAL (: x:any -- )
  0 SWAP OP-LIT EMIT-IR ; IMMEDIATE

CREATE STR-SCRATCH 4096 ALLOT
VARIABLE STR-TOGGLE

: KC-EMIT-STR-OP (: a:addr u:int op:int -- )
  >R
  ALIGN HERE >R DUP >R
  HERE SWAP CMOVE R@ ALLOT ALIGN
  R> R> R> EMIT-IR ;

: SLITERAL (: a:addr u:int -- )
  OP-SLIT KC-EMIT-STR-OP ; IMMEDIATE

: S" ( -- a u )
  [CHAR] " PARSE
  STATE @ 0<> IF
    OP-SLIT KC-EMIT-STR-OP
  ELSE
    255 MIN
    STR-TOGGLE @ 256 * STR-SCRATCH +
    DUP >R SWAP DUP >R CMOVE
    STR-TOGGLE @ 1+ 15 AND STR-TOGGLE !
    R> R> SWAP
  THEN ; IMMEDIATE

: ." (: -- )
  [CHAR] " PARSE
  STATE @ 0<> IF
    OP-DOTS KC-EMIT-STR-OP
  ELSE
    TYPE
  THEN ; IMMEDIATE

: ABORT" ( flag -- )
  [CHAR] " PARSE
  STATE @ 0<> IF
    OP-SLIT KC-EMIT-STR-OP
    S" (ABORT-Q)" SYS-FIND-HDR EMIT-IR-CALL
  ELSE
    ROT 0<> IF TYPE CR -2 THROW ELSE 2DROP THEN
  THEN ; IMMEDIATE

: POSTPONE (: -- ) FE-DO-POSTPONE ; IMMEDIATE

: CREATE (: -- )
  PARSE-NAME FLG-CREATE MK-HDR >R
  ALIGN HERE DUP R@ HDR-BODY + !
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-CREATE
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  0 R> HDR-CLEN + ! ;

: (DOES>) (: does-xt:xt -- )
  LAST-HDR @ >R
  R@ HDR-BODY + @ SWAP
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-DOES
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  R@ HDR-FLAGS + DUP @ FLG-DOES OR SWAP !
  R> DROP ;

: DOES> (: -- ) FE-DO-DOES ; IMMEDIATE

: VARIABLE  (: -- ) CREATE 0 , ;
: 2VARIABLE (: -- ) CREATE 0 , 0 , ;

: CONSTANT (: x:any -- )
  PARSE-NAME FLG-CONST MK-HDR >R
  0 HOOK-JIT-PROTECT B-HERE >R
  DUP HOOK-EMIT-CONST
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  R> HDR-IR + ! ;

: 2CONSTANT ( x1 x2 -- )
  CREATE , , DOES> 2@ ;

: VALUE (: x:any -- )
  PARSE-NAME 0 MK-HDR >R
  ALIGN HERE DUP R@ HDR-BODY + !
  SWAP ,
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-VALUE
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R> HDR-XT + ! ;

: TO ( x -- ) FE-DO-SETVAL ; IMMEDIATE

: DEFER (: -- )
  PARSE-NAME FLG-DEFER MK-HDR >R
  ALIGN HERE DUP R@ HDR-BODY + !
  0 ,
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-DEFER
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R> HDR-XT + ! ;

VARIABLE KDN-HDR
: KC-DEF-NOOP-WORD (: na:addr nu:int sig:addr -- )
  >R 0 MK-HDR KDN-HDR !
  R> KDN-HDR @ HDR-TYPE + !
  0 KDN-HDR @ HDR-IR + !
  0 KDN-HDR @ HDR-IRLEN + !
  0 HOOK-JIT-PROTECT B-HERE >R
  CUR-IR 0 KDN-HDR @ HOOK-COMPILE-IR
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  KDN-HDR @ HDR-CLEN + !
  KDN-HDR @ HDR-XT + ! ;

: TYPE:       (: -- ) HOOK-DEF-TYPE ;
: MULTI-TYPE: (: -- ) HOOK-DEF-MULTI ;

: IS ( xt -- ) FE-DO-SETVAL ; IMMEDIATE

VARIABLE SEE-HDR
VARIABLE SEE-IND
: SEE-HEX (: u:int -- ) BASE-VAR @ SWAP HEX U. BASE-VAR ! ;
: SEE-NL (: -- ) CR SEE-IND @ 2* SPACES ;

: SEE (: -- )
  PARSE-NAME FIND-HDR ?DUP 0= IF ." Word not found" CR EXIT THEN
  SEE-HDR !
  SEE-HDR @ HDR-FLAGS + @ FLG-PRIM AND 0<> IF
    ." PRIMITIVE " SEE-HDR @ HDR-NAMEPTR + @ SEE-HDR @ HDR-NLEN + @ TYPE
    ."  (native " HOOK-ARCH-NAME TYPE ."  at $" SEE-HDR @ HDR-XT + @ SEE-HEX ." )" CR
    EXIT
  THEN
  ." : " SEE-HDR @ HDR-NAMEPTR + @ SEE-HDR @ HDR-NLEN + @ TYPE SPACE
  SEE-HDR @ HDR-TYPE + @ ?DUP IF HOOK-SEE-TYPE THEN
  CR
  SEE-HDR @ HDR-SPEC + @ ?DUP IF HOOK-SEE-SPEC THEN
  1 SEE-IND !
  SEE-NL
  SEE-HDR @ 1 IR-READ
  SEE-HDR @ HDR-IRLEN + @
  OVER 0= OVER 0<> AND IF DROP 0 ." \ not kept " THEN
  0 ?DO
    DUP I IR-SIZE * + >R
    R@ IR-OP + @
    CASE
      OP-LIT     OF R@ IR-ARG1 + @ . ENDOF
      OP-CALL    OF R@ IR-ARG1 + @ DUP HDR-NAMEPTR + @ SWAP HDR-NLEN + @ TYPE SPACE ENDOF
      OP-SLIT    OF [CHAR] S EMIT [CHAR] " EMIT SPACE
                    R@ IR-ARG1 + @ R@ IR-ARG2 + @ TYPE [CHAR] " EMIT SPACE ENDOF
      OP-DOTS    OF [CHAR] . EMIT [CHAR] " EMIT SPACE
                    R@ IR-ARG1 + @ R@ IR-ARG2 + @ TYPE [CHAR] " EMIT SPACE ENDOF
      OP-IF      OF ." if" 1 SEE-IND +! SEE-NL ENDOF
      OP-ELSE    OF -1 SEE-IND +! SEE-NL ." else" 1 SEE-IND +! SEE-NL ENDOF
      OP-THEN    OF -1 SEE-IND +! SEE-NL ." then " ENDOF
      OP-BEGIN   OF ." begin" 1 SEE-IND +! SEE-NL ENDOF
      OP-WHILE   OF ." while " ENDOF
      OP-REPEAT  OF -1 SEE-IND +! SEE-NL ." repeat " ENDOF
      OP-UNTIL   OF -1 SEE-IND +! SEE-NL ." until " ENDOF
      OP-AGAIN   OF -1 SEE-IND +! SEE-NL ." again " ENDOF
      OP-DO      OF ." do" 1 SEE-IND +! SEE-NL ENDOF
      OP-QDO     OF ." ?do" 1 SEE-IND +! SEE-NL ENDOF
      OP-LOOP    OF -1 SEE-IND +! SEE-NL ." loop " ENDOF
      OP-PLOOP   OF -1 SEE-IND +! SEE-NL ." +loop " ENDOF
      OP-LEAVE   OF ." leave " ENDOF
      OP-EXIT    OF ." exit " ENDOF
      OP-RECURSE OF ." recurse " ENDOF
      OP-ASSERT  OF ." --# assert " R@ IR-ARG1 + @ R@ IR-ARG2 + @ TYPE SEE-NL ENDOF
      OP-INV     OF ." --# invariant " R@ IR-ARG1 + @ R@ IR-ARG2 + @ TYPE SEE-NL ENDOF
      OP-VAR     OF ." --# variant " R@ IR-ARG1 + @ R@ IR-ARG2 + @ TYPE SEE-NL ENDOF
      OP-DOES    OF ." does> " ENDOF
    ENDCASE
    R> DROP
  LOOP DROP
  ." ;" CR
  ." \ Native " HOOK-ARCH-NAME TYPE ."  code at $" SEE-HDR @ HDR-XT + @ SEE-HEX
  ." (" SEE-HDR @ HDR-CLEN + @ . ." bytes, IR ops: " SEE-HDR @ HDR-IRLEN + @ . ." )" CR ;

: GEN-WHY3 (: out-a:addr out-u:int -- )
  LATEST-VAR @ -ROT HOOK-WHY3 ;

: DIGIT? (: c:int base:int -- n:int true | false ) FE-DIGIT? ;
: PARSE-NUM (: a:addr u:int -- n:int true | false ) BASE-VAR @ FE-PARSE-NUM ;

: [DEFINED]   (: -- flag:bool ) PARSE-NAME FE-FIND-HDR 0<> ; IMMEDIATE
: [UNDEFINED] (: -- flag:bool ) PARSE-NAME FE-FIND-HDR 0= ; IMMEDIATE
: [ELSE] (: -- ) FALSE FE-COND-SKIP ; IMMEDIATE
: [THEN] (: -- ) ; IMMEDIATE
: [IF]   (: flag:any -- ) 0= IF TRUE FE-COND-SKIP THEN ; IMMEDIATE

: [ (: -- ) 0 STATE ! ; IMMEDIATE
: ] (: -- ) 1 STATE ! ;

VARIABLE UNKNOWN-WORDS                  \ how many INTERPRET has complained about

: INTERPRET ( -- )
  BEGIN
    PARSE-NAME DUP 0> WHILE
    2DUP FIND-HDR ?DUP IF
      NIP NIP
      DUP HDR-FLAGS + @ FLG-IMMED AND 0<> STATE @ 0= OR IF
        HDR-XT + @ EXECUTE
      ELSE
        EMIT-IR-CALL
      THEN
    ELSE
      2DUP PARSE-NUM IF
        NIP NIP
        STATE @ 0<> IF 0 SWAP OP-LIT EMIT-IR THEN
      ELSE
        ." Unknown word: " TYPE CR
        1 UNKNOWN-WORDS +!
        0 STATE ! EXIT
      THEN
    THEN
  REPEAT 2DROP ;

: EVALUATE (: a:addr u:int -- )
  ['] INTERPRET EXECUTE-PARSING ;

: INCLUDED (: a:addr u:int -- )
  2DUP R/O OPEN-FILE ?DUP IF ." Cannot open file" CR ABORT THEN
  CUR-FD @ >R SRC-ADDR @ >R SRC-LEN @ >R >IN-VAR @ >R
  CUR-SRC-FILE @ >R CUR-SRC-LINE @ >R
  SOURCE-PAGE @ >R SOURCE-POS @ >R SOURCE-END @ >R
  12288 ALLOCATE 0<> IF ." Source allocation failed" CR ABORT THEN
  SOURCE-PAGE ! 0 SOURCE-POS ! 0 SOURCE-END !
  CUR-FD !
  HOOK-INTERN-FILE CUR-SRC-FILE !
  0 CUR-SRC-LINE !
  BEGIN REFILL WHILE INTERPRET REPEAT
  CUR-FD @ CLOSE-FILE DROP
  SOURCE-PAGE @ FREE DROP
  R> SOURCE-END ! R> SOURCE-POS ! R> SOURCE-PAGE !
  R> CUR-SRC-LINE ! R> CUR-SRC-FILE !
  R> >IN-VAR ! R> SRC-LEN ! R> SRC-ADDR ! R> CUR-FD ! ;

: INCLUDE (: -- ) PARSE-NAME INCLUDED ;

\ Lists the first word list in the search order.
: WORDS (: -- )
  #ORDER @ 0= IF CR EXIT THEN
  CONTEXT @ @ BEGIN ?DUP WHILE
    DUP HDR-NAMEPTR + @ OVER HDR-NLEN + @ TYPE SPACE
    HDR-LINK + @
  REPEAT CR ;

\ Drops from a word list every header at or above the marker's HERE.
: MK-PRUNE (: wid:addr here:addr -- )
  >R
  BEGIN DUP @ DUP 0<> SWAP R@ U< 0= AND WHILE
    DUP @ HDR-LINK + @ OVER !
  REPEAT DROP R> DROP ;

\ Restores HERE, the word lists (dropping those made since) and the search
\ order. Body: here meta-dp current #order context[#VOCS]
: MARKER (: -- )
  ALIGN #ORDER @ CURRENT @ META-DP @ HERE
  CREATE , , , ,
  CONTEXT HERE #VOCS CELLS CMOVE #VOCS CELLS ALLOT
  DOES>
    DUP @ DP !
    CELL+ DUP @ META-DP !
    CELL+ DUP @ CURRENT !
    CELL+ DUP @ #ORDER !
    CELL+ CONTEXT #VOCS CELLS CMOVE
    BEGIN VOC-LINK @ DUP 0<> SWAP HERE U< 0= AND WHILE
      VOC-LINK @ CELL+ @ VOC-LINK !
    REPEAT
    LATEST-VAR HERE MK-PRUNE
    VOC-LINK @ BEGIN ?DUP WHILE DUP HERE MK-PRUNE CELL+ @ REPEAT
    LATEST-VAR @ LAST-HDR !
    NAME-INDEX INDEX-RESET
    XT-CACHE-RESET ;

: ENVIRONMENT? ( a u -- false | i*x true )
  2DUP S" /COUNTED-STRING"    ISTR= IF 2DROP 255 TRUE EXIT THEN
  2DUP S" /HOLD"              ISTR= IF 2DROP 128 TRUE EXIT THEN
  2DUP S" /PAD"               ISTR= IF 2DROP 512 TRUE EXIT THEN
  2DUP S" ADDRESS-UNIT-BITS"  ISTR= IF 2DROP 8 TRUE EXIT THEN
  2DUP S" FLOORED"            ISTR= IF 2DROP FALSE TRUE EXIT THEN
  2DUP S" MAX-CHAR"           ISTR= IF 2DROP 255 TRUE EXIT THEN
  2DUP S" MAX-N"              ISTR= IF 2DROP -1 1 RSHIFT TRUE EXIT THEN
  2DUP S" MAX-U"              ISTR= IF 2DROP -1 TRUE EXIT THEN
  2DUP S" MAX-D"              ISTR= IF 2DROP -1 -1 1 RSHIFT TRUE EXIT THEN
  2DUP S" MAX-UD"             ISTR= IF 2DROP -1 -1 TRUE EXIT THEN
  2DUP S" RETURN-STACK-CELLS" ISTR= IF 2DROP 65536 TRUE EXIT THEN
  2DUP S" STACK-CELLS"        ISTR= IF 2DROP 65536 TRUE EXIT THEN
  2DUP S" CORE"               ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" CORE-EXT"           ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" EXCEPTION"          ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" EXCEPTION-EXT"      ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" FILE"               ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" MEMORY-ALLOC"       ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" TOOLS"              ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" TOOLS-EXT"          ISTR= IF 2DROP TRUE TRUE EXIT THEN
  2DUP S" VTF-ARCH"           ISTR= IF 2DROP HOOK-ARCH-NAME TRUE EXIT THEN
  2DUP S" VTF-OS"             ISTR= IF 2DROP HOOK-OS-NAME TRUE EXIT THEN
  2DROP FALSE ;

: QUIT (: -- )
  0 CUR-FD ! 0 STATE ! DECIMAL
  S" <stdin>" HOOK-INTERN-FILE CUR-SRC-FILE !
  0 CUR-SRC-LINE !
  ." VTForth (Verified & Typed Forth - " HOOK-ARCH-NAME TYPE ." /" HOOK-OS-NAME TYPE ." )" CR
  BEGIN
    ." ok> "
    REFILL WHILE
    INTERPRET
  REPEAT ;

: INIT-JIT-MEM (: -- )
  JIT-RW-BASE @ 0<> IF EXIT THEN
  JIT-RX-FIXED JIT-RX-BASE !
  JIT-SIZE JIT-RX-BASE @ OS-INIT-JIT
  JIT-RX-BASE !
  DUP JIT-RW-BASE !
  JIT-DP ! ;

: WIRE-LIVE-HOOKS (: -- )
  ['] LIVE-C-HERE     IS B-HERE
  ['] LIVE-C-ALLOT    IS B-ALLOT
  ['] LIVE-C-C,       IS B-C,
  ['] LIVE-C-VADDR    IS B-VADDR
  ['] LIVE-ANY-V>H    IS B-V>H
  ['] LIVE-D-HERE     IS D-HERE
  ['] LIVE-D-ALLOT    IS D-ALLOT
  ['] LIVE-D-C,       IS D-C,
  ['] LIVE-ID         IS D-VADDR
  ['] LIVE-M-HERE     IS M-HERE
  ['] LIVE-M-ALLOT    IS M-ALLOT
  ['] LIVE-M-C,       IS M-C,
  ['] LIVE-ID         IS M-VADDR
  ['] FIND-HDR        IS FE-FIND-HDR
  ['] SYS-FIND-HDR    IS FE-FIND-SYS
  ['] EMIT-IR         IS FE-EMIT-IR
  ['] LIVE-ID         IS FE-HDR-V>H
  ['] @               IS FE-T@
  ['] @               IS FE-TS@
  ['] !               IS FE-T!
  ['] FE-ID           IS FE-TFLD
  ['] IR-ID           IS IR-MAP-VA
  ['] IR-ID           IS IR-UNMAP-VA
  ['] IR-ID           IS IR-WRAP
  ['] CUR-HDR         IS FE-CUR-HDR
  ['] STATE           IS FE-STATE-VAR
  ['] LAST-HDR        IS FE-LATEST-VAR
  ['] REFILL          IS FE-REFILL?
  ['] KC-EMIT-STR-OP  IS FE-EMIT-STR
  ['] HOOK-PARSE-TYPE IS FE-PARSE-TYPE
  ['] HOOK-PARSE-SPEC IS FE-PARSE-SPEC
  ['] KC-ALLOC-SPEC   IS FE-ALLOC-SPEC
  ['] PARSE-NAME      IS FE-PARSE-NAME
  ['] PARSE           IS FE-PARSE ;

: WIRE-SYSTEM-HOOKS (: -- )
  INIT-JIT-MEM
  WIRE-LIVE-HOOKS
  0 NAME-INDEX 3 CELLS + !
  HOOK-INIT-BACKEND
  S" TYPE" SYS-FIND-HDR HOOK-INIT-DOTS ;

VARIABLE KRP-CAP   VARIABLE KRP-OUT   VARIABLE KRP-LEN
VARIABLE KRP-PID   VARIABLE KRP-RFD   VARIABLE KRP-WFD
: KC-UNLINK (: a:addr u:int -- ) OS-UNLINK ;
: KC-BOOT-LATEST (: -- addr ) INIT-LATEST-VAR @ ;

: KC-RUN-PIPE (: cmd:addr cu:int out:addr cap:int -- len:int status:int ) OS-RUN-PIPE ;

: PRINT-HELP (: -- )
  ." Usage: vtforth [options] [files...] [-e expr]" CR
  ." Options:" CR
  ."   -o <file>         Compile source file to native/WASI output" CR
  ."   --entry <word>    Entry word for -o output (default: MAIN)" CR
  ."   --arch <arch>     Target arch: " HOOK-PRINT-ARCHS CR
  ."   --os <os>         Target OS: " HOOK-PRINT-OSES CR
  ."   --strict-types    Require (: ... ) signatures on all definitions" CR
  ."   --verify          Generate VCs and run 'why3 prove -P z3'" CR
  ."   --no-verify       Omit Why3 verifier module from target builds" CR
  ."   --native-only     Omit foreign arch/C backends in --build-self" CR
  ."   --no-posix        Use freestanding no-POSIX OS stub in target builds" CR
  ."   --firmware        Emit coreboot SELF image + external .debug ELF" CR
  ."   --profile <name>  Modules for --build-self/--full: full (default) or" CR
  ."                     firmware (one backend, no cross/C/type/Why3 tools)" CR
  ."   --strip           Strip unused words, names, and debug sections" CR
  ."   --release         Alias for --strip" CR
  ."   --full            Include full compiler/REPL inside compiled binary" CR
  ."   --safe-runtime    Emit runtime null-pointer and div-by-zero checks" CR
  ."   --pie             Emit position-independent (ASLR/PIE) executable" CR
  ."   --inline <0-3>    Primitive bodies inlined on call-only backends:" CR
  ."                     0 none, 1 short, 2 up to 3 instructions, 3 all" CR
  ."   --small           Small code and a small memory layout" CR
  ."   --build-self      Cross-compile the full VTForth system to -o <file>" CR
  ."   -e <expr>         Evaluate Forth expression" CR
  ."   -h, --help        Show this help message" CR ;

VARIABLE CLI-HAS-ARCH   VARIABLE CLI-ARCH-A   VARIABLE CLI-ARCH-U
VARIABLE CLI-HAS-OS     VARIABLE CLI-OS-A     VARIABLE CLI-OS-U
VARIABLE CLI-HAS-OUT    VARIABLE CLI-OUT-A    VARIABLE CLI-OUT-U
VARIABLE CLI-HAS-ENTRY  VARIABLE CLI-ENTRY-A  VARIABLE CLI-ENTRY-U
VARIABLE CLI-HAS-SRC    VARIABLE CLI-SRC-A    VARIABLE CLI-SRC-U
VARIABLE CLI-VERIFY     VARIABLE CLI-WORK     VARIABLE CLI-BUILD-SELF
VARIABLE CLI-ARG-IDX

: DEFAULT-OS-FOR (: aa:addr au:int -- oa:addr ou:int )
  2DUP S" z80"    ISTR= IF 2DROP S" cpm"  EXIT THEN
  2DUP S" wasm32" ISTR= IF 2DROP S" wasi" EXIT THEN
  2DROP S" linux" ;

: DEFAULT-ARCH-FOR (: oa:addr ou:int -- aa:addr au:int )
  2DUP S" macos"   ISTR= IF 2DROP S" aarch64" EXIT THEN
  2DUP S" amigaos" ISTR= IF 2DROP S" m68k"    EXIT THEN
  2DUP S" cpm"     ISTR= IF 2DROP S" z80"     EXIT THEN
  2DUP S" wasi"    ISTR= IF 2DROP S" wasm32"  EXIT THEN
  2DROP HOOK-ARCH-NAME ;

: MAIN (: -- )
  INIT-HERE-VAR @ DP !
  INIT-META-HERE-VAR @ META-DP !
  INIT-LATEST-VAR @ LATEST-VAR !
  LATEST-VAR CURRENT ! LATEST-VAR CONTEXT ! 1 #ORDER !
  0 VOC-LINK ! LATEST-VAR @ LAST-HDR !
  10 BASE-VAR ! 0 STATE ! 0 CUR-FD !
  0 CLI-HAS-ARCH ! 0 CLI-HAS-OS ! 0 CLI-HAS-OUT ! 0 CLI-HAS-ENTRY !
  0 CLI-HAS-SRC ! 0 CLI-VERIFY ! 0 CLI-WORK ! 0 CLI-BUILD-SELF !
  WIRE-SYSTEM-HOOKS
  ARGC@ 1 <= IF QUIT EXIT THEN

  \ Pass 1: parse flags, target settings, -o/--entry/src, and --help
  1 BEGIN DUP ARGC@ < WHILE
    DUP CELLS ARGV@ + @ ZLEN
    2DUP S" --help" ISTR= >R 2DUP S" -h" ISTR= R> OR IF
      2DROP DROP PRINT-HELP BYE EXIT
    ELSE 2DUP S" --strip" ISTR= >R 2DUP S" --release" ISTR= R> OR IF
      2DROP 1 HOOK-SET-STRIP
    ELSE 2DUP S" --full" ISTR= IF
      2DROP 1 HOOK-SET-FULL
    ELSE 2DUP S" --safe-runtime" ISTR= IF
      2DROP 1 HOOK-SET-SAFE
    ELSE 2DUP S" --pie" ISTR= IF
      2DROP 1 HOOK-SET-PIE
    ELSE 2DUP S" --build-self" ISTR= IF
      2DROP 1 CLI-BUILD-SELF ! 1 CLI-WORK !
    ELSE 2DUP S" --strict-types" ISTR= IF
      2DROP 1 HOOK-SET-STRICT
    ELSE 2DUP S" --verify" ISTR= IF
      2DROP 1 CLI-VERIFY ! 1 CLI-WORK !
    ELSE 2DUP S" --no-verify" ISTR= IF
      2DROP 1 HOOK-SET-NOVERIFY
    ELSE 2DUP S" --native-only" ISTR= IF
      2DROP 1 HOOK-SET-NATIVE
    ELSE 2DUP S" --no-posix" ISTR= IF
      2DROP 1 HOOK-SET-NOPOSIX
    ELSE 2DUP S" --firmware" ISTR= IF
      2DROP 1 HOOK-SET-FW
    ELSE 2DUP S" --profile" ISTR= IF
      2DROP 1+ DUP ARGC@ >= IF DROP ." Error: --profile requires argument" CR ABORT THEN
      DUP CELLS ARGV@ + @ ZLEN HOOK-SET-PROFILE
    ELSE 2DUP S" --small" ISTR= IF
      2DROP 1 HOOK-SET-SMALL
    ELSE 2DUP S" --inline" ISTR= IF
      2DROP 1+ DUP ARGC@ >= IF DROP ." Error: --inline requires 0, 1, 2 or 3" CR ABORT THEN
      DUP CELLS ARGV@ + @ ZLEN 1 <> IF DROP ." Error: --inline requires 0, 1, 2 or 3" CR ABORT THEN
      C@ [CHAR] 0 - DUP 4 U< 0= IF DROP ." Error: --inline requires 0, 1, 2 or 3" CR ABORT THEN
      HOOK-SET-INLINE
    ELSE 2DUP S" --arch" ISTR= IF
      2DROP 1+ DUP ARGC@ >= IF DROP ." Error: --arch requires argument" CR ABORT THEN
      DUP CELLS ARGV@ + @ ZLEN CLI-ARCH-U ! CLI-ARCH-A ! 1 CLI-HAS-ARCH !
    ELSE 2DUP S" --os" ISTR= IF
      2DROP 1+ DUP ARGC@ >= IF DROP ." Error: --os requires argument" CR ABORT THEN
      DUP CELLS ARGV@ + @ ZLEN CLI-OS-U ! CLI-OS-A ! 1 CLI-HAS-OS !
    ELSE 2DUP S" -o" ISTR= IF
      2DROP 1+ DUP ARGC@ >= IF DROP ." Error: -o requires output filename" CR ABORT THEN
      DUP CELLS ARGV@ + @ ZLEN CLI-OUT-U ! CLI-OUT-A ! 1 CLI-HAS-OUT ! 1 CLI-WORK !
    ELSE 2DUP S" --entry" ISTR= IF
      2DROP 1+ DUP ARGC@ >= IF DROP ." Error: --entry requires word name" CR ABORT THEN
      DUP CELLS ARGV@ + @ ZLEN CLI-ENTRY-U ! CLI-ENTRY-A ! 1 CLI-HAS-ENTRY !
    ELSE 2DUP S" -e" ISTR= IF
      2DROP 1+ 1 CLI-WORK !
    ELSE
      CLI-SRC-U ! CLI-SRC-A ! 1 CLI-HAS-SRC ! 1 CLI-WORK !
    THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN THEN
    1+
  REPEAT DROP

  \ Apply --arch / --os selection if requested
  CLI-HAS-ARCH @ 0<> CLI-HAS-OS @ 0<> OR IF
    CLI-HAS-ARCH @ 0= IF
      CLI-OS-A @ CLI-OS-U @ DEFAULT-ARCH-FOR CLI-ARCH-U ! CLI-ARCH-A !
    THEN
    CLI-HAS-OS @ 0= IF
      CLI-ARCH-A @ CLI-ARCH-U @ DEFAULT-OS-FOR CLI-OS-U ! CLI-OS-A !
    THEN
    CLI-ARCH-A @ CLI-ARCH-U @ CLI-OS-A @ CLI-OS-U @ HOOK-SET-TARGET
  THEN

  CLI-WORK @ 0= IF QUIT EXIT THEN

  \ Cross-target full system build (--build-self -o <file>)
  CLI-BUILD-SELF @ 0<> IF
    CLI-HAS-OUT @ 0= IF ." Error: --build-self requires -o <file>" CR ABORT THEN
    CLI-OUT-A @ CLI-OUT-U @ HOOK-BUILD-SELF EXIT
  THEN

  \ AOT compile mode (-o <file>)
  CLI-HAS-OUT @ 0<> IF
    CLI-HAS-SRC @ 0= IF ." Error: -o requires an input .fs source file" CR ABORT THEN
    CLI-HAS-ENTRY @ 0= IF S" MAIN" CLI-ENTRY-U ! CLI-ENTRY-A ! THEN
    CLI-VERIFY @ 0<> IF
      CLI-SRC-A @ CLI-SRC-U @ INCLUDED
      LATEST-VAR @ HOOK-PROVE-WHY3
    THEN
    CLI-SRC-A @ CLI-SRC-U @
    CLI-ENTRY-A @ CLI-ENTRY-U @
    CLI-OUT-A @ CLI-OUT-U @
    HOOK-TARGET-COMP EXIT
  THEN

  \ Pass 2: execute files and -e expressions in command-line order.
  \ The index lives in a variable so user code starts with an empty stack.
  1 CLI-ARG-IDX !
  BEGIN CLI-ARG-IDX @ ARGC@ < WHILE
    CLI-ARG-IDX @ CELLS ARGV@ + @ ZLEN
    2DUP S" --strip"        ISTR= >R
    2DUP S" --release"      ISTR= >R
    2DUP S" --full"         ISTR= >R
    2DUP S" --safe-runtime" ISTR= >R
    2DUP S" --pie"          ISTR= >R
    2DUP S" --strict-types" ISTR= >R
    2DUP S" --verify"       ISTR= >R
    2DUP S" --no-verify"    ISTR= >R
    2DUP S" --native-only"  ISTR= >R
    2DUP S" --no-posix"     ISTR= >R
    2DUP S" --small"        ISTR= >R
    2DUP S" --firmware"     ISTR= R> R> R> R> R> R> R> R> R> R> R> OR OR OR OR OR OR OR OR OR OR OR IF
      2DROP
    ELSE 2DUP S" --arch" ISTR= >R 2DUP S" --os" ISTR= >R 2DUP S" --entry" ISTR= >R
         2DUP S" --profile" ISTR= >R 2DUP S" --inline" ISTR= R> R> R> R> OR OR OR OR IF
      2DROP 1 CLI-ARG-IDX +!
    ELSE 2DUP S" -e" ISTR= IF
      2DROP 1 CLI-ARG-IDX +! CLI-ARG-IDX @ ARGC@ < IF
        S" <eval>" HOOK-INTERN-FILE CUR-SRC-FILE ! 1 CUR-SRC-LINE !
        CLI-ARG-IDX @ CELLS ARGV@ + @ ZLEN
        EVALUATE
      THEN
    ELSE
      INCLUDED
    THEN THEN THEN
    1 CLI-ARG-IDX +!
  REPEAT

  CLI-VERIFY @ 0<> IF
    LATEST-VAR @ HOOK-PROVE-WHY3
  THEN ;
