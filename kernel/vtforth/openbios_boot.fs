\ openbios_boot.fs - Post-kernel OpenBIOS runtime hooks & C binding words
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Loaded at the end of META-RUN-SYSTEM-MODULES for --os openbios images.
\ Runs after kernel_core.fs so it has full access to MK-HDR, EMIT-IR,
\ HOOK-COMPILE-IR, WIRE-SYSTEM-HOOKS, and INTERPRET.

: OB-BOOT-INIT (: -- )
  WIRE-SYSTEM-HOOKS
  \ Disable IR OPT-SIMPLIFY at runtime: OpenBIOS JIT-compiles ~3,000
  \ one-shot Forth/FCode boot definitions on every cold boot, and
  \ skipping the fixpoint optimizer cuts cold-boot time ~8x on QEMU.
  1 OPT-DISABLE !
  ['] OB-JIT-PROTECT IS HOOK-JIT-PROTECT
  ['] OB-JIT-FLUSH   IS HOOK-JIT-FLUSH
  FORTH-WORDLIST CURRENT !
  FORTH-WORDLIST CONTEXT !
  1 #ORDER ! ;

\ The length of a jump through a cell
VARIABLE OB-JUMP-LEN
: OB-JUMP-LEN? (: slot:addr -- len:int )
  JIT-DP @ SWAP HOOK-EMIT-DEFER DROP
  JIT-DP @ OVER - SWAP JIT-DP ! ;

\ Leave room for OB-REDIRECT to put a jump over the code of a word
: OB-PAD-CODE (: len:int -- len':int )
  OB-JUMP-LEN @ 0= IF HERE OB-JUMP-LEN? OB-JUMP-LEN ! THEN
  BEGIN DUP OB-JUMP-LEN @ < WHILE 0 B-C, 1+ REPEAT ;

\ Here, only SEE reads the IR of a word again. 0: save the memory.
CREATE KEEP-IR 1 ,

\ Compile CUR-IR into native machine code for CUR-HDR and reveal it.
: OB-FINISH-WORD (: -- fn:xt )
  KEEP-IR @ IF
    M-ALIGN M-HERE M-VADDR >R
    CUR-IR CUR-IRLEN @ R@ M-HERE IR-PACK M-ALLOT M-ALIGN
    R> CUR-HDR @ HDR-IR + !
  THEN
  CUR-IRLEN @ CUR-HDR @ HDR-IRLEN + !
  0 HOOK-JIT-PROTECT
  B-HERE >R
  CUR-IR CUR-IRLEN @ CUR-HDR @ HOOK-COMPILE-IR OB-PAD-CODE
  R> KC-JIT-FLUSH-FROM
  1 HOOK-JIT-PROTECT
  CUR-HDR @ HDR-CLEN + !
  DUP CUR-HDR @ HDR-XT + !
  CUR-HDR @ HDR-FLAGS + DUP @ FLG-SMUDGE INVERT AND SWAP !
  0 CUR-HDR ! ;

\ AOT-resident wrappers for JIT-protected word creation so JIT-compiled
\ OpenBIOS words never execute from the JIT page while it is mapped RW.
: OB-MK-CREATE (: na:addr nu:int -- hdr:addr )
  FLG-CREATE MK-HDR >R
  ALIGN HERE DUP R@ HDR-BODY + !
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-CREATE
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  0 R@ HDR-CLEN + !
  R> ;

: OB-MK-CONST (: x:any na:addr nu:int -- hdr:addr )
  FLG-CONST MK-HDR >R
  0 HOOK-JIT-PROTECT B-HERE >R
  DUP HOOK-EMIT-CONST
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  R@ HDR-IR + !
  R> ;

: OB-MK-VALUE (: x:any na:addr nu:int -- hdr:addr )
  0 MK-HDR >R
  ALIGN HERE DUP R@ HDR-BODY + !
  SWAP ,
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-VALUE
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  R> ;

: OB-MK-DEFER (: def-xt:any na:addr nu:int -- hdr:addr )
  FLG-DEFER MK-HDR >R
  ALIGN HERE DUP R@ HDR-BODY + !
  SWAP ,
  0 HOOK-JIT-PROTECT B-HERE >R
  HOOK-EMIT-DEFER
  R> KC-JIT-FLUSH-FROM 1 HOOK-JIT-PROTECT
  R@ HDR-XT + !
  R> ;

\ Code for the word of a header becomes a jump through a new cell. False: the
\ code is too short for that.
: OB-REDIRECT (: fn:xt hdr:addr -- done?:bool )
  >R
  ALIGN HERE SWAP ,
  0 HOOK-JIT-PROTECT
  DUP OB-JUMP-LEN?
  R@ HDR-CLEN + @ > IF
    DROP 1 HOOK-JIT-PROTECT R> DROP FALSE EXIT
  THEN
  JIT-DP @ SWAP
  R> HDR-XT + @ B-V>H DUP JIT-DP ! >R
  HOOK-EMIT-DEFER DROP
  R> KC-JIT-FLUSH-FROM
  JIT-DP !
  1 HOOK-JIT-PROTECT TRUE ;

\ Machine code at HERE that continues with the word in a cell
: OB-CODE-JUMP, (: slot:addr -- )
  JIT-DP @ >R HERE JIT-DP !
  TRUE B-PACKED ! HOOK-EMIT-DEFER DROP FALSE B-PACKED !
  JIT-DP @ DP ! ALIGN R> JIT-DP ! ;

\ Drop a word and all words after it
: OB-FORGET (: hdr:addr -- )
  DP !
  CURRENT @ HERE U< 0= IF LATEST-VAR CURRENT ! THEN
  0 #ORDER @ 0 ?DO                      \ drop new word lists from the order
    I CELLS CONTEXT + @ DUP HERE U< IF
      OVER CELLS CONTEXT + ! 1+
    ELSE DROP THEN
  LOOP
  DUP 0= IF LATEST-VAR CONTEXT ! 1+ THEN #ORDER !
  BEGIN VOC-LINK @ DUP 0<> SWAP HERE U< 0= AND WHILE
    VOC-LINK @ CELL+ @ VOC-LINK !
  REPEAT
  LATEST-VAR HERE MK-PRUNE
  VOC-LINK @ BEGIN ?DUP WHILE DUP HERE MK-PRUNE CELL+ @ REPEAT
  LATEST-VAR @ LAST-HDR !
  NAME-INDEX INDEX-RESET
  XT-CACHE-RESET ;

\ Bind a named C function ( void (*fn)(void) ) as a native Forth word.
: IS-CFUNC (: cfn:addr na:addr nu:int -- )
  FLG-SMUDGE MK-HDR CUR-HDR !
  0 CUR-IRLEN !
  0 SWAP OP-LIT EMIT-IR
  S" CALL-C" SYS-FIND-HDR EMIT-IR-CALL
  OB-FINISH-WORD DROP ;

\ Bind an anonymous C function and return its native xt.
: IS-NONAME-CFUNC (: cfn:addr -- fn:xt )
  S" " FLG-SMUDGE MK-HDR CUR-HDR !
  0 CUR-IRLEN !
  0 SWAP OP-LIT EMIT-IR
  S" CALL-C" SYS-FIND-HDR EMIT-IR-CALL
  OB-FINISH-WORD ;

\ Bind a named C function with ( xt arg ) prepended before CALL-C.
: IS-XT-CFUNC (: fn:xt arg:any cfn:addr na:addr nu:int -- )
  FLG-SMUDGE MK-HDR CUR-HDR !
  0 CUR-IRLEN !
  >R >R
  0 SWAP OP-LIT EMIT-IR
  0 R>   OP-LIT EMIT-IR
  0 R>   OP-LIT EMIT-IR
  S" CALL-C" SYS-FIND-HDR EMIT-IR-CALL
  OB-FINISH-WORD DROP ;

\ Evaluate a multi-line Forth source buffer in memory, supporting REFILL
\ (needed for multi-line comments and [IF]..[THEN] across lines).
VARIABLE OB-SRC-BUF
VARIABLE OB-SRC-LEN
VARIABLE OB-SRC-POS

: OB-MEM-REFILL (: -- flag:bool )
  OB-SRC-POS @ OB-SRC-LEN @ >= IF FALSE EXIT THEN
  OB-SRC-BUF @ OB-SRC-POS @ + DUP SRC-ADDR !
  0
  BEGIN
    OB-SRC-POS @ OB-SRC-LEN @ < WHILE
    OB-SRC-BUF @ OB-SRC-POS @ + C@
    1 OB-SRC-POS +!
    DUP 10 = IF DROP SRC-LEN ! DROP 0 >IN-VAR ! 1 CUR-SRC-LINE +! TRUE EXIT THEN
    13 <> IF 1+ THEN
  REPEAT
  SRC-LEN ! DROP 0 >IN-VAR ! 1 CUR-SRC-LINE +! TRUE ;

\ Stops at a line with an unknown word, as the words after it would be wrong
: OB-EVAL-BUFFER (: a:addr u:int -- )
  OB-SRC-BUF @ >R OB-SRC-LEN @ >R OB-SRC-POS @ >R
  SRC-ADDR @ >R SRC-LEN @ >R >IN-VAR @ >R
  OB-SRC-LEN ! OB-SRC-BUF ! 0 OB-SRC-POS !
  ['] OB-MEM-REFILL IS FE-REFILL?
  0 UNKNOWN-WORDS !
  BEGIN
    UNKNOWN-WORDS @ IF
      ." In the line: " SRC-ADDR @ SRC-LEN @ TYPE CR FALSE
    ELSE OB-MEM-REFILL THEN
  WHILE
    INTERPRET
  REPEAT
  ['] REFILL IS FE-REFILL?
  R> >IN-VAR ! R> SRC-LEN ! R> SRC-ADDR !
  R> OB-SRC-POS ! R> OB-SRC-LEN ! R> OB-SRC-BUF ! ;
