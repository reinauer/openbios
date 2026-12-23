\
\ OpenBIOS classic HFS (Hierarchical File System) filesystem package
\ (IEEE 1275-1994 / Apple Open Firmware FCode)
\
\ Supports:
\   - Classic Macintosh HFS (MDB signature 0x4244, excluding wrapped HFS+/HFSX)
\   - Catalog B-Tree & Extents Overflow B-Tree traversal (512-byte nodes)
\   - Full MacRoman case-insensitive HFS collation order
\   - Data-fork reading with arbitrary extent counts (> 3 extents via overflow)
\   - Apple OF blessed System Folder alias ("\\"), ":type" OSType lookup
\     (e.g. "\\:tbxi"), and "open-nwrom" Mac OS ROM search
\   - dir with Mac->Unix timestamps, load, seek, tell, offset, volume-name,
\     get-path (via catalog directory thread reconstruction), get-fstype
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 1996-1998 Robert Leslie (libhfs)
\   Copyright (C) 2001-2004 Samuel Rydh (samuel@ibrium.se)
\   Copyright (C) 2010 Mark Cave-Ayland (mark.cave-ayland@siriusit.co.uk)
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" hfs-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

h# 4244    constant hfs-sig-word        \ 'BD' classic HFS
h# 482b    constant hfsp-sig-word       \ 'H+' embedded HFS+
h# 4858    constant hfsx-sig-word       \ 'HX' embedded HFSX

d# 512     constant hfs-node-sz
d# 1024    constant hfs-mdb-off         \ MDB is at logical block 2

1          constant cnid-root-par
2          constant cnid-root-dir
3          constant cnid-extents
4          constant cnid-catalog

0          constant nd-index
1          constant nd-header
2          constant nd-map
h# ff      constant nd-leaf

1          constant cdr-dir-rec
2          constant cdr-fil-rec
3          constant cdr-thd-rec
4          constant cdr-fthd-rec

h# 74627869 constant os-tbxi            \ 'tbxi'
h# 63687270 constant os-chrp            \ 'chrp'
h# 464e4452 constant os-fndr            \ 'FNDR'
h# 4d414353 constant os-macs            \ 'MACS'
h# 7a737973 constant os-zsys            \ 'zsys'

h# 7c25b080 constant mac-epoch-diff     \ 2082844800 seconds (1904 -> 1970)

\ -------------------------------------------------------------------------
\ Per-instance open state (isolated across concurrent opens)
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value inst-alblksiz
0 instance value inst-lpa               \ 512-byte sectors per allocation block
0 instance value inst-alblst            \ drAlBlSt (in 512-byte blocks)
0 instance value inst-blessed           \ drFndrInfo[0] blessed folder CNID
0 instance value inst-xt-size
0 instance value inst-xt-root
0 instance value inst-xt-nnodes
0 instance value inst-ct-size
0 instance value inst-ct-root
0 instance value inst-ct-fnode
0 instance value inst-ct-nnodes

0 instance value inst-ext-buf           \ 36 B: [0..11] xt-ext, [12..23] ct-ext, [24..35] file-ext

0 instance value inst-file-cnid
0 instance value inst-file-parid
0 instance value inst-file-size
0 instance value inst-file-pos
0 instance value inst-is-dir?

0 instance value inst-vol-buf           \ 32 B volume name
0 instance value inst-vol-len
0 instance value inst-path-buf          \ 256 B resolved path
0 instance value inst-path-len

\ -------------------------------------------------------------------------
\ Byte-order, string, and HFS MacRoman collation helpers
\ -------------------------------------------------------------------------

: get-be16 ( addr -- u16 )
  dup 1+ c@ swap c@ bwjoin
;

: get-be32 ( addr -- u32 )
  dup 2+ get-be16 swap get-be16 wljoin
;

: /string ( addr len n -- addr+n len-n )
  tuck - >r + r>
;

: u32-cmp ( a b -- -1|0|1 )
  2dup = if 2drop 0 exit then
  u< if -1 else 1 then
;

\ Classic HFS MacRoman case-insensitive collation table (from Inside Macintosh
\ / libhfs data.c). Maps each byte 0..255 to its primary sort weight.
create hfs-charorder
  h# 00 c, h# 01 c, h# 02 c, h# 03 c, h# 04 c, h# 05 c, h# 06 c, h# 07 c,
  h# 08 c, h# 09 c, h# 0a c, h# 0b c, h# 0c c, h# 0d c, h# 0e c, h# 0f c,
  h# 10 c, h# 11 c, h# 12 c, h# 13 c, h# 14 c, h# 15 c, h# 16 c, h# 17 c,
  h# 18 c, h# 19 c, h# 1a c, h# 1b c, h# 1c c, h# 1d c, h# 1e c, h# 1f c,

  h# 20 c, h# 22 c, h# 23 c, h# 28 c, h# 29 c, h# 2a c, h# 2b c, h# 2c c,
  h# 2f c, h# 30 c, h# 31 c, h# 32 c, h# 33 c, h# 34 c, h# 35 c, h# 36 c,
  h# 37 c, h# 38 c, h# 39 c, h# 3a c, h# 3b c, h# 3c c, h# 3d c, h# 3e c,
  h# 3f c, h# 40 c, h# 41 c, h# 42 c, h# 43 c, h# 44 c, h# 45 c, h# 46 c,

  h# 47 c, h# 48 c, h# 58 c, h# 5a c, h# 5e c, h# 60 c, h# 67 c, h# 69 c,
  h# 6b c, h# 6d c, h# 73 c, h# 75 c, h# 77 c, h# 79 c, h# 7b c, h# 7f c,
  h# 8d c, h# 8f c, h# 91 c, h# 93 c, h# 96 c, h# 98 c, h# 9f c, h# a1 c,
  h# a3 c, h# a5 c, h# a8 c, h# aa c, h# ab c, h# ac c, h# ad c, h# ae c,

  h# 54 c, h# 48 c, h# 58 c, h# 5a c, h# 5e c, h# 60 c, h# 67 c, h# 69 c,
  h# 6b c, h# 6d c, h# 73 c, h# 75 c, h# 77 c, h# 79 c, h# 7b c, h# 7f c,
  h# 8d c, h# 8f c, h# 91 c, h# 93 c, h# 96 c, h# 98 c, h# 9f c, h# a1 c,
  h# a3 c, h# a5 c, h# a8 c, h# af c, h# b0 c, h# b1 c, h# b2 c, h# b3 c,

  h# 4c c, h# 50 c, h# 5c c, h# 62 c, h# 7d c, h# 81 c, h# 9a c, h# 55 c,
  h# 4a c, h# 56 c, h# 4c c, h# 4e c, h# 50 c, h# 5c c, h# 62 c, h# 64 c,
  h# 65 c, h# 66 c, h# 6f c, h# 70 c, h# 71 c, h# 72 c, h# 7d c, h# 89 c,
  h# 8a c, h# 8b c, h# 81 c, h# 83 c, h# 9c c, h# 9d c, h# 9e c, h# 9a c,

  h# b4 c, h# b5 c, h# b6 c, h# b7 c, h# b8 c, h# b9 c, h# ba c, h# 95 c,
  h# bb c, h# bc c, h# bd c, h# be c, h# bf c, h# c0 c, h# 52 c, h# 85 c,
  h# c1 c, h# c2 c, h# c3 c, h# c4 c, h# c5 c, h# c6 c, h# c7 c, h# c8 c,
  h# c9 c, h# ca c, h# cb c, h# 57 c, h# 8c c, h# cc c, h# 52 c, h# 85 c,

  h# cd c, h# ce c, h# cf c, h# d0 c, h# d1 c, h# d2 c, h# d3 c, h# 26 c,
  h# 27 c, h# d4 c, h# 20 c, h# 4a c, h# 4e c, h# 83 c, h# 87 c, h# 87 c,
  h# d5 c, h# d6 c, h# 24 c, h# 25 c, h# 2d c, h# 2e c, h# d7 c, h# d8 c,
  h# a7 c, h# d9 c, h# da c, h# db c, h# dc c, h# dd c, h# de c, h# df c,

  h# e0 c, h# e1 c, h# e2 c, h# e3 c, h# e4 c, h# e5 c, h# e6 c, h# e7 c,
  h# e8 c, h# e9 c, h# ea c, h# eb c, h# ec c, h# ed c, h# ee c, h# ef c,
  h# f0 c, h# f1 c, h# f2 c, h# f3 c, h# f4 c, h# f5 c, h# f6 c, h# f7 c,
  h# f8 c, h# f9 c, h# fa c, h# fb c, h# fc c, h# fd c, h# fe c, h# ff c,

0 value cmp-a1
0 value cmp-l1
0 value cmp-a2
0 value cmp-l2
0 value cmp-min

0 value cmp-res

\ Compare two strings using HFS MacRoman collation: returns -1, 0, or 1
: hfs-relstring ( a1 l1 a2 l2 -- -1|0|1 )
  to cmp-l2 to cmp-a2 to cmp-l1 to cmp-a1
  cmp-l1 cmp-l2 min to cmp-min
  0 to cmp-res
  cmp-min 0 ?do
    cmp-a1 i + c@ hfs-charorder + c@
    cmp-a2 i + c@ hfs-charorder + c@
    2dup <> if
      < if -1 else 1 then to cmp-res
      leave
    then
    2drop
  loop
  cmp-res ?dup if exit then
  cmp-l1 cmp-l2 u32-cmp
;

\ -------------------------------------------------------------------------
\ Active volume work context (used by open/read/dir/open-nwrom; safe for
\ static methods because it never touches instance values directly)
\ -------------------------------------------------------------------------

0 value v-ih
0 value v-seek-xt
0 value v-read-xt
0 value v-alblksiz
0 value v-lpa
0 value v-alblst
0 value v-blessed
0 value v-xt-size
0 value v-xt-root
0 value v-xt-nnodes
0 value v-ct-size
0 value v-ct-root
0 value v-ct-fnode
0 value v-ct-nnodes
0 value v-xt-ext                        \ pointer to 12 B extents B-Tree ExtDataRec
0 value v-ct-ext                        \ pointer to 12 B catalog B-Tree ExtDataRec
0 value v-node-buf                      \ 512 B node scratch buffer (catalog)
0 value v-ext-buf                       \ 512 B node scratch buffer (extents overflow)

: save-inst-ctx ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-alblksiz to inst-alblksiz
  v-lpa to inst-lpa
  v-alblst to inst-alblst
  v-blessed to inst-blessed
  v-xt-size to inst-xt-size
  v-xt-root to inst-xt-root
  v-xt-nnodes to inst-xt-nnodes
  v-ct-size to inst-ct-size
  v-ct-root to inst-ct-root
  v-ct-fnode to inst-ct-fnode
  v-ct-nnodes to inst-ct-nnodes
  v-xt-ext inst-ext-buf d# 12 move
  v-ct-ext inst-ext-buf d# 12 + d# 12 move
;

: load-inst-ctx ( -- )
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  inst-alblksiz to v-alblksiz
  inst-lpa to v-lpa
  inst-alblst to v-alblst
  inst-blessed to v-blessed
  inst-xt-size to v-xt-size
  inst-xt-root to v-xt-root
  inst-xt-nnodes to v-xt-nnodes
  inst-ct-size to v-ct-size
  inst-ct-root to v-ct-root
  inst-ct-fnode to v-ct-fnode
  inst-ct-nnodes to v-ct-nnodes
  inst-ext-buf to v-xt-ext
  inst-ext-buf d# 12 + to v-ct-ext
;

\ -------------------------------------------------------------------------
\ Device I/O helpers (64-bit byte offsets)
\ -------------------------------------------------------------------------

: resolve-ih-io ( ih -- flag )
  dup 0= if drop false exit then
  dup to v-ih
  ihandle>phandle
  dup " seek" rot find-method if to v-seek-xt else drop false exit then
  " read" rot find-method if to v-read-xt else false exit then
  true
;

: dev-read-at ( buf len off.lo off.hi -- actual )
  v-seek-xt v-ih call-package -1 = if
    2drop -1 exit
  then
  v-read-xt v-ih call-package
;

\ Convert allocation block number to 64-bit byte offset on the volume:
\   byte_off = drAlBlSt * 512 + ablk * drAlBlkSiz
: ablk>byte-off ( ablk -- off.lo off.hi )
  v-alblksiz um*
  v-alblst d# 512 um*
  d+
;

\ -------------------------------------------------------------------------
\ Extent mapping: inline 3-extent ExtDataRec + Extents Overflow B-Tree
\ -------------------------------------------------------------------------

0 value me-rel
0 value me-ptr
0 value me-st
0 value me-cnt

0 value me-pblk
0 value me-rem
0 value me-ok?

\ Map relative allocation block index within a 3-extent descriptor (12 B)
: map-ext3 ( ext3-buf rel-abn -- pblk rem-abn true | false )
  to me-rel to me-ptr
  false to me-ok?
  3 0 do
    me-ptr i 4 * + get-be16 to me-st
    me-ptr i 4 * 2+ + get-be16 to me-cnt
    me-cnt 0= if
      leave
    then
    me-rel me-cnt u< if
      me-st me-rel + to me-pblk
      me-cnt me-rel - to me-rem
      true to me-ok?
      leave
    then
    me-rel me-cnt - to me-rel
  loop
  me-ok? if me-pblk me-rem true else false then
;

\ Record pointer & data payload helpers for a 512-byte B-Tree node
: bt-nrecs ( node -- n )
  h# 0a + get-be16
;

: bt-rec-ptr ( node idx -- rec-ptr | 0 )
  2* d# 510 swap - over + get-be16      ( node off )
  dup h# 0e u< over d# 508 u> or if
    2drop 0 exit
  then
  +
;

: bt-rec-data ( rec-ptr -- data-ptr )
  dup c@ 2 + -2 and +
;

\ Read a 512-byte node from the Extents Overflow B-Tree (CNID 3, inline only)
0 value ebn-sec
0 value ebn-abn

: read-ext-node ( nnum buf -- flag )
  over v-lpa /mod to ebn-abn to ebn-sec
  nip                                   ( buf )
  v-xt-ext ebn-abn map-ext3 0= if
    drop false exit
  then
  drop                                  ( buf pblk )
  ablk>byte-off
  ebn-sec d# 512 um* d+
  hfs-node-sz rot rot dev-read-at hfs-node-sz =
;

\ Compare an ExtKeyRec at rec against ( cnid, fork=0, fabn )
0 value ek-cnid
0 value ek-fabn

: ext-key-cmp ( rec -- -1|0|1 )
  dup 2+ get-be32 ek-cnid u32-cmp ?dup if nip exit then
  dup 1+ c@ 0 u32-cmp ?dup if nip exit then
  6 + get-be16 ek-fabn u32-cmp
;

\ Search Extents Overflow B-Tree for ( cnid, data-fork=0, fabn )
0 value ex-nnum
0 value ex-depth
0 value ex-nrecs
0 value ex-hit
0 value ex-rec

: ext-bt-lookup ( cnid fabn -- pblk rem-abn true | false )
  v-xt-root 0= if 2drop false exit then
  v-ext-buf 0= if 2drop false exit then
  to ek-fabn to ek-cnid
  v-xt-root to ex-nnum
  0 to ex-depth
  begin
    ex-depth d# 32 u>= if false exit then
    ex-depth 1+ to ex-depth
    ex-nnum v-ext-buf read-ext-node 0= if false exit then
    v-ext-buf bt-nrecs to ex-nrecs
    ex-nrecs d# 250 u> if false exit then
    \ Scan backwards for last record with key <= (ek-cnid, 0, ek-fabn)
    -1 to ex-hit
    ex-nrecs 0 ?do
      ex-nrecs 1- i -                   ( idx )
      v-ext-buf over bt-rec-ptr ?dup if
        dup c@ 0<> if
          ext-key-cmp 0<= if
            to ex-hit leave
          else
            drop
          then
        else
          2drop
        then
      else
        drop
      then
    loop
    ex-hit 0< if false exit then
    v-ext-buf ex-hit bt-rec-ptr to ex-rec
    v-ext-buf 8 + c@
    dup nd-index = if
      drop
      ex-rec bt-rec-data get-be32 to ex-nnum
    else
      nd-leaf = if
        ex-rec 2+ get-be32 ek-cnid <> if false exit then
        ex-rec 1+ c@ 0<> if false exit then
        ex-rec 6 + get-be16             ( rec-fabn )
        dup ek-fabn u> if drop false exit then
        ek-fabn swap -                  ( rel-abn )
        ex-rec bt-rec-data swap map-ext3 exit
      else
        false exit
      then
    then
  again
;

\ Map allocation block fabn for any file (cnid, inline 3-extent rec)
0 value mf-cnid
0 value mf-fabn
0 value mf-ext3

: map-file-abn ( cnid ext3-buf fabn -- pblk rem-abn true | false )
  to mf-fabn to mf-ext3 to mf-cnid
  mf-ext3 mf-fabn map-ext3 if
    true exit
  then
  mf-cnid cnid-extents = if
    false exit
  then
  mf-cnid mf-fabn ext-bt-lookup
;

\ Read a 512-byte node from the Catalog B-Tree (CNID 4)
0 value cbn-sec
0 value cbn-abn

: read-cat-node ( nnum buf -- flag )
  over v-lpa /mod to cbn-abn to cbn-sec
  nip                                   ( buf )
  cnid-catalog v-ct-ext cbn-abn map-file-abn 0= if
    drop false exit
  then
  drop                                  ( buf pblk )
  ablk>byte-off
  cbn-sec d# 512 um* d+
  hfs-node-sz rot rot dev-read-at hfs-node-sz =
;

\ -------------------------------------------------------------------------
\ Volume mount (MDB + Extents & Catalog B-Tree header nodes)
\ -------------------------------------------------------------------------

0 value vm-mdb
0 value vm-rec0

: mount-hfs-volume ( ih vol-buf -- vol-len true | false )
  swap resolve-ih-io 0= if drop false exit then
  hfs-node-sz alloc-mem to vm-mdb
  vm-mdb hfs-node-sz hfs-mdb-off 0 dev-read-at hfs-node-sz <> if
    vm-mdb hfs-node-sz free-mem drop false exit
  then
  \ Check classic HFS signature 'BD' and reject embedded HFS+/HFSX wrappers
  vm-mdb get-be16 hfs-sig-word <> if
    vm-mdb hfs-node-sz free-mem drop false exit
  then
  vm-mdb h# 7c + get-be16
  dup hfsp-sig-word = swap hfsx-sig-word = or if
    vm-mdb hfs-node-sz free-mem drop false exit
  then
  \ Allocation block size must be non-zero multiple of 512
  vm-mdb h# 14 + get-be32 dup 0= over h# 1ff and 0<> or if
    drop vm-mdb hfs-node-sz free-mem drop false exit
  then
  dup to v-alblksiz
  9 rshift to v-lpa
  vm-mdb h# 1c + get-be16 to v-alblst
  vm-mdb h# 5c + get-be32 to v-blessed
  \ Extents Overflow B-Tree metadata
  vm-mdb h# 82 + get-be32 to v-xt-size
  vm-mdb h# 86 + v-xt-ext d# 12 move
  \ Catalog B-Tree metadata
  vm-mdb h# 92 + get-be32 to v-ct-size
  vm-mdb h# 96 + v-ct-ext d# 12 move
  \ Copy volume name Pascal string (up to 27 chars) if vol-buf <> 0
  vm-mdb h# 24 + c@ d# 27 min           ( vol-buf vlen )
  over 0<> if
    vm-mdb h# 25 + rot 2 pick move      ( vlen )
  else
    nip
  then
  vm-mdb hfs-node-sz free-mem
  \ Read Extents Overflow B-Tree header node (optional if empty)
  0 to v-xt-root
  0 to v-xt-nnodes
  v-xt-size hfs-node-sz u>= if
    0 v-ext-buf read-ext-node if
      v-ext-buf 8 + c@ nd-header = if
        v-ext-buf 0 bt-rec-ptr ?dup if
          dup h# 12 + get-be16 hfs-node-sz = if
            dup 2+ get-be32 to v-xt-root
            h# 16 + get-be32 to v-xt-nnodes
          else
            drop
          then
        then
      then
    then
  then
  \ Read Catalog B-Tree header node (mandatory)
  v-ct-size hfs-node-sz u< if drop false exit then
  0 v-node-buf read-cat-node 0= if drop false exit then
  v-node-buf 8 + c@ nd-header <> if drop false exit then
  v-node-buf 0 bt-rec-ptr dup 0= if 2drop false exit then
  to vm-rec0
  vm-rec0 h# 12 + get-be16 hfs-node-sz <> if drop false exit then
  vm-rec0 2+ get-be32 to v-ct-root
  vm-rec0 h# 0a + get-be32 to v-ct-fnode
  vm-rec0 h# 16 + get-be32 to v-ct-nnodes
  v-ct-root 0= if drop false exit then
  true
;

\ -------------------------------------------------------------------------
\ Catalog B-Tree search and directory seek
\ -------------------------------------------------------------------------

0 value ck-parid
0 value ck-name
0 value ck-len

: cat-key-cmp ( rec -- -1|0|1 )
  dup 2+ get-be32 ck-parid u32-cmp ?dup if nip exit then
  6 + dup 1+ swap c@                    ( rec-name rec-len )
  ck-name ck-len hfs-relstring
;

0 value cs-nnum
0 value cs-depth
0 value cs-nrecs
0 value cs-hit
0 value cs-rec
0 value cs-exact?

\ Exact search in Catalog B-Tree for ( parid, name, len ).
\ On match, leaves leaf node in v-node-buf and returns ( rec-ptr true ).
: cat-bt-search ( parid name len -- rec-ptr true | false )
  to ck-len to ck-name to ck-parid
  v-ct-root to cs-nnum
  0 to cs-depth
  begin
    cs-depth d# 32 u>= if false exit then
    cs-depth 1+ to cs-depth
    cs-nnum v-node-buf read-cat-node 0= if false exit then
    v-node-buf bt-nrecs to cs-nrecs
    cs-nrecs d# 250 u> if false exit then
    -1 to cs-hit
    false to cs-exact?
    cs-nrecs 0 ?do
      cs-nrecs 1- i -                   ( idx )
      v-node-buf over bt-rec-ptr ?dup if
        dup c@ 0<> if
          cat-key-cmp                   ( idx cmp )
          dup 0<= if
            0= to cs-exact?
            to cs-hit leave
          else
            2drop
          then
        else
          2drop
        then
      else
        drop
      then
    loop
    cs-hit 0< if false exit then
    v-node-buf cs-hit bt-rec-ptr to cs-rec
    v-node-buf 8 + c@
    dup nd-index = if
      drop
      cs-rec bt-rec-data get-be32 to cs-nnum
    else
      nd-leaf = if
        cs-exact? if
          cs-rec true exit
        else
          false exit
        then
      else
        false exit
      then
    then
  again
;

\ Seek to the leaf node containing (or immediately preceding) children of dir-id.
\ Leaves that leaf node in v-node-buf and returns ( leaf-nnum start-idx true | false ).
: cat-bt-seek-dir ( dir-id -- nnum idx true | false )
  to ck-parid 0 to ck-name 0 to ck-len
  v-ct-root to cs-nnum
  0 to cs-depth
  begin
    cs-depth d# 32 u>= if false exit then
    cs-depth 1+ to cs-depth
    cs-nnum v-node-buf read-cat-node 0= if false exit then
    v-node-buf bt-nrecs to cs-nrecs
    cs-nrecs d# 250 u> if false exit then
    -1 to cs-hit
    cs-nrecs 0 ?do
      cs-nrecs 1- i -                   ( idx )
      v-node-buf over bt-rec-ptr ?dup if
        dup c@ 0<> if
          cat-key-cmp 0<= if
            to cs-hit leave
          else
            drop
          then
        else
          2drop
        then
      else
        drop
      then
    loop
    v-node-buf 8 + c@
    dup nd-index = if
      drop
      \ If all index keys > (dir-id, ""), descend to first child (record 0)
      cs-hit 0< if 0 to cs-hit then
      v-node-buf cs-hit bt-rec-ptr dup 0= if drop false exit then
      bt-rec-data get-be32 to cs-nnum
    else
      nd-leaf = if
        cs-nnum
        cs-hit 0< if 0 else cs-hit then
        true exit
      else
        false exit
      then
    then
  again
;

\ -------------------------------------------------------------------------
\ Leaf iteration helper over all catalog records with ckrParID == dir-id
\ -------------------------------------------------------------------------

0 value di-dirid
0 value di-nnum
0 value di-idx
0 value di-nrecs
0 value di-guard

\ Initialize directory iterator. Returns false if B-Tree seek fails.
: dir-iter-init ( dir-id -- flag )
  dup to di-dirid
  cat-bt-seek-dir 0= if false exit then
  to di-idx to di-nnum
  v-node-buf bt-nrecs to di-nrecs
  0 to di-guard
  true
;

\ Advance to next catalog record belonging to di-dirid (excluding thread recs).
\ Returns ( rec-ptr true | false ).
0 value din-rec
0 value din-par

: dir-iter-next ( -- rec-ptr true | false )
  begin
    begin di-idx di-nrecs >= while
      v-node-buf get-be32 to di-nnum    \ ndFLink
      di-nnum 0= if false exit then
      di-guard 1+ dup to di-guard v-ct-nnodes u> if false exit then
      di-nnum v-node-buf read-cat-node 0= if false exit then
      v-node-buf 8 + c@ nd-leaf <> if false exit then
      v-node-buf bt-nrecs to di-nrecs
      0 to di-idx
    repeat
    v-node-buf di-idx bt-rec-ptr to din-rec
    di-idx 1+ to di-idx
    din-rec 0<> if
      din-rec c@ 0<> if
        din-rec 2+ get-be32 to din-par
        din-par di-dirid u> if false exit then
        din-par di-dirid = if
          din-rec bt-rec-data c@
          dup cdr-dir-rec = swap cdr-fil-rec = or if
            din-rec true exit
          then
        then
      then
    then
  again
;

\ -------------------------------------------------------------------------
\ Path resolution (handles "\\", leading/trailing "\" or ":", ":type")
\ -------------------------------------------------------------------------

0 value pr-addr
0 value pr-len
0 value pr-cur-dir
0 value pr-comp-a
0 value pr-comp-l
0 value pr-sep-i
0 value pr-rec
0 value pr-data
0 value pr-type4

\ Find first file in dir-id whose 4-byte fdType == type4
: find-by-ostype ( dir-id type4 -- rec-ptr true | false )
  to pr-type4
  dir-iter-init 0= if false exit then
  begin dir-iter-next while
    dup bt-rec-data
    dup c@ cdr-fil-rec = if
      4 + get-be32 pr-type4 = if
        true exit
      else
        drop
      then
    else
      2drop
    then
  repeat
  false
;

\ Split next component delimited by '\' (or ':' if allow-colon? is true)
0 value pr-colon?

: next-path-comp ( -- comp-a comp-l )
  begin pr-len 0> while
    pr-addr c@
    dup h# 5c = swap h# 3a = pr-colon? and or if
      pr-addr pr-len 1 /string to pr-len to pr-addr
    else
      0 to pr-sep-i
      begin pr-sep-i pr-len < while
        pr-addr pr-sep-i + c@
        dup h# 5c = swap h# 3a = pr-colon? and or if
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

\ Resolve a path string to either:
\   ( dir-id 0 true )       -> directory
\   ( rec-ptr 1 true )      -> file (leaf record in v-node-buf)
\   ( false )               -> not found / error
: resolve-hfs-path ( addr len allow-colon? -- val kind true | false )
  to pr-colon? to pr-len to pr-addr
  cnid-root-dir to pr-cur-dir
  \ Check "\\" prefix for blessed System Folder
  pr-len 2 >= if
    pr-addr c@ h# 5c = pr-addr 1+ c@ h# 5c = and if
      v-blessed 0= if false exit then
      v-blessed to pr-cur-dir
      pr-addr pr-len 2 /string to pr-len to pr-addr
    then
  then
  \ Walk path components
  begin
    next-path-comp to pr-comp-l to pr-comp-a
    pr-comp-l 0= if
      pr-cur-dir 0 true exit
    then
    \ Support ':xxxx' OSType lookup on final component (when not splitting on ':')
    pr-colon? 0= pr-comp-l 5 >= and if
      pr-comp-a c@ h# 3a = if
        pr-cur-dir pr-comp-a 1+ get-be32 find-by-ostype if
          1 true exit
        else
          false exit
        then
      then
    then
    pr-cur-dir pr-comp-a pr-comp-l cat-bt-search 0= if
      false exit
    then
    to pr-rec
    pr-rec bt-rec-data to pr-data
    pr-data c@
    dup cdr-dir-rec = if
      drop
      pr-data 6 + get-be32 to pr-cur-dir
    else
      cdr-fil-rec = if
        \ Skip any trailing separators; error if more components follow
        next-path-comp nip 0<> if false exit then
        pr-rec 1 true exit
      else
        false exit
      then
    then
  again
;

\ -------------------------------------------------------------------------
\ Reconstruct full backslash path via catalog directory thread records
\ -------------------------------------------------------------------------

0 value bp-pos
0 value bp-id
0 value bp-nlen
0 value bp-naddr

: prepend-path-comp ( addr len -- ok? )
  dup 1+ bp-pos u> if 2drop false exit then
  bp-pos over - to bp-pos
  inst-path-buf bp-pos + swap move
  bp-pos 1- to bp-pos
  h# 5c inst-path-buf bp-pos + c!
  true
;

\ Build "\Dir1\Dir2\FileName" in inst-path-buf from ( parid, name, len ).
\ Requires v-node-buf to be allocated!
: build-thread-path ( parid name len -- )
  d# 256 to bp-pos
  prepend-path-comp 0= if
    drop 0 to inst-path-len exit
  then
  to bp-id
  d# 32 0 do
    bp-id cnid-root-dir = bp-id cnid-root-par = or bp-id 0= or if
      leave
    then
    bp-id 0 0 cat-bt-search 0= if leave then
    bt-rec-data
    dup c@ cdr-thd-rec <> if drop leave then
    dup d# 10 + get-be32 to bp-id
    d# 14 + dup c@ d# 31 min to bp-nlen
    1+ to bp-naddr
    bp-nlen 0> if
      bp-naddr bp-nlen prepend-path-comp 0= if leave then
    then
  loop
  d# 256 bp-pos - to inst-path-len
  inst-path-buf bp-pos + inst-path-buf inst-path-len move
;

\ -------------------------------------------------------------------------
\ Date & directory listing formatting (Mac 1904 epoch -> UTC YYYY-MM-DD)
\ -------------------------------------------------------------------------

create mdays-norm  d# 31 c, d# 28 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
                   d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
create mdays-leap  d# 31 c, d# 29 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
                   d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,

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

: print-hfs-date ( mac-sec -- )
  dup mac-epoch-diff u< if
    drop 0
  else
    mac-epoch-diff -
  then
  0 d# 60 um/mod swap to dt-sec
  0 d# 60 um/mod swap to dt-min
  0 d# 24 um/mod swap to dt-hr
  to dt-days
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
\ open-nwrom helper: scan catalog leaves for Mac OS ROM + System + Finder
\ -------------------------------------------------------------------------

0 value nw-nnum
0 value nw-nrecs
0 value nw-guard
0 value nw-rec
0 value nw-data
0 value nw-parid
0 value nw-cnid
0 value nw-size
0 value nw-has-fndr?
0 value nw-has-zsys?
0 value nw-ext-tmp
0 value nw-name-tmp
0 value nw-name-len

: dir-has-sys-and-finder? ( dir-id -- flag )
  false to nw-has-fndr?
  false to nw-has-zsys?
  dir-iter-init 0= if false exit then
  begin dir-iter-next while
    bt-rec-data
    dup c@ cdr-fil-rec = if
      dup 4 + get-be32 swap 8 + get-be32  ( fdType fdCreator )
      dup os-macs = if
        drop
        dup os-fndr = if true to nw-has-fndr? then
        os-zsys = if true to nw-has-zsys? then
      else
        2drop
      then
    else
      drop
    then
    nw-has-fndr? nw-has-zsys? and if true exit then
  repeat
  false
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 / OpenBIOS filesystem package methods
\ -------------------------------------------------------------------------

external

\ Static method: ( offs.lo offs.hi ih -- flag )
0 value prb-ih
0 value prb-seek
0 value prb-read
0 value prb-buf
0 value prb-ok?

: probe ( offs.lo offs.hi ih -- flag )
  dup to prb-ih
  ihandle>phandle
  dup " seek" rot find-method if to prb-seek else drop 2drop false exit then
  " read" rot find-method if to prb-read else 2drop false exit then
  hfs-mdb-off 0 d+
  prb-seek prb-ih call-package -1 = if false exit then
  hfs-node-sz alloc-mem to prb-buf
  prb-buf hfs-node-sz prb-read prb-ih call-package hfs-node-sz = if
    prb-buf get-be16 hfs-sig-word =
    prb-buf h# 7c + get-be16 dup hfsp-sig-word <> swap hfsx-sig-word <> and and
    prb-buf h# 14 + get-be32 dup 0<> swap h# 1ff and 0= and and
    to prb-ok?
  else
    false to prb-ok?
  then
  prb-buf hfs-node-sz free-mem
  prb-ok?
;

\ Instance method: ( -- flag )
0 value op-kind
0 value op-val
0 value op-data
0 value op-name-buf
0 value op-name-len

: open ( -- flag )
  my-parent 0= if false exit then
  d# 36 alloc-mem to inst-ext-buf
  inst-ext-buf d# 36 0 fill
  d# 32 alloc-mem to inst-vol-buf
  inst-vol-buf d# 32 0 fill
  d# 256 alloc-mem to inst-path-buf
  inst-path-buf d# 256 0 fill
  0 to inst-vol-len
  0 to inst-path-len
  0 to inst-file-cnid
  0 to inst-file-parid
  0 to inst-file-size
  0 to inst-file-pos
  false to inst-is-dir?

  inst-ext-buf to v-xt-ext
  inst-ext-buf d# 12 + to v-ct-ext
  hfs-node-sz alloc-mem to v-node-buf
  hfs-node-sz alloc-mem to v-ext-buf

  my-parent inst-vol-buf mount-hfs-volume 0= if
    v-node-buf hfs-node-sz free-mem 0 to v-node-buf
    v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
    inst-ext-buf d# 36 free-mem 0 to inst-ext-buf
    inst-vol-buf d# 32 free-mem 0 to inst-vol-buf
    inst-path-buf d# 256 free-mem 0 to inst-path-buf
    false exit
  then
  to inst-vol-len
  save-inst-ctx

  my-args false resolve-hfs-path 0= if
    v-node-buf hfs-node-sz free-mem 0 to v-node-buf
    v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
    inst-ext-buf d# 36 free-mem 0 to inst-ext-buf
    inst-vol-buf d# 32 free-mem 0 to inst-vol-buf
    inst-path-buf d# 256 free-mem 0 to inst-path-buf
    false exit
  then
  to op-kind to op-val

  op-kind 0= if
    \ Opened a directory
    op-val to inst-file-cnid
    true to inst-is-dir?
    my-args d# 255 min dup to inst-path-len
    inst-path-buf swap move
  else
    \ Opened a file: op-val is rec-ptr inside v-node-buf
    false to inst-is-dir?
    op-val 2+ get-be32 to inst-file-parid
    op-val bt-rec-data to op-data
    op-data d# 20 + get-be32 to inst-file-cnid
    op-data d# 26 + get-be32 to inst-file-size
    op-data d# 74 + inst-ext-buf d# 24 + d# 12 move
    \ Copy filename out of v-node-buf before build-thread-path reuses v-node-buf
    d# 32 alloc-mem to op-name-buf
    op-val 6 + c@ d# 31 min to op-name-len
    op-val 7 + op-name-buf op-name-len move
    inst-file-parid op-name-buf op-name-len build-thread-path
    op-name-buf d# 32 free-mem
  then

  v-node-buf hfs-node-sz free-mem 0 to v-node-buf
  v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
  true
;

\ Instance method: ( -- )
: close ( -- )
  inst-ext-buf ?dup if d# 36 free-mem 0 to inst-ext-buf then
  inst-vol-buf ?dup if d# 32 free-mem 0 to inst-vol-buf then
  inst-path-buf ?dup if d# 256 free-mem 0 to inst-path-buf then
;

\ Instance method: ( buf len -- actual )
0 value rd-buf
0 value rd-rem
0 value rd-done
0 value rd-abn
0 value rd-inab
0 value rd-chunk
0 value rd-got

: read ( buf len -- actual )
  inst-is-dir? if 2drop -1 exit then
  inst-file-pos inst-file-size u>= if 2drop 0 exit then
  inst-file-size inst-file-pos - min    ( buf clamped-len )
  dup 0= if 2drop 0 exit then
  to rd-rem to rd-buf
  0 to rd-done
  load-inst-ctx
  0 to v-ext-buf
  begin rd-rem 0> while
    inst-file-pos 0 v-alblksiz um/mod to rd-abn to rd-inab
    \ Try inline 3 extents first; lazily allocate v-ext-buf only if overflowing
    inst-ext-buf d# 24 + rd-abn map-ext3 0= if
      v-ext-buf 0= if hfs-node-sz alloc-mem to v-ext-buf then
      inst-file-cnid rd-abn ext-bt-lookup 0= if
        v-ext-buf ?dup if hfs-node-sz free-mem 0 to v-ext-buf then
        rd-done exit
      then
    then                                ( pblk rem-abn )
    \ Contiguous bytes available from this extent run
    v-alblksiz um*                      ( pblk run.lo run.hi )
    \ Cap chunk to 32-bit rd-rem before subtracting rd-inab
    if drop rd-rem else rd-inab - rd-rem min then
    to rd-chunk                         ( pblk )
    ablk>byte-off rd-inab 0 d+          ( off.lo off.hi )
    rd-buf rd-chunk 2swap dev-read-at to rd-got
    rd-got 0<= if
      v-ext-buf ?dup if hfs-node-sz free-mem 0 to v-ext-buf then
      rd-done exit
    then
    rd-buf rd-got + to rd-buf
    rd-done rd-got + to rd-done
    rd-rem rd-got - to rd-rem
    inst-file-pos rd-got + to inst-file-pos
  repeat
  v-ext-buf ?dup if hfs-node-sz free-mem 0 to v-ext-buf then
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
  hfs-node-sz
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
  " HFS"
;

0 value nw-found?

\ Instance method: ( -- flag )
\ Search volume for NewWorld Mac OS ROM ('tbxi'/'chrp' named "Mac OS ROM")
\ residing in a folder that also contains Finder ('FNDR'/'MACS') and
\ System ('zsys'/'MACS'), switching the open instance to that file.
: open-nwrom ( -- flag )
  load-inst-ctx
  hfs-node-sz alloc-mem to v-node-buf
  hfs-node-sz alloc-mem to v-ext-buf
  d# 12 alloc-mem to nw-ext-tmp
  d# 32 alloc-mem to nw-name-tmp
  false to nw-found?

  v-ct-fnode to nw-nnum
  0 to nw-guard
  begin nw-nnum 0<> nw-found? 0= and while
    nw-guard 1+ dup to nw-guard v-ct-nnodes u> if
      0 to nw-nnum
    else
      nw-nnum v-node-buf read-cat-node 0= if
        0 to nw-nnum
      else
        v-node-buf 8 + c@ nd-leaf <> if
          0 to nw-nnum
        else
          v-node-buf bt-nrecs to nw-nrecs
          nw-nrecs 0 ?do
            v-node-buf i bt-rec-ptr to nw-rec
            nw-rec 0<> if
              nw-rec c@ 0<> if
                nw-rec bt-rec-data to nw-data
                nw-data c@ cdr-fil-rec = if
                  nw-data 4 + get-be32 os-tbxi =
                  nw-data 8 + get-be32 os-chrp = and if
                    nw-rec 6 + dup 1+ swap c@ " Mac OS ROM" hfs-relstring 0= if
                      \ Save candidate before dir-has-sys-and-finder? overwrites v-node-buf
                      nw-rec 2+ get-be32 to nw-parid
                      nw-data d# 20 + get-be32 to nw-cnid
                      nw-data d# 26 + get-be32 to nw-size
                      nw-data d# 74 + nw-ext-tmp d# 12 move
                      nw-rec 6 + c@ d# 31 min to nw-name-len
                      nw-rec 7 + nw-name-tmp nw-name-len move
                      nw-parid dir-has-sys-and-finder? if
                        false to inst-is-dir?
                        nw-parid to inst-file-parid
                        nw-cnid to inst-file-cnid
                        nw-size to inst-file-size
                        0 to inst-file-pos
                        nw-ext-tmp inst-ext-buf d# 24 + d# 12 move
                        nw-parid nw-name-tmp nw-name-len build-thread-path
                        true to nw-found?
                        leave
                      then
                      \ Re-read current leaf node to continue scan
                      nw-nnum v-node-buf read-cat-node drop
                    then
                  then
                then
              then
            then
          loop
          nw-found? 0= if
            v-node-buf get-be32 to nw-nnum
          then
        then
      then
    then
  repeat

  v-node-buf hfs-node-sz free-mem 0 to v-node-buf
  v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
  nw-ext-tmp d# 12 free-mem
  nw-name-tmp d# 32 free-mem
  nw-found?
;

\ Static method: ( path-str path-len ih -- )
0 value dr-ih
0 value dr-path-a
0 value dr-path-l
0 value dr-ext-tmp
0 value dr-kind
0 value dr-dirid
0 value dr-rec
0 value dr-data

: dir ( path-str path-len ih -- )
  to dr-ih to dr-path-l to dr-path-a
  d# 24 alloc-mem to dr-ext-tmp
  dr-ext-tmp to v-xt-ext
  dr-ext-tmp d# 12 + to v-ct-ext
  hfs-node-sz alloc-mem to v-node-buf
  hfs-node-sz alloc-mem to v-ext-buf

  dr-ih 0 mount-hfs-volume 0= if
    v-node-buf hfs-node-sz free-mem 0 to v-node-buf
    v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
    dr-ext-tmp d# 24 free-mem
    exit
  then
  drop                                  \ discard vol-len

  dr-path-a dr-path-l true resolve-hfs-path 0= if
    v-node-buf hfs-node-sz free-mem 0 to v-node-buf
    v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
    dr-ext-tmp d# 24 free-mem
    exit
  then
  to dr-kind to dr-dirid

  dr-kind 0<> if
    v-node-buf hfs-node-sz free-mem 0 to v-node-buf
    v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
    dr-ext-tmp d# 24 free-mem
    exit
  then

  cr
  dr-dirid dir-iter-init if
    begin dir-iter-next while
      to dr-rec
      dr-rec bt-rec-data to dr-data
      dr-data c@ cdr-dir-rec = if
        0 .dec10 space
        dr-data d# 14 + get-be32 print-hfs-date
        dr-rec 6 + dup 1+ swap c@ type
        h# 5c emit cr
      else
        dr-data d# 26 + get-be32 .dec10 space
        dr-data d# 48 + get-be32 print-hfs-date
        dr-rec 6 + dup 1+ swap c@ type cr
      then
    repeat
  then

  v-node-buf hfs-node-sz free-mem 0 to v-node-buf
  v-ext-buf hfs-node-sz free-mem 0 to v-ext-buf
  dr-ext-tmp d# 24 free-mem
;

headerless

\ Register this filesystem package with /packages/disk-label at load time
" register-fs-package" $find if execute else 2drop then

end0
