\ tag: forth interpreter
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ 7.3.4.6 Display pause

0 value interactive?
0 value terminate?
0 value lines/page
0 value (#lines-out)

: exit? ( -- flag )
  interactive? 0= lines/page 0<= or if
    false exit
  then
  (#lines-out) 1+ dup to (#lines-out)
  lines/page 1- 1 max < if
    false exit
  then
  0 to (#lines-out)
  s" More [<space>,<cr>,q]? " type
  key
  cr
  case
    71 of true endof   \ 'q'
    51 of true endof   \ 'Q'
    03 of true endof   \ Ctrl-C
    1b of true endof   \ ESC
    0d of lines/page 2 - 0 max to (#lines-out) false endof
    0a of lines/page 2 - 0 max to (#lines-out) false endof
    false swap
  endcase ;

\ 7.3.9.2.4 Miscellaneous dictionary

defer sys-debug
' drop is sys-debug

\ 7.6.6 Symbolic debugging. A program can install its own words here.
defer sym>value ( addr len -- addr len false | n true )
' false is sym>value

defer value>sym ( n1 -- n1 false | n2 addr len true )
' false is value>sym

: interpret ( -- )
  begin
    parse-word dup 0>
  while
    $find if
      dup immediate? state @ 0= or if
        execute
      else
        compile,
      then
    else
      2dup $number if
        sym>value if
          1 handle-lit
        else
          source nip >in !
          type 3a emit
          -13 throw
        then
      else
        -rot 2drop 1 handle-lit
      then
    then
    depth 200 >= if -3 throw then
    depth 0<     if -4 throw then
  repeat
  2drop ;

: (refill-ib) ( -- )
  ib #ib @ expect
  span @ src-len !
  0 >in ! ;

: print-status ( exception -- )
  space
  ?dup if
    dup sys-debug
    case
       -1 of s" Aborted." type endof
       -2 of s" Aborted." type endof
       -3 of s" Stack Overflow." type clear endof
       -4 of s" Stack Underflow." type clear endof
       -5 of s" Return Stack Overflow." type endof
       -6 of s" Return Stack Underflow." type endof
       -8 of s" dictionary full." type endof
      -13 of s" undefined word." type endof
      -15 of s" out of memory." type endof
      -21 of s" undefined method." type endof
      -22 of s" no such device." type endof
      dup s" Exception #" type .
    endcase
    0 state !
    locals-cancel
    tmp-cancel
  else
    state @ 0= if s" ok" else s" compiled" then type
  then
  cr ;

defer status
' noop is status

: print-prompt ( -- )
  0 to (#lines-out)
  0 #line !
  status
  depth . 3e emit space ;

\ A line for the prompt. A break on a serial line ends this with an exception.
: (read-command) ( -- interpret? )
  ib #ib @ 0 fill
  (refill-ib)

  s" (check-command-security)" $find if
    ib span @ rot execute
  else
    2drop true
  then ;

defer outer-interpreter
:noname
  (fence) 0= if here to (fence) then
  cr
  begin
    print-prompt
    ['] (read-command) catch ?dup if
      print-status
    else
      if ['] interpret catch print-status then
    then
    terminate?
  until
; is outer-interpreter

\ 7.3.8.5 Other control flow commands

: (eval-line) ( str len -- )
  src-addr @ >r src-len @ >r >in @ >r source-id >r span @ >r
  -1 to source-id
  dup span ! src-len ! src-addr ! 0 >in !
  ['] interpret catch
  r> span ! r> to source-id r> >in ! r> src-len ! r> src-addr !
  throw ;

: evaluate ( str len -- ??? )
  2dup + -rot
  over + over ?do
    i c@ dup 0a = swap 0d = or if
      i over -
      rot >r
      (eval-line)
      r>
      i 1+
    then
  loop
  swap over - (eval-line) ;

: eval evaluate ;
