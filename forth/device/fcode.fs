\ tag: FCode implementation functions
\ 
\ this code implements IEEE 1275-1994 ch. 5.3.3
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

hex 

0    value fcode-sys-table \ table with built-in fcodes (0-0x7ff)
0    value fcode-sys-imm   \ immediate flags for built-in fcodes (0-0x7ff)

true value ?fcode-offset16 \ fcode offsets are 16 instead of 8 bit?
1    value fcode-spread    \ fcode spread (1, 2 or 4)
0    value fcode-table     \ pointer to fcode table
false value ?fcode-verbose  \ do verbose fcode execution?

defer _fcode-debug?        \ If true, save names for FCodes with headers
true value fcode-headers?  \ If true, possibly save names for FCodes.

0 value fcode-stream-start \ start address of fcode stream
0 value fcode-stream       \ current fcode stream address

variable fcode-end         \ state variable, if true, fcode program terminates.
defer fcode-c@             \ get byte

: fcode-push-state ( -- <state information> )
  ?fcode-offset16
  fcode-spread
  fcode-table
  fcode-headers?
  fcode-stream-start
  fcode-stream
  fcode-end @
  ['] fcode-c@ behavior
;

: fcode-pop-state ( <state information> -- )
  to fcode-c@
  fcode-end !
  to fcode-stream
  to fcode-stream-start
  to fcode-headers?
  to fcode-table
  to fcode-spread
  to ?fcode-offset16
;
  
\ 
\ fcode access helper functions
\ 

\ fcode-ptr
\   convert FCode number to pointer to xt in FCode table.

: fcode-ptr ( u16 -- *xt )
  dup h# 1000 u>= abort" Invalid FCODE#."
  dup h# 800 u< if
    cells fcode-sys-table + exit
  then
  fcode-table ?dup 0= abort" User FCODE# referenced."
  swap h# 800 - cells +
;

: fcode-imm-ptr ( u16 -- addr )
  dup h# 1000 u>= abort" Invalid FCODE#."
  dup h# 800 u< if
    fcode-sys-imm + exit
  then
  fcode-table ?dup 0= abort" User FCODE# referenced."
  h# 800 cells + swap h# 800 - +
;
  
\ fcode>xt
\   get xt according to an FCode#

: fcode>xt ( u16 -- xt )
  fcode-ptr @
  ;

\ fcode-num8
\   get 8bit from FCode stream, taking spread into regard.

: fcode-num8 ( -- c ) ( F: c -- )
  fcode-stream
  dup fcode-spread + to fcode-stream 
  fcode-c@
  ;

\ fcode-num8-signed ( -- c ) ( F: c -- )
\   get 8bit signed from FCode stream

: fcode-num8-signed
  fcode-num8
  dup 80 and 0> if
     ff invert or
  then
  ;

\ fcode-num16
\   get 16bit from FCode stream

: fcode-num16 ( -- num16 )
  fcode-num8 fcode-num8 swap bwjoin
  ;

\ fcode-num16-signed ( -- c ) ( F: c -- )
\   get 16bit signed from FCode stream

: fcode-num16-signed
  fcode-num16
  dup 8000 and 0> if
     ffff invert or
  then
  ;

\ fcode-num32
\   get 32bit from FCode stream

: fcode-num32 ( -- num32 )
  fcode-num8 fcode-num8
  fcode-num8 fcode-num8
  swap 2swap swap bljoin
  ;
 
\ fcode#
\   Get an FCode# from FCode stream

: fcode# ( -- fcode# )
  fcode-num8
  dup 1 f between if
    fcode-num8 swap bwjoin
  then
  ;

\ w, and l, for FCode programs. Unlike our own words they do not align, so
\ that packed tables can be built with them.

: fcode-w, ( w -- ) here 2 allot unaligned-w! ;
: fcode-l, ( quad -- ) here 4 allot unaligned-l! ;


\ fcode-offset
\   get offset from FCode stream.

: fcode-offset ( -- offset )
  ?fcode-offset16 if
    fcode-num16-signed
  else
    fcode-num8-signed
  then

  \ Display offset in verbose mode
  ?fcode-verbose if
    dup ."        (offset) " . cr
  then
  ;

\ fcode-string
\   get a string from FCode stream, store in pocket.

: fcode-string ( -- addr len )
  pocket dup
  fcode-num8
  dup rot c!
  2dup bounds ?do
    fcode-num8 i c!
  loop

  \ Display string in verbose mode
  ?fcode-verbose if
    2dup ."        (const) " type cr
  then
  ;
    
\ fcode-checksum-ok? ( stored-sum len -- ok? )
\   Verify FCode body checksum (bytes 8..len-1). Accepts both IEEE 1275-1994
\   5.2.2.5 modulo-65536 checksum and Sun OBP end-around-carry checksum.
\   Skips verification if stored checksum is 0 or spread is 0.

: (fcode-cpeek-ready?) ( -- flag )
  s" sfsr@" $find if
    behavior s" (undefined-defer)" $find if
      <>
    else
      2drop drop true
    then
  else
    2drop true
  then
  ;

: (fcode-cpeek) ( addr -- byte true | false )
  (fcode-cpeek-ready?) if
    s" cpeek" $find if
      execute exit
    else
      2drop
    then
  then
  c@ true
  ;

: (fcode-mem-reader?) ( -- flag )
  ['] fcode-c@ behavior
  dup ['] c@ = if drop true exit then
  s" rb@" $find if
    =
  else
    2drop drop false
  then
  ;

: (fcode-range-ok?) ( len -- ok? )
  (fcode-mem-reader?) 0= if
    drop true exit
  then
  9 - fcode-spread *
  fcode-stream tuck +
  2dup u> if 2drop false exit then
  over (fcode-cpeek) 0= if 2drop false exit then drop
  dup (fcode-cpeek) 0= if 2drop false exit then drop
  swap
  begin 2dup - h# 1000 u> while
    h# 1000 +
    dup (fcode-cpeek) 0= if 2drop false exit then drop
  repeat
  2drop true
  ;

: fcode-checksum-ok? ( stored-sum len -- ok? )
  over 0= fcode-spread 0= or if
    2drop true exit
  then
  dup 8 u< over h# 400000 u> or if
    2drop false exit
  then
  dup 8 = if
    drop 0= exit
  then
  dup (fcode-range-ok?) 0= if
    2drop false exit
  then
  8 - 0 swap
  fcode-stream -rot
  0 ?do
    over fcode-c@ +
    swap fcode-spread + swap
  loop
  nip
  dup ffff and 2 pick = if
    2drop true exit
  then
  dup ffff and swap d# 16 rshift +
  dup ffff and swap d# 16 rshift +
  =
  ;

\ fcode-header
\   retrieve FCode header from FCode stream

: fcode-header
  fcode-num8
  fcode-num16
  fcode-num32
  ?fcode-verbose if
    ." Found FCode header:" cr
    2 pick ."   Format   : " u. cr
    over   ."   Checksum : " u. cr
    dup    ."   Length   : " u. cr
  then
  rot h# 08 = if
    fcode-checksum-ok? 0= if
      ." Warning: FCode checksum mismatch" cr
    then
  else
    2drop
  then
  ;

\ Pending FCode token definition state (populated by new-token / named-token / external-token)
variable fc-def-num
variable fc-def-na
variable fc-def-nu
variable fc-def-active

\ Control-flow stack for structured FCode -> VTForth IR compilation
\ Tags: 1=BEGIN, 2=IF, 3=WHILE, 4=REPEAT-DONE, 5=ELSE, 6=SKIP-RESOLVE,
\ 7=THEN for one of several WHILEs
create fc-cf-stk 40 cells allot
variable fc-cf-sp
variable fc-tmp-depth

: fc-cf-push ( tag -- )
  fc-cf-stk fc-cf-sp @ cells + !
  1 fc-cf-sp +! ;

: fc-cf-pop ( -- tag )
  -1 fc-cf-sp +!
  fc-cf-stk fc-cf-sp @ cells + @ ;

: fc-cf-top ( -- tag )
  fc-cf-sp @ 0> if
    fc-cf-stk fc-cf-sp @ 1- cells + @
  else 0 then ;

: fc-reset-cf ( -- )
  0 fc-cf-sp !
  0 fc-tmp-depth !
  0 fc-def-active !
  0 state ! ;

: fc-tmp-begin ( -- )
  state @ 0= if
    hdr-size alloc-mem dup hdr-size 0 fill cur-hdr !
    0 cur-irlen !
    1 state !
    1 fc-tmp-depth !
  else
    fc-tmp-depth @ 0> if 1 fc-tmp-depth +! then
  then ;

: fc-tmp-end ( -- )
  fc-tmp-depth @ 0> if
    -1 fc-tmp-depth +!
    fc-tmp-depth @ 0= if
      cur-hdr @ >r
      ob-finish-word
      r> hdr-size free-mem
      0 state !
      execute
    then
  then ;

: fc-peek-c@ ( addr -- byte )
  fcode-c@ ;

\ Is there at addr a bbranch back to a b(<mark) that we have passed already?
\ The bytes of a bbranch can also be the end of another token followed by a
\ third one, so check where it goes.
: fc-repeat-at? ( addr -- flag )
  dup fc-peek-c@ 13 <> if drop false exit then
  fcode-spread +                        \ address of the offset
  dup fc-peek-c@ dup 80 and 0= if 2drop false exit then
  ?fcode-offset16 if
    8 lshift over fcode-spread + fc-peek-c@ or h# 10000 -
  else
    h# 100 -
  then
  1- fcode-spread * +                   \ address before the branch target
  dup fcode-stream-start u< over fcode-stream u>= or if drop false exit then
  fc-peek-c@ h# b1 = ;

\ Check if a forward b?branch is a WHILE. Then it goes behind the b(>resolve)
\ that follows the bbranch of the REPEAT. A loop with more than one WHILE has
\ several b(>resolve) there, the last one for the first WHILE.
\ Note: IEEE 1275 offsets are relative to the first byte of the offset field,
\ while fcode-stream has already advanced past the 2-byte (or 1-byte) offset.
: fc-is-while? ( off -- flag )
  ?fcode-offset16 if 6 else 4 then -
  fcode-spread * fcode-stream +
  begin
    dup fc-repeat-at? if drop true exit then
    dup ?fcode-offset16 if 2 else 1 then fcode-spread * +
    fc-peek-c@ h# b2 =                  \ another b(>resolve) before ours?
    over fcode-stream u> and
  while
    fcode-spread -
  repeat
  drop false ;

\ Tags for the b(>resolve) behind a REPEAT. It has resolved the last WHILE
\ itself, for the others each b(>resolve) is a THEN.
: fc-repeat-tags ( -- )
  0 begin fc-cf-top 3 = while fc-cf-pop drop 1+ repeat
  fc-cf-pop drop                        ( #whiles )
  dup 1 = if drop 4 fc-cf-push exit then
  2 fc-cf-push
  2 ?do 7 fc-cf-push loop
  6 fc-cf-push ;

: fc-bind-xt ( xt -- )
  fc-def-num @ dup >r fcode-ptr !
  0 r> fcode-imm-ptr c! ;

: fc-def-name ( -- a u )
  fc-def-na @ fc-def-nu @ ;

\ instance-init ( wid buffer -- )
\   Copy template from specified wordlist to instance

: instance-init ( wid buffer -- )
  swap @
  begin ?dup while
    dup hdr-flags + @ flg-instance and if
      dup hdr-body + @                  \ buffer hdr body
      dup 2 cells +                     \ buffer hdr body src
      over @ 4 pick +                   \ buffer hdr body src dest
      rot cell+ @                       \ buffer hdr src dest size
      move
    then
    hdr-link + @
  repeat
  drop
  ;


\ new-token ( F:/FCode#/ -- )
\   Prepare a new unnamed FCode function

: new-token
  0 fc-def-na ! 0 fc-def-nu !
  fcode# fc-def-num !
  ?fcode-verbose if
    ."        (fcode#) " fc-def-num @ . cr
  then
  ;


\ named-token ( F:/FCode-string FCode#/ -- )
\   Prepare a new possibly named FCode function

: named-token
  fcode-string
  _fcode-debug? not if
    2drop 0 0
  then
  fc-def-nu ! fc-def-na !
  fcode# fc-def-num !
  ?fcode-verbose if
    ."        (fcode#) " fc-def-num @ . cr
  then
  ;


\ external-token ( F:/FCode-string FCode#/ -- )
\   Prepare a new named FCode function

: external-token
  fcode-string fc-def-nu ! fc-def-na !
  fcode# fc-def-num !
  ?fcode-verbose if
    ."        (fcode#) " fc-def-num @ . cr
  then
  ;


\ b(;) ( -- )
\   End an FCode colon definition

: b(;)
  ob-finish-word
  0 state !
  fc-def-active @ if
    0 fc-def-active !
    fc-bind-xt
  else
    drop
  then
  ; immediate


\ b(:) ( -- ) ( E: ... -- ??? )
\   Defines type of new FCode function as colon definition

: b(:)
  fc-def-name flg-smudge mk-hdr cur-hdr !
  0 cur-irlen !
  1 fc-def-active !
  1 state !
  ;


\ b(buffer:) ( size -- ) ( E: -- a-addr )
\   Defines type of new FCode function as buffer:

: b(buffer:)
  fc-def-name $buffer: drop
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;

\ b(constant) ( n -- ) ( E: -- n )
\   Defines type of new FCode function as constant. The boot blocks of
\   Solaris change constants with b(to), so that this has to work like a value.

: b(constant)
  fc-def-name ob-mk-value drop
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;


\ b(create) ( -- ) ( E: -- a-addr )
\   Defines type of new FCode function as create word

: b(create)
  fc-def-name $create
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;


\ b(defer) ( -- ) ( E: ... -- ??? )
\   Defines type of new FCode function as defer word

: b(defer)
  fc-def-name $defer
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;


\ b(field) ( offset size -- offset+size ) ( E: addr -- addr+offset )
\   Defines type of new FCode function as field

: (fc-field-does) ( addr body -- addr+offset )
  @ + ;

: b(field)
  fc-def-name $create
  over , +
  ['] (fc-field-does) (does>)
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;


\ b(value) ( x -- ) ( E: -- x )
\   Defines type of new FCode function as value

: b(value)
  fc-def-name $value
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;


\ b(variable) ( -- ) ( E: -- a-addr )
\   Defines type of new FCode function as variable

: b(variable)
  fc-def-name $variable
  last-hdr @ hdr-xt + @ fc-bind-xt
  ;


\ (is-user-word) ( name-str name-len xt -- ) ( E: ... -- ??? )
\   Create a new named user interface command in the forth vocabulary

: (is-user-word) ( name-str name-len xt -- )
  get-current >r
  forth-wordlist set-current
  -rot flg-smudge mk-hdr cur-hdr !
  0 cur-irlen !
  compile,
  ob-finish-word drop
  r> set-current
  ;


\ get-token ( fcode# -- xt immediate? )
\   Convert FCode number to function execution token

: get-token
  dup fcode>xt swap fcode-imm-ptr c@ 0<>
  ;


\ set-token ( xt immediate? fcode# -- )
\   Assign FCode number to existing function

: set-token
  >r 0<> 1 and r@ fcode-imm-ptr c!
  r> fcode-ptr !
  ;




\
\ 5.3.3.2 Literals
\


\ b(lit) ( -- n1 )
\   Numeric literal FCode. Followed by FCode-num32.

64bit? [IF]
: b(lit)
  fcode-num32 32>64
  state @ if
    postpone literal
  then
  ; immediate
[ELSE]
: b(lit)
  fcode-num32
  state @ if
    postpone literal
  then
  ; immediate
[THEN]


\ b(') ( -- xt )
\   Function literal FCode. Followed by FCode#

: b(')
  fcode# fcode>xt
  state @ if
    postpone literal
  then
  ; immediate


\ b(") ( -- str len )
\   String literal FCode. Followed by FCode-string

: b(")
  fcode-string
  state @ if
    handle-text
  then
  ; immediate


\
\ 5.3.3.3 Controlling values and defers
\

\ b(to) ( new-value -- )
\   FCode for setting values and defers. Followed by FCode#.

: b(to)
  fcode# fcode>xt
  (to-xt)
  ; immediate



\
\ 5.3.3.4 Control flow
\


\ offset16 ( -- )
\   Makes subsequent FCode-offsets use 16-bit (not 8-bit) form.

: offset16
  true to ?fcode-offset16
  ;


\ Outside of definitions a forward branch moves the FCode stream. Offsets
\ count from the first byte of the offset, which has already been read.

: fc-skip ( offset -- )
  ?fcode-offset16 if 2 else 1 then -
  fcode-spread * fcode-stream + to fcode-stream
  ;


\ bbranch ( -- )
\   Unconditional branch FCode. Followed by FCode-offset.

: bbranch
  fcode-offset
  state @ 0= over 0> and if fc-skip exit then
  0< if
    fc-cf-top 3 = if
      postpone repeat
      fc-repeat-tags
    else
      fc-cf-pop drop
      postpone again
      fc-tmp-end
    then
  else
    fc-cf-pop drop
    postpone else
    5 fc-cf-push
    6 fc-cf-push
  then
  ; immediate


\ b?branch ( continue? -- )
\   Conditional branch FCode. Followed by FCode-offset.

: b?branch
  fcode-offset
  state @ 0= over 0> and if
    swap if drop else fc-skip then exit
  then
  dup 0< if
    drop
    fc-cf-pop drop
    postpone until
    fc-tmp-end
  else
    fc-is-while? if
      postpone while
      3 fc-cf-push
    else
      fc-tmp-begin
      postpone if
      2 fc-cf-push
    then
  then
  ; immediate


\ b(<mark) ( -- )
\   Target of backward branches.

: b(<mark)
  fc-tmp-begin
  postpone begin
  1 fc-cf-push
  ; immediate


\ b(>resolve) ( -- )
\   Target of forward branches.

: b(>resolve)
  fc-cf-top case
    4 of fc-cf-pop drop fc-tmp-end endof
    6 of fc-cf-pop drop endof
    7 of fc-cf-pop drop postpone then endof
    2 of fc-cf-pop drop postpone then fc-tmp-end endof
    5 of fc-cf-pop drop postpone then fc-tmp-end endof
  endcase
  ; immediate


\ b(loop) ( -- )
\   End FCode do..loop. Followed by FCode-offset.

: b(loop)
  fcode-offset drop
  postpone loop
  fc-tmp-end
  ; immediate


\ b(+loop) ( delta -- )
\   End FCode do..+loop. Followed by FCode-offset.

: b(+loop)
  fcode-offset drop
  postpone +loop
  fc-tmp-end
  ; immediate


\ b(do) ( limit start -- )
\   Begin FCode do..loop. Followed by FCode-offset.

: b(do)
  fcode-offset drop
  fc-tmp-begin
  postpone do
  ; immediate


\ b(?do) ( limit start -- )
\   Begin FCode ?do..loop. Followed by FCode-offset.

: b(?do)
  fcode-offset drop
  fc-tmp-begin
  postpone ?do
  ; immediate


\ b(leave) ( -- )
\   Exit from a do..loop.

: b(leave)
  postpone leave
  ; immediate


\ b(case) ( sel -- sel )
\   Begin a case (multiple selection) statement.

: b(case)
  fc-tmp-begin
  postpone case
  ; immediate


\ b(endcase) ( sel | <nothing> -- )
\   End a case (multiple selection) statement.

: b(endcase)
  postpone endcase
  fc-tmp-end
  ; immediate


\ b(of) ( sel of-val -- sel | <nothing> )
\   FCode for of in case statement. Followed by FCode-offset.

: b(of)
  fcode-offset drop
  postpone of
  ; immediate

\ b(endof) ( -- )
\   FCode for endof in case statement. Followed by FCode-offset.

: b(endof)
  fcode-offset drop
  postpone endof
  ; immediate
