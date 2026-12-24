\
\ PE32+ program loader for UEFI (IEEE 1275-1994 FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" pe-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" load-size" find-xt value load-size-xt

: get-le16 ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: get-le32 ( addr -- u32 )
  dup get-le16 swap 2+ get-le16 wljoin
;

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Probe load-base for a PE32+ file with one of the EFI subsystems
: probe-image ( addr -- flag )
  load-size-xt ?dup 0= if drop false exit then
  execute                              ( addr size )
  dup h# 40 u< if 2drop false exit then
  over get-le16 h# 5a4d <> if 2drop false exit then      \ "MZ"
  over h# 3c + get-le32                ( addr size offs )
  \ All fields used here are in the first 0x60 bytes
  tuck h# 60 + u< if 2drop false exit then
  +                                    ( pe-hdr )
  dup get-le32 h# 4550 <> if drop false exit then        \ "PE"
  dup h# 18 + get-le16 h# 20b <> if drop false exit then
  h# 5c + get-le16 d# 10 d# 13 between
;

: init-program ( -- )
  " (efi-init-program)" find-xt ?dup if execute then
;

headerless

\ Register this loader package with the Forth loader list
" register-loader" find-xt ?dup if execute then

end0
