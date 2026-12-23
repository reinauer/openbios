\
\ OpenBIOS unified UFS1 / BSD FFS1 / UFS2 (BE & LE) filesystem package
\ (IEEE 1275-1994 / Sun OpenBoot FCode)
\
\ Supports:
\   - Solaris / SunOS UFS1 (0x00011954), 4.2BSD & 4.4BSD FFS1, and
\     FreeBSD / NetBSD / OpenBSD UFS2 (0x19540119)
\   - Auto-detected big-endian and little-endian volume byte order
\   - Standard superblock search offsets (64 KiB, 8 KiB, 256 KiB, 0)
\   - 128-byte UFS1 and 256-byte UFS2 inodes, direct + single/double/triple
\     indirect blocks, fragment-granular tail reads, sparse holes, fast &
\     slow symbolic links, dir with Unix timestamps, volume-name, load
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2000, 2001 Free Software Foundation, Inc.
\   Copyright (C) 2005 Rink Springer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" ufs-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

h# 560     constant ufs-sb-sz           \ sizeof(struct fs) = 1376
h# 55c     constant ufs-magic-off       \ offset of fs_magic
h# 00011954 constant fs-ufs1-magic
h# 19540119 constant fs-ufs2-magic

h# f000    constant s-ifmt
h# 4000    constant s-ifdir
h# 8000    constant s-ifreg
h# a000    constant s-iflnk

2          constant ufs-root-ino
h# 100     constant max-ino-sz          \ 256 B holds both UFS1 (128B) and UFS2 (256B)

\ -------------------------------------------------------------------------
\ Per-instance open state (isolated across concurrent opens)
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value fs-ufs2?               \ true = UFS2, false = UFS1/FFS1
0 instance value fs-le?                 \ true = little-endian, false = big-endian
0 instance value fs-bsd44-dir?          \ true = 4.4BSD d_type+u8 namlen, false = 4.2BSD/Solaris u16 namlen
0 instance value fs-bsize               \ basic block size (4096..65536)
0 instance value fs-fsize               \ fragment size (512..8192)
0 instance value fs-frag                \ frags per block (1..8)
0 instance value fs-nindir              \ indirect ptrs per block
0 instance value fs-ipg                 \ inodes per cylinder group
0 instance value fs-fpg                 \ frags per cylinder group
0 instance value fs-iblkno              \ inode block offset in cg (frags)
0 instance value fs-cgoffset            \ UFS1 fs_old_cgoffset
0 instance value fs-cgmask              \ UFS1 fs_old_cgmask
0 instance value fs-maxsym              \ fs_maxsymlinklen

0 instance value file-ino
0 instance value file-size-lo
0 instance value file-size-hi
0 instance value file-pos-lo
0 instance value file-pos-hi
0 instance value is-dir?

0 instance value file-inode             \ 256 B copy of open file's dinode
0 instance value frag-buf               \ fs-fsize cached data fragment
-1 instance value frag-cached-lo
-1 instance value frag-cached-hi
0 instance value ind-buf                \ fs-fsize indirect lookup buffer

0 instance value vol-name-buf           \ 32 B fs_volname
0 instance value vol-name-len
0 instance value open-path-buf
0 instance value open-path-len

\ -------------------------------------------------------------------------
\ Endian-aware unaligned readers & 64-bit double math
\ -------------------------------------------------------------------------

0 value v-le?

: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-be16 ( addr -- u )
  dup 1+ c@ swap c@ bwjoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
;

: get-be32 ( addr -- u )
  dup 2+ get-be16 swap get-be16 wljoin
;

: u64>d ( lo32 hi32 -- d.lo d.hi )
  /n 8 = if
    d# 32 lshift or 0
  then
;

: ufs-w@ ( addr -- u16 )
  v-le? if get-le16 else get-be16 then
;

: ufs-l@ ( addr -- u32 )
  v-le? if get-le32 else get-be32 then
;

: ufs-q@ ( addr -- d.lo d.hi )
  v-le? if
    dup get-le32 swap 4 + get-le32 u64>d
  else
    dup 4 + get-be32 swap get-be32 u64>d
  then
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

: d*u ( d.lo d.hi u -- r.lo r.hi )
  tuck * >r um* r> +
;

: d/u ( d.lo d.hi u -- q rem )
  um/mod swap
;

: pow2? ( u -- flag )
  dup 0> swap dup 1- and 0= and
;

: sep? ( c -- flag )
  dup h# 2f = swap h# 5c = or
;

0 value cmp-rem

: str=? ( a1 l1 a2 l2 -- flag )
  rot over <> if drop 2drop false exit then
  to cmp-rem
  begin cmp-rem 0> while
    over c@ over c@ <> if 2drop false exit then
    1+ swap 1+ swap
    cmp-rem 1- to cmp-rem
  repeat
  2drop true
;

\ -------------------------------------------------------------------------
\ Active volume context (shared across open, read, and static dir)
\ -------------------------------------------------------------------------

0 value v-ih
0 value v-seek-xt
0 value v-read-xt
0 value v-ufs2?
0 value v-bsd44-dir?
0 value v-bsize
0 value v-fsize
0 value v-frag
0 value v-nindir
0 value v-ipg
0 value v-fpg
0 value v-iblkno
0 value v-cgoffset
0 value v-cgmask
0 value v-maxsym
0 value v-ind-buf

: load-inst-vol ( -- )
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  fs-ufs2? to v-ufs2?
  fs-le? to v-le?
  fs-bsd44-dir? to v-bsd44-dir?
  fs-bsize to v-bsize
  fs-fsize to v-fsize
  fs-frag to v-frag
  fs-nindir to v-nindir
  fs-ipg to v-ipg
  fs-fpg to v-fpg
  fs-iblkno to v-iblkno
  fs-cgoffset to v-cgoffset
  fs-cgmask to v-cgmask
  fs-maxsym to v-maxsym
  ind-buf to v-ind-buf
;

: save-inst-vol ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-ufs2? to fs-ufs2?
  v-le? to fs-le?
  v-bsd44-dir? to fs-bsd44-dir?
  v-bsize to fs-bsize
  v-fsize to fs-fsize
  v-frag to fs-frag
  v-nindir to fs-nindir
  v-ipg to fs-ipg
  v-fpg to fs-fpg
  v-iblkno to fs-iblkno
  v-cgoffset to fs-cgoffset
  v-cgmask to fs-cgmask
  v-maxsym to fs-maxsym
;

: init-io ( ih -- ok? )
  dup 0= if drop false exit then
  dup to v-ih
  dup ihandle>phandle " seek" rot find-method 0= if drop false exit then
  to v-seek-xt
  ihandle>phandle " read" rot find-method 0= if false exit then
  to v-read-xt
  true
;

: read-bytes ( buf len pos.lo pos.hi -- ok? )
  v-seek-xt v-ih call-package 0< if
    2drop false exit
  then
  dup >r
  v-read-xt v-ih call-package
  r> =
;

: read-frag ( frag.lo frag.hi buf -- ok? )
  -rot v-fsize d*u
  v-fsize -rot read-bytes
;

\ -------------------------------------------------------------------------
\ Superblock probe & mount (UFS2 @ 64K/256K, UFS1/FFS1 @ 8K/0, BE & LE)
\ -------------------------------------------------------------------------

0 value sb-vol-buf                      \ optional 32B volume name output
0 value sb-vol-len

\ Validate a 1376-byte superblock candidate read from sboff
: parse-ufs-sb ( sb sboff -- ok? )
  0 to sb-vol-len
  over ufs-magic-off +                  \ ( sb sboff magic-ptr )
  dup get-be32 dup fs-ufs2-magic = if
    drop drop false to v-le? true to v-ufs2?
  else
    fs-ufs1-magic = if
      drop false to v-le? false to v-ufs2?
    else
      get-le32 dup fs-ufs2-magic = if
        drop true to v-le? true to v-ufs2?
      else
        fs-ufs1-magic = if
          true to v-le? false to v-ufs2?
        else
          2drop false exit
        then
      then
    then
  then

  \ UFS2 superblocks live at 64 KiB (0x10000) or 256 KiB (0x40000)
  v-ufs2? if
    dup h# 10000 <> over h# 40000 <> and if
      2drop false exit
    then
  then
  drop                                  \ ( sb )

  \ Validate fs_bsize (+0x30), fs_fsize (+0x34), fs_frag (+0x38), fs_ipg (+0xb8), fs_fpg (+0xbc)
  dup h# 30 + ufs-l@
  dup h# 1000 h# 10000 between over pow2? and 0= if 2drop false exit then
  to v-bsize

  dup h# 34 + ufs-l@
  dup h# 200 v-bsize between over pow2? and 0= if 2drop false exit then
  to v-fsize

  dup h# 38 + ufs-l@
  dup 1 8 between 0= over v-fsize * v-bsize <> or if 2drop false exit then
  to v-frag

  dup h# b8 + ufs-l@ dup 0= if 2drop false exit then
  to v-ipg
  dup h# bc + ufs-l@ dup 0= if 2drop false exit then
  to v-fpg

  dup h# 10 + ufs-l@ to v-iblkno
  dup h# 18 + ufs-l@ to v-cgoffset
  dup h# 1c + ufs-l@ to v-cgmask
  dup h# 528 + ufs-l@ to v-maxsym

  \ Indirect pointers per block: bsize/8 for UFS2, bsize/4 for UFS1
  v-bsize v-ufs2? if 3 else 2 then rshift to v-nindir

  \ Directory format: 4.4BSD/UFS2 uses u8 d_type + u8 d_namlen;
  \ 4.2BSD/SunOS/Solaris UFS1 uses u16 d_namlen.
  v-ufs2?
  over h# 52c + ufs-l@ 2 >= or
  v-maxsym 0> or
  to v-bsd44-dir?

  \ Copy optional 32-byte fs_volname (+0x2a8)
  sb-vol-buf if
    dup h# 2a8 + sb-vol-buf d# 32 move
    0 to sb-vol-len
    begin
      sb-vol-len d# 32 u< dup if
        drop sb-vol-buf sb-vol-len + c@ 0<>
      then
    while
      sb-vol-len 1+ to sb-vol-len
    repeat
  then

  drop true
;

0 value mt-sb

: try-sb-off ( sboff -- ok? )
  mt-sb ufs-sb-sz 2 pick 0 read-bytes 0= if drop false exit then
  mt-sb swap parse-ufs-sb
;

: mount-ufs ( -- ok? )
  ufs-sb-sz alloc-mem to mt-sb
  mt-sb 0= if false exit then

  \ FreeBSD/NetBSD/Solaris SBLOCKSEARCH order: 64K (UFS2), 8K (UFS1), 256K, 0
  h# 10000 try-sb-off
  dup 0= if drop h# 2000  try-sb-off then
  dup 0= if drop h# 40000 try-sb-off then
  dup 0= if drop 0        try-sb-off then

  mt-sb ufs-sb-sz free-mem 0 to mt-sb
;

\ -------------------------------------------------------------------------
\ Inode loading & field accessors (UFS1 128B & UFS2 256B)
\ -------------------------------------------------------------------------

0 value gi-cg
0 value gi-idx

: read-inode ( ino buf -- ok? )
  swap v-ipg u/mod                      \ ( buf idx cg )
  to gi-cg to gi-idx

  \ cgstart(fs, cg) + fs_iblkno (in frags)
  gi-cg v-fpg um*                       \ ( buf cgbase.lo cgbase.hi )
  v-ufs2? 0= if
    gi-cg v-cgmask invert and v-cgoffset um* d+
  then
  v-iblkno 0 d+                         \ ( buf cgimin.lo cgimin.hi )

  \ Byte offset = cgimin * fs_fsize + idx * ino_sz
  v-fsize d*u
  gi-idx v-ufs2? if h# 100 else h# 80 then um* d+
  v-ufs2? if h# 100 else h# 80 then -rot
  read-bytes
;

: ino-mode ( ino-buf -- mode )
  ufs-w@
;

: ino-size ( ino-buf -- size.lo size.hi )
  v-ufs2? if h# 10 else 8 then + ufs-q@
;

: ino-mtime ( ino-buf -- secs )
  v-ufs2? if
    h# 28 + ufs-q@ drop
  else
    h# 18 + ufs-l@
  then
;

: ino-blocks-zero? ( ino-buf -- flag )
  v-ufs2? if
    h# 18 + ufs-q@ or 0=
  else
    h# 68 + ufs-l@ 0=
  then
;

: ino-db ( ino-buf idx -- frag.lo frag.hi )
  v-ufs2? if
    3 lshift swap h# 70 + + ufs-q@
  else
    2 lshift swap h# 28 + + ufs-l@ 0
  then
;

: ino-ib ( ino-buf level -- frag.lo frag.hi )
  v-ufs2? if
    3 lshift swap h# d0 + + ufs-q@
  else
    2 lshift swap h# 58 + + ufs-l@ 0
  then
;

\ -------------------------------------------------------------------------
\ Logical block -> physical starting fragment mapping (direct + 1/2/3 indirect)
\ -------------------------------------------------------------------------

\ Read pointer[idx] from indirect block starting at (tbl.lo tbl.hi)
0 value is-idx
0 value is-poff

: ind-step ( tbl.lo tbl.hi idx -- next.lo next.hi )
  to is-idx
  2dup or 0= if 2drop 0 0 exit then
  is-idx v-ufs2? if 3 else 2 then lshift \ byte offset of ptr within indirect block
  v-fsize u/mod                         \ ( tbl.lo tbl.hi foff fidx )
  swap to is-poff                       \ ( tbl.lo tbl.hi fidx )
  0 d+ v-ind-buf read-frag 0= if 0 0 exit then
  v-ind-buf is-poff +
  v-ufs2? if ufs-q@ else ufs-l@ 0 then
;

0 value mp-n
0 value mp-n2

: map-block ( ino-buf lblk -- frag.lo frag.hi )
  \ Direct blocks 0..11
  dup d# 12 u< if
    ino-db exit
  then
  d# 12 -
  v-nindir to mp-n

  \ Single indirect (di_ib[0])
  dup mp-n u< if
    swap 0 ino-ib rot ind-step exit
  then
  mp-n -

  \ Double indirect (di_ib[1])
  mp-n mp-n * to mp-n2
  dup mp-n2 u< if
    mp-n u/mod                          \ ( ino-buf idx2 idx1 )
    rot 1 ino-ib rot ind-step           \ ( idx2 blk2.lo blk2.hi )
    rot ind-step exit
  then
  mp-n2 -

  \ Triple indirect (di_ib[2])
  mp-n2 u/mod                           \ ( ino-buf rem2 idx1 )
  rot 2 ino-ib rot ind-step             \ ( rem2 blk2.lo blk2.hi )
  rot mp-n u/mod                        \ ( blk2.lo blk2.hi idx3 idx2 )
  2swap rot ind-step                    \ ( idx3 blk3.lo blk3.hi )
  rot ind-step
;

\ -------------------------------------------------------------------------
\ Fragment-granular read helper for arbitrary inode (used by dir & slow symlinks)
\ -------------------------------------------------------------------------

0 value ir-ino
0 value ir-dst
0 value ir-rem
0 value ir-pos
0 value ir-lblk
0 value ir-boff
0 value ir-fidx
0 value ir-foff
0 value ir-cnt
0 value ir-flo
0 value ir-fhi
0 value wk-frag-buf

: read-inode-range ( ino-buf pos dst len -- ok? )
  to ir-rem to ir-dst to ir-pos to ir-ino
  begin ir-rem 0> while
    ir-pos v-bsize u/mod                \ ( boff lblk )
    to ir-lblk to ir-boff
    ir-boff v-fsize u/mod               \ ( foff fidx )
    to ir-fidx to ir-foff
    v-fsize ir-foff - ir-rem min to ir-cnt

    ir-ino ir-lblk map-block to ir-fhi to ir-flo
    ir-flo ir-fhi or 0= if
      ir-dst ir-cnt 0 fill
    else
      ir-flo ir-fhi ir-fidx 0 d+ wk-frag-buf read-frag 0= if
        false exit
      then
      wk-frag-buf ir-foff + ir-dst ir-cnt move
    then
    ir-dst ir-cnt + to ir-dst
    ir-pos ir-cnt + to ir-pos
    ir-rem ir-cnt - to ir-rem
  repeat
  true
;

\ -------------------------------------------------------------------------
\ Directory traversal & symlink resolution
\ -------------------------------------------------------------------------

0 value wk-ino-buf                      \ 256 B: current inode
0 value wk-dir-buf                      \ 512 B (DIRBLKSIZ) directory chunk
0 value wk-path-buf                     \ 512 B: active path copy
0 value wk-link-buf                     \ 512 B: symlink target
0 value wk-comp-buf                     \ 256 B: search component

0 value cur-ino
0 value parent-ino
0 value sr-comp-len
0 value sr-pos
0 value sr-size
0 value sr-off
0 value sr-reclen
0 value sr-nlen
0 value sr-found-ino

: dirent-namlen ( de -- nlen )
  v-bsd44-dir? if
    7 + c@
  else
    6 + ufs-w@ h# ff and
  then
;

: search-ufs-dir ( -- ino|0 )
  wk-ino-buf ino-size drop to sr-size
  0 to sr-pos
  0 to sr-found-ino

  begin sr-pos sr-size u< sr-found-ino 0= and while
    sr-size sr-pos - h# 200 min         \ read one 512B DIRBLKSIZ chunk
    wk-ino-buf sr-pos wk-dir-buf 3 pick read-inode-range 0= if
      drop 0 exit
    then
    0 to sr-off
    begin sr-off 8 + over u<= sr-found-ino 0= and while
      wk-dir-buf sr-off +               \ ( chunk-len de )
      dup 4 + ufs-w@ to sr-reclen
      sr-reclen 8 u< sr-off sr-reclen + 2 pick u> or if
        drop dup to sr-off
      else
        dup ufs-l@ ?dup if              \ ( chunk-len de ino )
          over dirent-namlen to sr-nlen
          swap 8 + sr-nlen wk-comp-buf sr-comp-len str=? if
            to sr-found-ino
          else
            drop
          then
        else
          drop
        then
        sr-off sr-reclen + to sr-off
      then
    repeat
    sr-pos + to sr-pos
  repeat
  sr-found-ino
;

0 value sl-len

: read-symlink-target ( -- len )
  wk-ino-buf ino-size drop h# 1ff min to sl-len
  sl-len 0= if 0 exit then

  \ Fast inline symlink in di_db area (di_blocks == 0 or size <= fs_maxsymlinklen)
  wk-ino-buf ino-blocks-zero?
  sl-len v-maxsym u<= or
  sl-len v-ufs2? if d# 120 else d# 60 then u<= and if
    wk-ino-buf v-ufs2? if h# 70 else h# 28 then +
    wk-link-buf sl-len move
    sl-len exit
  then

  \ Slow symlink stored in data blocks
  wk-ino-buf 0 wk-link-buf sl-len read-inode-range 0= if 0 exit then
  sl-len
;

0 value p-pos
0 value p-len
0 value sym-depth
0 value sym-tlen
0 value rem-start
0 value rem-len

: resolve-path ( addr len -- ok? )
  dup 0> if
    over c@ h# 2c = if 1- swap 1+ swap then
  then

  h# 1ff min to p-len
  wk-path-buf p-len move
  0 to p-pos
  0 to sym-depth

  ufs-root-ino to cur-ino
  ufs-root-ino to parent-ino
  cur-ino wk-ino-buf read-inode 0= if false exit then

  begin
    begin
      p-pos p-len u< if wk-path-buf p-pos + c@ sep? else false then
    while
      p-pos 1+ to p-pos
    repeat

    p-pos p-len u<
  while
    wk-ino-buf ino-mode s-ifmt and s-ifdir <> if false exit then

    0 to sr-comp-len
    begin
      p-pos p-len u< if wk-path-buf p-pos + c@ sep? 0= else false then
    while
      sr-comp-len h# ff u< if
        wk-path-buf p-pos + c@ wk-comp-buf sr-comp-len + c!
        sr-comp-len 1+ to sr-comp-len
      then
      p-pos 1+ to p-pos
    repeat

    cur-ino to parent-ino
    search-ufs-dir dup 0= if drop false exit then
    to cur-ino
    cur-ino wk-ino-buf read-inode 0= if false exit then

    wk-ino-buf ino-mode s-ifmt and s-iflnk = if
      sym-depth 8 u>= if false exit then
      sym-depth 1+ to sym-depth
      read-symlink-target dup 0= if drop false exit then
      to sym-tlen

      p-pos to rem-start
      p-len p-pos - to rem-len

      wk-link-buf c@ sep? if
        ufs-root-ino to cur-ino
      else
        parent-ino to cur-ino
      then
      cur-ino wk-ino-buf read-inode 0= if false exit then

      sym-tlen rem-len + h# 1ff u> if
        h# 1ff sym-tlen - 0 max to rem-len
      then
      rem-len 0> if
        wk-path-buf rem-start + wk-path-buf sym-tlen + rem-len move
      then
      wk-link-buf wk-path-buf sym-tlen move
      sym-tlen rem-len + to p-len
      0 to p-pos
    then
  repeat
  true
;

\ -------------------------------------------------------------------------
\ Formatted `dir` timestamp & entry printing
\ -------------------------------------------------------------------------

: .dec2 ( n -- )
  base @ >r d# 10 base !
  dup d# 10 u< if h# 30 emit then
  <# u#s u#> type
  r> base !
;

: .dec-size ( n -- )
  base @ >r d# 10 base !
  <# u#s u#>
  dup d# 10 swap - 0 max spaces
  type space
  r> base !
;

: leap? ( yr -- flag )
  dup 4 mod 0= over d# 100 mod 0<> and swap d# 400 mod 0= or
;

: month-days ( m yr -- days )
  swap
  dup 2 = if drop leap? if d# 29 else d# 28 then exit then
  nip
  dup 4 = over 6 = or over 9 = or swap d# 11 = or if
    d# 30
  else
    d# 31
  then
;

0 value ts-s
0 value ts-m
0 value ts-h
0 value ts-d
0 value ts-yr
0 value ts-mo

: print-unix-time ( secs -- )
  d# 60 u/mod swap to ts-s
  d# 60 u/mod swap to ts-m
  d# 24 u/mod swap to ts-h
  to ts-d
  d# 1970 to ts-yr
  begin
    ts-yr leap? if d# 366 else d# 365 then
    dup ts-d u<=
  while
    ts-d swap - to ts-d
    ts-yr 1+ to ts-yr
  repeat
  drop
  1 to ts-mo
  begin
    ts-mo ts-yr month-days
    dup ts-d u<=
  while
    ts-d swap - to ts-d
    ts-mo 1+ to ts-mo
  repeat
  drop
  base @ >r d# 10 base !
  ts-yr <# u#s u#> type
  r> base !
  h# 2d emit ts-mo .dec2
  h# 2d emit ts-d 1+ .dec2 space
  ts-h .dec2 h# 3a emit ts-m .dec2 h# 3a emit ts-s .dec2 space
;

: alloc-walk ( -- ok? )
  v-fsize alloc-mem to wk-frag-buf
  v-fsize alloc-mem to v-ind-buf
  max-ino-sz alloc-mem to wk-ino-buf
  h# 200 alloc-mem to wk-dir-buf
  h# 200 alloc-mem to wk-path-buf
  h# 200 alloc-mem to wk-link-buf
  h# 100 alloc-mem to wk-comp-buf
  wk-frag-buf 0<> v-ind-buf 0<> and wk-ino-buf 0<> and wk-dir-buf 0<> and
  wk-path-buf 0<> and wk-link-buf 0<> and wk-comp-buf 0<> and
;

: free-walk ( -- )
  wk-frag-buf ?dup if v-fsize free-mem 0 to wk-frag-buf then
  v-ind-buf ?dup if v-fsize free-mem 0 to v-ind-buf then
  wk-ino-buf ?dup if max-ino-sz free-mem 0 to wk-ino-buf then
  wk-dir-buf ?dup if h# 200 free-mem 0 to wk-dir-buf then
  wk-path-buf ?dup if h# 200 free-mem 0 to wk-path-buf then
  wk-link-buf ?dup if h# 200 free-mem 0 to wk-link-buf then
  wk-comp-buf ?dup if h# 100 free-mem 0 to wk-comp-buf then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 / Sun OpenBoot filesystem package methods
\ -------------------------------------------------------------------------

external

\ Static probe: ( offs.lo offs.hi ih -- flag )
0 value pr-ih
0 value pr-seek-xt
0 value pr-read-xt
0 value pr-lo
0 value pr-hi
0 value pr-sb

: probe-at ( sboff -- ok? )
  dup 0 pr-lo pr-hi d+
  pr-seek-xt pr-ih call-package 0< if drop false exit then
  pr-sb ufs-sb-sz pr-read-xt pr-ih call-package ufs-sb-sz <> if
    drop false exit
  then
  pr-sb swap parse-ufs-sb
;

: probe ( offs.lo offs.hi ih -- flag )
  to pr-ih to pr-hi to pr-lo
  pr-ih ihandle>phandle " seek" rot find-method 0= if false exit then
  to pr-seek-xt
  pr-ih ihandle>phandle " read" rot find-method 0= if false exit then
  to pr-read-xt

  ufs-sb-sz alloc-mem to pr-sb
  pr-sb 0= if false exit then
  0 to sb-vol-buf

  h# 10000 probe-at
  dup 0= if drop h# 2000  probe-at then
  dup 0= if drop h# 40000 probe-at then
  dup 0= if drop 0        probe-at then

  pr-sb ufs-sb-sz free-mem 0 to pr-sb
;

: open ( -- flag )
  0 to file-ino  0 to file-size-lo  0 to file-size-hi
  0 to file-pos-lo  0 to file-pos-hi
  false to is-dir?
  0 to file-inode  0 to frag-buf  0 to ind-buf
  -1 to frag-cached-lo  -1 to frag-cached-hi
  0 to vol-name-buf  0 to vol-name-len
  0 to open-path-buf  0 to open-path-len

  my-parent dup 0= if drop false exit then
  init-io 0= if false exit then

  d# 32 alloc-mem dup to vol-name-buf to sb-vol-buf
  mount-ufs 0= if
    vol-name-buf ?dup if d# 32 free-mem 0 to vol-name-buf then
    0 to sb-vol-buf
    false exit
  then
  sb-vol-len to vol-name-len
  0 to sb-vol-buf

  save-inst-vol

  alloc-walk 0= if
    free-walk
    vol-name-buf ?dup if d# 32 free-mem 0 to vol-name-buf then
    false exit
  then

  my-args resolve-path 0= if
    free-walk
    vol-name-buf ?dup if d# 32 free-mem 0 to vol-name-buf then
    false exit
  then

  cur-ino to file-ino
  wk-ino-buf ino-size to file-size-hi to file-size-lo
  wk-ino-buf ino-mode s-ifmt and s-ifdir = to is-dir?

  max-ino-sz alloc-mem to file-inode
  file-inode 0= if
    free-walk
    vol-name-buf ?dup if d# 32 free-mem 0 to vol-name-buf then
    false exit
  then
  wk-ino-buf file-inode max-ino-sz move

  free-walk

  my-args dup 0> if
    dup 1+ alloc-mem to open-path-buf
    open-path-buf if
      dup to open-path-len
      open-path-buf swap move
      0 open-path-buf open-path-len + c!
    else
      2drop
    then
  else
    2drop
  then

  is-dir? 0= if
    fs-fsize alloc-mem to frag-buf
    fs-fsize alloc-mem to ind-buf
    frag-buf 0= ind-buf 0= or if
      frag-buf ?dup if fs-fsize free-mem 0 to frag-buf then
      ind-buf ?dup if fs-fsize free-mem 0 to ind-buf then
      file-inode max-ino-sz free-mem 0 to file-inode
      vol-name-buf ?dup if d# 32 free-mem 0 to vol-name-buf then
      open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf then
      false exit
    then
  then
  true
;

: close ( -- )
  frag-buf ?dup if fs-fsize free-mem 0 to frag-buf then
  ind-buf ?dup if fs-fsize free-mem 0 to ind-buf then
  file-inode ?dup if max-ino-sz free-mem 0 to file-inode then
  vol-name-buf ?dup if d# 32 free-mem 0 to vol-name-buf 0 to vol-name-len then
  open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf 0 to open-path-len then
;

\ ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  is-dir? if 2drop -1 exit then
  over -1 = over -1 = and if
    2drop file-size-lo to file-pos-lo file-size-hi to file-pos-hi 0 exit
  then
  2dup file-size-lo file-size-hi du> if
    2drop -1 exit
  then
  to file-pos-hi to file-pos-lo 0
;

: tell ( -- pos.lo pos.hi )
  is-dir? if -1 -1 exit then
  file-pos-lo file-pos-hi
;

: offset ( -- pos.lo pos.hi )
  tell
;

\ ( buf len -- actual )
0 value rd-dst
0 value rd-rem
0 value rd-got
0 value rd-lblk
0 value rd-boff
0 value rd-fidx
0 value rd-foff
0 value rd-cnt
0 value rd-flo
0 value rd-fhi

: read ( buf len -- actual )
  is-dir? if 2drop 0 exit then
  file-pos-lo file-pos-hi file-size-lo file-size-hi du>= if
    2drop 0 exit
  then

  file-size-lo file-size-hi file-pos-lo file-pos-hi d-
  0= if min else drop then
  to rd-rem to rd-dst
  0 to rd-got

  load-inst-vol

  begin rd-rem 0> while
    file-pos-lo file-pos-hi v-bsize d/u \ ( lblk boff )
    to rd-boff to rd-lblk
    rd-boff v-fsize u/mod               \ ( foff fidx )
    to rd-fidx to rd-foff
    v-fsize rd-foff - rd-rem min to rd-cnt

    file-inode rd-lblk map-block to rd-fhi to rd-flo
    rd-flo rd-fhi or 0= if
      rd-dst rd-cnt 0 fill
    else
      rd-flo rd-fhi rd-fidx 0 d+ to rd-fhi to rd-flo
      rd-flo frag-cached-lo <> rd-fhi frag-cached-hi <> or if
        rd-flo rd-fhi frag-buf read-frag 0= if
          rd-got exit
        then
        rd-flo to frag-cached-lo
        rd-fhi to frag-cached-hi
      then
      frag-buf rd-foff + rd-dst rd-cnt move
    then

    rd-dst rd-cnt + to rd-dst
    rd-got rd-cnt + to rd-got
    file-pos-lo file-pos-hi rd-cnt 0 d+ to file-pos-hi to file-pos-lo
    rd-rem rd-cnt - to rd-rem
  repeat
  rd-got
;

\ ( addr -- size )
: load ( addr -- size )
  is-dir? if drop 0 exit then
  0 to file-pos-lo  0 to file-pos-hi
  file-size-lo read
;

\ Static method: ( path-str path-len ih -- )
0 value dir-ent-ino
0 value dir-ent-buf

: dir ( path-str path-len ih -- )
  init-io 0= if 2drop exit then
  0 to sb-vol-buf
  mount-ufs 0= if 2drop exit then
  alloc-walk 0= if free-walk 2drop exit then

  resolve-path 0= if free-walk exit then
  wk-ino-buf ino-mode s-ifmt and s-ifdir <> if free-walk exit then

  max-ino-sz alloc-mem to dir-ent-buf
  dir-ent-buf 0= if free-walk exit then

  cr
  wk-ino-buf ino-size drop to sr-size
  0 to sr-pos
  begin sr-pos sr-size u< while
    sr-size sr-pos - h# 200 min
    wk-ino-buf sr-pos wk-dir-buf 3 pick read-inode-range 0= if
      drop sr-size to sr-pos
    else
      0 to sr-off
      begin sr-off 8 + over u<= while
        wk-dir-buf sr-off +
        dup 4 + ufs-w@ to sr-reclen
        sr-reclen 8 u< sr-off sr-reclen + 2 pick u> or if
          drop dup to sr-off
        else
          dup ufs-l@ dup to dir-ent-ino 0<> if
            dir-ent-ino dir-ent-buf read-inode if
              dir-ent-buf ino-size drop .dec-size
              dir-ent-buf ino-mtime print-unix-time
              dup 8 + over dirent-namlen type
              dir-ent-buf ino-mode s-ifmt and s-ifdir = if h# 5c emit then
              cr
            then
          then
          drop
          sr-off sr-reclen + to sr-off
        then
      repeat
      sr-pos + to sr-pos
    then
  repeat

  dir-ent-buf max-ino-sz free-mem 0 to dir-ent-buf
  free-walk
;

: block-size ( -- size )
  fs-fsize
;

: volume-name ( -- str len )
  vol-name-buf vol-name-len
;

: get-path ( -- str len )
  open-path-buf open-path-len
;

: get-fstype ( -- str len )
  fs-ufs2? if " UFS2" else " UFS1" then
;

headerless

" register-fs-package" $find if
  execute
else
  2drop
then

end0
