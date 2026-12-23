\
\ OpenBIOS SPARC a.out program loader (IEEE 1275 / Sun OBP FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2003 SONE Takeshi
\   Copyright (C) 2010 Mark Cave-Ayland
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" aout-loader" device-name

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
" aout" find-xt value type-aout-xt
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

: type-aout ( -- n )
  type-aout-xt execute
;

\ Unaligned big-endian readers
: get-be16 ( addr -- u )
  dup 1+ c@ swap c@ bwjoin
;

: get-be32 ( addr -- u )
  dup 2+ get-be16 swap get-be16 wljoin
;

\ SPARC a.out constants (from arch/sparc{32,64}/a.out.h)
h# 20   constant aout-hdr-sz            \ sizeof(struct exec) = 32
h# 2000 constant sparc-pgsize           \ 8 KiB Sun4/SPARC segment size
h# 0107 constant aout-omagic            \ 0407 impure executable
h# 0108 constant aout-nmagic            \ 0410 pure executable
h# 010b constant aout-zmagic            \ 0413 demand-paged executable
h# 00cc constant aout-qmagic            \ 0314 header-in-text executable

: addr-fixup ( addr -- addr' )
  h# 00ffffff and
;

0 value ao-dev
0 value ao-seek-xt
0 value ao-read-xt
0 value ao-hdrbuf
0 value ao-offs
0 value ao-magic
0 value ao-text
0 value ao-data
0 value ao-entry
0 value ao-txtoff
0 value ao-txtaddr
0 value ao-dataddr
0 value ao-size
0 value ao-base

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Check if memory at addr holds a SPARC a.out header (a_info @ +2)
: probe-image ( addr -- flag )
  2+ get-be16
  dup aout-omagic = swap
  dup aout-nmagic = swap
  dup aout-zmagic = swap
      aout-qmagic =
  or or or
;

\ Scan raw device for a SPARC a.out image and load it at load-base
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip
  0 set-state-valid

  dup to ao-dev
  dup ihandle>phandle " seek" rot find-method 0= if drop 0 exit then
  to ao-seek-xt
  ihandle>phandle " read" rot find-method 0= if 0 exit then
  to ao-read-xt

  aout-hdr-sz alloc-mem to ao-hdrbuf
  ao-hdrbuf 0= if 0 exit then

  0 to ao-offs
  false
  begin ao-offs h# 2000 u< over 0= and while
    ao-offs 0 ao-seek-xt ao-dev call-package 0>= if
      ao-hdrbuf aout-hdr-sz ao-read-xt ao-dev call-package aout-hdr-sz = if
        ao-hdrbuf probe-image if
          drop true
        else
          ao-offs h# 200 + to ao-offs
        then
      else
        h# 2000 to ao-offs
      then
    else
      h# 2000 to ao-offs
    then
  repeat

  0= if
    ao-hdrbuf aout-hdr-sz free-mem 0 exit
  then

  ao-hdrbuf 2+    get-be16 to ao-magic
  ao-hdrbuf 4 +   get-be32 to ao-text
  ao-hdrbuf 8 +   get-be32 to ao-data
  ao-hdrbuf h# 14 + get-be32 to ao-entry

  \ SunOS bootblock quirk
  ao-text h# 30800007 = if
    h# 10000 to ao-text
  then

  \ Compute N_TXTOFF, N_TXTADDR, N_DATADDR
  ao-magic aout-zmagic = if 0 else aout-hdr-sz then to ao-txtoff
  ao-magic aout-zmagic = ao-entry sparc-pgsize u< and if
    0
  else
    sparc-pgsize
  then to ao-txtaddr

  ao-magic aout-omagic = if
    ao-txtaddr ao-text +
  else
    ao-txtaddr ao-text + sparc-pgsize 1- + sparc-pgsize 1- invert and
  then to ao-dataddr

  ao-magic aout-nmagic = if
    ao-dataddr addr-fixup ao-data addr-fixup +
  else
    ao-text addr-fixup ao-data addr-fixup +
  then
  d# 7680 max to ao-size

  get-load-base to ao-base
  ao-hdrbuf ao-base aout-hdr-sz move
  ao-hdrbuf aout-hdr-sz free-mem

  ." Loading a.out image..." cr
  ao-offs ao-txtoff + 0 ao-seek-xt ao-dev call-package 0< if 0 exit then

  ao-magic aout-nmagic = if
    ao-base ao-txtoff + ao-text ao-read-xt ao-dev call-package
    ao-text <> if 0 exit then
    ao-base ao-dataddr + ao-data ao-read-xt ao-dev call-package
    ao-data <> if 0 exit then
  else
    ao-base ao-txtoff + ao-size ao-read-xt ao-dev call-package
    ao-size <> if 0 exit then
  then

  ao-size set-ls-size
  type-aout set-ls-type
  ao-size
;

\ Relocate a.out image down by sizeof(struct exec) (OBP / NeXTSTEP convention)
: init-program ( -- )
  get-load-base to ao-base
  get-ls-size dup 0= if
    drop get-load-size dup set-ls-size
  then
  to ao-size

  ao-base ao-base aout-hdr-sz - ao-size move

  ao-base set-ls-entry
  type-aout set-ls-type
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
