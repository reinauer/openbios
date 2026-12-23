\
\ OpenBIOS HFS+ / HFSX (Hierarchical File System Plus) filesystem package
\ (IEEE 1275-1994 / Apple Open Firmware FCode)
\
\ Supports:
\   - Native HFS+ ('H+', version 4) and HFSX ('HX', version 5) volumes
\   - HFS-wrapped HFS+/HFSX volumes ('BD' MDB with drEmbedSigWord 'H+'/'HX')
\   - Dynamic B-Tree nodeSize buffers (512..65536 B) for Catalog & Extents
\   - Catalog B-Tree & Extents Overflow B-Tree traversal (including >8 extents)
\   - Apple fastUnicodeCompare BMP case-folding AND HFSX 0xbc binary compare
\   - Full 64-bit file sizes, offsets, seek/tell, and decimal listing
\   - Apple OF blessed System Folder alias ("\\"), ":type" OSType lookup
\     (e.g. "\\:tbxi"), and "open-nwrom" (excluding BootX)
\   - dir with Mac->Unix UTC timestamps, load, block-size, volume-name,
\     get-path (via catalog folder thread reconstruction), get-fstype ("HFS+")
\
\ Copyright (C) 2026 Stefan Reinauer
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2000 Klaus Halfmann <khalfmann@libra.de>
\   Copyright (C) 1996-1998 Robert Leslie <rob@mars.org>
\   Copyright (C) 2000 Brad Boyer <flar@pants.nu>
\   Copyright (C) 2001-2004 Samuel Rydh <samuel@ibrium.se>
\   Copyright (C) 2010 Mark Cave-Ayland <mark.cave-ayland@siriusit.co.uk>
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

" hfsplus-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

h# 4244    constant hfs-sig-word        \ 'BD' HFS wrapper
h# 482b    constant hfsp-sig-word       \ 'H+' HFS+
h# 4858    constant hfsx-sig-word       \ 'HX' HFSX

d# 512     constant hfsp-sec-sz
h# 400     constant hfsp-vh-off         \ Volume header at byte offset 1024

1          constant cnid-root-par
2          constant cnid-root-dir
3          constant cnid-extents
4          constant cnid-catalog

0          constant nd-index
1          constant nd-header
2          constant nd-map
h# ff      constant nd-leaf

1          constant rec-folder
2          constant rec-file
3          constant rec-folder-thd
4          constant rec-file-thd

h# bc      constant ktype-binary        \ HFSX case-sensitive binary compare
4          constant bt-var-ndx-key      \ B-Tree header attribute bit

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

0 instance value inst-embed-lo
0 instance value inst-embed-hi
0 instance value inst-blksiz
0 instance value inst-blessed
0 instance value inst-hfsx?

0 instance value inst-xt-size-lo
0 instance value inst-xt-size-hi
0 instance value inst-xt-root
0 instance value inst-xt-nnodes
0 instance value inst-xt-nodesz
0 instance value inst-xt-attrs

0 instance value inst-ct-size-lo
0 instance value inst-ct-size-hi
0 instance value inst-ct-root
0 instance value inst-ct-fnode
0 instance value inst-ct-nnodes
0 instance value inst-ct-nodesz
0 instance value inst-ct-maxkey
0 instance value inst-ct-attrs
0 instance value inst-binary-cmp?

0 instance value inst-ext-buf           \ 192 B: [0..63] xt, [64..127] ct, [128..191] file

0 instance value inst-file-cnid
0 instance value inst-file-parid
0 instance value inst-file-size-lo
0 instance value inst-file-size-hi
0 instance value inst-file-pos-lo
0 instance value inst-file-pos-hi
0 instance value inst-is-dir?

0 instance value inst-vol-buf           \ 256 B volume name
0 instance value inst-vol-len
0 instance value inst-path-buf          \ 256 B resolved path
0 instance value inst-path-len

\ -------------------------------------------------------------------------
\ Byte-order, 64-bit double-cell math, and string helpers
\ -------------------------------------------------------------------------

: get-be16 ( addr -- u16 )
  dup 1+ c@ swap c@ bwjoin
;

: get-be32 ( addr -- u32 )
  dup 2+ get-be16 swap get-be16 wljoin
;

: get-be64 ( addr -- d.lo d.hi )
  dup 4 + get-be32 swap get-be32
  /n 8 = if
    d# 32 lshift or 0
  then
;

: /string ( addr len n -- addr+n len-n )
  tuck - >r + r>
;

: pow2? ( u -- flag )
  dup 0> swap dup 1- and 0= and
;

: u32-cmp ( a b -- -1|0|1 )
  2dup = if 2drop 0 exit then
  u< if -1 else 1 then
;

: du> ( lo1 hi1 lo2 hi2 -- flag )
  rot 2dup <> if
    u< nip nip
  else
    2drop u>
  then
;

: du>= ( lo1 hi1 lo2 hi2 -- flag )
  rot 2dup <> if
    u< nip nip
  else
    2drop u>=
  then
;

: d/u ( d.lo d.hi u -- q rem )
  um/mod swap
;

: ascii-lower ( c -- c' )
  dup h# 41 h# 5b within if h# 20 + then
;

: ascii-strcasecmp ( a1 l1 a2 l2 -- flag )
  rot over <> if drop 2drop false exit then
  0 ?do
    over i + c@ ascii-lower
    over i + c@ ascii-lower
    <> if 2drop false unloop exit then
  loop
  2drop true
;

\ -------------------------------------------------------------------------
\ Apple HFS+ fastUnicodeCompare BMP case-folding table
\ Equivalent to Apple TN1150 / gLowerCaseTable across all 65,536 BMP units:
\   Each 3-u16 entry is ( tag, a, b ):
\     kind = tag >> 8:
\       0 = single:    if c == a -> b
\       1 = ignorable: if a <= c <= b -> 0
\       2 = step-1:    if a <= c <= b -> c + (tag & 0xff)
\       3 = step-2:    if a <= c <= b and ((c - a) & 1) == 0 -> c + (tag & 0xff)
\ -------------------------------------------------------------------------

here dup aligned swap - allot
create hfsp-fold-tbl
  h# 0000 w, h# 0000 w, h# ffff w,
  h# 0000 w, h# 00c6 w, h# 00e6 w,
  h# 0000 w, h# 00d0 w, h# 00f0 w,
  h# 0000 w, h# 00d8 w, h# 00f8 w,
  h# 0000 w, h# 00de w, h# 00fe w,
  h# 0000 w, h# 0110 w, h# 0111 w,
  h# 0000 w, h# 0126 w, h# 0127 w,
  h# 0000 w, h# 0132 w, h# 0133 w,
  h# 0301 w, h# 013f w, h# 0141 w,
  h# 0000 w, h# 014a w, h# 014b w,
  h# 0000 w, h# 0152 w, h# 0153 w,
  h# 0000 w, h# 0166 w, h# 0167 w,
  h# 0000 w, h# 0181 w, h# 0253 w,
  h# 0301 w, h# 0182 w, h# 0184 w,
  h# 0000 w, h# 0186 w, h# 0254 w,
  h# 0000 w, h# 0187 w, h# 0188 w,
  h# 02cd w, h# 0189 w, h# 018a w,
  h# 0000 w, h# 018b w, h# 018c w,
  h# 0000 w, h# 018e w, h# 01dd w,
  h# 0000 w, h# 018f w, h# 0259 w,
  h# 0000 w, h# 0190 w, h# 025b w,
  h# 0000 w, h# 0191 w, h# 0192 w,
  h# 0000 w, h# 0193 w, h# 0260 w,
  h# 0000 w, h# 0194 w, h# 0263 w,
  h# 0000 w, h# 0196 w, h# 0269 w,
  h# 0000 w, h# 0197 w, h# 0268 w,
  h# 0000 w, h# 0198 w, h# 0199 w,
  h# 0000 w, h# 019c w, h# 026f w,
  h# 0000 w, h# 019d w, h# 0272 w,
  h# 0000 w, h# 019f w, h# 0275 w,
  h# 0301 w, h# 01a2 w, h# 01a4 w,
  h# 0000 w, h# 01a7 w, h# 01a8 w,
  h# 0000 w, h# 01a9 w, h# 0283 w,
  h# 0000 w, h# 01ac w, h# 01ad w,
  h# 0000 w, h# 01ae w, h# 0288 w,
  h# 02d9 w, h# 01b1 w, h# 01b2 w,
  h# 0301 w, h# 01b3 w, h# 01b5 w,
  h# 0000 w, h# 01b7 w, h# 0292 w,
  h# 0000 w, h# 01b8 w, h# 01b9 w,
  h# 0000 w, h# 01bc w, h# 01bd w,
  h# 0000 w, h# 01c4 w, h# 01c6 w,
  h# 0000 w, h# 01c5 w, h# 01c6 w,
  h# 0000 w, h# 01c7 w, h# 01c9 w,
  h# 0000 w, h# 01c8 w, h# 01c9 w,
  h# 0000 w, h# 01ca w, h# 01cc w,
  h# 0000 w, h# 01cb w, h# 01cc w,
  h# 0000 w, h# 01e4 w, h# 01e5 w,
  h# 0000 w, h# 01f1 w, h# 01f3 w,
  h# 0000 w, h# 01f2 w, h# 01f3 w,
  h# 0220 w, h# 0391 w, h# 03a1 w,
  h# 0220 w, h# 03a3 w, h# 03a9 w,
  h# 0301 w, h# 03e2 w, h# 03ee w,
  h# 0350 w, h# 0402 w, h# 0404 w,
  h# 0250 w, h# 0405 w, h# 0406 w,
  h# 0250 w, h# 0408 w, h# 040b w,
  h# 0000 w, h# 040f w, h# 045f w,
  h# 0220 w, h# 0410 w, h# 0418 w,
  h# 0220 w, h# 041a w, h# 042f w,
  h# 0301 w, h# 0460 w, h# 0474 w,
  h# 0301 w, h# 0478 w, h# 0480 w,
  h# 0301 w, h# 0490 w, h# 04be w,
  h# 0000 w, h# 04c3 w, h# 04c4 w,
  h# 0000 w, h# 04c7 w, h# 04c8 w,
  h# 0000 w, h# 04cb w, h# 04cc w,
  h# 0230 w, h# 0531 w, h# 0556 w,
  h# 0230 w, h# 10a0 w, h# 10c5 w,
  h# 0100 w, h# 200c w, h# 200f w,
  h# 0100 w, h# 202a w, h# 202e w,
  h# 0100 w, h# 206a w, h# 206f w,
  h# 0210 w, h# 2160 w, h# 216f w,
  h# 0100 w, h# feff w, h# feff w,
  h# 0220 w, h# ff21 w, h# ff3a w,

0 value fld-d

: hfsp-fold-u16 ( c -- c' )
  dup h# 41 h# 5b within if h# 20 + exit then
  dup h# 20 h# 80 within if exit then
  dup 8 rshift
  dup 5 u<= if
    2 = if exit then
  else
    dup h# 10 <> over h# 20 <> and over h# 21 <> and
    over h# fe <> and swap h# ff <> and if exit then
  then
  d# 72 0 do
    hfsp-fold-tbl i 6 * +               ( c rule )
    dup 2+ w@                           ( c rule a )
    2 pick over u< if 2drop leave then
    over 4 + w@                         ( c rule a b )
    2 pick w@                           ( c rule a b tag )
    dup 8 rshift                        ( c rule a b tag kind )
    dup 0= if
      2drop drop                        ( c rule a )
      2 pick = if 4 + w@ nip unloop exit then
      drop
    else
      dup 1 = if
        2drop nip                       ( c rule b )
        2 pick swap u<= if 2drop 0 unloop exit then
        drop
      else
        swap h# ff and to fld-d         ( c rule a b kind )
        2 = if
          nip                           ( c rule b )
          2 pick swap u<= if drop fld-d + unloop exit then
          drop
        else
          3 pick swap u<= if            ( c rule a )
            2 pick swap - 1 and 0= if
              drop fld-d + unloop exit
            then
          else
            drop
          then
          drop
        then
      then
    then
  loop
;

\ Convert UTF-16BE HFSUniStr255 (len u16 + chars) to ASCII/ISO-8859-1 buffer
0 value u2a-dst
0 value u2a-max
0 value u2a-cnt
0 value u2a-out

: uni2asc ( ustr dst max -- len )
  to u2a-max to u2a-dst
  u2a-max 0<= if drop 0 exit then
  dup get-be16 u2a-max min to u2a-cnt
  2+                                    ( u16-ptr )
  0 to u2a-out
  u2a-cnt 0 ?do
    dup i 2* + get-be16
    dup h# 20 h# 100 within if
      dup h# 7f h# a0 within if drop h# 3f then
    else
      drop h# 3f
    then
    u2a-dst u2a-out + c!
    u2a-out 1+ to u2a-out
  loop
  drop
  u2a-out
;

\ -------------------------------------------------------------------------
\ Active volume work context (used by open/read/dir/open-nwrom; safe for
\ static methods because it never touches instance values directly)
\ -------------------------------------------------------------------------

0 value v-ih
0 value v-seek-xt
0 value v-read-xt

0 value v-embed-lo
0 value v-embed-hi
0 value v-blksiz
0 value v-blessed
0 value v-hfsx?

0 value v-xt-size-lo
0 value v-xt-size-hi
0 value v-xt-root
0 value v-xt-nnodes
0 value v-xt-nodesz
0 value v-xt-attrs

0 value v-ct-size-lo
0 value v-ct-size-hi
0 value v-ct-root
0 value v-ct-fnode
0 value v-ct-nnodes
0 value v-ct-nodesz
0 value v-ct-maxkey
0 value v-ct-attrs
0 value v-binary-cmp?

0 value v-xt-ext                        \ pointer to 64 B extents B-Tree extents[8]
0 value v-ct-ext                        \ pointer to 64 B catalog B-Tree extents[8]
0 value v-node-buf                      \ dynamic v-ct-nodesz buffer (catalog)
0 value v-ext-buf                       \ dynamic v-xt-nodesz buffer (extents overflow)

: save-inst-ctx ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-embed-lo to inst-embed-lo
  v-embed-hi to inst-embed-hi
  v-blksiz to inst-blksiz
  v-blessed to inst-blessed
  v-hfsx? to inst-hfsx?
  v-xt-size-lo to inst-xt-size-lo
  v-xt-size-hi to inst-xt-size-hi
  v-xt-root to inst-xt-root
  v-xt-nnodes to inst-xt-nnodes
  v-xt-nodesz to inst-xt-nodesz
  v-xt-attrs to inst-xt-attrs
  v-ct-size-lo to inst-ct-size-lo
  v-ct-size-hi to inst-ct-size-hi
  v-ct-root to inst-ct-root
  v-ct-fnode to inst-ct-fnode
  v-ct-nnodes to inst-ct-nnodes
  v-ct-nodesz to inst-ct-nodesz
  v-ct-maxkey to inst-ct-maxkey
  v-ct-attrs to inst-ct-attrs
  v-binary-cmp? to inst-binary-cmp?
  v-xt-ext inst-ext-buf d# 64 move
  v-ct-ext inst-ext-buf d# 64 + d# 64 move
;

: load-inst-ctx ( -- )
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  inst-embed-lo to v-embed-lo
  inst-embed-hi to v-embed-hi
  inst-blksiz to v-blksiz
  inst-blessed to v-blessed
  inst-hfsx? to v-hfsx?
  inst-xt-size-lo to v-xt-size-lo
  inst-xt-size-hi to v-xt-size-hi
  inst-xt-root to v-xt-root
  inst-xt-nnodes to v-xt-nnodes
  inst-xt-nodesz to v-xt-nodesz
  inst-xt-attrs to v-xt-attrs
  inst-ct-size-lo to v-ct-size-lo
  inst-ct-size-hi to v-ct-size-hi
  inst-ct-root to v-ct-root
  inst-ct-fnode to v-ct-fnode
  inst-ct-nnodes to v-ct-nnodes
  inst-ct-nodesz to v-ct-nodesz
  inst-ct-maxkey to v-ct-maxkey
  inst-ct-attrs to v-ct-attrs
  inst-binary-cmp? to v-binary-cmp?
  inst-ext-buf to v-xt-ext
  inst-ext-buf d# 64 + to v-ct-ext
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

\ Convert HFS+ allocation block number to 64-bit byte offset on device:
\   byte_off = v-embed + pblk * v-blksiz
: pblk>byte-off ( pblk -- off.lo off.hi )
  v-blksiz um*
  v-embed-lo v-embed-hi d+
;

\ -------------------------------------------------------------------------
\ Extent mapping: inline 8-extent ForkData + Extents Overflow B-Tree
\ -------------------------------------------------------------------------

0 value me-rel
0 value me-ptr
0 value me-st
0 value me-cnt
0 value me-pblk
0 value me-rem
0 value me-ok?

\ Map relative allocation block index within an 8-extent array (64 B)
: map-ext8 ( ext8-buf rel-abn -- pblk rem-abn true | false )
  to me-rel to me-ptr
  false to me-ok?
  8 0 do
    me-ptr i 8 * + get-be32 to me-st
    me-ptr i 8 * 4 + + get-be32 to me-cnt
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

\ B-Tree node inspection helpers (variable nodeSize)
: bt-nrecs ( node -- n )
  h# 0a + get-be16
;

0 value btp-node
0 value btp-nsz

: bt-rec-ptr ( node nodesz idx -- rec-ptr | 0 )
  rot to btp-node swap to btp-nsz
  1+ 2* btp-nsz swap - btp-node + get-be16
  dup h# 0e u< over btp-nsz 2 - u>= or if
    drop 0 exit
  then
  btp-node +
;

: bt-rec-data ( rec-ptr -- data-ptr )
  dup get-be16 + 2+
;

: cat-ndx-child ( rec-ptr -- nnum )
  v-ct-attrs bt-var-ndx-key and if
    bt-rec-data
  else
    v-ct-maxkey + 2+
  then
  get-be32
;

\ Forward-referenced via ext-bt-lookup / map-file-abn
0 value rfn-cnid
0 value rfn-ext8
0 value rfn-buf
0 value rfn-rem
0 value rfn-off-lo
0 value rfn-off-hi
0 value rfn-abn
0 value rfn-inab
0 value rfn-chunk

\ Forward declarations implemented via mutual factoring:
\ Extents Overflow uses only its inline 8 extents, so read-ext-node needs
\ only map-ext8; read-cat-node can then call ext-bt-lookup when >8 extents.
: read-ext-node ( nnum buf -- flag )
  to rfn-buf
  v-xt-nodesz dup to rfn-rem
  um* to rfn-off-hi to rfn-off-lo
  begin rfn-rem 0> while
    rfn-off-lo rfn-off-hi v-blksiz d/u to rfn-inab to rfn-abn
    v-xt-ext rfn-abn map-ext8 0= if false exit then
    v-blksiz um*
    if drop rfn-rem else rfn-inab - rfn-rem min then
    to rfn-chunk
    pblk>byte-off rfn-inab 0 d+
    rfn-buf rfn-chunk 2swap dev-read-at
    rfn-chunk <> if false exit then
    rfn-buf rfn-chunk + to rfn-buf
    rfn-off-lo rfn-off-hi rfn-chunk 0 d+ to rfn-off-hi to rfn-off-lo
    rfn-rem rfn-chunk - to rfn-rem
  repeat
  true
;

\ Compare an HFSPlusExtentKey at rec against ( forkType=0, fileID, startBlock )
\   +0: keyLength (u16=10), +2: forkType (u8), +3: pad, +4: fileID, +8: startBlock
0 value ek-cnid
0 value ek-fabn

: ext-key-cmp ( rec -- -1|0|1 )
  dup 2 + c@ 0 u32-cmp ?dup if nip exit then
  dup 4 + get-be32 ek-cnid u32-cmp ?dup if nip exit then
  8 + get-be32 ek-fabn u32-cmp
;

\ Search Extents Overflow B-Tree for ( cnid, fork=0, fabn )
0 value ex-nnum
0 value ex-depth
0 value ex-nrecs
0 value ex-hit
0 value ex-rec

: ext-bt-lookup ( cnid fabn -- pblk rem-abn true | false )
  v-xt-root 0= v-xt-nodesz 0= or if 2drop false exit then
  v-ext-buf 0= if 2drop false exit then
  to ek-fabn to ek-cnid
  v-xt-root to ex-nnum
  0 to ex-depth
  begin
    ex-depth d# 32 u>= if false exit then
    ex-depth 1+ to ex-depth
    ex-nnum v-ext-buf read-ext-node 0= if false exit then
    v-ext-buf bt-nrecs to ex-nrecs
    ex-nrecs v-xt-nodesz 2 rshift u> if false exit then
    -1 to ex-hit
    ex-nrecs 0 ?do
      ex-nrecs 1- i -                   ( idx )
      v-ext-buf v-xt-nodesz 2 pick bt-rec-ptr ?dup if
        dup get-be16 d# 10 >= if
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
    v-ext-buf v-xt-nodesz ex-hit bt-rec-ptr to ex-rec
    v-ext-buf 8 + c@
    dup nd-index = if
      drop
      ex-rec bt-rec-data get-be32 to ex-nnum
    else
      nd-leaf = if
        ex-rec 2 + c@ 0<> if false exit then
        ex-rec 4 + get-be32 ek-cnid <> if false exit then
        ex-rec 8 + get-be32             ( rec-fabn )
        dup ek-fabn u> if drop false exit then
        ek-fabn swap -                  ( rel-abn )
        ex-rec bt-rec-data swap map-ext8 exit
      else
        false exit
      then
    then
  again
;

\ Map allocation block fabn for any fork (cnid, inline 8-extent array)
0 value mf-cnid
0 value mf-fabn
0 value mf-ext8

: map-file-abn ( cnid ext8-buf fabn -- pblk rem-abn true | false )
  to mf-fabn to mf-ext8 to mf-cnid
  mf-ext8 mf-fabn map-ext8 if
    true exit
  then
  mf-cnid cnid-extents = if
    false exit
  then
  mf-cnid mf-fabn ext-bt-lookup
;

\ Read a dynamic nodeSize node from the Catalog B-Tree (CNID 4)
: read-cat-node ( nnum buf -- flag )
  to rfn-buf
  v-ct-nodesz dup to rfn-rem
  um* to rfn-off-hi to rfn-off-lo
  begin rfn-rem 0> while
    rfn-off-lo rfn-off-hi v-blksiz d/u to rfn-inab to rfn-abn
    cnid-catalog v-ct-ext rfn-abn map-file-abn 0= if false exit then
    v-blksiz um*
    if drop rfn-rem else rfn-inab - rfn-rem min then
    to rfn-chunk
    pblk>byte-off rfn-inab 0 d+
    rfn-buf rfn-chunk 2swap dev-read-at
    rfn-chunk <> if false exit then
    rfn-buf rfn-chunk + to rfn-buf
    rfn-off-lo rfn-off-hi rfn-chunk 0 d+ to rfn-off-hi to rfn-off-lo
    rfn-rem rfn-chunk - to rfn-rem
  repeat
  true
;

\ -------------------------------------------------------------------------
\ Catalog B-Tree search and directory seek
\ -------------------------------------------------------------------------

0 value ck-parid
0 value ck-name
0 value ck-len

0 value nc-u16p
0 value nc-u16l
0 value nc-i1
0 value nc-i2
0 value nc-c1
0 value nc-c2

: cat-name-cmp ( u16-ptr u16-len -- -1|0|1 )
  to nc-u16l to nc-u16p
  v-binary-cmp? if
    nc-u16l ck-len min 0 ?do
      nc-u16p i 2* + get-be16
      ck-name i + c@
      2dup <> if
        u< if -1 else 1 then unloop exit
      then
      2drop
    loop
    nc-u16l ck-len u32-cmp exit
  then
  0 to nc-i1
  0 to nc-i2
  begin
    0 to nc-c1
    begin nc-i1 nc-u16l u< nc-c1 0= and while
      nc-u16p nc-i1 2* + get-be16 hfsp-fold-u16 to nc-c1
      nc-i1 1+ to nc-i1
    repeat
    0 to nc-c2
    begin nc-i2 ck-len u< nc-c2 0= and while
      ck-name nc-i2 + c@ hfsp-fold-u16 to nc-c2
      nc-i2 1+ to nc-i2
    repeat
    nc-c1 nc-c2 <> if
      nc-c1 nc-c2 u< if -1 else 1 then exit
    then
    nc-c1 0= if 0 exit then
  again
;

: cat-key-cmp ( rec -- -1|0|1 )
  dup 2+ get-be32 ck-parid u32-cmp ?dup if nip exit then
  6 + dup 2+ swap get-be16               ( u16-ptr u16-len )
  cat-name-cmp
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
    cs-nrecs v-ct-nodesz 2 rshift u> if false exit then
    -1 to cs-hit
    false to cs-exact?
    cs-nrecs 0 ?do
      cs-nrecs 1- i -                   ( idx )
      v-node-buf v-ct-nodesz 2 pick bt-rec-ptr ?dup if
        dup get-be16 6 >= if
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
    v-node-buf v-ct-nodesz cs-hit bt-rec-ptr to cs-rec
    v-node-buf 8 + c@
    dup nd-index = if
      drop
      cs-rec cat-ndx-child to cs-nnum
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
    cs-nrecs v-ct-nodesz 2 rshift u> if false exit then
    -1 to cs-hit
    cs-nrecs 0 ?do
      cs-nrecs 1- i -                   ( idx )
      v-node-buf v-ct-nodesz 2 pick bt-rec-ptr ?dup if
        dup get-be16 6 >= if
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
      cs-hit 0< if 0 to cs-hit then
      v-node-buf v-ct-nodesz cs-hit bt-rec-ptr dup 0= if drop false exit then
      cat-ndx-child to cs-nnum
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
\ Volume mount (Volume Header / HFS wrapper + B-Tree headers & vol name)
\ -------------------------------------------------------------------------

0 value vm-hdr
0 value vm-sig
0 value vm-ver
0 value vm-alblksiz
0 value vm-alblst
0 value vm-emb-st
0 value vm-emb-cnt
0 value vm-vbuf
0 value vm-vlen

: read-bt-hdr0 ( ext8-buf buf -- flag )
  swap 0 map-ext8 0= if drop false exit then
  drop pblk>byte-off                    ( buf off.lo off.hi )
  >r >r hfsp-sec-sz r> r> dev-read-at hfsp-sec-sz =
;

: mount-hfsp-volume ( ih vol-buf -- vol-len true | false )
  to vm-vbuf
  resolve-ih-io 0= if false exit then
  0 to v-node-buf
  0 to v-ext-buf
  0 to v-xt-root
  0 to v-xt-nnodes
  0 to v-xt-nodesz

  hfsp-sec-sz alloc-mem to vm-hdr
  vm-hdr 0= if false exit then
  vm-hdr hfsp-sec-sz hfsp-vh-off 0 dev-read-at hfsp-sec-sz <> if
    vm-hdr hfsp-sec-sz free-mem false exit
  then

  0 to v-embed-lo
  0 to v-embed-hi
  vm-hdr get-be16 to vm-sig

  \ Unwrap HFS wrapper ('BD') if drEmbedSigWord is 'H+' or 'HX'
  vm-sig hfs-sig-word = if
    vm-hdr h# 14 + get-be32 to vm-alblksiz
    vm-alblksiz hfsp-sec-sz u< vm-alblksiz h# 1ff and 0<> or if
      vm-hdr hfsp-sec-sz free-mem false exit
    then
    vm-hdr h# 1c + get-be16 to vm-alblst
    vm-hdr h# 7c + get-be16
    dup hfsp-sig-word <> swap hfsx-sig-word <> and if
      vm-hdr hfsp-sec-sz free-mem false exit
    then
    vm-hdr h# 7e + get-be16 to vm-emb-st
    vm-hdr h# 80 + get-be16 to vm-emb-cnt
    vm-emb-cnt 0= if
      vm-hdr hfsp-sec-sz free-mem false exit
    then
    vm-emb-st vm-alblksiz um*
    vm-alblst hfsp-sec-sz um* d+
    to v-embed-hi to v-embed-lo
    vm-hdr hfsp-sec-sz
    v-embed-lo v-embed-hi hfsp-vh-off 0 d+
    dev-read-at hfsp-sec-sz <> if
      vm-hdr hfsp-sec-sz free-mem false exit
    then
    vm-hdr get-be16 to vm-sig
  then

  \ Validate HFS+ ('H+' v4) or HFSX ('HX' v5) Volume Header
  vm-hdr 2+ get-be16 to vm-ver
  vm-sig hfsp-sig-word = vm-ver 4 = and
  vm-sig hfsx-sig-word = vm-ver 5 = and or 0= if
    vm-hdr hfsp-sec-sz free-mem false exit
  then
  vm-sig hfsx-sig-word = to v-hfsx?

  vm-hdr h# 28 + get-be32
  dup hfsp-sec-sz u< over pow2? 0= or if
    drop vm-hdr hfsp-sec-sz free-mem false exit
  then
  to v-blksiz
  vm-hdr h# 2c + get-be32 0= if
    vm-hdr hfsp-sec-sz free-mem false exit
  then

  \ Blessed System Folder CNID: finderInfo[0], fallback [3] (OS9), fallback [5] (OSX)
  vm-hdr h# 50 + get-be32
  ?dup 0= if
    vm-hdr h# 5c + get-be32
    ?dup 0= if vm-hdr h# 64 + get-be32 then
  then
  to v-blessed

  \ Extents Overflow B-Tree ForkData (+0xc0)
  vm-hdr h# c0 + get-be64 to v-xt-size-hi to v-xt-size-lo
  vm-hdr h# d0 + v-xt-ext d# 64 move

  \ Catalog B-Tree ForkData (+0x110)
  vm-hdr h# 110 + get-be64 to v-ct-size-hi to v-ct-size-lo
  vm-hdr h# 120 + v-ct-ext d# 64 move

  \ Read Extents Overflow B-Tree header node (optional if empty)
  v-xt-size-lo v-xt-size-hi hfsp-sec-sz 0 du>= if
    v-xt-ext vm-hdr read-bt-hdr0 if
      vm-hdr 8 + c@ nd-header = if
        vm-hdr h# 20 + get-be16        ( nodeSize )
        dup hfsp-sec-sz u>= over pow2? and if
          to v-xt-nodesz
          vm-hdr h# 10 + get-be32 to v-xt-root
          vm-hdr h# 24 + get-be32 to v-xt-nnodes
          vm-hdr h# 34 + get-be32 to v-xt-attrs
        else
          drop
        then
      then
    then
  then

  \ Read Catalog B-Tree header node (mandatory)
  v-ct-size-lo v-ct-size-hi hfsp-sec-sz 0 du>= 0= if
    vm-hdr hfsp-sec-sz free-mem false exit
  then
  v-ct-ext vm-hdr read-bt-hdr0 0= if
    vm-hdr hfsp-sec-sz free-mem false exit
  then
  vm-hdr 8 + c@ nd-header <> if
    vm-hdr hfsp-sec-sz free-mem false exit
  then
  vm-hdr h# 20 + get-be16
  dup hfsp-sec-sz u< over pow2? 0= or if
    drop vm-hdr hfsp-sec-sz free-mem false exit
  then
  to v-ct-nodesz
  vm-hdr h# 10 + get-be32 to v-ct-root
  vm-hdr h# 18 + get-be32 to v-ct-fnode
  vm-hdr h# 22 + get-be16 to v-ct-maxkey
  vm-hdr h# 24 + get-be32 to v-ct-nnodes
  vm-hdr h# 33 + c@ ktype-binary = v-hfsx? and to v-binary-cmp?
  vm-hdr h# 34 + get-be32 to v-ct-attrs
  vm-hdr hfsp-sec-sz free-mem

  v-ct-root 0= if false exit then

  \ Allocate dynamic B-Tree node scratch buffers
  v-ct-nodesz alloc-mem to v-node-buf
  v-node-buf 0= if false exit then
  v-xt-root 0<> v-xt-nodesz 0<> and if
    v-xt-nodesz alloc-mem to v-ext-buf
    v-ext-buf 0= if
      v-node-buf v-ct-nodesz free-mem 0 to v-node-buf
      false exit
    then
  then

  \ Extract volume name from Root Folder Thread (parentID=2, name="")
  0 to vm-vlen
  vm-vbuf 0<> if
    cnid-root-dir 0 0 cat-bt-search if
      bt-rec-data
      dup get-be16 rec-folder-thd = if
        8 + vm-vbuf d# 255 uni2asc to vm-vlen
      else
        drop
      then
    then
    vm-vlen 0= if
      cnid-root-par cat-bt-seek-dir if
        2drop
        v-node-buf v-ct-nodesz 0 bt-rec-ptr ?dup if
          dup 2+ get-be32 cnid-root-par = if
            dup bt-rec-data get-be16 rec-folder = if
              6 + vm-vbuf d# 255 uni2asc to vm-vlen
            else
              drop
            then
          else
            drop
          then
        then
      then
    then
  then
  vm-vlen true
;

\ -------------------------------------------------------------------------
\ Leaf iteration helper over all catalog records with parentID == dir-id
\ -------------------------------------------------------------------------

0 value di-dirid
0 value di-nnum
0 value di-idx
0 value di-nrecs
0 value di-guard

: dir-iter-init ( dir-id -- flag )
  dup to di-dirid
  cat-bt-seek-dir 0= if false exit then
  to di-idx to di-nnum
  v-node-buf bt-nrecs to di-nrecs
  0 to di-guard
  true
;

0 value din-rec
0 value din-par

: dir-iter-next ( -- rec-ptr true | false )
  begin
    begin di-idx di-nrecs >= while
      v-node-buf get-be32 to di-nnum    \ fLink
      di-nnum 0= if false exit then
      di-guard 1+ dup to di-guard v-ct-nnodes u> if false exit then
      di-nnum v-node-buf read-cat-node 0= if false exit then
      v-node-buf 8 + c@ nd-leaf <> if false exit then
      v-node-buf bt-nrecs to di-nrecs
      0 to di-idx
    repeat
    v-node-buf v-ct-nodesz di-idx bt-rec-ptr to din-rec
    di-idx 1+ to di-idx
    din-rec 0<> if
      din-rec get-be16 6 >= if
        din-rec 2+ get-be32 to din-par
        din-par di-dirid u> if false exit then
        din-par di-dirid = if
          din-rec bt-rec-data get-be16
          dup rec-folder = swap rec-file = or if
            din-rec true exit
          then
        then
      then
    then
  again
;

\ -------------------------------------------------------------------------
\ Path resolution (handles "\\", leading/trailing "\" or "/", ":type")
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

\ Find first file in dir-id whose userInfo.fdType (+0x30) == type4
: find-by-ostype ( dir-id type4 -- rec-ptr true | false )
  to pr-type4
  dir-iter-init 0= if false exit then
  begin dir-iter-next while
    dup bt-rec-data
    dup get-be16 rec-file = if
      h# 30 + get-be32 pr-type4 = if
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

\ Resolve a path string to either:
\   ( dir-id 0 true )       -> directory
\   ( rec-ptr 1 true )      -> file (leaf record in v-node-buf)
\   ( false )               -> not found / error
: resolve-hfsp-path ( addr len -- val kind true | false )
  to pr-len to pr-addr
  cnid-root-dir to pr-cur-dir
  \ Check "\\" prefix for blessed System Folder
  pr-len 2 >= if
    pr-addr c@ h# 5c = pr-addr 1+ c@ h# 5c = and if
      v-blessed 0= if false exit then
      v-blessed to pr-cur-dir
      pr-addr pr-len 2 /string to pr-len to pr-addr
    then
  then
  begin
    next-path-comp to pr-comp-l to pr-comp-a
    pr-comp-l 0= if
      pr-cur-dir 0 true exit
    then
    \ Support ':xxxx' OSType lookup on final component
    pr-comp-l 5 >= if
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
    pr-data get-be16
    dup rec-folder = if
      drop
      pr-data 8 + get-be32 to pr-cur-dir
    else
      rec-file = if
        next-path-comp nip 0<> if false exit then
        pr-rec 1 true exit
      else
        false exit
      then
    then
  again
;

\ -------------------------------------------------------------------------
\ Reconstruct full backslash path via catalog folder thread records
\ -------------------------------------------------------------------------

0 value bp-pos
0 value bp-id
0 value bp-nlen
0 value bp-tbuf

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
  d# 256 alloc-mem to bp-tbuf
  bp-tbuf 0= if
    d# 256 bp-pos - to inst-path-len
    inst-path-buf bp-pos + inst-path-buf inst-path-len move
    exit
  then
  d# 32 0 do
    bp-id cnid-root-dir = bp-id cnid-root-par = or bp-id 0= or if
      leave
    then
    bp-id 0 0 cat-bt-search 0= if leave then
    bt-rec-data
    dup get-be16 rec-folder-thd <> if drop leave then
    dup 4 + get-be32 to bp-id
    8 + bp-tbuf d# 255 uni2asc to bp-nlen
    bp-nlen 0> if
      bp-tbuf bp-nlen prepend-path-comp 0= if leave then
    then
  loop
  bp-tbuf d# 256 free-mem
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

: .dec10-d ( d.lo d.hi -- )
  base @ >r d# 10 base !
  <# #s #>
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

: print-mac-date ( mac-sec -- )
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

\ Pick contentModDate (+0x10) if nonzero, else createDate (+0x0c)
: rec-mod-date ( rec-data -- mac-sec )
  dup h# 10 + get-be32 ?dup if nip exit then
  h# 0c + get-be32
;

\ -------------------------------------------------------------------------
\ open-nwrom helper: scan catalog leaves for NewWorld Mac OS ROM
\ (excluding BootX) in a folder containing Finder and System
\ -------------------------------------------------------------------------

0 value nw-nnum
0 value nw-nrecs
0 value nw-guard
0 value nw-rec
0 value nw-data
0 value nw-parid
0 value nw-cnid
0 value nw-size-lo
0 value nw-size-hi
0 value nw-has-fndr?
0 value nw-has-zsys?
0 value nw-ext-tmp
0 value nw-name-tmp
0 value nw-name-len
0 value nw-fb-valid?
0 value nw-fb-parid
0 value nw-fb-cnid
0 value nw-fb-size-lo
0 value nw-fb-size-hi
0 value nw-fb-ext
0 value nw-fb-name
0 value nw-fb-nlen

: dir-has-sys-and-finder? ( dir-id -- flag )
  false to nw-has-fndr?
  false to nw-has-zsys?
  dir-iter-init 0= if false exit then
  begin dir-iter-next while
    dup bt-rec-data
    dup get-be16 rec-file = if
      dup h# 30 + get-be32 os-fndr =
      over h# 34 + get-be32 os-macs = and if
        true to nw-has-fndr?
      then
      dup h# 30 + get-be32 os-zsys =
      over h# 34 + get-be32 os-macs = and if
        true to nw-has-zsys?
      then
      drop
      6 + nw-name-tmp d# 256 + d# 255 uni2asc    ( len )
      nw-name-tmp d# 256 + over " Finder" ascii-strcasecmp if true to nw-has-fndr? then
      nw-name-tmp d# 256 + swap " System" ascii-strcasecmp if true to nw-has-zsys? then
    else
      2drop
    then
    nw-has-fndr? nw-has-zsys? and if true exit then
  repeat
  false
;

\ Scratch temporaries for public methods (kept headerless)
0 value prb-ih
0 value prb-seek
0 value prb-read
0 value prb-buf
0 value prb-lo
0 value prb-hi
0 value prb-ok?
0 value prb-alblk
0 value prb-alst
0 value prb-est
0 value prb-ecnt

0 value op-kind
0 value op-val
0 value op-data
0 value op-name-buf
0 value op-name-len

0 value rd-buf
0 value rd-rem
0 value rd-done
0 value rd-abn
0 value rd-inab
0 value rd-chunk
0 value rd-got

0 value nw-found?

0 value dr-ih
0 value dr-path-a
0 value dr-path-l
0 value dr-ext-tmp
0 value dr-name-tmp
0 value dr-kind
0 value dr-dirid
0 value dr-rec
0 value dr-data

: free-open-state ( -- )
  v-node-buf ?dup if v-ct-nodesz free-mem 0 to v-node-buf then
  v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
  inst-ext-buf ?dup if d# 192 free-mem 0 to inst-ext-buf then
  inst-vol-buf ?dup if d# 256 free-mem 0 to inst-vol-buf then
  inst-path-buf ?dup if d# 256 free-mem 0 to inst-path-buf then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 / OpenBIOS filesystem package methods
\ -------------------------------------------------------------------------

external

\ Static method: ( offs.lo offs.hi ih -- flag )

: probe ( offs.lo offs.hi ih -- flag )
  to prb-ih to prb-hi to prb-lo
  prb-ih ihandle>phandle
  dup " seek" rot find-method if to prb-seek else drop false exit then
  " read" rot find-method if to prb-read else false exit then

  hfsp-sec-sz alloc-mem to prb-buf
  prb-buf 0= if false exit then
  false to prb-ok?

  prb-lo prb-hi hfsp-vh-off 0 d+
  prb-seek prb-ih call-package -1 <> if
    prb-buf hfsp-sec-sz prb-read prb-ih call-package hfsp-sec-sz = if
      prb-buf get-be16
      dup hfs-sig-word = if
        drop
        prb-buf h# 14 + get-be32 to prb-alblk
        prb-buf h# 1c + get-be16 to prb-alst
        prb-buf h# 7c + get-be16
        dup hfsp-sig-word = swap hfsx-sig-word = or
        prb-alblk hfsp-sec-sz u>= and
        prb-alblk h# 1ff and 0= and if
          prb-buf h# 7e + get-be16 to prb-est
          prb-buf h# 80 + get-be16 to prb-ecnt
          prb-ecnt 0> if
            prb-est prb-alblk um*
            prb-alst hfsp-sec-sz um* d+
            prb-lo prb-hi d+ hfsp-vh-off 0 d+
            prb-seek prb-ih call-package -1 <> if
              prb-buf hfsp-sec-sz prb-read prb-ih call-package hfsp-sec-sz = if
                prb-buf get-be16
              else
                0
              then
            else
              0
            then
          else
            0
          then
        else
          0
        then
      then
      \ ( sig | 0 )
      dup hfsp-sig-word = prb-buf 2+ get-be16 4 = and
      swap hfsx-sig-word = prb-buf 2+ get-be16 5 = and or
      prb-buf h# 28 + get-be32 dup hfsp-sec-sz u>= swap pow2? and and
      prb-buf h# 2c + get-be32 0<> and
      to prb-ok?
    then
  then
  prb-buf hfsp-sec-sz free-mem
  prb-ok?
;

\ Instance method: ( -- flag )

: open ( -- flag )
  my-parent 0= if false exit then
  0 to inst-ext-buf
  0 to inst-vol-buf
  0 to inst-path-buf
  0 to inst-vol-len
  0 to inst-path-len
  0 to inst-file-cnid
  0 to inst-file-parid
  0 to inst-file-size-lo
  0 to inst-file-size-hi
  0 to inst-file-pos-lo
  0 to inst-file-pos-hi
  0 to inst-ct-nodesz
  0 to inst-xt-nodesz
  false to inst-is-dir?

  d# 192 alloc-mem to inst-ext-buf
  d# 256 alloc-mem to inst-vol-buf
  d# 256 alloc-mem to inst-path-buf
  inst-ext-buf 0= inst-vol-buf 0= or inst-path-buf 0= or if
    free-open-state false exit
  then
  inst-ext-buf d# 192 0 fill
  inst-vol-buf d# 256 0 fill
  inst-path-buf d# 256 0 fill

  inst-ext-buf to v-xt-ext
  inst-ext-buf d# 64 + to v-ct-ext

  my-parent inst-vol-buf mount-hfsp-volume 0= if
    free-open-state false exit
  then
  to inst-vol-len
  save-inst-ctx

  my-args resolve-hfsp-path 0= if
    free-open-state false exit
  then
  to op-kind to op-val

  op-kind 0= if
    op-val to inst-file-cnid
    true to inst-is-dir?
    my-args d# 255 min dup to inst-path-len
    inst-path-buf swap move
  else
    false to inst-is-dir?
    op-val 2+ get-be32 to inst-file-parid
    op-val bt-rec-data to op-data
    op-data 8 + get-be32 to inst-file-cnid
    op-data h# 58 + get-be64 to inst-file-size-hi to inst-file-size-lo
    op-data h# 68 + inst-ext-buf d# 128 + d# 64 move
    d# 256 alloc-mem to op-name-buf
    op-name-buf if
      op-val 6 + op-name-buf d# 255 uni2asc to op-name-len
      inst-file-parid op-name-buf op-name-len build-thread-path
      op-name-buf d# 256 free-mem
    then
  then

  v-node-buf ?dup if v-ct-nodesz free-mem 0 to v-node-buf then
  v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
  true
;

\ Instance method: ( -- )
: close ( -- )
  inst-ext-buf ?dup if d# 192 free-mem 0 to inst-ext-buf then
  inst-vol-buf ?dup if d# 256 free-mem 0 to inst-vol-buf then
  inst-path-buf ?dup if d# 256 free-mem 0 to inst-path-buf then
;

\ Instance method: ( buf len -- actual )

: read ( buf len -- actual )
  inst-is-dir? if 2drop -1 exit then
  inst-file-pos-lo inst-file-pos-hi
  inst-file-size-lo inst-file-size-hi du>= if
    2drop 0 exit
  then
  inst-file-size-lo inst-file-size-hi
  inst-file-pos-lo inst-file-pos-hi d-
  0= if min else drop then
  dup 0= if 2drop 0 exit then
  to rd-rem to rd-buf
  0 to rd-done
  load-inst-ctx
  0 to v-ext-buf
  begin rd-rem 0> while
    inst-file-pos-lo inst-file-pos-hi v-blksiz d/u to rd-inab to rd-abn
    inst-ext-buf d# 128 + rd-abn map-ext8 0= if
      v-xt-root 0= v-xt-nodesz 0= or if
        v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
        rd-done exit
      then
      v-ext-buf 0= if v-xt-nodesz alloc-mem to v-ext-buf then
      v-ext-buf 0= if rd-done exit then
      inst-file-cnid rd-abn ext-bt-lookup 0= if
        v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
        rd-done exit
      then
    then                                ( pblk rem-abn )
    v-blksiz um*                        ( pblk run.lo run.hi )
    if drop rd-rem else rd-inab - rd-rem min then
    to rd-chunk                         ( pblk )
    pblk>byte-off rd-inab 0 d+          ( off.lo off.hi )
    rd-buf rd-chunk 2swap dev-read-at to rd-got
    rd-got 0<= if
      v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
      rd-done exit
    then
    rd-buf rd-got + to rd-buf
    rd-done rd-got + to rd-done
    rd-rem rd-got - to rd-rem
    inst-file-pos-lo inst-file-pos-hi rd-got 0 d+
    to inst-file-pos-hi to inst-file-pos-lo
  repeat
  v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
  rd-done
;

\ Instance method: ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  inst-is-dir? if 2drop -1 exit then
  2dup -1 = swap -1 = and if
    2drop
    inst-file-size-lo to inst-file-pos-lo
    inst-file-size-hi to inst-file-pos-hi
    0 exit
  then
  2dup inst-file-size-lo inst-file-size-hi du> if
    2drop -1 exit
  then
  to inst-file-pos-hi to inst-file-pos-lo
  0
;

\ Instance method: ( -- pos.lo pos.hi )
: tell ( -- pos.lo pos.hi )
  inst-file-pos-lo inst-file-pos-hi
;

\ Instance method: ( -- pos.lo pos.hi )
: offset ( -- pos.lo pos.hi )
  0 0
;

\ Instance method: ( addr -- size )
: load ( addr -- size )
  inst-is-dir? if drop -1 exit then
  0 to inst-file-pos-lo
  0 to inst-file-pos-hi
  inst-file-size-lo read
;

\ Instance method: ( -- n )
: block-size ( -- n )
  inst-blksiz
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
  " HFS+"
;

\ Instance method: ( -- flag )
\ Search volume for NewWorld Mac OS ROM ('tbxi'/'chrp', excluding "BootX")
\ residing in a folder containing Finder and System, switching the open
\ instance to that file.
: open-nwrom ( -- flag )
  load-inst-ctx
  v-ct-nodesz alloc-mem to v-node-buf
  v-xt-root 0<> v-xt-nodesz 0<> and if
    v-xt-nodesz alloc-mem to v-ext-buf
  else
    0 to v-ext-buf
  then
  d# 64 alloc-mem to nw-ext-tmp
  d# 512 alloc-mem to nw-name-tmp
  d# 64 alloc-mem to nw-fb-ext
  d# 256 alloc-mem to nw-fb-name
  false to nw-found?
  false to nw-fb-valid?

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
            v-node-buf v-ct-nodesz i bt-rec-ptr to nw-rec
            nw-rec 0<> if
              nw-rec get-be16 6 >= if
                nw-rec bt-rec-data to nw-data
                nw-data get-be16 rec-file = if
                  nw-data h# 30 + get-be32 os-tbxi =
                  nw-data h# 34 + get-be32 os-chrp = and if
                    nw-rec 6 + nw-name-tmp d# 255 uni2asc to nw-name-len
                    nw-name-tmp nw-name-len " BootX" ascii-strcasecmp 0= if
                      nw-rec 2+ get-be32 to nw-parid
                      nw-data 8 + get-be32 to nw-cnid
                      nw-data h# 58 + get-be64 to nw-size-hi to nw-size-lo
                      nw-data h# 68 + nw-ext-tmp d# 64 move
                      nw-parid dir-has-sys-and-finder? if
                        nw-name-tmp nw-name-len " Mac OS ROM" ascii-strcasecmp if
                          false to inst-is-dir?
                          nw-parid to inst-file-parid
                          nw-cnid to inst-file-cnid
                          nw-size-lo to inst-file-size-lo
                          nw-size-hi to inst-file-size-hi
                          0 to inst-file-pos-lo
                          0 to inst-file-pos-hi
                          nw-ext-tmp inst-ext-buf d# 128 + d# 64 move
                          nw-parid nw-name-tmp nw-name-len build-thread-path
                          true to nw-found?
                          leave
                        else
                          nw-fb-valid? 0= if
                            true to nw-fb-valid?
                            nw-parid to nw-fb-parid
                            nw-cnid to nw-fb-cnid
                            nw-size-lo to nw-fb-size-lo
                            nw-size-hi to nw-fb-size-hi
                            nw-ext-tmp nw-fb-ext d# 64 move
                            nw-name-tmp nw-fb-name nw-name-len move
                            nw-name-len to nw-fb-nlen
                          then
                        then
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

  nw-found? 0= nw-fb-valid? and if
    false to inst-is-dir?
    nw-fb-parid to inst-file-parid
    nw-fb-cnid to inst-file-cnid
    nw-fb-size-lo to inst-file-size-lo
    nw-fb-size-hi to inst-file-size-hi
    0 to inst-file-pos-lo
    0 to inst-file-pos-hi
    nw-fb-ext inst-ext-buf d# 128 + d# 64 move
    nw-fb-parid nw-fb-name nw-fb-nlen build-thread-path
    true to nw-found?
  then

  v-node-buf ?dup if v-ct-nodesz free-mem 0 to v-node-buf then
  v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
  nw-ext-tmp d# 64 free-mem
  nw-name-tmp d# 512 free-mem
  nw-fb-ext d# 64 free-mem
  nw-fb-name d# 256 free-mem
  nw-found?
;

\ Static method: ( path-str path-len ih -- )

: dir ( path-str path-len ih -- )
  to dr-ih to dr-path-l to dr-path-a
  d# 128 alloc-mem to dr-ext-tmp
  d# 256 alloc-mem to dr-name-tmp
  dr-ext-tmp to v-xt-ext
  dr-ext-tmp d# 64 + to v-ct-ext

  dr-ih 0 mount-hfsp-volume 0= if
    dr-ext-tmp d# 128 free-mem
    dr-name-tmp d# 256 free-mem
    exit
  then
  drop                                  \ discard vol-len

  dr-path-a dr-path-l resolve-hfsp-path 0= if
    v-node-buf ?dup if v-ct-nodesz free-mem 0 to v-node-buf then
    v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
    dr-ext-tmp d# 128 free-mem
    dr-name-tmp d# 256 free-mem
    exit
  then
  to dr-kind to dr-dirid

  dr-kind 0<> if
    v-node-buf ?dup if v-ct-nodesz free-mem 0 to v-node-buf then
    v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
    dr-ext-tmp d# 128 free-mem
    dr-name-tmp d# 256 free-mem
    exit
  then

  cr
  dr-dirid dir-iter-init if
    begin dir-iter-next while
      to dr-rec
      dr-rec bt-rec-data to dr-data
      dr-data get-be16 rec-folder = if
        0 0 .dec10-d space
        dr-data rec-mod-date print-mac-date
        dr-rec 6 + dr-name-tmp d# 255 uni2asc
        dr-name-tmp swap type
        h# 5c emit cr
      else
        dr-data h# 58 + get-be64 .dec10-d space
        dr-data rec-mod-date print-mac-date
        dr-rec 6 + dr-name-tmp d# 255 uni2asc
        dr-name-tmp swap type cr
      then
    repeat
  then

  v-node-buf ?dup if v-ct-nodesz free-mem 0 to v-node-buf then
  v-ext-buf ?dup if v-xt-nodesz free-mem 0 to v-ext-buf then
  dr-ext-tmp d# 128 free-mem
  dr-name-tmp d# 256 free-mem
;

headerless

\ Register this filesystem package with /packages/disk-label at load time
" register-fs-package" $find if execute else 2drop then

end0
