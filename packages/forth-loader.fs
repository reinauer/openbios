\
\ OpenBIOS Forth source loader (IEEE 1275-1994 7.6.2)
\
\ Copyright (C) 2004-2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" forth-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" state-valid" find-xt value state-valid-xt
" load-state" find-xt value load-state-xt
" >ls.entry" find-xt value ls-entry-xt
" >ls.file-size" find-xt value ls-size-xt
" >ls.file-type" find-xt value ls-type-xt
" load-size" find-xt value load-size-xt
" forth" find-xt value type-forth-xt
" (arch-init-program)" find-xt value arch-init-xt

: get-load-base ( -- addr )
  " load-base" $find if execute else 2drop 0 then
;

: get-load-size ( -- size )
  load-size-xt ?dup if execute else 0 then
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

: get-ls-size ( -- val )
  load-state-xt execute ls-size-xt execute @
;

: set-ls-type ( val -- )
  load-state-xt execute ls-type-xt execute !
;

: type-forth ( -- n )
  type-forth-xt execute
;

0 value fl-dev
0 value fl-seek-xt
0 value fl-read-xt
0 value fl-tell-xt

: dev-seek ( lo hi -- status )
  fl-seek-xt fl-dev call-package
;

: dev-read ( buf len -- actual )
  fl-read-xt fl-dev call-package
;

0 value nul-idx

\ Scan chunk for first NUL byte; return trimmed length and nul-found?
: scan-nul ( addr len -- trimmed-len nul? )
  0 to nul-idx
  begin dup nul-idx u> while
    over nul-idx + c@ 0= if
      2drop nul-idx true exit
    then
    nul-idx 1+ to nul-idx
  repeat
  2drop nul-idx false
;

\ Read raw device in 512-byte chunks up to 64 KiB (stopping at EOF or NUL)
: read-raw-forth ( dest -- size )
  0 0 dev-seek 0< if drop 0 exit then
  0                                     \ ( dest total )
  begin dup h# 10000 u< while
    2dup + h# 200 dev-read              \ ( dest total actual )
    dup 0<= if drop nip exit then
    2 pick 2 pick + over scan-nul       \ ( dest total actual trimmed nul? )
    if
      nip + nip exit
    then
    drop +
  repeat
  nip
;

external

: open ( -- true )
  true
;

: close ( -- )
;

\ IEEE 1275-1994: Forth source files begin with "\ " (backslash + space)
: probe-image ( addr -- flag )
  dup c@ h# 5c = swap 1+ c@ h# 20 = and
;

\ Load Forth source from raw device or file ihandle into load-base
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip
  0 set-state-valid

  dup to fl-dev
  dup ihandle>phandle " seek" rot find-method 0= if drop 0 exit then
  to fl-seek-xt
  dup ihandle>phandle " read" rot find-method 0= if drop 0 exit then
  to fl-read-xt
  ihandle>phandle " tell" rot find-method if to fl-tell-xt else 0 to fl-tell-xt then

  0 0 dev-seek 0< if 0 exit then

  \ Peek first 2 bytes for "\ " magic
  2 alloc-mem dup 0= if exit then
  dup 2 dev-read 2 <> if
    2 free-mem 0 exit
  then
  dup probe-image 0= if
    2 free-mem 0 exit
  then
  2 free-mem

  ." Loading forth source ..."

  \ Determine file size via seek(-1) + tell if supported, else stream chunks
  0
  fl-tell-xt if
    -1 -1 dev-seek 0>= if
      fl-tell-xt fl-dev call-package drop \ ( 0 size.lo )
      dup 0> if nip then
    then
  then

  dup 0> if
    0 0 dev-seek 0< if drop 0 exit then
    get-load-base over dev-read over <> if
      ." Can't read forth text" cr
      drop 0 exit
    then
  else
    drop
    get-load-base read-raw-forth
    dup 0= if
      ." Can't read forth text" cr
      exit
    then
  then

  \ NUL-terminate buffer
  0 get-load-base 2 pick + c!
  ." ok" cr

  dup set-ls-size
  type-forth set-ls-type
;

: init-program ( -- )
  \ Ensure file size is populated when loaded via a filesystem package
  get-ls-size 0= if
    get-load-size set-ls-size
  then
  get-load-base set-ls-entry
  type-forth set-ls-type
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
