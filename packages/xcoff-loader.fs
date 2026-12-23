\
\ OpenBIOS XCOFF program loader (IEEE 1275 / PowerPC FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2009 Laurent Vivier (Laurent@vivier.eu)
\   From original XCOFF loader by Steven Noonan <steven@uplinklabs.net>
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" xcoff-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" state-valid" find-xt value state-valid-xt
" load-state" find-xt value load-state-xt
" >ls.entry" find-xt value ls-entry-xt
" >ls.file-size" find-xt value ls-size-xt
" >ls.file-type" find-xt value ls-type-xt
" xcoff" find-xt value type-xcoff-xt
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

: type-xcoff ( -- n )
  type-xcoff-xt execute
;

\ Unaligned big-endian readers
: get-be16 ( addr -- u )
  dup 1+ c@ swap c@ bwjoin
;

: get-be32 ( addr -- u )
  dup 2+ get-be16 swap get-be16 wljoin
;

\ Exact NUL-terminated section name match against 8-byte s_name field
0 value nm-len
0 value nm-idx

: sec-name=? ( s_name str len -- flag )
  to nm-len
  0 to nm-idx
  begin nm-idx nm-len u< while
    over nm-idx + c@ over nm-idx + c@ <> if
      2drop false exit
    then
    nm-idx 1+ to nm-idx
  repeat
  drop
  nm-len 8 u< if
    nm-len + c@ 0=
  else
    drop true
  then
;

\ Check XCOFF magic: U802WRMAGIC (0x02da), U802ROMAGIC (0x02df),
\ U802TOCMAGIC (0x02e1), or U802TOMAGIC (0x01df)
: xcoff-magic? ( u16 -- flag )
  dup h# 01df = swap
  dup h# 02da = swap
  dup h# 02df = swap
      h# 02e1 =
  or or or
;

\ XCOFF header sizes (all big-endian)
h# 14 constant coff-fhdr-sz              \ sizeof(COFF_filehdr_t) = 20
h# 48 constant coff-ahdr-sz              \ sizeof(COFF_aouthdr_t) = 72
h# 5c constant coff-scn-off              \ 20 + 72 = 92
h# 28 constant coff-scn-sz               \ sizeof(COFF_scnhdr_t) = 40

0 value xc-base
0 value xc-nscns
0 value xc-entry-ptr
0 value xc-idx
0 value xc-sh
0 value xc-vaddr
0 value xc-size
0 value xc-scnptr

0 value xc-dev
0 value xc-seek-xt
0 value xc-read-xt
0 value xc-offs
0 value xc-hdrbuf
0 value xc-shbuf
0 value xc-shtbl-sz
0 value xc-img-end

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Validate XCOFF file header + optional a.out header at addr
: probe-image ( addr -- flag )
  dup get-be16 dup xcoff-magic? 0= if
    2drop false exit
  then
  \ If magic != 0x01df, require COFF_F_EXEC (bit 1) in f_flags (+0x12)
  h# 01df <> if
    dup h# 12 + get-be16 2 and 0= if
      drop false exit
    then
  then
  \ f_opthdr (+0x10) must equal sizeof(COFF_aouthdr_t) (0x48)
  dup h# 10 + get-be16 coff-ahdr-sz <> if
    drop false exit
  then
  \ Optional a.out header magic (+0x14) must equal AOUT_MAGIC (0x010b)
  coff-fhdr-sz + get-be16 h# 010b =
;

\ Scan raw device for an XCOFF image and load it into load-base
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip
  0 set-state-valid

  dup to xc-dev
  dup ihandle>phandle " seek" rot find-method 0= if drop 0 exit then
  to xc-seek-xt
  ihandle>phandle " read" rot find-method 0= if 0 exit then
  to xc-read-xt

  coff-scn-off alloc-mem to xc-hdrbuf
  xc-hdrbuf 0= if 0 exit then

  0 to xc-offs
  false
  begin xc-offs h# 2000 u< over 0= and while
    xc-offs 0 xc-seek-xt xc-dev call-package 0>= if
      xc-hdrbuf coff-scn-off xc-read-xt xc-dev call-package coff-scn-off = if
        xc-hdrbuf probe-image if
          drop true
        else
          xc-offs h# 200 + to xc-offs
        then
      else
        h# 2000 to xc-offs
      then
    else
      h# 2000 to xc-offs
    then
  repeat

  0= if
    xc-hdrbuf coff-scn-off free-mem 0 exit
  then

  xc-hdrbuf 2+ get-be16 to xc-nscns
  xc-hdrbuf coff-scn-off free-mem

  xc-nscns 0= xc-nscns h# 40 u> or if 0 exit then

  \ Read section headers to compute full image size
  xc-nscns coff-scn-sz * to xc-shtbl-sz
  xc-shtbl-sz alloc-mem to xc-shbuf
  xc-shbuf 0= if 0 exit then

  xc-offs coff-scn-off + 0 xc-seek-xt xc-dev call-package 0< if
    xc-shbuf xc-shtbl-sz free-mem 0 exit
  then
  xc-shbuf xc-shtbl-sz xc-read-xt xc-dev call-package xc-shtbl-sz <> if
    xc-shbuf xc-shtbl-sz free-mem 0 exit
  then

  coff-scn-off xc-shtbl-sz + to xc-img-end
  0 to xc-idx
  begin xc-idx xc-nscns u< while
    xc-shbuf xc-idx coff-scn-sz * + to xc-sh
    xc-sh h# 10 + get-be32 to xc-size
    xc-sh h# 14 + get-be32 to xc-scnptr
    xc-sh " .text" sec-name=? xc-sh " .data" sec-name=? or if
      xc-scnptr xc-size + dup xc-img-end u> if
        to xc-img-end
      else
        drop
      then
    then
    xc-idx 1+ to xc-idx
  repeat

  xc-shbuf xc-shtbl-sz free-mem

  \ Read entire XCOFF image into load-base
  xc-offs 0 xc-seek-xt xc-dev call-package 0< if 0 exit then
  get-load-base xc-img-end xc-read-xt xc-dev call-package
  xc-img-end <> if 0 exit then

  xc-img-end set-ls-size
  type-xcoff set-ls-type
  xc-img-end
;

\ Copy .text/.data sections, zero .bss, resolve TOC entry descriptor
: init-program ( -- )
  get-load-base to xc-base
  xc-base probe-image 0= if exit then

  xc-base 2+ get-be16 to xc-nscns
  xc-base coff-fhdr-sz + h# 10 + get-be32 to xc-entry-ptr

  0 to xc-idx
  begin xc-idx xc-nscns u< while
    xc-base coff-scn-off + xc-idx coff-scn-sz * + to xc-sh
    xc-sh h# 0c + get-be32 to xc-vaddr
    xc-sh h# 10 + get-be32 to xc-size
    xc-sh h# 14 + get-be32 to xc-scnptr

    xc-sh " .text" sec-name=? if
      xc-base xc-scnptr + xc-vaddr xc-size move
      flush-icache-xt ?dup if
        xc-vaddr xc-size rot execute
      then
    else
      xc-sh " .data" sec-name=? if
        xc-base xc-scnptr + xc-vaddr xc-size move
      else
        xc-sh " .bss" sec-name=? if
          xc-vaddr xc-size 0 fill
        then
      then
    then

    xc-idx 1+ to xc-idx
  repeat

  \ XCOFF entry point is the first 32-bit word of the TOC descriptor at ahdr.entry
  xc-entry-ptr get-be32 set-ls-entry
  type-xcoff set-ls-type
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
