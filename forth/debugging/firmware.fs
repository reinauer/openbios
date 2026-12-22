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

: (colon-1cell?) ( xt -- flag )
  dup ['] (lit) = over ['] dobranch = or over ['] do?branch = or
  over ['] (?do) = or over ['] (loop) = or over ['] (+loop) = or
  swap ['] (does>) = or
  ;

: (colon-next-cell) ( p -- p' )
  dup @ dup ['] (") = if drop dup cell+ @ + aligned cell+ cell+ exit then
  (colon-1cell?) if cell+ then
  cell+
  ;

: (xt-calls?) ( target-xt word-xt -- found? )
  dup @ dup 5 = if drop cell+ @ = exit then
  dup 0d = if drop 3 cells + @ = exit then
  1 <> if 2drop false exit then
  cell+
  begin
    dup here u< if dup @ ['] (semis) <> else false then
  while
    2dup @ = if 2drop true exit then
    (colon-next-cell)
  repeat
  2drop false
  ;

: (.calls-wordlist) ( target-xt wid -- )
  begin @ ?dup while
    2dup cell+ (xt-calls?) if
      dup lfa2name ?dup if type space else drop then
    then
  repeat
  drop
  ;

: .calls    ( xt -- )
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


\ 7.5.3.3    Patch

0 value (patch-new)
0 value (patch-new-num?)
0 value (patch-old)
0 value (patch-old-num?)

: (patch)    ( new-n1 num1? old-n2 num2? xt -- )
  >r
  r@ @ 5 = if
    over 0= 3 pick 0= and if
      drop nip r@ cell+ @ = if r@ cell+ ! else drop then
    else 2drop 2drop then
    r> drop exit
  then
  r@ @ 1 <> if 2drop 2drop r> drop exit then
  to (patch-old-num?) to (patch-old)
  to (patch-new-num?) to (patch-new)
  (patch-new-num?) (patch-old-num?) 0= and if
    0 0 header here 1 , ['] (lit) , (patch-new) , ['] (semis) , reveal
    to (patch-new)
  then
  r> cell+
  begin
    dup here u< if dup @ ['] (semis) <> else false then
  while
    dup @ dup ['] (lit) = if
      drop (patch-old-num?) if
        dup cell+ @ (patch-old) = if
          (patch-new-num?) if
            (patch-new) over cell+ !
          else
            (patch-new) over ! ['] noop over cell+ !
          then
          drop exit
        then
      then
      cell+
    else
      dup ['] (") = if
        drop dup cell+ @ + aligned cell+
      else
        (colon-1cell?) if
          cell+
        else
          (patch-old-num?) 0= if
            dup @ (patch-old) = if (patch-new) over ! drop exit then
          then
        then
      then
    then
    cell+
  repeat
  drop
  ;

: (patch-resolve) ( str len -- n num? true | false )
  $find if false true exit then
  2dup $number 0= if -rot 2drop true true exit then
  type ."  not found" cr false
  ;

: patch ( "new-name< >old-name< >word-to-patch< >" -- )
  parse-word dup 0= if 2drop exit then
  (patch-resolve) 0= if exit then
  parse-word dup 0= if 2drop 2drop exit then
  (patch-resolve) 0= if 2drop exit then
  parse-word dup 0= if 2drop 2drop 2drop exit then
  $find 0= if type ."  not found" cr 2drop 2drop exit then
  (patch)
  ;


\ 7.5.3.4    Forth source-level debugger

variable (trace-mode?)
0 (trace-mode?) !

: debug    ( "old-name< >" -- )
  parse-word
  $find
  0 = if
    ." could not locate word for debugging"
    2drop
  else
    (debug
  then
  ;

: stepping    ( -- )
  0 (trace-mode?) !
  ;

: tracing    ( -- )
  -1 (trace-mode?) !
  ;

: debug-off    ( -- )
  (debug-off)
  ;

: resume    ( -- )
  1 to terminate?
  ;
