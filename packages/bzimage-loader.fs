\
\ OpenBIOS Linux x86/x86-64 bzImage program loader (IEEE 1275-1994 FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" bzimage-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" load-size" find-xt value load-size-xt
" (x86-bzimage-init)" find-xt value x86-bzimage-init-xt

: get-le16 ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Probe load-base for a Linux x86/x86-64 bzImage/zImage header (protocol >= 2.00)
: probe-image ( addr -- flag )
  load-size-xt ?dup 0= if drop false exit then
  execute h# 230 < if drop false exit then
  dup h# 1fe + get-le16 h# aa55 <> if drop false exit then
  dup h# 202 + c@ h# 48 <> if drop false exit then       \ 'H'
  dup h# 203 + c@ h# 64 <> if drop false exit then       \ 'd'
  dup h# 204 + c@ h# 72 <> if drop false exit then       \ 'r'
  dup h# 205 + c@ h# 53 <> if drop false exit then       \ 'S'
  h# 206 + get-le16 h# 200 >=
;

: init-program ( -- )
  x86-bzimage-init-xt ?dup if
    execute
  else
    " (x86-bzimage-init)" find-xt ?dup if
      dup to x86-bzimage-init-xt
      execute
    then
  then
;

headerless

\ Register this loader package with the Forth loader list
" register-loader" find-xt ?dup if execute then

end0
