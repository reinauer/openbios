\
\ OpenBIOS exFAT (read-only) filesystem package (IEEE 1275-1994 FCode)
\
\ Implements Microsoft exFAT Specification (read-only):
\   - Boot sector validation ("EXFAT   " + 53 zero bytes + 0xAA55)
\   - Both FAT-chained and contiguous NoFatChain (flag 0x02) allocations
\   - File (0x85) + Stream Extension (0xC0) + File Name (0xC1, UTF-16LE)
\     directory entry sets and Volume Label (0x83)
\   - 64-bit file sizes, ValidDataLength zero-tail handling, case-insensitive
\     path lookup, dir, load, seek, tell, offset, volume-name, get-fstype
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" exfat-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

h# 10 constant attr-dir
h# 02 constant flag-no-fat-chain        \ Stream Extension GeneralSecondaryFlags
h# 400 constant fat-cache-sz            \ 1 KiB FAT cache

\ -------------------------------------------------------------------------
\ Per-instance open state (isolated across concurrent opens)
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value ex-bps                 \ bytes per sector (512..4096)
0 instance value ex-spc                 \ sectors per cluster
0 instance value ex-bpc                 \ bytes per cluster
0 instance value ex-fat-off             \ FatOffset (sectors)
0 instance value ex-heap-off            \ ClusterHeapOffset (sectors)
0 instance value ex-clus-cnt            \ ClusterCount
0 instance value ex-root-clus           \ FirstClusterOfRootDirectory

0 instance value file-clus
0 instance value file-nofat?            \ true if NoFatChain contiguous
0 instance value file-size-lo
0 instance value file-size-hi
0 instance value file-vlen-lo           \ ValidDataLength (bytes past this -> 0)
0 instance value file-vlen-hi
0 instance value file-pos-lo
0 instance value file-pos-hi
0 instance value is-dir?

\ Per-instance O(1) sequential FAT cursor
0 instance value cur-cidx
0 instance value cur-clus

0 instance value sec-buf                \ ex-bps sector cache
-1 instance value sec-cached-lo
-1 instance value sec-cached-hi
0 instance value fat-buf                \ 1 KiB FAT cache
-1 instance value fat-cached-off

0 instance value vol-name-buf           \ 24 B volume label
0 instance value vol-name-len
0 instance value open-path-buf
0 instance value open-path-len

\ -------------------------------------------------------------------------
\ Unaligned little-endian, 64-bit double math, and string helpers
\ -------------------------------------------------------------------------

: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
;

: u64>d ( lo32 hi32 -- d.lo d.hi )
  /n 8 = if
    d# 32 lshift or 0
  then
;

: get-le64 ( addr -- d.lo d.hi )
  dup get-le32 swap 4 + get-le32 u64>d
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

: to-lower ( c -- c' )
  dup h# 41 h# 5a between if h# 20 or then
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
0 value v-fat-off
0 value v-heap-off
0 value v-clus-cnt
0 value v-root-clus
0 value v-fat-buf
-1 value v-fat-cached

: load-inst-vol ( -- )
  my-parent to v-ih
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  ex-bps to v-bps
  ex-spc to v-spc
  ex-bpc to v-bpc
  ex-fat-off to v-fat-off
  ex-heap-off to v-heap-off
  ex-clus-cnt to v-clus-cnt
  ex-root-clus to v-root-clus
  fat-buf to v-fat-buf
  fat-cached-off to v-fat-cached
;

: save-inst-vol ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-bps to ex-bps
  v-spc to ex-spc
  v-bpc to ex-bpc
  v-fat-off to ex-fat-off
  v-heap-off to ex-heap-off
  v-clus-cnt to ex-clus-cnt
  v-root-clus to ex-root-clus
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

: read-vol-sec ( sec.lo sec.hi buf -- ok? )
  -rot v-bps d*u
  v-bps -rot read-bytes
;

\ -------------------------------------------------------------------------
\ Boot sector validation & mount
\ -------------------------------------------------------------------------

0 value zb-i

: parse-exfat-boot ( boot -- ok? )
  \ Check "EXFAT   " signature at +3 and 0xAA55 at +510
  dup 3 + 8 " EXFAT   " str=? 0= if drop false exit then
  dup h# 1fe + get-le16 h# aa55 <> if drop false exit then

  \ MustBeZero[53] at +11..+63 must all be 0
  0 to zb-i
  begin zb-i d# 53 u< while
    dup d# 11 + zb-i + c@ 0<> if drop false exit then
    zb-i 1+ to zb-i
  repeat

  \ BytesPerSectorShift (+108) in 9..12 (512..4096 bytes)
  dup d# 108 + c@
  dup 9 d# 12 between 0= if 2drop false exit then
  dup 1 swap lshift to v-bps

  \ SectorsPerClusterShift (+109): bps_shift + spc_shift <= 25 (max 32 MiB)
  over d# 109 + c@
  dup rot + d# 25 u> if 2drop false exit then
  1 swap lshift to v-spc
  v-bps v-spc * to v-bpc

  \ NumberOfFats (+110): 1 or 2
  dup d# 110 + c@ dup 1 2 between 0= if 2drop false exit then
  drop

  dup h# 50 + get-le32 to v-fat-off
  dup h# 58 + get-le32 to v-heap-off
  dup h# 5c + get-le32 dup 0= if 2drop false exit then
  to v-clus-cnt
  h# 60 + get-le32 dup 2 u< if drop false exit then
  to v-root-clus
  true
;

: mount-exfat ( -- ok? )
  h# 200 alloc-mem dup 0= if exit then
  dup h# 200 0 0 read-bytes 0= if
    h# 200 free-mem false exit
  then
  dup parse-exfat-boot
  swap h# 200 free-mem
;

\ -------------------------------------------------------------------------
\ Cluster addressing & 32-bit exFAT FAT lookup
\ -------------------------------------------------------------------------

0 value fc-win
0 value fc-in

: next-cluster ( clus -- next|0 )
  dup 2 u< over v-clus-cnt 1+ u> or if drop 0 exit then
  2 lshift                              \ byte offset in FAT
  dup h# 1ff invert and to fc-win
  fc-win - to fc-in

  fc-win v-fat-cached <> if
    v-fat-off 0 v-bps d*u fc-win 0 d+
    v-fat-buf fat-cache-sz 2swap read-bytes 0= if
      v-fat-off 0 v-bps d*u fc-win 0 d+
      v-fat-buf h# 200 2swap read-bytes 0= if
        0 exit
      then
    then
    fc-win to v-fat-cached
  then

  v-fat-buf fc-in + get-le32
  dup 2 u<
  over h# fff8 h# ffff wljoin u>= or
  over v-clus-cnt 1+ u> or if
    drop 0
  then
;

: clus>sec ( clus sec-in-clus -- sec.lo sec.hi )
  swap 2 - v-spc um*
  v-heap-off 0 d+
  rot 0 d+
;

\ -------------------------------------------------------------------------
\ Directory entry set parsing (0x85 File + 0xC0 Stream + 0xC1 Name + 0x83 Label)
\ -------------------------------------------------------------------------

0 value wk-sec-buf                      \ v-bps sector buffer
0 value wk-name-buf                     \ 260 B decoded entry name
0 value wk-comp-buf                     \ 256 B search component
0 value wk-vlabel-buf                   \ optional 24B volume label output
0 value wk-vlabel-len

0 value set-active
0 value set-sec-rem
0 value set-got-stream
0 value set-attr
0 value set-mtime
0 value set-clus
0 value set-nofat?
0 value set-size-lo
0 value set-size-hi
0 value set-vlen-lo
0 value set-vlen-hi
0 value set-exp-nlen
0 value set-nlen

0 value ent-clus
0 value ent-nofat?
0 value ent-size-lo
0 value ent-size-hi
0 value ent-vlen-lo
0 value ent-vlen-hi
0 value ent-attr

0 value sr-comp-len
0 value sr-found
0 value sr-done
0 value sr-list-mode
0 value sr-clus
0 value sr-nofat?
0 value sr-rem-lo
0 value sr-rem-hi
0 value sr-bounded?
0 value sr-sic
0 value sr-off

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

: print-exfat-entry ( -- )
  set-size-lo .dec-size
  set-mtime d# 16 rshift                \ DOS date (high 16 bits)
  base @ >r d# 10 base !
  dup 9 rshift d# 1980 + <# u#s u#> type
  r> base !
  h# 2d emit dup 5 rshift h# 0f and .dec2
  h# 2d emit h# 1f and .dec2 space
  set-mtime h# ffff and                 \ DOS time (low 16 bits)
  dup d# 11 rshift .dec2 h# 3a emit
  dup 5 rshift h# 3f and .dec2 h# 3a emit
  h# 1f and 1 lshift .dec2 space
  wk-name-buf set-nlen type
  set-attr attr-dir and if h# 5c emit then
  cr
;

: finish-entry-set ( -- )
  false to set-active
  set-got-stream 0= set-nlen 0= or if exit then

  sr-list-mode if
    print-exfat-entry
  else
    wk-name-buf set-nlen wk-comp-buf sr-comp-len str-ci=? if
      set-clus to ent-clus
      set-nofat? to ent-nofat?
      set-size-lo to ent-size-lo
      set-size-hi to ent-size-hi
      set-vlen-lo to ent-vlen-lo
      set-vlen-hi to ent-vlen-hi
      set-attr to ent-attr
      true to sr-found
      true to sr-done
    then
  then
;

0 value fn-i

: handle-exfat-entry ( ent -- )
  dup c@                                \ ( ent type )
  dup 0= if 2drop true to sr-done exit then

  \ Unused/deleted entry (bit 7 == 0)
  dup h# 80 and 0= if
    2drop false to set-active exit
  then

  \ Volume Label entry (0x83): capture UTF-16LE label if buffer provided
  dup h# 83 = if
    drop
    wk-vlabel-buf if
      dup 1+ c@ d# 11 min to wk-vlabel-len
      0 to fn-i
      begin fn-i wk-vlabel-len u< while
        dup 2+ fn-i 2* + get-le16
        dup h# 80 u>= if drop h# 5f then
        wk-vlabel-buf fn-i + c!
        fn-i 1+ to fn-i
      repeat
    then
    drop
    false to set-active exit
  then

  \ File primary directory entry (0x85)
  dup h# 85 = if
    drop
    dup 1+ c@ dup 2 u< if
      2drop false to set-active exit
    then
    to set-sec-rem
    dup 4 + get-le16 to set-attr
    d# 12 + get-le32 to set-mtime
    true to set-active
    false to set-got-stream
    0 to set-nlen
    0 to set-exp-nlen
    exit
  then

  \ Stream Extension secondary entry (0xC0)
  dup h# c0 = if
    drop
    set-active 0= set-sec-rem 0= or if drop false to set-active exit then
    dup 1+ c@ flag-no-fat-chain and 0<> to set-nofat?
    dup 3 + c@ to set-exp-nlen
    dup 8 + get-le64 to set-vlen-hi to set-vlen-lo
    dup d# 20 + get-le32 to set-clus
    d# 24 + get-le64 to set-size-hi to set-size-lo
    true to set-got-stream
    set-sec-rem 1- to set-sec-rem
    set-sec-rem 0= if finish-entry-set then
    exit
  then

  \ File Name secondary entry (0xC1): up to 15 UTF-16LE chars at +2..+31
  dup h# c1 = if
    drop
    set-active 0= set-got-stream 0= or set-sec-rem 0= or if
      drop false to set-active exit
    then
    0 to fn-i
    begin fn-i d# 15 u< set-nlen set-exp-nlen u< and while
      dup 2+ fn-i 2* + get-le16
      dup 0= if
        drop set-exp-nlen to set-nlen   \ stop on early NUL
      else
        dup h# 80 u>= if drop h# 5f then
        set-nlen d# 255 u< if
          wk-name-buf set-nlen + c!
          set-nlen 1+ to set-nlen
        else
          drop
        then
      then
      fn-i 1+ to fn-i
    repeat
    drop
    set-sec-rem 1- to set-sec-rem
    set-sec-rem 0= if finish-entry-set then
    exit
  then

  \ Other secondary entry (0xC2..0xFF): skip while counting down set-sec-rem
  h# 40 and if
    drop
    set-active set-sec-rem 0> and if
      set-sec-rem 1- to set-sec-rem
      set-sec-rem 0= if finish-entry-set then
    then
  else
    drop
    false to set-active
  then
;

: walk-exfat-dir ( clus nofat? size.lo size.hi bounded? list? -- found? )
  to sr-list-mode
  to sr-bounded?
  to sr-rem-hi to sr-rem-lo
  to sr-nofat?
  to sr-clus
  false to sr-found
  false to sr-done
  false to set-active

  begin
    sr-clus 2 u>= sr-done 0= and
    sr-bounded? if sr-rem-lo sr-rem-hi or 0<> and then
  while
    0 to sr-sic
    begin
      sr-sic v-spc u< sr-done 0= and
      sr-bounded? if sr-rem-lo sr-rem-hi or 0<> and then
    while
      sr-clus sr-sic clus>sec wk-sec-buf read-vol-sec 0= if
        true to sr-done
      else
        0 to sr-off
        begin sr-off v-bps u< sr-done 0= and while
          wk-sec-buf sr-off + handle-exfat-entry
          sr-off d# 32 + to sr-off
        repeat
        sr-bounded? if
          sr-rem-lo sr-rem-hi v-bps 0 du> if
            sr-rem-lo sr-rem-hi v-bps 0 d- to sr-rem-hi to sr-rem-lo
          else
            0 to sr-rem-lo 0 to sr-rem-hi
          then
        then
      then
      sr-sic 1+ to sr-sic
    repeat
    sr-done 0= if
      sr-nofat? if
        sr-clus 1+ to sr-clus
      else
        sr-clus next-cluster to sr-clus
      then
    then
  repeat
  sr-found
;

0 value p-addr
0 value p-len
0 value p-pos
0 value cur-bounded?

\ Resolve path (addr len) starting from exFAT root cluster
: resolve-path ( addr len -- ok? )
  dup 0> if
    over c@ h# 2c = if 1- swap 1+ swap then
  then
  to p-len to p-addr
  0 to p-pos

  v-root-clus to ent-clus
  false to ent-nofat?
  0 to ent-size-lo  0 to ent-size-hi
  0 to ent-vlen-lo  0 to ent-vlen-hi
  attr-dir to ent-attr
  false to cur-bounded?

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

    ent-clus ent-nofat? ent-size-lo ent-size-hi cur-bounded? false
    walk-exfat-dir 0= if false exit then
    true to cur-bounded?
  repeat
  true
;

: alloc-walk ( -- ok? )
  v-bps alloc-mem to wk-sec-buf
  fat-cache-sz alloc-mem to v-fat-buf
  -1 to v-fat-cached
  h# 110 alloc-mem to wk-name-buf
  h# 100 alloc-mem to wk-comp-buf
  wk-sec-buf 0<> v-fat-buf 0<> and wk-name-buf 0<> and wk-comp-buf 0<> and
;

: free-walk ( -- )
  wk-sec-buf ?dup if v-bps free-mem 0 to wk-sec-buf then
  v-fat-buf ?dup if fat-cache-sz free-mem 0 to v-fat-buf then
  -1 to v-fat-cached
  wk-name-buf ?dup if h# 110 free-mem 0 to wk-name-buf then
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
  pr-buf h# 200 pr-read-xt pr-ih call-package h# 200 = if
    pr-buf parse-exfat-boot
  else
    false
  then
  pr-buf h# 200 free-mem
;

: open ( -- flag )
  0 to file-clus  false to file-nofat?
  0 to file-size-lo  0 to file-size-hi
  0 to file-vlen-lo  0 to file-vlen-hi
  0 to file-pos-lo   0 to file-pos-hi
  false to is-dir?
  0 to cur-cidx  0 to cur-clus
  0 to sec-buf  -1 to sec-cached-lo  -1 to sec-cached-hi
  0 to fat-buf  -1 to fat-cached-off
  0 to vol-name-buf  0 to vol-name-len
  0 to open-path-buf  0 to open-path-len

  my-parent dup 0= if drop false exit then
  init-io 0= if false exit then
  mount-exfat 0= if false exit then
  save-inst-vol

  alloc-walk 0= if free-walk false exit then

  \ Capture Volume Label (0x83) if encountered while scanning root
  d# 24 alloc-mem dup to vol-name-buf to wk-vlabel-buf
  0 to wk-vlabel-len

  my-args resolve-path 0= if
    0 to wk-vlabel-buf
    vol-name-buf ?dup if d# 24 free-mem 0 to vol-name-buf then
    free-walk false exit
  then

  wk-vlabel-len to vol-name-len
  0 to wk-vlabel-buf

  ent-clus to file-clus
  ent-nofat? to file-nofat?
  ent-size-lo to file-size-lo
  ent-size-hi to file-size-hi
  ent-vlen-lo to file-vlen-lo
  ent-vlen-hi to file-vlen-hi
  ent-attr attr-dir and 0<> to is-dir?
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

  is-dir? 0= if
    ex-bps alloc-mem to sec-buf
    fat-cache-sz alloc-mem to fat-buf
    -1 to fat-cached-off
    sec-buf 0= fat-buf 0= or if
      sec-buf ?dup if ex-bps free-mem 0 to sec-buf then
      fat-buf ?dup if fat-cache-sz free-mem 0 to fat-buf then
      vol-name-buf ?dup if d# 24 free-mem 0 to vol-name-buf then
      open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf then
      false exit
    then
  then
  true
;

: close ( -- )
  sec-buf ?dup if ex-bps free-mem 0 to sec-buf then
  fat-buf ?dup if fat-cache-sz free-mem 0 to fat-buf then
  vol-name-buf ?dup if d# 24 free-mem 0 to vol-name-buf 0 to vol-name-len then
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
0 value rd-cidx
0 value rd-coff
0 value rd-sic
0 value rd-soff
0 value rd-cnt
0 value rd-slo
0 value rd-shi
0 value rd-clus

: read ( buf len -- actual )
  is-dir? if 2drop 0 exit then
  file-pos-lo file-pos-hi file-size-lo file-size-hi du>= if
    2drop 0 exit
  then

  \ Clamp len to remaining bytes (file-size - file-pos)
  file-size-lo file-size-hi file-pos-lo file-pos-hi d-
  0= if min else drop then
  to rd-rem to rd-dst
  0 to rd-got

  load-inst-vol

  begin rd-rem 0> while
    \ Bytes at or past ValidDataLength read as zeroes per exFAT spec
    file-pos-lo file-pos-hi file-vlen-lo file-vlen-hi du>= if
      rd-dst rd-rem 0 fill
      rd-got rd-rem + to rd-got
      file-pos-lo file-pos-hi rd-rem 0 d+ to file-pos-hi to file-pos-lo
      0 to rd-rem
    else
      file-pos-lo file-pos-hi v-bpc d/u \ ( cidx coff )
      to rd-coff to rd-cidx

      file-nofat? if
        file-clus rd-cidx + to rd-clus
      else
        rd-cidx cur-cidx u< if
          0 to cur-cidx
          file-clus to cur-clus
        then
        begin cur-cidx rd-cidx u< cur-clus 0<> and while
          cur-clus next-cluster to cur-clus
          cur-cidx 1+ to cur-cidx
        repeat
        v-fat-cached to fat-cached-off
        cur-clus to rd-clus
      then

      rd-clus 2 u< if rd-got exit then

      rd-coff v-bps u/mod               \ ( soff sic )
      to rd-sic to rd-soff
      rd-clus rd-sic clus>sec to rd-shi to rd-slo

      rd-slo sec-cached-lo <> rd-shi sec-cached-hi <> or if
        rd-slo rd-shi sec-buf read-vol-sec 0= if
          rd-got exit
        then
        rd-slo to sec-cached-lo
        rd-shi to sec-cached-hi
      then

      v-bps rd-soff - rd-rem min to rd-cnt
      \ Clamp chunk at ValidDataLength boundary if straddling it
      file-vlen-lo file-vlen-hi file-pos-lo file-pos-hi d-
      0= if rd-cnt min to rd-cnt else drop then

      sec-buf rd-soff + rd-dst rd-cnt move

      rd-dst rd-cnt + to rd-dst
      rd-got rd-cnt + to rd-got
      file-pos-lo file-pos-hi rd-cnt 0 d+ to file-pos-hi to file-pos-lo
      rd-rem rd-cnt - to rd-rem
    then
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
: dir ( path-str path-len ih -- )
  init-io 0= if 2drop exit then
  mount-exfat 0= if 2drop exit then
  alloc-walk 0= if free-walk 2drop exit then
  0 to wk-vlabel-buf

  resolve-path 0= if free-walk exit then
  ent-attr attr-dir and 0= if free-walk exit then

  cr
  ent-clus ent-nofat? ent-size-lo ent-size-hi cur-bounded? true
  walk-exfat-dir drop
  free-walk
;

: block-size ( -- size )
  ex-bps
;

: volume-name ( -- str len )
  vol-name-buf vol-name-len
;

: get-path ( -- str len )
  open-path-buf open-path-len
;

: get-fstype ( -- str len )
  " exFAT"
;

headerless

" register-fs-package" $find if
  execute
else
  2drop
then

end0
