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
0 value nvkill
0 value nvklen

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

: (nv-save-kill) ( start len -- )
  dup 0<= if 2drop exit then
  nvkill 0= if
    nvbuf-size alloc-mem dup 0= if drop 2drop exit then
    to nvkill
  then
  nvbuf-size min dup to nvklen
  swap nvbuf + nvkill rot move
;

: (nv-kill-range) ( start end -- )
  over - dup 0<= if 2drop exit then
  2dup (nv-save-kill)
  >r dup to nvcur
  dup r@ + nvlen < if
    nvbuf over + r@ + nvbuf 2 pick + nvlen 3 pick - r@ - move
  then
  drop
  nvlen r> - to nvlen
;

: (nv-kill-eol) ( -- )
  nvcur (nv-line-end)
  dup nvcur = if
    dup nvlen < if 1+ then
  then
  nvcur swap (nv-kill-range)
;

: (nv-kill-line) ( -- )
  nvcur (nv-line-start)
  dup (nv-line-end)
  dup nvlen < if 1+ then
  (nv-kill-range)
;

: (nv-refresh-line) ( -- )
  cr (nv-prompt)
  nvcur (nv-line-start) dup (nv-line-end) over -
  over nvbuf + over type
  + nvcur - 0 ?do 8 emit loop
;

: (nv-prev-line) ( -- )
  nvcur (nv-line-start) dup 0= if drop exit then
  nvcur over - >r
  1- dup (nv-line-start)
  swap over r> + min to nvcur
  drop
  (nv-refresh-line)
;

: (nv-next-line) ( -- )
  nvcur (nv-line-end) dup nvlen >= if drop exit then
  nvcur nvcur (nv-line-start) - >r
  1+ dup (nv-line-end)
  swap r> + min to nvcur
  (nv-refresh-line)
;

: (nv-word-back) ( pos -- pos' )
  begin dup 0> dup if drop dup 1- nvbuf + c@ bl <= then while 1- repeat
  begin dup 0> dup if drop dup 1- nvbuf + c@ bl >  then while 1- repeat
;

: (nv-word-fwd) ( pos -- pos' )
  begin dup nvlen < dup if drop dup nvbuf + c@ bl <= then while 1+ repeat
  begin dup nvlen < dup if drop dup nvbuf + c@ bl >  then while 1+ repeat
;

: (nv-yank) ( -- )
  nvkill 0= nvklen 0<= or if exit then
  nvklen 0 ?do
    nvkill i + c@ (nv-insert-char)
  loop
  (nv-refresh-line)
;

: (nv-csi) ( -- )
  key case
    h# 41 of (nv-prev-line) endof
    h# 42 of (nv-next-line) endof
    h# 43 of nvcur nvlen < if nvcur 1+ to nvcur then endof
    h# 44 of nvcur 0> if nvcur 1- to nvcur then endof
    h# 48 of nvcur (nv-line-start) to nvcur endof
    h# 46 of nvcur (nv-line-end) to nvcur endof
  endcase
;

: (nv-esc) ( -- )
  key case
    h# 42 of nvcur (nv-word-back) to nvcur endof
    h# 62 of nvcur (nv-word-back) to nvcur endof
    h# 46 of nvcur (nv-word-fwd) to nvcur endof
    h# 66 of nvcur (nv-word-fwd) to nvcur endof
    h# 44 of nvcur dup (nv-word-fwd) (nv-kill-range) (nv-refresh-line) endof
    h# 64 of nvcur dup (nv-word-fwd) (nv-kill-range) (nv-refresh-line) endof
    h# 48 of nvcur dup (nv-word-back) swap (nv-kill-range) (nv-refresh-line) endof
    h# 68 of nvcur dup (nv-word-back) swap (nv-kill-range) (nv-refresh-line) endof
    h# 08 of nvcur dup (nv-word-back) swap (nv-kill-range) (nv-refresh-line) endof
    h# 7f of nvcur dup (nv-word-back) swap (nv-kill-range) (nv-refresh-line) endof
    h# 5b of (nv-csi) endof
  endcase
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
        1b of (nv-esc) endof
        0d of true to nv-last-cr? 0a (nv-insert-char) cr (nv-prompt) endof
        0a of 0a (nv-insert-char) cr (nv-prompt) endof
        0f of 0a (nv-insert-char) nvcur 1- to nvcur (nv-refresh-line) endof
        08 of (nv-delete-back) endof
        7f of (nv-delete-back) endof
        04 of (nv-delete-fwd) endof
        01 of nvcur (nv-line-start) to nvcur endof
        05 of nvcur (nv-line-end) to nvcur endof
        02 of nvcur 0> if nvcur 1- to nvcur then endof
        06 of nvcur nvlen < if nvcur 1+ to nvcur then endof
        0e of (nv-next-line) endof
        10 of (nv-prev-line) endof
        0b of (nv-kill-eol) (nv-refresh-line) endof
        15 of (nv-kill-line) cr (nv-prompt) endof
        17 of nvcur dup (nv-word-back) swap (nv-kill-range) (nv-refresh-line) endof
        19 of (nv-yank) endof
        11 of key dup (nv-insert-char) dup 20 7e between if emit else drop then endof
        12 of (nv-refresh-line) endof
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
  nv-active? if
    ." Discard nvramrc edits [y/n]? "
    key dup emit cr
    upc ascii Y <> if exit then
  then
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
