\
\ OpenBIOS AFFS (Amiga Fast / Old File System) filesystem package
\ (IEEE 1275-1994 FCode)
\
\ Supports:
\   - Amiga OFS (DOS\0, DOS\2, DOS\4, DOS\6) with 24-byte T_DATA header
\     stripping (488 B payload per block)
\   - Amiga FFS (DOS\1, DOS\3, DOS\5, DOS\7) with raw 512 B data blocks
\   - INTL Latin-1 case-insensitive hashing and filename comparison
\     (224..254 except 247)
\   - DIRCACHE (DOS\4..DOS\7) read-only hash-table traversal
\   - >72-block files via FileKeyExtension (T_LIST = 16) chain
\   - Hash-chain collision resolution (hashchain)
\   - dir with Amiga 1978-epoch -> UTC timestamps, load, seek, tell,
\     offset, block-size, volume-name, get-path, get-fstype ("AFFS")
\
\ Copyright (C) 2026 Stefan Reinauer
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2004 Stefan Reinauer
\   Copyright (C) 2004 Samuel Rydh
\   Copyright (C) 2010 Mark Cave-Ayland
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" affs-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

d# 512     constant affs-blk-sz
d# 488     constant ofs-pay-sz
d# 24      constant ofs-hdr-sz
d# 72      constant affs-ht-sz
d# 2922    constant amiga-epoch-days    \ Days from 1970-01-01 to 1978-01-01

h# 444f5300 constant dos-magic-base     \ "DOS\0"
h# ff00 h# ffff wljoin constant dos-magic-mask

2          constant t-short
8          constant t-data
d# 16      constant t-list

1          constant st-root
2          constant st-userdir
h# fffd h# ffff wljoin constant st-file \ -3 as 32-bit unsigned

\ -------------------------------------------------------------------------
\ Per-instance open state
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value inst-dos-flags
0 instance value inst-ffs?
0 instance value inst-intl?
0 instance value inst-root-blk
0 instance value inst-ht-sz

0 instance value inst-file-hdr-blk
0 instance value inst-file-size
0 instance value inst-file-pos
0 instance value inst-is-dir?

0 instance value inst-cache-ext-idx
0 instance value inst-cache-ext-blk
0 instance value inst-cache-loaded
0 instance value inst-cache-buf         \ 512 B cached T_SHORT/T_LIST block

0 instance value inst-vol-buf           \ 32 B volume name
0 instance value inst-vol-len
0 instance value inst-path-buf          \ 256 B path
0 instance value inst-path-len

\ -------------------------------------------------------------------------
\ Byte-order, checksum, string, and Amiga hash helpers
\ -------------------------------------------------------------------------

: get-be16 ( addr -- u16 )
  dup 1+ c@ swap c@ bwjoin
;

: get-be32 ( addr -- u32 )
  dup 2+ get-be16 swap get-be16 wljoin
;

: blk-w@ ( blk word-idx -- u32 )
  4 * + get-be32
;

: /string ( addr len n -- addr+n len-n )
  tuck - >r + r>
;

: affs-chksum-ok? ( blk -- flag )
  0 d# 128 0 do
    over i blk-w@ +
  loop
  nip h# ffff h# ffff wljoin and 0=
;

: amiga-upper ( c intl? -- c' )
  swap
  dup h# 61 h# 7b within if
    nip h# 20 - exit
  then
  swap if
    dup h# e0 h# ff within over h# f7 <> and if
      h# 20 -
    then
  then
;

0 value hash-intl?

: affs-hash ( addr len intl? htsize -- bucket )
  >r to hash-intl?
  dup                                   ( addr len h )
  rot rot                               ( h addr len )
  0 ?do
    dup i + c@ hash-intl? amiga-upper   ( h addr uc )
    rot d# 13 * + h# 7ff and            ( addr h' )
    swap
  loop
  drop
  r> mod
;

0 value cmp-intl?

: affs-streq? ( a1 l1 a2 l2 intl? -- flag )
  to cmp-intl?
  rot over <> if drop 2drop false exit then
  0 ?do
    over i + c@ cmp-intl? amiga-upper
    over i + c@ cmp-intl? amiga-upper
    <> if 2drop false unloop exit then
  loop
  2drop true
;

\ -------------------------------------------------------------------------
\ Active volume work context & device I/O
\ -------------------------------------------------------------------------

0 value v-ih
0 value v-seek-xt
0 value v-read-xt
0 value v-part-lo
0 value v-part-hi
0 value v-dos-flags
0 value v-ffs?
0 value v-intl?
0 value v-root-blk
0 value v-ht-sz

: save-inst-ctx ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-dos-flags to inst-dos-flags
  v-ffs? to inst-ffs?
  v-intl? to inst-intl?
  v-root-blk to inst-root-blk
  v-ht-sz to inst-ht-sz
;

: load-inst-ctx ( -- )
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  inst-dos-flags to v-dos-flags
  inst-ffs? to v-ffs?
  inst-intl? to v-intl?
  inst-root-blk to v-root-blk
  inst-ht-sz to v-ht-sz
;

: resolve-ih-io ( ih -- flag )
  dup 0= if drop false exit then
  dup to v-ih
  ihandle>phandle
  dup " seek" rot find-method if to v-seek-xt else drop false exit then
  " read" rot find-method if to v-read-xt else false exit then
  true
;

: read-blk ( bnum buf -- flag )
  swap affs-blk-sz um*
  v-part-lo v-part-hi d+
  v-seek-xt v-ih call-package -1 = if
    drop false exit
  then
  affs-blk-sz v-read-xt v-ih call-package affs-blk-sz =
;

\ -------------------------------------------------------------------------
\ Volume mount (BootBlock + RootBlock validation)
\ -------------------------------------------------------------------------

0 value vm-buf
0 value vm-dtype
0 value vm-rb
0 value vm-vbuf
0 value vm-vlen
0 value vm-tell-xt

: valid-root-blk? ( bnum buf -- flag )
  tuck read-blk 0= if drop false exit then
  dup 0 blk-w@ t-short <> if drop false exit then
  dup d# 127 blk-w@ st-root <> if drop false exit then
  dup 3 blk-w@ dup 1 < over affs-ht-sz > or if
    2drop false exit
  then
  to v-ht-sz
  affs-chksum-ok?
;

: detect-root-fallback ( buf -- bnum true | false )
  v-ih ihandle>phandle " tell" rot find-method if
    to vm-tell-xt
    -1 -1 v-seek-xt v-ih call-package -1 <> if
      vm-tell-xt v-ih call-package        ( buf sz.lo sz.hi )
      affs-blk-sz um/mod nip              ( buf total-blks )
      1+ 2/ dup 2 >= if
        2dup swap valid-root-blk? if
          nip true exit
        then
      then
      drop
    then
  then
  \ Check standard 880 KiB ADF root block (880) if size unavailable
  d# 880 swap valid-root-blk? if d# 880 true else false then
;

: mount-affs-volume ( ih vol-buf -- vol-len true | false )
  to vm-vbuf
  resolve-ih-io 0= if false exit then
  affs-blk-sz alloc-mem to vm-buf
  vm-buf 0= if false exit then

  0 vm-buf read-blk 0= if
    vm-buf affs-blk-sz free-mem false exit
  then

  vm-buf get-be32 to vm-dtype
  vm-dtype dos-magic-mask and dos-magic-base <> if
    vm-buf affs-blk-sz free-mem false exit
  then
  vm-dtype h# ff and dup 7 u> if
    drop vm-buf affs-blk-sz free-mem false exit
  then
  dup to v-dos-flags
  dup 1 and 0<> to v-ffs?
  2 and 0<> to v-intl?

  vm-buf 8 + get-be32 to vm-rb
  0 to v-root-blk
  vm-rb 2 >= if
    vm-rb vm-buf valid-root-blk? if
      vm-rb to v-root-blk
    then
  then
  v-root-blk 0= if
    vm-buf detect-root-fallback if
      to v-root-blk
    else
      vm-buf affs-blk-sz free-mem false exit
    then
  then

  0 to vm-vlen
  vm-vbuf 0<> if
    vm-buf d# 108 4 * + c@ d# 30 min to vm-vlen
    vm-buf d# 108 4 * + 1+ vm-vbuf vm-vlen move
  then
  vm-buf affs-blk-sz free-mem
  vm-vlen true
;

\ -------------------------------------------------------------------------
\ Directory entry lookup & path resolution
\ -------------------------------------------------------------------------

0 value lp-dir-buf
0 value lp-ent-buf
0 value lp-blk
0 value lp-guard
0 value lp-name-a
0 value lp-name-l
0 value lp-found?

: lookup-in-dir ( dir-blk name-a name-l -- ent-blk s-type true | false )
  to lp-name-l to lp-name-a
  lp-dir-buf read-blk 0= if false exit then
  lp-dir-buf 0 blk-w@ t-short <> if false exit then
  lp-dir-buf d# 127 blk-w@
  dup st-root <> swap st-userdir <> and if false exit then

  lp-name-a lp-name-l v-intl? v-ht-sz affs-hash
  6 + lp-dir-buf swap blk-w@ to lp-blk
  0 to lp-guard
  false to lp-found?

  begin lp-blk 0<> lp-found? 0= and while
    lp-guard 1+ dup to lp-guard d# 4096 u> if
      0 to lp-blk
    else
      lp-blk lp-ent-buf read-blk 0= if
        0 to lp-blk
      else
        lp-ent-buf 0 blk-w@ t-short <>
        lp-ent-buf affs-chksum-ok? 0= or if
          0 to lp-blk
        else
          lp-ent-buf d# 108 4 * + dup 1+ swap c@ d# 30 min
          lp-name-a lp-name-l v-intl? affs-streq? if
            true to lp-found?
          else
            lp-ent-buf d# 124 blk-w@ to lp-blk
          then
        then
      then
    then
  repeat

  lp-found? if
    lp-blk lp-ent-buf d# 127 blk-w@ true
  else
    false
  then
;

0 value pr-addr
0 value pr-len
0 value pr-cur-blk
0 value pr-cur-stype
0 value pr-comp-a
0 value pr-comp-l
0 value pr-sep-i

: sep? ( c -- flag )
  dup h# 5c = swap h# 2f = or
;

: next-path-comp ( -- comp-a comp-l )
  begin pr-len 0> while
    pr-addr c@ sep? if
      pr-addr pr-len 1 /string to pr-len to pr-addr
    else
      0 to pr-sep-i
      begin pr-sep-i pr-len < while
        pr-addr pr-sep-i + c@ sep? if
          pr-addr pr-sep-i
          pr-addr pr-len pr-sep-i /string to pr-len to pr-addr
          exit
        then
        pr-sep-i 1+ to pr-sep-i
      repeat
      pr-addr pr-len
      0 to pr-len
      exit
    then
  repeat
  0 0
;

: resolve-affs-path ( addr len -- hdr-blk s-type true | false )
  to pr-len to pr-addr
  v-root-blk to pr-cur-blk
  st-root to pr-cur-stype
  begin
    next-path-comp to pr-comp-l to pr-comp-a
    pr-comp-l 0= if
      pr-cur-blk pr-cur-stype true exit
    then
    pr-cur-stype st-root <> pr-cur-stype st-userdir <> and if
      false exit
    then
    pr-cur-blk pr-comp-a pr-comp-l lookup-in-dir 0= if
      false exit
    then
    to pr-cur-stype to pr-cur-blk
  again
;

\ -------------------------------------------------------------------------
\ Amiga 1978 epoch date formatting (days, mins, ticks -> YYYY-MM-DD HH:MM:SS)
\ -------------------------------------------------------------------------

create mdays-norm  d# 31 c, d# 28 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
                   d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
create mdays-leap  d# 31 c, d# 29 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
                   d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
here dup aligned swap - allot

: leap-year? ( y -- flag )
  dup d# 400 mod 0= if drop true exit then
  dup d# 100 mod 0= if drop false exit then
  4 mod 0=
;

: .2d ( u -- )
  base @ >r d# 10 base !
  dup d# 10 < if h# 30 emit then
  <# u#s u#> type
  r> base !
;

: .4d ( u -- )
  base @ >r d# 10 base !
  <# u# u# u# u# u#> type
  r> base !
;

: .dec10 ( u -- )
  base @ >r d# 10 base !
  <# u#s u#>
  d# 10 over - 0 max spaces
  type
  r> base !
;

0 value dt-sec
0 value dt-min
0 value dt-hr
0 value dt-days
0 value dt-yr
0 value dt-mo
0 value dt-tbl

: print-amiga-date ( days mins ticks -- )
  d# 50 / d# 59 min to dt-sec
  d# 60 /mod to dt-hr to dt-min
  amiga-epoch-days + to dt-days
  d# 1970 to dt-yr
  begin
    dt-yr leap-year? if d# 366 else d# 365 then
    dup dt-days u<=
  while
    dt-days swap - to dt-days
    dt-yr 1+ to dt-yr
  repeat
  drop
  dt-yr leap-year? if mdays-leap else mdays-norm then to dt-tbl
  0 to dt-mo
  begin
    dt-mo d# 12 < if
      dt-tbl dt-mo + c@ dt-days u<=
    else
      false
    then
  while
    dt-days dt-tbl dt-mo + c@ - to dt-days
    dt-mo 1+ to dt-mo
  repeat
  dt-yr .4d h# 2d emit
  dt-mo 1+ .2d h# 2d emit
  dt-days 1+ .2d space
  dt-hr .2d h# 3a emit
  dt-min .2d h# 3a emit
  dt-sec .2d space
;

\ -------------------------------------------------------------------------
\ Scratch temporaries for public methods
\ -------------------------------------------------------------------------

0 value prb-ih
0 value prb-ok?

0 value op-blk
0 value op-stype

0 value rd-buf
0 value rd-rem
0 value rd-done
0 value rd-pay
0 value rd-bidx
0 value rd-boff
0 value rd-ext-idx
0 value rd-slot
0 value rd-dblk
0 value rd-chunk
0 value rd-data-buf
0 value rd-dlen

0 value dr-ih
0 value dr-pa
0 value dr-pl
0 value dr-blk
0 value dr-stype
0 value dr-cbuf
0 value dr-ebuf
0 value dr-bnum
0 value dr-guard
0 value dr-est

: free-open-state ( -- )
  inst-cache-buf ?dup if affs-blk-sz free-mem 0 to inst-cache-buf then
  inst-vol-buf ?dup if d# 32 free-mem 0 to inst-vol-buf then
  inst-path-buf ?dup if d# 256 free-mem 0 to inst-path-buf then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 / OpenBIOS filesystem package methods
\ -------------------------------------------------------------------------

external

\ Static method: ( offs.lo offs.hi ih -- flag )
: probe ( offs.lo offs.hi ih -- flag )
  to prb-ih
  to v-part-hi to v-part-lo
  false to prb-ok?
  prb-ih 0 mount-affs-volume if
    drop true to prb-ok?
  then
  0 to v-part-lo 0 to v-part-hi
  prb-ok?
;

\ Instance method: ( -- flag )
: open ( -- flag )
  my-parent 0= if false exit then
  0 to inst-cache-buf
  0 to inst-vol-buf
  0 to inst-path-buf
  0 to inst-vol-len
  0 to inst-path-len
  0 to inst-file-hdr-blk
  0 to inst-file-size
  0 to inst-file-pos
  -1 to inst-cache-ext-idx
  0 to inst-cache-ext-blk
  0 to inst-cache-loaded
  false to inst-is-dir?

  affs-blk-sz alloc-mem to inst-cache-buf
  d# 32 alloc-mem to inst-vol-buf
  d# 256 alloc-mem to inst-path-buf
  inst-cache-buf 0= inst-vol-buf 0= or inst-path-buf 0= or if
    free-open-state false exit
  then
  inst-vol-buf d# 32 0 fill
  inst-path-buf d# 256 0 fill

  my-parent inst-vol-buf mount-affs-volume 0= if
    free-open-state false exit
  then
  to inst-vol-len
  save-inst-ctx

  affs-blk-sz alloc-mem to lp-dir-buf
  affs-blk-sz alloc-mem to lp-ent-buf
  lp-dir-buf 0= lp-ent-buf 0= or if
    lp-dir-buf ?dup if affs-blk-sz free-mem 0 to lp-dir-buf then
    lp-ent-buf ?dup if affs-blk-sz free-mem 0 to lp-ent-buf then
    free-open-state false exit
  then

  my-args resolve-affs-path 0= if
    lp-dir-buf affs-blk-sz free-mem 0 to lp-dir-buf
    lp-ent-buf affs-blk-sz free-mem 0 to lp-ent-buf
    free-open-state false exit
  then
  to op-stype to op-blk

  op-stype st-root = op-stype st-userdir = or if
    true to inst-is-dir?
    op-blk to inst-file-hdr-blk
  else
    op-stype st-file = if
      false to inst-is-dir?
      op-blk to inst-file-hdr-blk
      lp-ent-buf d# 81 blk-w@ to inst-file-size
    else
      lp-dir-buf affs-blk-sz free-mem 0 to lp-dir-buf
      lp-ent-buf affs-blk-sz free-mem 0 to lp-ent-buf
      free-open-state false exit
    then
  then

  lp-dir-buf affs-blk-sz free-mem 0 to lp-dir-buf
  lp-ent-buf affs-blk-sz free-mem 0 to lp-ent-buf

  my-args dup 0> if
    d# 255 min dup to inst-path-len
    inst-path-buf swap move
  else
    2drop
    h# 5c inst-path-buf c!
    1 to inst-path-len
  then
  true
;

\ Instance method: ( -- )
: close ( -- )
  free-open-state
;

\ Instance method: ( buf len -- actual )
: read ( buf len -- actual )
  inst-is-dir? if 2drop -1 exit then
  inst-file-pos inst-file-size u>= if 2drop 0 exit then
  inst-file-size inst-file-pos - min
  dup 0= if 2drop 0 exit then
  to rd-rem to rd-buf
  0 to rd-done
  load-inst-ctx

  v-ffs? if affs-blk-sz else ofs-pay-sz then to rd-pay
  affs-blk-sz alloc-mem to rd-data-buf
  rd-data-buf 0= if 0 exit then

  begin rd-rem 0> while
    inst-file-pos rd-pay /mod to rd-bidx to rd-boff
    rd-bidx affs-ht-sz /mod to rd-ext-idx to rd-slot

    \ Seek to the FileHeader (ext-idx=0) or FileKeyExtension (T_LIST) block
    inst-cache-ext-idx rd-ext-idx u> inst-cache-ext-idx 0< or if
      inst-file-hdr-blk to inst-cache-ext-blk
      0 to inst-cache-ext-idx
    then
    begin inst-cache-ext-idx rd-ext-idx < while
      inst-cache-loaded inst-cache-ext-blk <> if
        inst-cache-ext-blk inst-cache-buf read-blk 0= if
          rd-data-buf affs-blk-sz free-mem rd-done exit
        then
        inst-cache-ext-blk to inst-cache-loaded
      then
      inst-cache-buf d# 126 blk-w@ dup 0= if
        drop rd-data-buf affs-blk-sz free-mem rd-done exit
      then
      to inst-cache-ext-blk
      inst-cache-ext-idx 1+ to inst-cache-ext-idx
    repeat
    inst-cache-loaded inst-cache-ext-blk <> if
      inst-cache-ext-blk inst-cache-buf read-blk 0= if
        rd-data-buf affs-blk-sz free-mem rd-done exit
      then
      inst-cache-ext-blk to inst-cache-loaded
    then

    inst-cache-buf d# 77 rd-slot - blk-w@ to rd-dblk
    rd-dblk 0= if
      rd-data-buf affs-blk-sz free-mem rd-done exit
    then
    rd-dblk rd-data-buf read-blk 0= if
      rd-data-buf affs-blk-sz free-mem rd-done exit
    then

    v-ffs? if
      rd-pay rd-boff - rd-rem min to rd-chunk
      rd-data-buf rd-boff + rd-buf rd-chunk move
    else
      rd-data-buf 0 blk-w@ t-data <> if
        rd-data-buf affs-blk-sz free-mem rd-done exit
      then
      rd-data-buf 3 blk-w@ ofs-pay-sz min to rd-dlen
      rd-boff rd-dlen u>= if
        rd-data-buf affs-blk-sz free-mem rd-done exit
      then
      rd-dlen rd-boff - rd-rem min to rd-chunk
      rd-data-buf ofs-hdr-sz + rd-boff + rd-buf rd-chunk move
    then

    rd-buf rd-chunk + to rd-buf
    rd-done rd-chunk + to rd-done
    rd-rem rd-chunk - to rd-rem
    inst-file-pos rd-chunk + to inst-file-pos
  repeat

  rd-data-buf affs-blk-sz free-mem
  rd-done
;

\ Instance method: ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  inst-is-dir? if 2drop -1 exit then
  2dup -1 = swap -1 = and if
    2drop inst-file-size to inst-file-pos 0 exit
  then
  0<> if drop -1 exit then
  dup inst-file-size u> if drop -1 exit then
  to inst-file-pos
  0
;

\ Instance method: ( -- pos.lo pos.hi )
: tell ( -- pos.lo pos.hi )
  inst-file-pos 0
;

\ Instance method: ( -- pos.lo pos.hi )
: offset ( -- pos.lo pos.hi )
  0 0
;

\ Instance method: ( addr -- size )
: load ( addr -- size )
  inst-is-dir? if drop -1 exit then
  0 to inst-file-pos
  inst-file-size read
;

\ Instance method: ( -- n )
: block-size ( -- n )
  affs-blk-sz
;

\ Instance method: ( -- str len )
: volume-name ( -- str len )
  inst-vol-buf inst-vol-len
;

\ Instance method: ( -- str len )
: get-path ( -- str len )
  inst-path-buf inst-path-len
;

\ Instance method: ( -- str len )
: get-fstype ( -- str len )
  " AFFS"
;

\ Static method: ( path-str path-len ih -- )
: dir ( path-str path-len ih -- )
  to dr-ih to dr-pl to dr-pa
  dr-ih 0 mount-affs-volume 0= if exit then
  drop                                  \ discard vol-len

  affs-blk-sz alloc-mem to lp-dir-buf
  affs-blk-sz alloc-mem to lp-ent-buf
  affs-blk-sz alloc-mem to dr-cbuf
  affs-blk-sz alloc-mem to dr-ebuf
  lp-dir-buf 0= lp-ent-buf 0= or dr-cbuf 0= or dr-ebuf 0= or if
    lp-dir-buf ?dup if affs-blk-sz free-mem 0 to lp-dir-buf then
    lp-ent-buf ?dup if affs-blk-sz free-mem 0 to lp-ent-buf then
    dr-cbuf ?dup if affs-blk-sz free-mem then
    dr-ebuf ?dup if affs-blk-sz free-mem then
    exit
  then

  dr-pa dr-pl resolve-affs-path 0= if
    lp-dir-buf affs-blk-sz free-mem 0 to lp-dir-buf
    lp-ent-buf affs-blk-sz free-mem 0 to lp-ent-buf
    dr-cbuf affs-blk-sz free-mem
    dr-ebuf affs-blk-sz free-mem
    exit
  then
  to dr-stype to dr-blk
  lp-dir-buf affs-blk-sz free-mem 0 to lp-dir-buf
  lp-ent-buf affs-blk-sz free-mem 0 to lp-ent-buf

  dr-stype st-root <> dr-stype st-userdir <> and if
    dr-cbuf affs-blk-sz free-mem
    dr-ebuf affs-blk-sz free-mem
    exit
  then

  dr-blk dr-cbuf read-blk 0= if
    dr-cbuf affs-blk-sz free-mem
    dr-ebuf affs-blk-sz free-mem
    exit
  then

  cr
  v-ht-sz 0 do
    dr-cbuf i 6 + blk-w@ to dr-bnum
    0 to dr-guard
    begin dr-bnum 0<> while
      dr-guard 1+ dup to dr-guard d# 4096 u> if
        0 to dr-bnum
      else
        dr-bnum dr-ebuf read-blk 0= if
          0 to dr-bnum
        else
          dr-ebuf 0 blk-w@ t-short <>
          dr-ebuf affs-chksum-ok? 0= or if
            0 to dr-bnum
          else
            dr-ebuf d# 127 blk-w@ to dr-est
            dr-est st-userdir = if
              0 .dec10 space
              dr-ebuf d# 105 blk-w@ dr-ebuf d# 106 blk-w@ dr-ebuf d# 107 blk-w@
              print-amiga-date
              dr-ebuf d# 108 4 * + dup 1+ swap c@ d# 30 min type
              h# 5c emit cr
            else
              dr-est st-file = if
                dr-ebuf d# 81 blk-w@ .dec10 space
                dr-ebuf d# 105 blk-w@ dr-ebuf d# 106 blk-w@ dr-ebuf d# 107 blk-w@
                print-amiga-date
                dr-ebuf d# 108 4 * + dup 1+ swap c@ d# 30 min type cr
              then
            then
            dr-ebuf d# 124 blk-w@ to dr-bnum
          then
        then
      then
    repeat
  loop

  dr-cbuf affs-blk-sz free-mem
  dr-ebuf affs-blk-sz free-mem
;

headerless

\ Register this filesystem package with /packages/disk-label at load time
" register-fs-package" $find if execute else 2drop then

end0
