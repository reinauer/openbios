\ tag: Firmware debugging
\
\ this code implements IEEE 1275-1994 ch. 7.5
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ 7.5 Firmware Debugging command group


\ 7.5.1    Automatic stack display

: (.s
  depth 0 ?do
    depth i - 1- pick .
  loop
  depth 0<> if ascii < emit space then
  ;

: showstack    ( -- )
  ['] (.s to status
  ;

: noshowstack    ( -- )
  ['] noop to status
  ;


\ 7.5.2    Serial download

h# 10000 constant (dl-max)
0 value (dl-base)
0 value (dl-ext)
0 value (dl-moff)
0 value (dl-rec)

: (dl-hex2) ( addr -- val true | false )
  0 2 0 do
    over i + c@
    dup 30 39 between if 30 - else
      upc dup 41 46 between if 37 - else 3drop false unloop exit then
    then
    swap 4 lshift or
  loop
  nip true
  ;

: (dl-ihex?) ( buf len -- flag )
  over + swap
  begin 2dup > while
    dup c@ dup bl = swap dup 09 = swap 0a = or or if 1+ else
      dup c@ 3a <> if 2drop false exit then
      swap over - 0b < if drop false exit then
      4 0 do
        dup 1+ i 2* + (dl-hex2) 0= if drop false unloop exit then drop
      loop
      drop true exit
    then
  repeat
  2drop false
  ;

: (dl-ihex-line) ( addr len -- eof? )
  begin dup 0> if over c@ dup bl = swap 09 = or else false then while 1 /string repeat
  dup 0b < if 2drop false exit then
  over c@ 3a <> if 2drop false exit then
  over 1+ (dl-hex2) 0= if 2drop false exit then
  dup 2* 0b + 2 pick > if drop 2drop false exit then
  0 over 5 + 0 do
    3 pick 1+ i 2* + (dl-hex2) 0= if drop 2drop 2drop false unloop exit then +
  loop
  ff and 0<> if drop 2drop false exit then
  nip swap to (dl-rec)
  (dl-rec) 3 + (dl-hex2) drop 8 lshift (dl-rec) 5 + (dl-hex2) drop or
  (dl-rec) 7 + (dl-hex2) drop ( count off type )
  dup 0= if
    drop over 0 ?do
      (dl-rec) 9 + i 2* + (dl-hex2) drop
      (dl-base) (dl-ext) + 2 pick + i + c!
    loop
    + (dl-ext) + (dl-moff) max to (dl-moff)
    false exit
  then
  dup 1 = if 3drop true exit then
  dup 2 = swap 4 = or if
    drop 2 = if
      (dl-rec) 9 + (dl-hex2) drop 8 lshift (dl-rec) 0b + (dl-hex2) drop or
      (dl-rec) 7 + (dl-hex2) drop 2 = if 4 else 10 then lshift to (dl-ext)
    then
  else
    2drop
  then
  false
  ;

: (dl-eval) ( buf len -- )
  2dup (dl-ihex?) if
    s" load-base" evaluate to (dl-base)
    0 to (dl-ext) 0 to (dl-moff)
    over + swap
    begin 2dup > while
      dup
      begin 2 pick over > if dup c@ 0a <> else false then while 1+ repeat
      over - 2dup + >r
      (dl-ihex-line) if r> drop dup else r> 1+ then
    repeat
    2drop
    (dl-moff) 0> if
      (dl-moff) s" !load-size" evaluate
      (dl-moff) s" load-state >ls.file-size !" evaluate
    then
  else
    ['] evaluate catch ?dup if
      0 state ! ." dl: exception " . cr 2drop
    then
  then
  ;

: dl    ( -- )
  (dl-max) alloc-mem ?dup 0= if ." dl: out of memory" cr exit then
  >r 0 false ( len last-cr?  R: buf )
  begin
    key
    dup 04 = if
      2drop r@ swap (dl-eval)
      r> (dl-max) free-mem exit
    then
    dup 03 = if
      3drop r> (dl-max) free-mem ." Aborted." cr exit
    then
    dup 0d = if
      2drop true
      over (dl-max) < if 0a r@ 3 pick + c! swap 1+ swap then
    else
      dup 0a = if
        drop if false else
          false over (dl-max) < if 0a r@ 3 pick + c! swap 1+ swap then
        then
      else
        nip false swap
        2 pick (dl-max) < if r@ 3 pick + c! swap 1+ swap else drop then
      then
    then
  again
  ;


\ 7.5.3    Dictionary

\ 7.5.3.1    Dictionary search

: (hdr-calls?) ( target-hdr word-hdr -- found? )
  dup hdr-flags + @ flg-defer and if
    hdr-body + @ @ swap hdr-xt + @ = exit
  then
  dup hdr-ir + @ ?dup 0= if 2drop false exit then
  over hdr-irlen + @ ?dup 0= if 3drop false exit then
  >r 1 ir-read r>
  0 ?do
    dup i ir-size * +
    dup ir-op + @ op-call = if
      ir-arg1 + @ 2 pick = if 2drop true unloop exit then
    else drop then
  loop
  2drop false
  ;

: (.calls-wordlist) ( target-hdr wid -- )
  @ begin ?dup while
    2dup (hdr-calls?) if
      dup lfa2name ?dup if type space else drop then
    then
    hdr-link + @
  repeat
  drop
  ;

: .calls    ( xt -- )
  xt>hdr ?dup 0= if exit then
  cr
  dup last (.calls-wordlist)
  last @ forth-last @ <> if
    dup forth-last (.calls-wordlist)
  then
  drop cr
  ;

: (substr-at?) ( addr1 addr2 len -- match? )
  0 ?do
    over i + c@ upc
    over i + c@ upc <> if
      2drop false unloop exit
    then
  loop
  2drop true
  ;

: substr? ( str1 len1 sub len2 -- flag )
  dup 0= if 2drop 2drop true exit then
  2 pick over < if 2drop 2drop false exit then
  2swap
  2 pick - 1+ 0 ?do
    dup i + 3 pick 3 pick (substr-at?) if
      3drop true unloop exit
    then
  loop
  3drop false
  ;

: $sift    ( text-addr text-len -- )
  cr
  last
  begin @ ?dup while
    dup lfa2name dup if
      2dup 6 pick 6 pick substr? if
        type space
      else
        2drop
      then
    else
      2drop
    then
  repeat
  2drop cr
  ;

: sifting    ( "text< >" -- )
  parse-word $sift
  ;

\ : words    ( -- )
\   \ Implemented in forth bootstrap.
\   ;


\ 7.5.3.2    Decompiler

\ implemented in see.fs


\ A word is changed by compiling its intermediate code again. The code that
\ it had becomes a jump to the new code, since other words call it directly.

\ Copy one operation to the word being compiled
: (ir-copy) ( ir -- )
  >r r@ ir-arg2 + @ r@ ir-arg1 + @ r> ir-op + @ emit-ir
  ;

: (ir-changeable?) ( hdr -- flag )
  dup hdr-flags + @ flg-prim flg-const or flg-create or and 0=
  swap hdr-irlen + @ 0<> and
  ;

\ Compile what is in cur-ir as the new code of a word. The header keeps the
\ xt and the size of the old code.
: (recompile) ( hdr -- done? )
  >r r@ hdr-xt + @ r@ hdr-clen + @
  r@ cur-hdr ! ob-finish-word           ( xt clen new-xt )
  swap r@ hdr-clen + !
  swap r@ hdr-xt + !
  r> ob-redirect
  ;


\ 7.5.3.3    Patch

0 value (patch-new)
0 value (patch-new-num?)
0 value (patch-old)
0 value (patch-old-num?)

: (patch-match?) ( ir -- flag )
  dup ir-arg1 + @ swap ir-op + @                ( arg op )
  dup op-lit = (patch-old-num?) 0= and if
    \ The word is a constant with this value, for example the word 3
    drop
    (patch-old) hdr-flags + @ flg-const and if
      (patch-old) hdr-ir + @ =
    else
      drop false
    then
    exit
  then
  (patch-old-num?) if op-lit else op-call then =
  swap (patch-old) = and
  ;

: (patch-ir) ( hdr -- found? )
  0 cur-irlen !
  dup hdr-irlen + @ >r 1 ir-read false swap r>  ( found? ir n )
  0 ?do                                         ( found? ir )
    over 0= if dup (patch-match?) else false then if
      nip true swap
      0 (patch-new) (patch-new-num?) if op-lit else op-call then emit-ir
    else
      dup (ir-copy)
    then
    ir-size +
  loop
  drop
  ;

: (patch)    ( new-n1 num1? old-n2 num2? xt -- )
  xt>hdr >r
  to (patch-old-num?) to (patch-old) to (patch-new-num?) to (patch-new)
  r@ 0= if r> drop ." patch: unknown word" cr exit then

  \ The contents of a defer word
  r@ hdr-flags + @ flg-defer and if
    r> hdr-body + @
    (patch-new-num?) (patch-old-num?) or 0= over @ (patch-old) = and if
      (patch-new) swap !
    else
      drop ." patch: not found" cr
    then
    exit
  then

  r@ (ir-changeable?) 0= if
    r> drop ." patch: this word can not be changed" cr exit
  then
  \ Calls refer to the header of a word
  (patch-new-num?) 0= if (patch-new) xt>hdr to (patch-new) then
  (patch-old-num?) 0= if (patch-old) xt>hdr to (patch-old) then
  r@ (patch-ir) if
    r@ (recompile) 0= if ." patch: this word is too short" cr then
  else
    ." patch: not found" cr
  then
  r> drop
  ;

: (patch-resolve) ( str len -- n num? )
  $find if false exit then
  2dup $number if type ."  not found" cr -1 throw then
  nip nip true
  ;

: patch ( "new-name< >old-name< >word-to-patch< >" -- )
  parse-word (patch-resolve)
  parse-word (patch-resolve)
  parse-word $find 0= if type ."  not found" cr -1 throw then
  (patch)
  ;


\ 7.5.3.4    Forth source-level debugger

\ The word is compiled again, with a call of (debug-step) before every
\ operation. Its header keeps the original intermediate code.

variable (trace-mode?)
0 (trace-mode?) !

false value (in-debugger?)
0 value (debug-quiet)                   \ header of a word to run to its end

struct
  /n field >dbg.next
  /n field >dbg.hdr
constant /dbg

variable (debug-list)
0 (debug-list) !

: (debugged) ( hdr -- entry | 0 )
  (debug-list) @ begin dup while
    2dup >dbg.hdr @ = if nip exit then
    >dbg.next @
  repeat
  nip
  ;

: (debug-stops?) ( op -- flag )
  case
    op-lit of true endof   op-call of true endof    op-slit of true endof
    op-dots of true endof  op-if of true endof      op-while of true endof
    op-until of true endof op-do of true endof      op-qdo of true endof
    op-ploop of true endof op-exit of true endof    op-recurse of true endof
    false swap
  endcase
  ;

: (.op) ( ir -- )
  dup ir-arg1 + @ swap dup ir-arg2 + @ swap ir-op + @   ( arg1 arg2 op )
  case
    op-lit of     drop . endof
    op-call of    drop lfa2name type endof
    op-slit of    ascii s emit ascii " emit space type ascii " emit endof
    op-dots of    ascii . emit ascii " emit space type ascii " emit endof
    op-if of      2drop ." if" endof
    op-while of   2drop ." while" endof
    op-until of   2drop ." until" endof
    op-do of      2drop ." do" endof
    op-qdo of     2drop ." ?do" endof
    op-ploop of   2drop ." +loop" endof
    op-exit of    2drop ." exit" endof
    op-recurse of 2drop ." recurse" endof
    nip nip
  endcase
  ;

defer (debug
defer (debug-step) ( ... index hdr -- ... )

: (debug-ir) ( hdr -- )
  0 cur-irlen !
  dup 1 ir-read over hdr-irlen + @ 0 ?do        ( hdr ir )
    dup ir-op + @ (debug-stops?) if
      0 i op-lit emit-ir
      0 2 pick op-lit emit-ir
      ['] (debug-step) compile,
    then
    dup (ir-copy)
    ir-size +
  loop
  2drop
  ;

\ The same intermediate code again, only the machine code differs
: (debug-compile) ( hdr -- done? )
  >r r@ hdr-ir + @ r@ hdr-irlen + @
  r@ (recompile)
  swap r@ hdr-irlen + !
  swap r> hdr-ir + !
  ;

: (debug-mark) ( xt -- )
  xt>hdr dup if dup (ir-changeable?) else false then 0= if
    drop ." This word can not be debugged" cr exit
  then
  dup (debugged) if drop exit then
  dup (debug-ir) dup (debug-compile) 0= if
    drop ." This word is too short to be debugged" cr exit
  then
  /dbg alloc-mem
  tuck >dbg.hdr !
  (debug-list) @ over >dbg.next !
  (debug-list) !
  ;
' (debug-mark) to (debug

: (debug-restore) ( hdr -- )
  0 cur-irlen !
  dup 1 ir-read over hdr-irlen + @ 0 ?do
    dup (ir-copy) ir-size +
  loop
  drop (debug-compile) drop
  ;

: (debug-unmark) ( hdr -- )
  (debug-list) begin dup @ while                ( hdr link )
    2dup @ >dbg.hdr @ = if
      dup @ dup >dbg.next @ rot !               \ next is the first field
      /dbg free-mem
      (debug-restore) exit
    then
    @
  repeat
  2drop
  ;

: debug-off    ( -- )
  begin (debug-list) @ ?dup while >dbg.hdr @ (debug-unmark) repeat
  ;

\ A new command line replaces the one in the input buffer
: (debug-interpret) ( -- )
  ib #ib @ dup alloc-mem dup >r swap move
  >in @ >r src-len @ >r span @ >r
  outer-interpreter
  false to terminate?
  r> span ! r> src-len ! r> >in !
  r> dup ib #ib @ move #ib @ free-mem
  ;

: resume    ( -- )
  true to terminate?
  ;

\ For a program that stops and wants the prompt, such as Stop-A in a kernel
: enter-prompt    ( -- )
  cr ." Type 'go' to resume" cr
  client-waits? true to client-waits?
  (debug-interpret)
  to client-waits?
  ;

\ A kernel that ends may leave the devices of the console turned off
defer restart-console ( -- )
' noop to restart-console

\ For a program that has ended, but cannot return to us
: end-program    ( -- )
  true to client-ended?  false to client-waits?
  restart-console
  cr ." Program terminated" cr
  begin (debug-interpret) again
  ;

: (debug-key) ( ir hdr -- )
  begin
    key case
      bl of 2drop exit endof
      ascii d of
        drop dup ir-op + @ op-call = if
          ir-arg1 + @ hdr-xt + @ (debug
        else
          drop
        then
        exit
      endof
      ascii u of nip dup to (debug-quiet) (debug-unmark) exit endof
      ascii c of 2drop -1 (trace-mode?) ! exit endof
      ascii f of 2>r (debug-interpret) 2r> endof
      ascii q of 2drop false to (in-debugger?) -1 throw endof
      ." <space>: next, d: down, u: up, c: continue, f: forth, q: quit" cr
    endcase
  again
  ;

\ The words that we use can be debugged as well, but not from here
: (debug-show) ( ... index hdr -- ... )
  (in-debugger?) if 2drop exit then
  dup (debug-quiet) = if 2drop exit then
  0 to (debug-quiet)
  true to (in-debugger?)
  >r >r
  cr ." ( " depth 0 ?do depth i - 1- pick . loop ." ) "
  r> r@ 2 ir-read swap ir-size * +              ( ... ir R: hdr )
  dup (.op) space
  (trace-mode?) @ if drop r> drop else r> (debug-key) then
  false to (in-debugger?)
  ;
' (debug-show) to (debug-step)

: debug    ( "old-name< >" -- )
  parse-word $find 0= if
    type ."  not found" cr -1 throw
  then
  (debug
  ;

: stepping    ( -- )
  0 (trace-mode?) !
  ;

: tracing    ( -- )
  -1 (trace-mode?) !
  ;
