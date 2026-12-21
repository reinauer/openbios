\ tag: NVRAMRC script editor
\ 
\ this code implements IEEE 1275-1994 ch. 7.4.4.2
\ 
\ Copyright (C) 2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ 7.4.4.2 The script

h# 800 constant nvbuf-size
create nvbuf nvbuf-size allot
0 value nvlen
0 value nvcur
0 value nv-active?
0 value nv-last-cr?

: (nv-load-nvramrc) ( -- )
  nvbuf nvbuf-size 0 fill
  nvramrc nvbuf-size min dup to nvlen
  dup to nvcur
  nvbuf swap move
  true to nv-active?
;

: (nv-cur-lineno) ( -- n )
  0
  nvcur 0 ?do
    nvbuf i + c@ 0a = if 1+ then
  loop
;

: (nv-prompt) ( -- )
  base @ >r decimal
  (nv-cur-lineno) 3 .r ." : "
  r> base !
;

: (nv-show) ( -- )
  base @ >r decimal
  0 0 3 .r ." : "
  nvlen 0 ?do
    nvbuf i + c@ dup 0a = if
      drop cr
      1+ dup 3 .r ." : "
    else
      emit
    then
  loop
  drop cr
  r> base !
;

: (nv-line-start) ( pos -- start )
  begin dup 0> while
    dup 1- nvbuf + c@ 0a = if exit then
    1-
  repeat
;

: (nv-line-end) ( pos -- end )
  begin dup nvlen < while
    dup nvbuf + c@ 0a = if exit then
    1+
  repeat
;

: (nv-insert-char) ( ch -- )
  nvlen nvbuf-size >= if drop exit then
  nvcur nvlen < if
    nvbuf nvcur + dup 1+ nvlen nvcur - move
  then
  nvbuf nvcur + c!
  nvlen 1+ to nvlen
  nvcur 1+ to nvcur
;

: (nv-delete-back) ( -- )
  nvcur 0<= if exit then
  nvcur 1- nvbuf + c@
  nvcur nvlen < if
    nvbuf nvcur + dup 1- swap nvlen nvcur - move
  then
  nvcur 1- to nvcur
  nvlen 1- to nvlen
  0a <> if
    8 emit bl emit 8 emit
  then
;

: (nv-delete-fwd) ( -- )
  nvcur nvlen >= if exit then
  nvcur 1+ nvlen < if
    nvbuf nvcur + 1+ nvbuf nvcur + nvlen nvcur - 1- move
  then
  nvlen 1- to nvlen
;

: (nv-kill-eol) ( -- )
  nvcur (nv-line-end) nvcur - dup 0<= if drop exit then
  >r
  nvcur r@ + nvlen < if
    nvbuf nvcur + r@ + nvbuf nvcur + nvlen nvcur - r@ - move
  then
  nvlen r> - to nvlen
;

: (nv-kill-line) ( -- )
  nvcur (nv-line-start)
  dup (nv-line-end)
  dup nvlen < if 1+ then
  over - dup 0<= if 2drop exit then
  ( start del-len )
  >r dup to nvcur
  dup r@ + nvlen < if
    nvbuf over + r@ + nvbuf 2 pick + nvlen 3 pick - r@ - move
  then
  drop
  nvlen r> - to nvlen
;

: nvedit    ( -- )
  nv-active? 0= if
    (nv-load-nvramrc)
  then
  nvlen to nvcur
  false to nv-last-cr?
  cr ." Type ^C to exit nvedit" cr
  nvlen 0> if
    (nv-show)
  then
  (nv-prompt)
  begin
    key
    dup 0a = nv-last-cr? and if
      drop false to nv-last-cr?
    else
      false to nv-last-cr?
      case
        03 of cr exit endof
        0d of true to nv-last-cr? 0a (nv-insert-char) cr (nv-prompt) endof
        0a of 0a (nv-insert-char) cr (nv-prompt) endof
        08 of (nv-delete-back) endof
        7f of (nv-delete-back) endof
        04 of (nv-delete-fwd) endof
        01 of nvcur (nv-line-start) to nvcur endof
        05 of nvcur (nv-line-end) to nvcur endof
        02 of nvcur 0> if nvcur 1- to nvcur then endof
        06 of nvcur nvlen < if nvcur 1+ to nvcur then endof
        0b of (nv-kill-eol) endof
        15 of (nv-kill-line) cr (nv-prompt) endof
        0c of cr (nv-show) (nv-prompt) endof
        09 of 09 (nv-insert-char) 09 emit endof
        dup 20 7e between if
          dup (nv-insert-char) dup emit
        then
      endcase
    then
  again
;

: nvstore    ( -- )
  nv-active? 0= if exit then
  nvbuf nvlen s" nvramrc" $setenv
  nvbuf nvbuf-size 0 fill
  0 to nvlen
  0 to nvcur
  false to nv-active?
;

: nvquit    ( -- )
  nvbuf nvbuf-size 0 fill
  0 to nvlen
  0 to nvcur
  false to nv-active?
;

: nvrecover    ( -- )
  (nv-load-nvramrc)
;

: nvrun    ( -- )
  nv-active? 0= if exit then
  nvlen 0> if
    nvbuf nvlen ['] evaluate catch ?dup if
      0 state !
      ." nvrun: exception " . cr
      2drop
    then
  then
;
