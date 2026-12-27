\
\ OpenBIOS FCode program loader (IEEE 1275-1994 7.6.2)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2009-2010 OpenBIOS contributors
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" fcode-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" state-valid" find-xt value state-valid-xt
" load-state" find-xt value load-state-xt
" >ls.entry" find-xt value ls-entry-xt
" >ls.file-size" find-xt value ls-size-xt
" >ls.file-type" find-xt value ls-type-xt
" fcode" find-xt value type-fcode-xt
" (arch-init-program)" find-xt value arch-init-xt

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

: type-fcode ( -- n )
  type-fcode-xt execute
;

\ Check whether byte is an IEEE 1275 FCode start token
: fcode-magic? ( byte -- flag )
  dup h# f0 = swap                      \ start0
  dup h# f1 = swap                      \ start1
  dup h# f2 = swap                      \ start2
  dup h# f3 = swap                      \ start4
      h# fd =                           \ version1
  or or or or
;

\ Unaligned big-endian 16/32-bit fetch
: get-be16 ( addr -- u )
  dup 1+ c@ swap c@ bwjoin
;

: get-be32 ( addr -- u )
  dup 2+ get-be16 swap get-be16 wljoin
;

0 value fc-dev
0 value fc-seek-xt
0 value fc-read-xt

: dev-seek ( offs -- status )
  0 fc-seek-xt fc-dev call-package
;

: dev-read ( buf len -- actual )
  fc-read-xt fc-dev call-package
;

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Check if memory at addr holds a valid IEEE 1275 FCode image header
: probe-image ( addr -- flag )
  dup c@ fcode-magic? 0= if
    drop false exit
  then
  \ Byte 1 is the format, 8 in IEEE 1275. The tokenizer of Sun writes a 3, which
  \ is what the boot blocks of Solaris have. Bytes 4..7 are the length, >= 8.
  dup 1+ c@ dup h# 08 = swap 3 = or 0= if
    drop false exit
  then
  4 + get-be32 8 u>=
;

\ Scan raw device for an FCode image and load it at load-base
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip                                   \ use load-base directly
  0 set-state-valid

  dup to fc-dev
  dup ihandle>phandle " seek" rot find-method 0= if drop 0 exit then
  to fc-seek-xt
  ihandle>phandle " read" rot find-method 0= if 0 exit then
  to fc-read-xt

  8 alloc-mem                           \ ( hdr-buf )
  dup 0= if exit then

  0                                     \ ( hdr-buf offset )
  begin dup h# 2000 u< while            \ scan first 16 * 512 bytes
    dup dev-seek 0>= if
      over 8 dev-read 8 = if
        over probe-image if
          \ Found FCode header at offset
          over 4 + get-be32             \ ( hdr-buf offset size )
          rot 8 free-mem                \ ( offset size )
          swap dev-seek 0< if drop 0 exit then
          cr ." Loading FCode image..." cr
          get-load-base over dev-read   \ ( size actual )
          over <> if
            ." Can't read FCode image" cr
            drop 0 exit
          then
          dup set-ls-size
          type-fcode set-ls-type
          exit
        then
      else
        drop 8 free-mem 0 exit
      then
    else
      drop 8 free-mem 0 exit
    then
    h# 200 +
  repeat
  drop 8 free-mem 0
;

: init-program ( -- )
  get-load-base set-ls-entry
  type-fcode set-ls-type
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
