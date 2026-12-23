\
\ OpenBIOS unified ext2 / ext3 / ext4 (read-only) filesystem package
\ (IEEE 1275-1994 FCode)
\
\ Supports:
\   - ext2 / ext3 direct, single-, double-, and triple-indirect blocks
\   - ext4 read-only extent trees (EXT4_EXTENTS_FL, unwritten extents -> zeros)
\   - ext4 256-byte inodes and 64-bit block group descriptors (INCOMPAT_64BIT)
\   - 1 KiB .. 64 KiB block sizes, sparse holes, fast & slow symlinks
\   - Full IEEE 1275 methods: probe, open, close, read, seek, tell, offset,
\     load, dir, block-size, volume-name, get-path, get-fstype
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2008-2009 Laurent Vivier <Laurent@lvivier.info>
\   Copyright (C) 2010 Mark Cave-Ayland <mark.cave-ayland@siriusit.co.uk>
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" ext2-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

h# ef53  constant ext2-super-magic
h# f30a  constant ext4-extent-magic
h# 80000 constant ext4-extents-fl       \ i_flags: inode uses extent tree
h# 80    constant ext4-incompat-64bit   \ s_feature_incompat: 64-bit group desc

h# f000  constant s-ifmt
h# 4000  constant s-ifdir
h# 8000  constant s-ifreg
h# a000  constant s-iflnk

2        constant ext2-root-ino
h# 80    constant inode-buf-sz          \ 128 B covers all core inode fields

\ -------------------------------------------------------------------------
\ Per-instance open state (isolated across concurrent opens)
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value sb-blk-sz              \ 1024 << s_log_block_size
0 instance value sb-blk-shift           \ 10 + s_log_block_size
0 instance value sb-first-blk           \ s_first_data_block
0 instance value sb-ino-per-grp         \ s_inodes_per_group
0 instance value sb-ino-sz              \ s_inode_size (128 or 256+)
0 instance value sb-desc-sz             \ 32 or 64
0 instance value sb-ptrs-per-blk        \ sb-blk-sz / 4

0 instance value file-ino
0 instance value file-size-lo
0 instance value file-size-hi
0 instance value file-pos-lo
0 instance value file-pos-hi
0 instance value is-dir?

0 instance value file-inode             \ 128 B copy of open file's inode
0 instance value data-buf               \ sb-blk-sz cached file data block
-1 instance value data-blk-lo
-1 instance value data-blk-hi
0 instance value ind-buf                \ sb-blk-sz scratch for indirect/extent

0 instance value vol-name-buf
0 instance value vol-name-len
0 instance value open-path-buf
0 instance value open-path-len

\ -------------------------------------------------------------------------
\ Unaligned little-endian & 64-bit double helpers
\ -------------------------------------------------------------------------

: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
;

\ Convert (lo32 hi32) pair into native cell-width double (d.lo d.hi)
: u64>d ( lo32 hi32 -- d.lo d.hi )
  /n 8 = if
    d# 32 lshift or 0
  then
;

\ Unsigned double compare: true if d1 > d2
: du> ( lo1 hi1 lo2 hi2 -- flag )
  rot 2dup <> if
    u< nip nip
  else
    2drop u>
  then
;

\ Unsigned double compare: true if d1 >= d2
: du>= ( lo1 hi1 lo2 hi2 -- flag )
  rot 2dup <> if
    u< nip nip
  else
    2drop u>=
  then
;

\ Unsigned double * single -> double
: d*u ( d.lo d.hi u -- r.lo r.hi )
  tuck * >r um* r> +
;

\ Unsigned double / single -> quotient.lo (assumes quotient fits in 1 cell)
: d/u ( d.lo d.hi u -- q rem )
  um/mod swap
;

: sep? ( c -- flag )
  dup h# 2f = swap h# 5c = or           \ '/' or '\'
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
\ Active volume context (used by open, read, and static dir)
\ -------------------------------------------------------------------------

0 value v-ih
0 value v-seek-xt
0 value v-read-xt
0 value v-blk-sz
0 value v-blk-shift
0 value v-first-blk
0 value v-ino-per-grp
0 value v-ino-sz
0 value v-desc-sz
0 value v-ptrs-per-blk
0 value v-ind-buf                       \ sb-blk-sz buffer for block-map lookups

: load-inst-vol ( -- )
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  sb-blk-sz to v-blk-sz
  sb-blk-shift to v-blk-shift
  sb-first-blk to v-first-blk
  sb-ino-per-grp to v-ino-per-grp
  sb-ino-sz to v-ino-sz
  sb-desc-sz to v-desc-sz
  sb-ptrs-per-blk to v-ptrs-per-blk
  ind-buf to v-ind-buf
;

: save-inst-vol ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-blk-sz to sb-blk-sz
  v-blk-shift to sb-blk-shift
  v-first-blk to sb-first-blk
  v-ino-per-grp to sb-ino-per-grp
  v-ino-sz to sb-ino-sz
  v-desc-sz to sb-desc-sz
  v-ptrs-per-blk to sb-ptrs-per-blk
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

\ Read len bytes at partition-relative byte offset (pos.lo pos.hi) into buf
: read-bytes ( buf len pos.lo pos.hi -- ok? )
  v-seek-xt v-ih call-package 0< if
    2drop false exit
  then
  dup >r
  v-read-xt v-ih call-package
  r> =
;

\ Read one filesystem block (blk.lo blk.hi) into buf
: read-fs-blk ( blk.lo blk.hi buf -- ok? )
  -rot v-blk-sz d*u                     \ ( buf pos.lo pos.hi )
  v-blk-sz -rot read-bytes
;

\ -------------------------------------------------------------------------
\ Superblock mount
\ -------------------------------------------------------------------------

0 value sb-vol-buf                      \ 16 B temporary copy of s_volume_name
0 value sb-vol-len

: mount-ext2 ( -- ok? )
  0 to sb-vol-len
  h# 400 alloc-mem dup 0= if exit then  \ ( sb )

  dup h# 400 h# 400 0 read-bytes 0= if
    h# 400 free-mem false exit
  then

  \ Check magic 0xEF53 at +0x38
  dup h# 38 + get-le16 ext2-super-magic <> if
    h# 400 free-mem false exit
  then

  \ Block size = 1024 << s_log_block_size (allow 1 KiB .. 64 KiB)
  dup h# 18 + get-le32
  dup 6 u> if drop h# 400 free-mem false exit then
  d# 10 + dup to v-blk-shift
  1 swap lshift dup to v-blk-sz
  2 rshift to v-ptrs-per-blk

  dup h# 14 + get-le32 to v-first-blk
  dup h# 28 + get-le32 dup 0= if
    drop h# 400 free-mem false exit
  then
  to v-ino-per-grp

  \ Revision 0 -> fixed 128-byte inodes; rev >= 1 -> s_inode_size at +0x58
  dup h# 4c + get-le32 0= if
    h# 80
  else
    dup h# 58 + get-le16 dup h# 80 u< if drop h# 80 then
  then
  to v-ino-sz

  \ Group descriptor size: 64B if INCOMPAT_64BIT (+0x60) & s_desc_size (+0xfe) >= 64
  h# 20 to v-desc-sz
  dup h# 60 + get-le32 ext4-incompat-64bit and if
    dup h# fe + get-le16 dup h# 40 u>= if
      to v-desc-sz
    else
      drop
    then
  then

  \ Copy NUL-terminated volume label (16 bytes at +0x78) if buffer provided
  sb-vol-buf if
    dup h# 78 + sb-vol-buf d# 16 move
    0 to sb-vol-len
    begin
      sb-vol-len d# 16 u< dup if
        drop sb-vol-buf sb-vol-len + c@ 0<>
      then
    while
      sb-vol-len 1+ to sb-vol-len
    repeat
  then

  h# 400 free-mem
  true
;

\ -------------------------------------------------------------------------
\ Inode loading (supports 32B & 64B block group descriptors, 128B & 256B inodes)
\ -------------------------------------------------------------------------

0 value gi-grp
0 value gi-idx
0 value gi-gd-lo
0 value gi-gd-hi
0 value gi-itbl-lo
0 value gi-itbl-hi

: read-inode ( ino buf -- ok? )
  over 0= if 2drop false exit then
  swap 1- v-ino-per-grp u/mod           \ ( buf idx grp )
  to gi-grp to gi-idx

  \ Read block group descriptor
  gi-grp v-desc-sz um*                  \ ( buf off.lo off.hi )
  v-first-blk 1+ 0 v-blk-sz d*u d+      \ ( buf gd-byte.lo gd-byte.hi )
  to gi-gd-hi to gi-gd-lo

  v-desc-sz alloc-mem dup 0= if 2drop false exit then
  dup v-desc-sz gi-gd-lo gi-gd-hi read-bytes 0= if
    v-desc-sz free-mem drop false exit
  then

  \ bg_inode_table_lo (+8), and bg_inode_table_hi (+0x28) when desc_size >= 64
  dup 8 + get-le32
  over v-desc-sz h# 40 u>= if
    h# 28 + get-le32
  else
    drop 0
  then
  u64>d to gi-itbl-hi to gi-itbl-lo
  v-desc-sz free-mem

  \ Compute byte offset = itable_blk * blk_sz + idx * inode_sz
  gi-itbl-lo gi-itbl-hi v-blk-sz d*u
  gi-idx v-ino-sz um* d+                \ ( buf pos.lo pos.hi )
  inode-buf-sz -rot read-bytes
;

\ Extract 64-bit file size from inode (i_size_lo @ +4, i_size_high @ +0x6c for REG)
: inode-size ( ino-buf -- size.lo size.hi )
  dup 4 + get-le32
  over get-le16 s-ifmt and s-ifreg = if
    swap h# 6c + get-le32
  else
    nip 0
  then
  u64>d
;

\ -------------------------------------------------------------------------
\ Logical -> Physical block mapping (ext2/3 indirect + ext4 extent tree)
\ -------------------------------------------------------------------------

0 value bm-lblk
0 value bm-ptr
0 value bm-cnt
0 value bm-i
0 value bm-depth
0 value bm-ee-blk
0 value bm-ee-len
0 value bm-p-lo
0 value bm-p-hi
0 value bm-found

\ Walk ext4 extent tree rooted at inode+0x28 -> physical block (0 0 = hole)
: map-ext4-extent ( ino-buf lblock -- phys.lo phys.hi )
  to bm-lblk
  h# 28 + to bm-ptr
  0 to bm-depth

  begin
    bm-ptr get-le16 ext4-extent-magic <> if 0 0 exit then
    bm-ptr 2+ get-le16 to bm-cnt
    bm-cnt 0= if 0 0 exit then

    bm-ptr 6 + get-le16                 \ eh_depth
    dup 0= if
      \ Leaf node: scan ext4_extent entries (12 bytes each at +12)
      drop
      0 to bm-i
      begin bm-i bm-cnt u< while
        bm-ptr d# 12 + bm-i d# 12 * +   \ ( ee )
        dup get-le32 to bm-ee-blk
        dup 4 + get-le16 to bm-ee-len
        \ Length > 0x8000 indicates an unwritten/uninitialized extent (zeros)
        bm-ee-len h# 8000 u> if
          bm-ee-len h# 8000 -
        else
          bm-ee-len
        then
        bm-lblk bm-ee-blk u>= swap bm-ee-blk + bm-lblk swap u< and if
          bm-ee-len h# 8000 u> if
            drop 0 0 exit               \ unwritten extent -> zero-filled hole
          then
          dup 8 + get-le32 swap 6 + get-le16 u64>d
          bm-lblk bm-ee-blk - 0 d+
          exit
        then
        drop
        bm-i 1+ to bm-i
      repeat
      0 0 exit
    then

    \ Internal index node (eh_depth > 0): find last ei_block <= lblock
    drop
    bm-depth 8 u>= if 0 0 exit then
    bm-depth 1+ to bm-depth

    false to bm-found
    0 to bm-i
    begin bm-i bm-cnt u< while
      bm-ptr d# 12 + bm-i d# 12 * +     \ ( ei )
      dup get-le32 bm-lblk u<= if
        dup 4 + get-le32 swap 8 + get-le16 u64>d
        to bm-p-hi to bm-p-lo
        true to bm-found
        bm-i 1+ to bm-i
      else
        drop
        bm-cnt to bm-i                  \ sorted ascending: stop scanning
      then
    repeat

    bm-found 0= if 0 0 exit then
    bm-p-lo bm-p-hi v-ind-buf read-fs-blk 0= if 0 0 exit then
    v-ind-buf to bm-ptr
  again
;

\ Dereference one level of 32-bit indirect block table
: ind-step ( tbl-blk idx -- next-blk )
  over 0= if 2drop 0 exit then
  swap 0 v-ind-buf read-fs-blk 0= if drop 0 exit then
  2 lshift v-ind-buf + get-le32
;

\ Classic ext2/ext3 direct + single/double/triple indirect block map
0 value ex-p
0 value ex-p2

: map-ext2-indirect ( ino-buf lblock -- phys.lo phys.hi )
  \ Direct blocks 0..11
  dup d# 12 u< if
    2 lshift swap h# 28 + + get-le32 0 exit
  then
  d# 12 -
  v-ptrs-per-blk to ex-p

  \ Single indirect (i_block[12] at +0x58)
  dup ex-p u< if
    swap h# 58 + get-le32 swap ind-step 0 exit
  then
  ex-p -

  \ Double indirect (i_block[13] at +0x5c)
  ex-p ex-p * to ex-p2
  dup ex-p2 u< if
    ex-p u/mod                          \ ( ino-buf rem idx1 )
    rot h# 5c + get-le32 swap ind-step  \ ( rem blk2 )
    swap ind-step 0 exit
  then
  ex-p2 -

  \ Triple indirect (i_block[14] at +0x60)
  ex-p2 u/mod                           \ ( ino-buf rem2 idx1 )
  rot h# 60 + get-le32 swap ind-step    \ ( rem2 blk2 )
  swap ex-p u/mod                       \ ( blk2 idx3 idx2 )
  rot swap ind-step                     \ ( idx3 blk3 )
  swap ind-step 0
;

\ Dispatch block mapping for an inode (ext4 extent tree vs ext2 indirect)
: map-block ( ino-buf lblock -- phys.lo phys.hi )
  over h# 20 + get-le32 ext4-extents-fl and if
    map-ext4-extent
  else
    map-ext2-indirect
  then
;

\ Read one logical block of an inode into buf (zeroes sparse holes)
: read-inode-blk ( ino-buf lblock buf -- ok? )
  -rot map-block                        \ ( buf phys.lo phys.hi )
  2dup or 0= if
    2drop v-blk-sz 0 fill true exit     \ sparse hole -> zeroes
  then
  rot read-fs-blk
;

\ -------------------------------------------------------------------------
\ Path lookup & symlink resolution (uses temporary walk buffers)
\ -------------------------------------------------------------------------

0 value wk-dir-buf                      \ v-blk-sz: directory block
0 value wk-ino-buf                      \ 128 B: current inode
0 value wk-path-buf                     \ 512 B: active path copy
0 value wk-link-buf                     \ 512 B: symlink target
0 value wk-comp-buf                     \ 256 B: current component

0 value cur-ino
0 value parent-ino
0 value sr-comp-len
0 value sr-blk
0 value sr-nblks
0 value sr-off
0 value sr-found-ino
0 value sr-reclen

\ Search directory inode (in wk-ino-buf) for component in wk-comp-buf
: search-ext2-dir ( -- ino|0 )
  wk-ino-buf inode-size drop            \ dir size fits in 32 bits
  v-blk-sz 1- + v-blk-shift rshift to sr-nblks
  0 to sr-blk
  0 to sr-found-ino

  begin sr-blk sr-nblks u< sr-found-ino 0= and while
    wk-ino-buf sr-blk wk-dir-buf read-inode-blk 0= if 0 exit then
    0 to sr-off
    begin sr-off 8 + v-blk-sz u<= sr-found-ino 0= and while
      wk-dir-buf sr-off +               \ ( de )
      dup 4 + get-le16 to sr-reclen
      sr-reclen 8 u< sr-off sr-reclen + v-blk-sz u> or if
        drop v-blk-sz to sr-off
      else
        dup get-le32                    \ ( de ino )
        ?dup if
          over 6 + c@                   \ ( de ino name-len )
          rot 8 + swap                  \ ( ino name-ptr name-len )
          wk-comp-buf sr-comp-len str=? if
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
    sr-blk 1+ to sr-blk
  repeat
  sr-found-ino
;

\ Read symlink target from wk-ino-buf into wk-link-buf -> target len
0 value sl-len

: read-symlink-target ( -- len )
  wk-ino-buf 4 + get-le32 h# 1ff min to sl-len
  sl-len 0= if 0 exit then

  \ Fast symlink: stored inline in i_block[0..14] (i_blocks == 0 and len <= 60)
  wk-ino-buf h# 1c + get-le32 0=
  wk-ino-buf h# 20 + get-le32 ext4-extents-fl and 0= and
  sl-len d# 60 u<= and if
    wk-ino-buf h# 28 + wk-link-buf sl-len move
    sl-len exit
  then

  \ Slow symlink: read first logical block
  wk-ino-buf 0 wk-dir-buf read-inode-blk 0= if 0 exit then
  wk-dir-buf wk-link-buf sl-len v-blk-sz min move
  sl-len v-blk-sz min
;

0 value p-pos
0 value p-len
0 value sym-depth
0 value sym-tlen
0 value rem-start
0 value rem-len

\ Resolve path (addr len) starting at root inode 2; result inode left in wk-ino-buf
: resolve-path ( addr len -- ok? )
  \ Strip optional leading ','
  dup 0> if
    over c@ h# 2c = if 1- swap 1+ swap then
  then

  h# 1ff min to p-len
  wk-path-buf p-len move
  0 to p-pos
  0 to sym-depth

  ext2-root-ino to cur-ino
  ext2-root-ino to parent-ino
  cur-ino wk-ino-buf read-inode 0= if false exit then

  begin
    \ Skip leading '/' or '\'
    begin
      p-pos p-len u< if
        wk-path-buf p-pos + c@ sep?
      else
        false
      then
    while
      p-pos 1+ to p-pos
    repeat

    p-pos p-len u<
  while
    \ Current inode must be a directory
    wk-ino-buf get-le16 s-ifmt and s-ifdir <> if false exit then

    \ Extract next path component
    0 to sr-comp-len
    begin
      p-pos p-len u< if
        wk-path-buf p-pos + c@ sep? 0=
      else
        false
      then
    while
      sr-comp-len h# ff u< if
        wk-path-buf p-pos + c@
        wk-comp-buf sr-comp-len + c!
        sr-comp-len 1+ to sr-comp-len
      then
      p-pos 1+ to p-pos
    repeat

    cur-ino to parent-ino
    search-ext2-dir dup 0= if drop false exit then
    to cur-ino
    cur-ino wk-ino-buf read-inode 0= if false exit then

    \ Follow symbolic links transparently (capped at depth 8)
    wk-ino-buf get-le16 s-ifmt and s-iflnk = if
      sym-depth 8 u>= if false exit then
      sym-depth 1+ to sym-depth
      read-symlink-target dup 0= if drop false exit then
      to sym-tlen

      p-pos to rem-start
      p-len p-pos - to rem-len

      wk-link-buf c@ sep? if
        ext2-root-ino to cur-ino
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

\ -------------------------------------------------------------------------
\ Walk scratch allocator / cleanup (shared by open and dir)
\ -------------------------------------------------------------------------

: alloc-walk ( -- ok? )
  v-blk-sz alloc-mem to wk-dir-buf
  v-blk-sz alloc-mem to v-ind-buf
  inode-buf-sz alloc-mem to wk-ino-buf
  h# 200 alloc-mem to wk-path-buf
  h# 200 alloc-mem to wk-link-buf
  h# 100 alloc-mem to wk-comp-buf
  wk-dir-buf 0<> v-ind-buf 0<> and wk-ino-buf 0<> and
  wk-path-buf 0<> and wk-link-buf 0<> and wk-comp-buf 0<> and
;

: free-walk ( -- )
  wk-dir-buf ?dup if v-blk-sz free-mem 0 to wk-dir-buf then
  v-ind-buf ?dup if v-blk-sz free-mem 0 to v-ind-buf then
  wk-ino-buf ?dup if inode-buf-sz free-mem 0 to wk-ino-buf then
  wk-path-buf ?dup if h# 200 free-mem 0 to wk-path-buf then
  wk-link-buf ?dup if h# 200 free-mem 0 to wk-link-buf then
  wk-comp-buf ?dup if h# 100 free-mem 0 to wk-comp-buf then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 filesystem package methods
\ -------------------------------------------------------------------------

external

\ Static probe: ( offs.lo offs.hi ih -- flag )
0 value pr-ih
0 value pr-seek-xt
0 value pr-read-xt
0 value pr-buf

: probe ( offs.lo offs.hi ih -- flag )
  to pr-ih
  pr-ih ihandle>phandle " seek" rot find-method 0= if 2drop false exit then
  to pr-seek-xt
  pr-ih ihandle>phandle " read" rot find-method 0= if 2drop false exit then
  to pr-read-xt

  \ Superblock is at byte offset 1024 (h# 400); magic 0xEF53 is at +0x38
  h# 400 0 d+
  pr-seek-xt pr-ih call-package 0< if false exit then

  h# 40 alloc-mem to pr-buf
  pr-buf 0= if false exit then
  pr-buf h# 40 pr-read-xt pr-ih call-package h# 40 = if
    pr-buf h# 38 + get-le16 ext2-super-magic =
  else
    false
  then
  pr-buf h# 40 free-mem
;

: open ( -- flag )
  0 to file-ino  0 to file-size-lo  0 to file-size-hi
  0 to file-pos-lo  0 to file-pos-hi
  false to is-dir?
  0 to file-inode  0 to data-buf  0 to ind-buf
  -1 to data-blk-lo  -1 to data-blk-hi
  0 to vol-name-buf  0 to vol-name-len
  0 to open-path-buf  0 to open-path-len

  my-parent dup 0= if drop false exit then
  init-io 0= if false exit then

  d# 16 alloc-mem dup to vol-name-buf to sb-vol-buf
  mount-ext2 0= if
    vol-name-buf ?dup if d# 16 free-mem 0 to vol-name-buf then
    0 to sb-vol-buf
    false exit
  then
  sb-vol-len to vol-name-len
  0 to sb-vol-buf

  save-inst-vol

  alloc-walk 0= if
    free-walk
    vol-name-buf ?dup if d# 16 free-mem 0 to vol-name-buf then
    false exit
  then

  my-args resolve-path 0= if
    free-walk
    vol-name-buf ?dup if d# 16 free-mem 0 to vol-name-buf then
    false exit
  then

  cur-ino to file-ino
  wk-ino-buf inode-size to file-size-hi to file-size-lo
  wk-ino-buf get-le16 s-ifmt and s-ifdir = to is-dir?

  \ Copy resolved inode into per-instance storage
  inode-buf-sz alloc-mem to file-inode
  file-inode 0= if
    free-walk
    vol-name-buf ?dup if d# 16 free-mem 0 to vol-name-buf then
    false exit
  then
  wk-ino-buf file-inode inode-buf-sz move

  free-walk

  \ Save opened path for get-path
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

  \ Allocate per-instance data block cache and indirect/extent buffer for files
  is-dir? 0= if
    sb-blk-sz alloc-mem to data-buf
    sb-blk-sz alloc-mem to ind-buf
    data-buf 0= ind-buf 0= or if
      data-buf ?dup if sb-blk-sz free-mem 0 to data-buf then
      ind-buf ?dup if sb-blk-sz free-mem 0 to ind-buf then
      file-inode inode-buf-sz free-mem 0 to file-inode
      vol-name-buf ?dup if d# 16 free-mem 0 to vol-name-buf then
      open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf then
      false exit
    then
  then
  true
;

: close ( -- )
  data-buf ?dup if sb-blk-sz free-mem 0 to data-buf then
  ind-buf ?dup if sb-blk-sz free-mem 0 to ind-buf then
  file-inode ?dup if inode-buf-sz free-mem 0 to file-inode then
  vol-name-buf ?dup if d# 16 free-mem 0 to vol-name-buf 0 to vol-name-len then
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
0 value rd-off
0 value rd-cnt
0 value rd-plo
0 value rd-phi

: read ( buf len -- actual )
  is-dir? if 2drop 0 exit then
  file-pos-lo file-pos-hi file-size-lo file-size-hi du>= if
    2drop 0 exit
  then

  \ Clamp requested length to remaining bytes in file
  file-size-lo file-size-hi file-pos-lo file-pos-hi d-
  0= if                                 \ remaining fits in 1 cell
    min
  else
    drop                                \ > 4 GiB remaining: keep len
  then
  to rd-rem to rd-dst
  0 to rd-got

  load-inst-vol

  begin rd-rem 0> while
    file-pos-lo file-pos-hi v-blk-sz d/u \ ( lblk off )
    to rd-off to rd-lblk

    file-inode rd-lblk map-block to rd-phi to rd-plo
    v-blk-sz rd-off - rd-rem min to rd-cnt

    rd-plo rd-phi or 0= if
      \ Sparse hole or unwritten ext4 extent -> zeroes
      rd-dst rd-cnt 0 fill
    else
      \ Cache physical block in per-instance data-buf
      rd-plo data-blk-lo <> rd-phi data-blk-hi <> or if
        rd-plo rd-phi data-buf read-fs-blk 0= if
          rd-got exit
        then
        rd-plo to data-blk-lo
        rd-phi to data-blk-hi
      then
      data-buf rd-off + rd-dst rd-cnt move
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
  mount-ext2 0= if 2drop exit then

  alloc-walk 0= if
    free-walk 2drop exit
  then

  resolve-path 0= if
    free-walk exit
  then
  wk-ino-buf get-le16 s-ifmt and s-ifdir <> if
    free-walk exit
  then

  inode-buf-sz alloc-mem to dir-ent-buf
  dir-ent-buf 0= if free-walk exit then

  cr
  wk-ino-buf inode-size drop
  v-blk-sz 1- + v-blk-shift rshift to sr-nblks
  0 to sr-blk

  begin sr-blk sr-nblks u< while
    wk-ino-buf sr-blk wk-dir-buf read-inode-blk 0= if
      sr-nblks to sr-blk
    else
      0 to sr-off
      begin sr-off 8 + v-blk-sz u<= while
        wk-dir-buf sr-off +             \ ( de )
        dup 4 + get-le16 to sr-reclen
        sr-reclen 8 u< sr-off sr-reclen + v-blk-sz u> or if
          drop v-blk-sz to sr-off
        else
          dup get-le32 dup to dir-ent-ino
          0<> if
            dir-ent-ino dir-ent-buf read-inode if
              dir-ent-buf 4 + get-le32 .dec-size
              dir-ent-buf h# 10 + get-le32 print-unix-time
              dup 8 + over 6 + c@ type
              dir-ent-buf get-le16 s-ifmt and
              dup s-ifdir = if
                drop h# 5c emit
              else
                s-iflnk = if
                  dir-ent-buf h# 1c + get-le32 0=
                  dir-ent-buf 4 + get-le32 d# 60 u<= and if
                    ."  -> "
                    dir-ent-buf h# 28 + dir-ent-buf 4 + get-le32 type
                  then
                then
              then
              cr
            then
          then
          drop
          sr-off sr-reclen + to sr-off
        then
      repeat
      sr-blk 1+ to sr-blk
    then
  repeat

  dir-ent-buf inode-buf-sz free-mem 0 to dir-ent-buf
  free-walk
;

: block-size ( -- size )
  sb-blk-sz
;

: volume-name ( -- str len )
  vol-name-buf vol-name-len
;

: get-path ( -- str len )
  open-path-buf open-path-len
;

: get-fstype ( -- str len )
  " ext2"
;

headerless

" register-fs-package" $find if
  execute
else
  2drop
then

end0
