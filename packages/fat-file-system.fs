\
\ OpenBIOS FAT12 / FAT16 / FAT32 + VFAT Long Filenames filesystem package
\ (IEEE 1275-1994 FCode)
\
\ Implements Microsoft fatgen103 BPB parsing, FAT12/16/32 cluster-chain
\ traversal, VFAT LFN assembly with 8.3 checksum validation, case-insensitive
\ LFN and 8.3 matching, and full IEEE 1275 package methods.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2000, 2001 Free Software Foundation, Inc.
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" fat-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

h# 08 constant attr-volid
h# 10 constant attr-dir
h# 0f constant attr-lfn
h# 3f constant attr-lfn-mask

h# 400 constant fat-cache-sz            \ 1 KiB (2 sectors, handles FAT12 straddle)
h# 120 constant lfn-buf-sz              \ 288 B (20 LFN slots * 13 = 260 + NUL)

\ -------------------------------------------------------------------------
\ Per-instance open state (isolated across concurrent opens)
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value fs-bps                 \ bytes per sector (512..4096)
0 instance value fs-spc                 \ sectors per cluster (1..128)
0 instance value fs-bpc                 \ bytes per cluster (bps * spc)
0 instance value fs-fat-bits            \ 12, 16, or 32
0 instance value fs-eof-mark            \ 0x0ff8, 0xfff8, or 0x0ffffff8
0 instance value fs-fat-sec             \ active FAT starting sector
0 instance value fs-root-sec            \ FAT12/16 root dir starting sector
0 instance value fs-root-ents           \ FAT12/16 root dir entry count
0 instance value fs-root-clus           \ FAT32 root dir first cluster
0 instance value fs-data-sec            \ cluster 2 starting sector

0 instance value file-clus              \ first cluster of open file/dir
0 instance value file-size              \ byte size (32-bit unsigned)
0 instance value file-pos               \ current read offset
0 instance value is-dir?
0 instance value file-attr
0 instance value file-date
0 instance value file-time
0 instance value file-dir               \ first cluster of its directory
-1 instance value file-off              \ offset of its entry there, -1 for the root
0 instance value file-nlfn              \ entries of its long name

\ Per-instance O(1) sequential cluster cursor
0 instance value cur-cidx               \ logical cluster index cached
0 instance value cur-clus               \ physical cluster at cur-cidx

0 instance value sec-buf                \ fs-bps sector cache
-1 instance value sec-cached-lo
-1 instance value sec-cached-hi
0 instance value fat-buf                \ 1 KiB FAT table cache
-1 instance value fat-cached-off
0 instance value inst-gen

0 instance value vol-name-buf           \ 11 B volume label
0 instance value vol-name-len
0 instance value open-path-buf
0 instance value open-path-len

\ -------------------------------------------------------------------------
\ Little-endian, double math, and string helpers
\ -------------------------------------------------------------------------

: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
;

: d*u ( d.lo d.hi u -- r.lo r.hi )
  tuck * >r um* r> +
;

: pow2? ( u -- flag )
  dup 0> swap dup 1- and 0= and
;

: to-lower ( c -- c' )
  dup h# 41 h# 5a between if h# 20 or then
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

: str-ci=? ( a1 l1 a2 l2 -- flag )
  rot over <> if drop 2drop false exit then
  to cmp-rem
  begin cmp-rem 0> while
    over c@ to-lower over c@ to-lower <> if 2drop false exit then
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
0 value v-bps
0 value v-spc
0 value v-bpc
0 value v-fat-bits
0 value v-eof-mark
0 value v-fat-sec
0 value v-root-sec
0 value v-root-ents
0 value v-root-clus
0 value v-data-sec
0 value v-fat-buf
-1 value v-fat-off                      \ cached byte offset inside FAT (-1=none)

0 value fat-gen                         \ changes with every write to a volume

: load-inst-vol ( -- )
  inst-gen fat-gen <> if
    \ Another instance may have changed what is in our buffers
    -1 to sec-cached-lo  -1 to sec-cached-hi
    -1 to fat-cached-off
    fat-gen to inst-gen
  then
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  fs-bps to v-bps
  fs-spc to v-spc
  fs-bpc to v-bpc
  fs-fat-bits to v-fat-bits
  fs-eof-mark to v-eof-mark
  fs-fat-sec to v-fat-sec
  fs-root-sec to v-root-sec
  fs-root-ents to v-root-ents
  fs-root-clus to v-root-clus
  fs-data-sec to v-data-sec
  fat-buf to v-fat-buf
  fat-cached-off to v-fat-off
;

: save-inst-vol ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-bps to fs-bps
  v-spc to fs-spc
  v-bpc to fs-bpc
  v-fat-bits to fs-fat-bits
  v-eof-mark to fs-eof-mark
  v-fat-sec to fs-fat-sec
  v-root-sec to fs-root-sec
  v-root-ents to fs-root-ents
  v-root-clus to fs-root-clus
  v-data-sec to fs-data-sec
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

\ Read one volume sector (sec.lo sec.hi) into buf
: read-vol-sec ( sec.lo sec.hi buf -- ok? )
  -rot v-bps d*u
  v-bps -rot read-bytes
;

\ -------------------------------------------------------------------------
\ BPB validation & mount (Microsoft fatgen103)
\ -------------------------------------------------------------------------

0 value bpb-rsvd
0 value bpb-nfats
0 value bpb-fatsz16
0 value bpb-fatsz
0 value bpb-totsec
0 value bpb-rdir-secs
0 value bpb-nclus
true value bpb-mirror?                  \ write to all FATs
0 value bpb-fsinfo                      \ FAT32 sector with the free count, or 0
0 value bpb-vol-buf                     \ optional 11B buffer for label copy
0 value bpb-vol-len

\ Validate a 512-byte FAT BPB buffer and populate v-* globals
: parse-bpb ( bpb -- ok? )
  0 to bpb-vol-len
  true to bpb-mirror?
  0 to bpb-fsinfo

  \ Reject exFAT ("EXFAT   ") and NTFS ("NTFS    ") boot sectors
  dup 3 + 8 " EXFAT   " str=? if drop false exit then
  dup 3 + 8 " NTFS    " str=? if drop false exit then

  \ Validate x86 jump instruction: 0xEB xx 0x90 or 0xE9
  dup c@ dup h# eb = if
    drop dup 2+ c@ h# 90 <> if drop false exit then
  else
    h# e9 <> if drop false exit then
  then

  \ Bytes per sector: 512, 1024, 2048, or 4096
  dup h# 0b + get-le16
  dup h# 200 h# 1000 between over pow2? and 0= if
    drop drop false exit
  then
  to v-bps

  \ Sectors per cluster: power of 2 in 1..128
  dup h# 0d + c@
  dup 1 h# 80 between over pow2? and 0= if
    drop drop false exit
  then
  to v-spc
  v-bps v-spc * to v-bpc

  \ Reserved sectors (> 0) and number of FATs (1..4)
  dup h# 0e + get-le16 dup 0= if 2drop false exit then
  to bpb-rsvd
  dup h# 10 + c@ dup 1 4 between 0= if 2drop false exit then
  to bpb-nfats

  \ Media descriptor byte must be 0xF0 or 0xF8..0xFF
  dup h# 15 + c@
  dup h# f0 <> swap h# f8 u< and if drop false exit then

  \ Root entry count, total sectors, FAT size
  dup h# 11 + get-le16 to v-root-ents
  dup h# 13 + get-le16 dup 0= if
    drop dup h# 20 + get-le32
  then
  dup 0= if 2drop false exit then
  to bpb-totsec

  dup h# 16 + get-le16 dup to bpb-fatsz16
  dup 0= if
    drop dup h# 24 + get-le32
  then
  dup 0= if 2drop false exit then
  to bpb-fatsz

  \ Compute root dir sectors, data start sector, and cluster count
  v-root-ents 5 lshift v-bps 1- + v-bps / to bpb-rdir-secs
  bpb-rsvd to v-fat-sec
  bpb-rsvd bpb-nfats bpb-fatsz * + dup to v-root-sec
  bpb-rdir-secs + to v-data-sec

  bpb-totsec v-data-sec u<= if drop false exit then
  bpb-totsec v-data-sec - v-spc / to bpb-nclus

  \ Microsoft fatgen103 FAT type rule (strictly by cluster count)
  bpb-nclus d# 4085 u< if
    bpb-fatsz16 0= if drop false exit then
    d# 12 to v-fat-bits
    h# 0ff8 to v-eof-mark
    0 to v-root-clus
  else
    bpb-nclus d# 65525 u< if
      bpb-fatsz16 0= if drop false exit then
      d# 16 to v-fat-bits
      h# fff8 to v-eof-mark
      0 to v-root-clus
    else
      bpb-fatsz16 0<> v-root-ents 0<> or if drop false exit then
      d# 32 to v-fat-bits
      h# 0fff h# fff8 swap wljoin to v-eof-mark
      \ FAT32 active FAT when mirroring disabled (extFlags bit 7)
      dup h# 28 + get-le16 dup h# 80 and if
        h# 0f and dup bpb-nfats u>= if 2drop false exit then
        bpb-fatsz * v-fat-sec + to v-fat-sec
        false to bpb-mirror?
      else
        drop
      then
      dup h# 2c + get-le32 dup 2 u< if 2drop false exit then
      to v-root-clus
      dup h# 30 + get-le16 dup h# ffff = if drop 0 then to bpb-fsinfo
    then
  then

  \ Copy 11-byte BPB volume label if requested
  bpb-vol-buf if
    v-fat-bits d# 32 = if
      dup h# 42 + c@ h# 29 = if dup h# 47 + else 0 then
    else
      dup h# 26 + c@ h# 29 = if dup h# 2b + else 0 then
    then
    ?dup if
      bpb-vol-buf d# 11 move
      d# 11 to bpb-vol-len
      begin
        bpb-vol-len 0> dup if
          drop bpb-vol-buf bpb-vol-len 1- + c@ h# 20 =
        then
      while
        bpb-vol-len 1- to bpb-vol-len
      repeat
    then
  then

  drop true
;

: mount-fat ( -- ok? )
  h# 200 alloc-mem dup 0= if exit then
  dup h# 200 0 0 read-bytes 0= if
    h# 200 free-mem false exit
  then
  dup parse-bpb
  swap h# 200 free-mem
;

\ -------------------------------------------------------------------------
\ FAT table lookup (FAT12 / FAT16 / FAT32 with 1 KiB sliding cache)
\ -------------------------------------------------------------------------

0 value fc-byte
0 value fc-win
0 value fc-in

\ Changes to the FAT are collected in the window. fat-write.fs sets the word
\ that writes them back.
0 value fat-dirty-end                   \ end of the changes, 0 = none
0 value fat-flush-xt

: fat-ensure ( byte-off -- ptr|0 )
  \ Align cache window to 512-byte boundary; 1 KiB window guarantees >= 512B ahead
  dup h# 1ff invert and to fc-win
  dup fc-win - to fc-in
  drop

  fc-win v-fat-off <> if
    fat-dirty-end if fat-flush-xt execute then
    -1 to v-fat-off
    v-fat-sec 0 v-bps d*u fc-win 0 d+   \ ( pos.lo pos.hi )
    v-fat-buf fat-cache-sz 2swap read-bytes 0= if
      \ Fallback to 512B read at end of tiny FAT12 floppies
      v-fat-sec 0 v-bps d*u fc-win 0 d+
      v-fat-buf h# 200 2swap read-bytes 0= if
        0 exit
      then
    then
    fc-win to v-fat-off
  then
  v-fat-buf fc-in +
;

\ Read an entry of the FAT. Returns 1, which is no valid entry, on errors
: fat@ ( clus -- value )
  v-fat-bits d# 12 = if
    dup dup 1 rshift + fat-ensure dup 0= if 2drop 1 exit then
    get-le16 swap 1 and if 4 rshift else h# 0fff and then
  else
    v-fat-bits d# 16 = if
      1 lshift fat-ensure dup 0= if drop 1 exit then
      get-le16
    else
      2 lshift fat-ensure dup 0= if drop 1 exit then
      get-le32 h# ffff h# 0fff wljoin and
    then
  then
;

\ Return next cluster in FAT chain, or 0 on EOF / error
: next-cluster ( clus -- next|0 )
  dup 2 u< if drop 0 exit then
  fat@
  dup 2 u< over v-eof-mark u>= or if drop 0 then
;

\ Convert cluster number (>= 2) + sector-in-cluster -> volume sector (sec.lo sec.hi)
: clus>sec ( clus sec-in-clus -- sec.lo sec.hi )
  swap 2 - v-spc um*                    \ ( sic off.lo off.hi )
  v-data-sec 0 d+
  rot 0 d+
;

\ -------------------------------------------------------------------------
\ VFAT LFN & 8.3 directory entry decoding
\ -------------------------------------------------------------------------

0 value wk-sec-buf                      \ v-bps sector buffer for dir scan
0 value wk-lfn-buf                      \ 288 B accumulated VFAT LFN
0 value wk-sfn-buf                      \ 16 B decoded 8.3 short name
0 value wk-comp-buf                     \ 256 B current search component

0 value lfn-valid
0 value lfn-expect
0 value lfn-total
0 value lfn-cksum
0 value lfn-len
0 value sfn-len

\ Compute Microsoft VFAT 8.3 checksum over 11-byte short name
0 value ck-sum
0 value ck-i

: sfn-checksum ( dir-ent -- cksum )
  0 to ck-sum
  0 to ck-i
  begin ck-i d# 11 u< while
    ck-sum 1 and 7 lshift ck-sum 1 rshift or
    over ck-i + c@ + h# ff and to ck-sum
    ck-i 1+ to ck-i
  repeat
  drop ck-sum
;

: reset-lfn ( -- )
  false to lfn-valid
  0 to lfn-expect
  0 to lfn-cksum
  0 to lfn-len
;

\ Store one UTF-16LE char from LFN entry at offset off into lfn-buf[slot_base + idx]
: lfn-put-ch ( ent off dst-ptr -- )
  -rot + get-le16                       \ ( dst-ptr u16 )
  dup 0= over h# ffff = or if
    drop 0
  else
    dup h# 80 u>= if drop h# 5f then    \ non-ASCII -> '_'
  then
  swap c!
;

0 value lf-ent
0 value lf-dst

: process-lfn-entry ( ent -- )
  dup to lf-ent
  \ Must have LDIR_Type (+12) == 0 and LDIR_FstClusLO (+26) == 0
  dup d# 12 + c@ 0<> over d# 26 + get-le16 0<> or if
    drop reset-lfn exit
  then
  c@                                    \ LDIR_Ord
  dup h# 40 and if
    h# 3f and
    dup 1 d# 20 between 0= if drop reset-lfn exit then
    dup to lfn-expect to lfn-total
    lf-ent d# 13 + c@ to lfn-cksum
    wk-lfn-buf lfn-buf-sz 0 fill
    true to lfn-valid
  else
    lfn-valid 0= if drop exit then
    lfn-expect 1- over <> lf-ent d# 13 + c@ lfn-cksum <> or if
      drop reset-lfn exit
    then
    to lfn-expect
  then

  wk-lfn-buf lfn-expect 1- d# 13 * + to lf-dst
  \ 5 chars at +1, +3, +5, +7, +9
  lf-ent  1 lf-dst      lfn-put-ch
  lf-ent  3 lf-dst  1+  lfn-put-ch
  lf-ent  5 lf-dst  2+  lfn-put-ch
  lf-ent  7 lf-dst  3 + lfn-put-ch
  lf-ent  9 lf-dst  4 + lfn-put-ch
  \ 6 chars at +14, +16, +18, +20, +22, +24
  lf-ent d# 14 lf-dst  5 + lfn-put-ch
  lf-ent d# 16 lf-dst  6 + lfn-put-ch
  lf-ent d# 18 lf-dst  7 + lfn-put-ch
  lf-ent d# 20 lf-dst  8 + lfn-put-ch
  lf-ent d# 22 lf-dst  9 + lfn-put-ch
  lf-ent d# 24 lf-dst d# 10 + lfn-put-ch
  \ 2 chars at +28, +30
  lf-ent d# 28 lf-dst d# 11 + lfn-put-ch
  lf-ent d# 30 lf-dst d# 12 + lfn-put-ch
;

\ Compute NUL-terminated length of wk-lfn-buf
: calc-lfn-len ( -- len )
  0
  begin dup d# 260 u< while
    wk-lfn-buf over + c@ 0= if exit then
    1+
  repeat
;

\ Decode 8.3 short name from directory entry into wk-sfn-buf
0 value sf-nt
0 value sf-end
0 value sf-i

: decode-sfn ( ent -- )
  dup d# 12 + c@ to sf-nt               \ NTRes lowercase flags (bit3=base, bit4=ext)
  0 to sfn-len

  \ Base name: bytes 0..7, trim trailing spaces
  8 to sf-end
  begin
    sf-end 0> dup if
      drop dup sf-end 1- + c@ h# 20 =
    then
  while
    sf-end 1- to sf-end
  repeat

  0 to sf-i
  begin sf-i sf-end u< while
    dup sf-i + c@
    \ Byte 0 == 0x05 encodes literal 0xE5 in FAT
    sf-i 0= over 5 = and if drop h# e5 then
    sf-nt 8 and if to-lower then
    wk-sfn-buf sfn-len + c!
    sfn-len 1+ to sfn-len
    sf-i 1+ to sf-i
  repeat

  \ Extension: bytes 8..10, trim trailing spaces
  3 to sf-end
  begin
    sf-end 0> dup if
      drop dup 8 + sf-end 1- + c@ h# 20 =
    then
  while
    sf-end 1- to sf-end
  repeat

  sf-end 0> if
    h# 2e wk-sfn-buf sfn-len + c!       \ '.'
    sfn-len 1+ to sfn-len
    0 to sf-i
    begin sf-i sf-end u< while
      dup 8 + sf-i + c@
      sf-nt h# 10 and if to-lower then
      wk-sfn-buf sfn-len + c!
      sfn-len 1+ to sfn-len
      sf-i 1+ to sf-i
    repeat
  then
  drop
;

\ Extract cluster number from 32-byte FAT directory entry
: entry-cluster ( ent -- clus )
  dup d# 26 + get-le16
  v-fat-bits d# 32 = if
    swap d# 20 + get-le16 wljoin h# 0fff h# ffff swap wljoin and
  else
    nip
  then
;

\ -------------------------------------------------------------------------
\ Directory iteration & path resolution
\ -------------------------------------------------------------------------

0 value ent-clus
0 value ent-size
0 value ent-attr
0 value ent-date
0 value ent-time
0 value ent-has-lfn
0 value ent-dir                         \ where the entry is, see file-dir
-1 value ent-off
0 value ent-nlfn

0 value sr-comp-len
0 value sr-found
0 value sr-done
0 value sr-clus
0 value sr-sic
0 value sr-rsec
0 value sr-rrem
0 value sr-off
0 value sr-dir
0 value sr-total                        \ offset in the directory
0 value sr-ent
0 value sr-list-mode                    \ false = search, true = print for `dir`
-1 value sr-index                       \ >= 0: find the entry with this number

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

: print-fat-entry ( -- )
  ent-size .dec-size
  base @ >r d# 10 base !
  ent-date 9 rshift d# 1980 + <# u#s u#> type
  r> base !
  h# 2d emit ent-date 5 rshift h# 0f and .dec2
  h# 2d emit ent-date h# 1f and .dec2 space
  ent-time d# 11 rshift .dec2 h# 3a emit
  ent-time 5 rshift h# 3f and .dec2 h# 3a emit
  ent-time h# 1f and 1 lshift .dec2 space
  ent-has-lfn if
    wk-lfn-buf lfn-len type
  else
    wk-sfn-buf sfn-len type
  then
  ent-attr attr-dir and if h# 5c emit then
  cr
;

: handle-dir-entry ( ent -- )
  dup to sr-ent
  c@
  dup 0= if drop true to sr-done exit then
  h# e5 = if reset-lfn exit then

  sr-ent d# 11 + c@
  \ VFAT Long Filename entry?
  dup attr-lfn-mask and attr-lfn = if
    drop sr-ent process-lfn-entry exit
  then
  \ Skip Volume ID label entries
  dup attr-volid and if
    drop reset-lfn exit
  then

  to ent-attr
  \ ".." in a directory of the root has cluster 0
  sr-ent entry-cluster
  dup 0= ent-attr attr-dir and 0<> and if drop v-root-clus then
  to ent-clus
  sr-dir to ent-dir
  sr-total to ent-off
  sr-ent d# 28 + get-le32 to ent-size
  sr-ent d# 24 + get-le16 to ent-date
  sr-ent d# 22 + get-le16 to ent-time

  \ Validate accumulated LFN against 8.3 checksum
  lfn-valid lfn-expect 1 = and if
    sr-ent sfn-checksum lfn-cksum = if
      calc-lfn-len to lfn-len
      lfn-len 0> to ent-has-lfn
    else
      false to ent-has-lfn
    then
  else
    false to ent-has-lfn
  then
  ent-has-lfn if lfn-total else 0 then to ent-nlfn
  sr-ent decode-sfn

  sr-index 0>= if
    \ Keep the long name of the entry that was found
    sr-index 0= if true to sr-found true to sr-done exit then
    sr-index 1- to sr-index
    reset-lfn exit
  then

  sr-list-mode if
    print-fat-entry
  else
    \ Case-insensitive match against LFN (if valid) OR 8.3 short name
    ent-has-lfn if
      wk-lfn-buf lfn-len wk-comp-buf sr-comp-len str-ci=?
    else
      false
    then
    dup 0= if
      drop wk-sfn-buf sfn-len wk-comp-buf sr-comp-len str-ci=?
    then
    if
      true to sr-found
      true to sr-done
    then
  then
  reset-lfn
;

: scan-dir-sector ( sec.lo sec.hi -- )
  wk-sec-buf read-vol-sec 0= if true to sr-done exit then
  0 to sr-off
  begin sr-off v-bps u< sr-done 0= and while
    wk-sec-buf sr-off + handle-dir-entry
    sr-off d# 32 + to sr-off
    sr-total d# 32 + to sr-total
  repeat
;

\ Walk either fixed FAT12/16 root (dir-clus == 0) or cluster-chained dir
: walk-fat-dir ( dir-clus list? -- found? )
  to sr-list-mode
  dup to sr-clus to sr-dir
  0 to sr-total
  false to sr-found
  false to sr-done
  reset-lfn

  sr-clus 0= if
    \ Fixed FAT12/16 root directory
    v-root-sec to sr-rsec
    v-root-ents 5 lshift v-bps 1- + v-bps / to sr-rrem
    begin sr-rrem 0> sr-done 0= and while
      sr-rsec 0 scan-dir-sector
      sr-rsec 1+ to sr-rsec
      sr-rrem 1- to sr-rrem
    repeat
  else
    \ Cluster-chained directory (FAT32 root or any subdir)
    begin sr-clus 0<> sr-done 0= and while
      0 to sr-sic
      begin sr-sic v-spc u< sr-done 0= and while
        sr-clus sr-sic clus>sec scan-dir-sector
        sr-sic 1+ to sr-sic
      repeat
      sr-done 0= if
        sr-clus next-cluster to sr-clus
      then
    repeat
  then
  sr-found
;

0 value p-addr
0 value p-len
0 value p-pos

\ Resolve path (addr len) starting from FAT root; leaves result in ent-*
: resolve-path ( addr len -- ok? )
  \ Strip optional leading ','
  dup 0> if
    over c@ h# 2c = if 1- swap 1+ swap then
  then
  to p-len to p-addr
  0 to p-pos

  \ Start at root directory (clus=0 for FAT12/16, v-root-clus for FAT32)
  v-root-clus to ent-clus
  0 to ent-size
  0 to ent-date
  0 to ent-time
  attr-dir to ent-attr
  0 to ent-dir
  -1 to ent-off
  0 to ent-nlfn

  begin
    begin
      p-pos p-len u< if p-addr p-pos + c@ sep? else false then
    while
      p-pos 1+ to p-pos
    repeat

    p-pos p-len u<
  while
    ent-attr attr-dir and 0= if false exit then

    0 to sr-comp-len
    begin
      p-pos p-len u< if p-addr p-pos + c@ sep? 0= else false then
    while
      sr-comp-len h# ff u< if
        p-addr p-pos + c@ wk-comp-buf sr-comp-len + c!
        sr-comp-len 1+ to sr-comp-len
      then
      p-pos 1+ to p-pos
    repeat

    ent-clus false walk-fat-dir 0= if false exit then
  repeat
  true
;

: alloc-walk ( -- ok? )
  v-bps alloc-mem to wk-sec-buf
  fat-cache-sz alloc-mem to v-fat-buf
  -1 to v-fat-off
  lfn-buf-sz alloc-mem to wk-lfn-buf
  d# 16 alloc-mem to wk-sfn-buf
  h# 100 alloc-mem to wk-comp-buf
  wk-sec-buf 0<> v-fat-buf 0<> and wk-lfn-buf 0<> and
  wk-sfn-buf 0<> and wk-comp-buf 0<> and
;

: free-walk ( -- )
  wk-sec-buf ?dup if v-bps free-mem 0 to wk-sec-buf then
  v-fat-buf ?dup if fat-cache-sz free-mem 0 to v-fat-buf then
  -1 to v-fat-off
  wk-lfn-buf ?dup if lfn-buf-sz free-mem 0 to wk-lfn-buf then
  wk-sfn-buf ?dup if d# 16 free-mem 0 to wk-sfn-buf then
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

  pr-seek-xt pr-ih call-package 0< if false exit then

  h# 200 alloc-mem to pr-buf
  pr-buf 0= if false exit then
  0 to bpb-vol-buf
  pr-buf h# 200 pr-read-xt pr-ih call-package h# 200 = if
    pr-buf parse-bpb
  else
    false
  then
  pr-buf h# 200 free-mem
;

: open ( -- flag )
  0 to file-clus  0 to file-size  0 to file-pos
  false to is-dir?
  0 to cur-cidx  0 to cur-clus
  0 to sec-buf  -1 to sec-cached-lo  -1 to sec-cached-hi
  0 to fat-buf  -1 to fat-cached-off
  0 to vol-name-buf  0 to vol-name-len
  0 to open-path-buf  0 to open-path-len

  my-parent dup 0= if drop false exit then
  init-io 0= if false exit then

  d# 11 alloc-mem dup to vol-name-buf to bpb-vol-buf
  mount-fat 0= if
    vol-name-buf ?dup if d# 11 free-mem 0 to vol-name-buf then
    0 to bpb-vol-buf
    false exit
  then
  bpb-vol-len to vol-name-len
  0 to bpb-vol-buf

  save-inst-vol

  alloc-walk 0= if
    free-walk
    vol-name-buf ?dup if d# 11 free-mem 0 to vol-name-buf then
    false exit
  then

  my-args resolve-path 0= if
    free-walk
    vol-name-buf ?dup if d# 11 free-mem 0 to vol-name-buf then
    false exit
  then

  ent-clus to file-clus
  ent-size to file-size
  ent-attr attr-dir and 0<> to is-dir?
  ent-attr to file-attr
  ent-date to file-date
  ent-time to file-time
  ent-dir to file-dir
  ent-off to file-off
  ent-nlfn to file-nlfn
  fat-gen to inst-gen
  0 to cur-cidx
  file-clus to cur-clus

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

  \ Allocate per-instance sector cache + FAT cache for files
  is-dir? 0= if
    fs-bps alloc-mem to sec-buf
    fat-cache-sz alloc-mem to fat-buf
    -1 to fat-cached-off
    sec-buf 0= fat-buf 0= or if
      sec-buf ?dup if fs-bps free-mem 0 to sec-buf then
      fat-buf ?dup if fat-cache-sz free-mem 0 to fat-buf then
      vol-name-buf ?dup if d# 11 free-mem 0 to vol-name-buf then
      open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf then
      false exit
    then
  then
  true
;

: close ( -- )
  sec-buf ?dup if fs-bps free-mem 0 to sec-buf then
  fat-buf ?dup if fat-cache-sz free-mem 0 to fat-buf then
  vol-name-buf ?dup if d# 11 free-mem 0 to vol-name-buf 0 to vol-name-len then
  open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf 0 to open-path-len then
;

\ ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  is-dir? if 2drop -1 exit then
  over -1 = over -1 = and if
    2drop file-size to file-pos 0 exit
  then
  0<> if drop -1 exit then
  dup file-size u> if drop -1 exit then
  to file-pos 0
;

: tell ( -- pos.lo pos.hi )
  is-dir? if -1 -1 exit then
  file-pos 0
;

: offset ( -- pos.lo pos.hi )
  tell
;

\ ( buf len -- actual )
0 value rd-dst
0 value rd-rem
0 value rd-got
0 value rd-cidx
0 value rd-coff
0 value rd-sic
0 value rd-soff
0 value rd-cnt
0 value rd-slo
0 value rd-shi
0 value rd-nsec
0 value rd-max

\ Read whole sectors from rd-slo/rd-shi straight into the caller's buffer,
\ going on for as long as the clusters of the file are consecutive
: read-run ( -- ok? )
  rd-rem v-bps / to rd-max
  v-spc rd-sic - to rd-nsec
  begin
    rd-nsec rd-max u< if cur-clus next-cluster cur-clus 1+ = else false then
  while
    cur-clus 1+ to cur-clus
    cur-cidx 1+ to cur-cidx
    rd-nsec v-spc + to rd-nsec
  repeat
  v-fat-off to fat-cached-off

  rd-nsec rd-max min v-bps * to rd-cnt
  rd-dst rd-cnt rd-slo rd-shi v-bps d*u read-bytes
;

\ Copy part of a sector through the sector cache
: read-partial ( -- ok? )
  rd-slo sec-cached-lo <> rd-shi sec-cached-hi <> or if
    -1 to sec-cached-lo  -1 to sec-cached-hi
    rd-slo rd-shi sec-buf read-vol-sec 0= if false exit then
    rd-slo to sec-cached-lo
    rd-shi to sec-cached-hi
  then
  v-bps rd-soff - rd-rem min to rd-cnt
  sec-buf rd-soff + rd-dst rd-cnt move
  true
;

: read ( buf len -- actual )
  is-dir? if 2drop 0 exit then
  file-pos file-size u>= if 2drop 0 exit then
  file-size file-pos - min
  to rd-rem to rd-dst
  0 to rd-got

  load-inst-vol

  begin rd-rem 0> while
    file-pos v-bpc u/mod                \ ( coff cidx )
    to rd-cidx to rd-coff

    \ Advance (or rewind) per-instance FAT cluster cursor to rd-cidx
    rd-cidx cur-cidx u< if
      0 to cur-cidx
      file-clus to cur-clus
    then
    begin cur-cidx rd-cidx u< cur-clus 0<> and while
      cur-clus next-cluster to cur-clus
      cur-cidx 1+ to cur-cidx
    repeat
    v-fat-off to fat-cached-off

    cur-clus 0= if rd-got exit then

    rd-coff v-bps u/mod                 \ ( soff sic )
    to rd-sic to rd-soff
    cur-clus rd-sic clus>sec to rd-shi to rd-slo

    rd-soff 0= rd-rem v-bps u>= and if read-run else read-partial then
    0= if rd-got exit then

    rd-dst rd-cnt + to rd-dst
    rd-got rd-cnt + to rd-got
    file-pos rd-cnt + to file-pos
    rd-rem rd-cnt - to rd-rem
  repeat
  rd-got
;

\ ( addr -- size )
: load ( addr -- size )
  is-dir? if drop 0 exit then
  0 to file-pos
  file-size read
;

\ Static method: ( path-str path-len ih -- )
: dir ( path-str path-len ih -- )
  init-io 0= if 2drop exit then
  0 to bpb-vol-buf
  mount-fat 0= if 2drop exit then

  alloc-walk 0= if
    free-walk 2drop exit
  then

  resolve-path 0= if
    free-walk exit
  then
  ent-attr attr-dir and 0= if
    free-walk exit
  then

  cr
  ent-clus true walk-fat-dir drop
  free-walk
;

\ DOS attributes, date and time of the open file or directory
: file-info ( -- size attr date time )
  file-size file-attr file-date file-time
;

h# 104 buffer: de-name
0 value de-len

\ Entry number n of the open directory
: dir-entry ( n -- name-str name-len size attr date time true | false )
  is-dir? 0= if drop false exit then
  load-inst-vol
  alloc-walk 0= if free-walk drop false exit then
  to sr-index
  file-clus false walk-fat-dir
  -1 to sr-index
  dup if
    ent-has-lfn if wk-lfn-buf lfn-len else wk-sfn-buf sfn-len then
    h# 104 min dup to de-len
    de-name swap move
  then
  free-walk
  if
    de-name de-len ent-size ent-attr ent-date ent-time true
  else
    false
  then
;

fload fat-write.fs

external

: block-size ( -- size )
  fs-bps
;

\ "NO NAME" stands for a volume without a label
: volume-name ( -- str len )
  vol-name-buf vol-name-len
  dup 7 = if
    over " NO NAME" comp 0= if drop 0 then
  then
;

: get-path ( -- str len )
  open-path-buf open-path-len
;

: get-fstype ( -- str len )
  fs-fat-bits d# 32 = if " FAT32" exit then
  fs-fat-bits d# 16 = if " FAT16" exit then
  " FAT12"
;

headerless

" register-fs-package" $find if
  execute
else
  2drop
then

end0
