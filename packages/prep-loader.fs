\
\ OpenBIOS PReP boot partition loader (PowerPC Reference Platform)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2018 Mark Cave-Ayland
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" prep-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" state-valid" find-xt value state-valid-xt
" load-state" find-xt value load-state-xt
" >ls.entry" find-xt value ls-entry-xt
" >ls.file-size" find-xt value ls-size-xt
" >ls.file-type" find-xt value ls-type-xt
" prep" find-xt value type-prep-xt
" (arch-init-program)" find-xt value arch-init-xt
" (flush-icache-range)" find-xt value flush-icache-xt

: get-load-base ( -- addr )
  " load-base" $find if execute else 2drop 0 then
;

: set-state-valid ( flag -- )
  state-valid-xt execute !
;

: set-ls-entry ( val -- )
  load-state-xt execute ls-entry-xt execute !
;

: set-ls-size ( val -- )
  load-state-xt execute ls-size-xt execute !
;

: set-ls-type ( val -- )
  load-state-xt execute ls-type-xt execute !
;

: get-ls-type ( -- val )
  load-state-xt execute ls-type-xt execute @
;

: type-prep ( -- n )
  type-prep-xt execute
;

\ Unaligned little-endian 16/32-bit fetch
: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
;

0 value pr-dev
0 value pr-seek-xt
0 value pr-read-xt
0 value pr-base
0 value pr-entry-offs
0 value pr-len
0 value pr-offs

external

: open ( -- true )
  true
;

: close ( -- )
;

\ PReP bootloaders are executed directly; match only if load detected PReP
: probe-image ( addr -- flag )
  drop
  get-ls-type type-prep =
;

\ Load PReP boot image: block 2 (offset 512) holds LE32 entry offset and length
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip
  0 set-state-valid

  dup to pr-dev
  dup ihandle>phandle " seek" rot find-method 0= if drop 0 exit then
  to pr-seek-xt
  ihandle>phandle " read" rot find-method 0= if 0 exit then
  to pr-read-xt

  get-load-base to pr-base

  \ Read block 2 (offset 512) containing the PReP boot info header
  h# 200 0 pr-seek-xt pr-dev call-package 0< if 0 exit then
  pr-base h# 200 pr-read-xt pr-dev call-package h# 200 <> if 0 exit then

  pr-base get-le32 to pr-entry-offs
  pr-base 4 + get-le32 to pr-len
  \ The program is behind the two header blocks. Anything else is no image
  pr-entry-offs h# 400 u< pr-entry-offs pr-len u< 0= or if 0 exit then

  \ Load entire image starting at offset 0
  0 0 pr-seek-xt pr-dev call-package 0< if 0 exit then
  0 to pr-offs
  begin pr-offs pr-len u< while
    pr-base pr-offs + h# 200 pr-read-xt pr-dev call-package
    dup 0<= if drop pr-offs to pr-len else pr-offs + to pr-offs then
  repeat

  pr-offs 0= if 0 exit then

  flush-icache-xt ?dup if
    pr-base pr-len rot execute
  then

  pr-base pr-entry-offs + set-ls-entry
  pr-len set-ls-size
  type-prep set-ls-type
  pr-len
;

: init-program ( -- )
  \ Entry point is already set by load; configure CPU context
  arch-init-xt ?dup if execute then
  -1 set-state-valid
;

headerless

" register-loader" $find if
  execute
else
  2drop
then

end0
