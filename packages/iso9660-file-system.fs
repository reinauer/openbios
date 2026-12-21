\
\ OpenBIOS unified ISO 9660 / Rock Ridge / Joliet filesystem package
\ (IEEE 1275-1994 FCode)
\
\ Unifies fs/iso9660 (Joliet, dir, load, seek, read) and
\ fs/grubfs/fsys_iso9660.c (Rock Ridge SUSP NM/PX/SL/CE, ;1 stripping)
\ across all OpenBIOS architectures.
\
\ Copyright (C) 1998, 1999 Kousuke Takai <tak@kmc.kyoto-u.ac.jp>
\ Copyright (C) 2005-2009 Laurent Vivier <Laurent@vivier.eu>
\ Copyright (C) 2010 Mark Cave-Ayland <mark.cave-ayland@siriusit.co.uk>
\ Copyright (C) 2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" iso9660-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants & per-instance state
\ -------------------------------------------------------------------------

h# 800 constant iso-blk-sz              \ 2048-byte ISO 9660 logical block
h# 2000 constant iso-work-sz            \ 8 KiB temporary mount/walk buffer

\ Offsets inside iso-work scratch block
h# 0000 constant wk-dir-sec             \ 2048 B: directory sector
h# 0800 constant wk-ce-sec              \ 2048 B: Rock Ridge CE sector
h# 1000 constant wk-ent-name            \ 256 B: decoded entry name
h# 1100 constant wk-rr-link             \ 512 B: Rock Ridge SL symlink target
h# 1300 constant wk-path-buf            \ 512 B: active path working copy
h# 1500 constant wk-comp-buf            \ 256 B: current search component
h# 1600 constant wk-vd-sec              \ 2048 B: volume descriptor sector
h# 1e00 constant wk-vol-id              \ 32 B: saved PVD volume identifier

\ Entry types
1 constant type-file
2 constant type-dir
3 constant type-symlink

\ Per-instance open file/directory state (isolated across concurrent opens)
0 instance value inst-seek-xt
0 instance value inst-read-xt
0 instance value file-ext               \ starting 2048B sector (+ ext_attr_len)
0 instance value file-size              \ byte size
0 instance value file-pos               \ current read offset
0 instance value is-dir?
0 instance value sec-buf                \ 2048 B sector cache for partial reads
-1 instance value sec-cached            \ cached sector number (-1 = none)
0 instance value vol-id-buf             \ 32 B volume identifier
0 instance value vol-id-len
0 instance value open-path-buf          \ saved opened path
0 instance value open-path-len

\ -------------------------------------------------------------------------
\ Unaligned little-endian & string helpers
\ -------------------------------------------------------------------------

: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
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

\ Strip ISO 9660 ";version" suffix and trailing '.' from (addr len)
0 value st-i

: strip-iso-ver ( addr len -- addr len' )
  \ Search backwards for ';' followed only by digits
  dup 2 u>= if
    dup 1- to st-i
    begin st-i 0> while
      over st-i + c@ h# 3b = if         \ ';'
        drop st-i
        0 to st-i                       \ exit loop
      else
        over st-i + c@ h# 30 h# 39 between if
          st-i 1- to st-i
        else
          0 to st-i                     \ non-digit -> no version suffix
        then
      then
    repeat
  then
  \ Strip trailing '.' if name is longer than 1 char
  dup 1 u> if
    2dup 1- + c@ h# 2e = if 1- then
  then
;

\ -------------------------------------------------------------------------
\ Device I/O context (shared by mount/walk/dir)
\ -------------------------------------------------------------------------

0 value io-ih
0 value io-seek-xt
0 value io-read-xt
0 value iso-work

: init-io ( ih -- ok? )
  dup to io-ih
  dup ihandle>phandle " seek" rot find-method 0= if
    drop false exit
  then
  to io-seek-xt
  ihandle>phandle " read" rot find-method 0= if
    false exit
  then
  to io-read-xt
  true
;

\ Read one 2048-byte ISO sector relative to partition/device offset 0
: read-iso-sec ( lba buf -- ok? )
  swap iso-blk-sz um*                   \ ( buf pos.lo pos.hi )
  io-seek-xt io-ih call-package 0< if
    drop false exit
  then
  iso-blk-sz io-read-xt io-ih call-package
  iso-blk-sz =
;

\ -------------------------------------------------------------------------
\ Volume Descriptor parsing (PVD + Joliet SVD + Rock Ridge SP check)
\ -------------------------------------------------------------------------

0 value pvd-root-ext
0 value pvd-root-len
0 value jol-root-ext
0 value jol-root-len
0 value jol-ucs
0 value use-joliet
0 value rr-skip
0 value mount-vol-buf
0 value mount-vol-len

\ Check whether buf holds a valid "CD001" version 1 descriptor of given type
: vd-match? ( buf type -- flag )
  over c@ <> if drop false exit then
  dup 6 + c@ 1 <> if drop false exit then
  1+ 5 " CD001" str=?
;

\ Check Joliet UCS-2 escape sequence at SVD offset 88 (unused3)
: joliet-level ( buf -- 0|1|2|3 )
  h# 58 +
  dup c@ h# 25 <> if drop 0 exit then   \ '%'
  dup 1+ c@ h# 2f <> if drop 0 exit then \ '/'
  dup 3 + c@ dup 0<> swap h# 20 <> and if drop 0 exit then
  2+ c@
  dup h# 40 = if drop 1 exit then       \ '@' -> UCS-2 Level 1
  dup h# 43 = if drop 2 exit then       \ 'C' -> UCS-2 Level 2
      h# 45 = if 3 exit then            \ 'E' -> UCS-2 Level 3
  0
;

\ Inspect root '.' record for SUSP "SP" indicator (0xbe 0xef) and LEN_SKP
: check-root-sp ( root-ext -- has-sp? )
  iso-work wk-dir-sec + read-iso-sec 0= if false exit then
  iso-work wk-dir-sec +                 \ ( rec )
  dup c@ dup d# 34 u< if 2drop false exit then
  over d# 32 + c@                       \ ( rec rec-len name-len )
  d# 34 + 1 invert and                  \ even-aligned SU offset
  2dup u<= if drop 2drop false exit then
  \ ( rec rec-len su-off )
  tuck -                                \ ( rec su-off su-rem )
  >r + r>                               \ ( su-ptr su-rem )
  begin dup 7 u>= while
    over 2 + c@ dup 4 u< if drop 2drop false exit then
    over over u< if drop 2drop false exit then
    2 pick c@ h# 53 =                   \ 'S'
    3 pick 1+ c@ h# 50 = and            \ 'P'
    3 pick 3 + c@ 1 = and               \ ver 1
    3 pick 4 + c@ h# be = and
    3 pick 5 + c@ h# ef = and if
      drop drop 6 + c@ to rr-skip
      true exit
    then
    tuck - >r + r>
  repeat
  2drop false
;

\ Mount ISO 9660 volume on io-ih (requires iso-work allocated)
: mount-iso ( -- ok? )
  0 to pvd-root-ext  0 to pvd-root-len
  0 to jol-root-ext  0 to jol-root-len
  0 to jol-ucs       0 to use-joliet
  0 to rr-skip       0 to mount-vol-len

  iso-work wk-vd-sec +                  \ ( vd )
  d# 16                                 \ ( vd sec )
  begin dup d# 32 u< while
    2dup swap read-iso-sec 0= if
      2drop pvd-root-ext 0<> exit
    then
    \ Reject High Sierra ("CDROM" at +9 with type 1 at +8)
    over 8 + c@ 1 = if
      over 9 + 5 " CDROM" str=? if
        2drop false exit
      then
    then
    \ Volume Descriptor Set Terminator (type 255)
    over h# ff vd-match? if
      2drop
      pvd-root-ext 0= if false exit then
      \ Prefer Rock Ridge over Joliet if PVD root carries SUSP "SP"
      pvd-root-ext check-root-sp 0= jol-ucs 0> and if
        jol-root-ext to pvd-root-ext
        jol-root-len to pvd-root-len
        jol-ucs to use-joliet
      then
      true exit
    then
    \ Primary Volume Descriptor (type 1)
    over 1 vd-match? pvd-root-ext 0= and if
      \ Root directory record is at PVD offset 156 (h# 9c)
      over h# 9c + dup 2+ get-le32 over 1+ c@ + to pvd-root-ext
      d# 10 + get-le32 to pvd-root-len
      \ Volume identifier at offset 40 (32 bytes, copy out before reading next VD)
      iso-work wk-vol-id + to mount-vol-buf
      over d# 40 + mount-vol-buf d# 32 move
      d# 32 to mount-vol-len
      begin mount-vol-len 0> while
        mount-vol-buf mount-vol-len 1- + c@ h# 20 = if
          mount-vol-len 1- to mount-vol-len
        else
          \ Stop trimming: use a quick exit via separate word? Use flag below
          mount-vol-len negate to mount-vol-len
        then
      repeat
      mount-vol-len 0< if mount-vol-len negate to mount-vol-len then
    then
    \ Supplementary Volume Descriptor (type 2): check for Joliet
    over 2 vd-match? if
      over joliet-level dup jol-ucs u> if
        to jol-ucs
        over h# 9c + dup 2+ get-le32 over 1+ c@ + to jol-root-ext
        d# 10 + get-le32 to jol-root-len
      else
        drop
      then
    then
    1+
  repeat
  2drop pvd-root-ext 0<>
;

\ -------------------------------------------------------------------------
\ Directory record + Rock Ridge SUSP + Joliet decoding
\ -------------------------------------------------------------------------

0 value ent-ext
0 value ent-size
0 value ent-type
0 value ent-date                        \ pointer to 7-byte ISO date in rec
0 value ent-name-len
0 value ent-raw-len
0 value ent-raw-ptr

0 value rr-link-len
0 value rr-got-nm
0 value rr-sl-sep
0 value su-ptr
0 value su-rem
0 value ce-ext
0 value ce-off
0 value ce-len
0 value has-ce
0 value ce-hops

: name-emit ( c -- )
  ent-name-len h# ff u< if
    iso-work wk-ent-name + ent-name-len + c!
    ent-name-len 1+ to ent-name-len
  else
    drop
  then
;

: name-append ( addr len -- )
  begin dup 0> while
    over c@ name-emit
    1- swap 1+ swap
  repeat
  2drop
;

: link-emit ( c -- )
  rr-link-len h# 1ff u< if
    iso-work wk-rr-link + rr-link-len + c!
    rr-link-len 1+ to rr-link-len
  else
    drop
  then
;

: link-append ( addr len -- )
  begin dup 0> while
    over c@ link-emit
    1- swap 1+ swap
  repeat
  2drop
;

\ Parse Rock Ridge SL (symlink) components inside SUSP entry ( ptr len )
0 value sl-p
0 value sl-end
0 value sl-cf
0 value sl-cl

: parse-rr-sl ( entry-ptr entry-len -- )
  over + to sl-end
  5 + to sl-p
  begin sl-p 2+ sl-end u<= while
    sl-p c@ to sl-cf
    sl-p 1+ c@ to sl-cl
    sl-p 2+ to sl-p
    sl-p sl-cl + sl-end u> if exit then

    rr-sl-sep if
      sl-cf 8 and 0= if
        h# 2f link-emit
      then
    then

    sl-cf 8 and if                      \ ROOT component
      0 to rr-link-len
      h# 2f link-emit
      false to rr-sl-sep
    else
      sl-cf 2 and if                    \ CURRENT '.'
        h# 2e link-emit
        true to rr-sl-sep
      else
        sl-cf 4 and if                  \ PARENT '..'
          h# 2e link-emit h# 2e link-emit
          true to rr-sl-sep
        else
          sl-p sl-cl link-append
          sl-cf 1 and 0= to rr-sl-sep
        then
      then
    then
    sl-p sl-cl + to sl-p
  repeat
;

\ Parse Rock Ridge SUSP entries (NM, PX, SL, CE, ST) for directory record
0 value rr-e
0 value rr-el

: parse-rock-ridge ( rec -- )
  false to rr-got-nm
  0 to rr-link-len
  false to rr-sl-sep
  false to has-ce
  0 to ce-hops

  dup c@                                \ ( rec rec-len )
  over d# 32 + c@ d# 34 + 1 invert and rr-skip +
  \ ( rec rec-len su-off )
  2dup u<= if drop 2drop exit then
  tuck - to su-rem
  + to su-ptr

  begin
    begin su-rem 4 u>= while
      su-ptr to rr-e
      rr-e 2+ c@ to rr-el
      rr-el 4 u< rr-el su-rem u> or if
        0 to su-rem
      else
        rr-e 3 + c@ 1 = if              \ SUSP version 1
          \ "ST": SUSP terminator
          rr-e c@ h# 53 = rr-e 1+ c@ h# 54 = and if
            0 to su-rem
            false to has-ce
          else
            \ "NM": alternate POSIX filename
            rr-e c@ h# 4e = rr-e 1+ c@ h# 4d = and rr-el 5 u>= and if
              rr-got-nm 0= if
                0 to ent-name-len
                true to rr-got-nm
              then
              rr-e 4 + c@
              dup 2 and if
                drop h# 2e name-emit
              else
                4 and if
                  h# 2e name-emit h# 2e name-emit
                else
                  rr-e 5 + rr-el 5 - name-append
                then
              then
            else
              \ "PX": POSIX mode/type
              rr-e c@ h# 50 = rr-e 1+ c@ h# 58 = and rr-el d# 12 u>= and if
                rr-e 4 + get-le32 h# f000 and
                dup h# 4000 = if drop type-dir to ent-type
                else dup h# a000 = if drop type-symlink to ent-type
                else h# 8000 = if type-file to ent-type
                then then then
              else
                \ "SL": symbolic link target
                rr-e c@ h# 53 = rr-e 1+ c@ h# 4c = and rr-el 5 u>= and if
                  rr-e rr-el parse-rr-sl
                else
                  \ "CE": continuation area
                  rr-e c@ h# 43 = rr-e 1+ c@ h# 45 = and rr-el d# 28 u>= and if
                    rr-e 4 + get-le32 to ce-ext
                    rr-e d# 12 + get-le32 to ce-off
                    rr-e d# 20 + get-le32 to ce-len
                    true to has-ce
                  then
                then
              then
            then
          then
        then
        su-rem if
          su-ptr rr-el + to su-ptr
          su-rem rr-el - to su-rem
        then
      then
    repeat

    \ Follow CE continuation area if present (capped at 8 hops)
    has-ce ce-hops 8 u< and ce-off iso-blk-sz u< and if
      false to has-ce
      ce-hops 1+ to ce-hops
      ce-ext iso-work wk-ce-sec + read-iso-sec if
        iso-work wk-ce-sec + ce-off + to su-ptr
        ce-len iso-blk-sz ce-off - min to su-rem
        true
      else
        false
      then
    else
      false
    then
  while repeat
;

\ Decode a single ISO directory record into ent-* globals
0 value j-i
0 value j-cnt

: decode-dir-rec ( rec -- )
  dup 2+ get-le32 over 1+ c@ + to ent-ext
  dup d# 10 + get-le32 to ent-size
  dup d# 18 + to ent-date
  dup d# 25 + c@ 2 and if type-dir else type-file then to ent-type
  dup d# 32 + c@ to ent-raw-len
  dup d# 33 + to ent-raw-ptr
  0 to ent-name-len
  0 to rr-link-len

  \ Special '.' (0x00) and '..' (0x01) records
  ent-raw-len 1 = ent-raw-ptr c@ 0= and if
    drop h# 2e name-emit exit
  then
  ent-raw-len 1 = ent-raw-ptr c@ 1 = and if
    drop h# 2e name-emit h# 2e name-emit exit
  then

  use-joliet if
    \ Joliet UCS-2BE -> ASCII
    drop
    ent-raw-len 1 rshift to j-cnt
    0 to j-i
    begin j-i j-cnt u< while
      ent-raw-ptr j-i 2* + dup c@ swap 1+ c@
      swap 0= over 0<> and if
        name-emit
      else
        drop h# 5f name-emit
      then
      j-i 1+ to j-i
    repeat
    \ Strip optional ;version from Joliet name
    iso-work wk-ent-name + ent-name-len strip-iso-ver nip to ent-name-len
  else
    \ Plain ISO 9660 name (with ;1 stripped), then override with Rock Ridge if present
    ent-raw-ptr ent-raw-len strip-iso-ver name-append
    parse-rock-ridge
  then
;

\ -------------------------------------------------------------------------
\ Directory scanning & path resolution (with symlink support)
\ -------------------------------------------------------------------------

0 value cur-dir-ext
0 value cur-dir-len
0 value scan-rem
0 value scan-lba
0 value scan-off
0 value scan-rec
0 value comp-len
0 value match-found

\ Check whether decoded entry matches search component (comp-buf comp-len)
: entry-matches? ( -- flag )
  iso-work wk-ent-name + ent-name-len
  iso-work wk-comp-buf + comp-len
  \ First try exact / case-insensitive match against decoded name
  str-ci=? if true exit then
  \ Also allow explicit ";1" in caller's query (legacy OpenBIOS scripts)
  iso-work wk-ent-name + ent-name-len
  iso-work wk-comp-buf + comp-len strip-iso-ver
  str-ci=?
;

\ Search directory (cur-dir-ext, cur-dir-len) for component in wk-comp-buf
: search-dir ( -- found? )
  cur-dir-ext to scan-lba
  cur-dir-len to scan-rem
  false to match-found

  begin scan-rem 0> match-found 0= and while
    scan-lba iso-work wk-dir-sec + read-iso-sec 0= if
      false exit
    then
    0 to scan-off
    begin
      scan-off iso-blk-sz u< match-found 0= and if
        iso-work wk-dir-sec + scan-off + c@
      else
        0
      then
      dup 0>
    while
      >r
      iso-work wk-dir-sec + scan-off + decode-dir-rec
      entry-matches? if
        true to match-found
      then
      r> scan-off + to scan-off
    repeat
    drop
    scan-lba 1+ to scan-lba
    scan-rem iso-blk-sz u> if scan-rem iso-blk-sz - else 0 then to scan-rem
  repeat
  match-found
;

0 value p-pos
0 value p-len
0 value sym-depth
0 value rem-start
0 value rem-len

\ Resolve path string (addr len) from root, following Rock Ridge symlinks
: resolve-path ( addr len -- found? )
  \ Strip optional leading ',' (e.g. cd:,\file)
  dup 0> if
    over c@ h# 2c = if 1- swap 1+ swap then
  then

  \ Copy initial path into wk-path-buf
  h# 1ff min to p-len
  iso-work wk-path-buf + p-len move
  0 to p-pos
  0 to sym-depth

  \ Start at volume root directory
  pvd-root-ext to ent-ext
  pvd-root-len to ent-size
  type-dir to ent-type

  begin
    \ Skip leading '/' or '\' separators
    begin
      p-pos p-len u< if
        iso-work wk-path-buf + p-pos + c@ sep?
      else
        false
      then
    while
      p-pos 1+ to p-pos
    repeat

    p-pos p-len u<
  while
    \ Must be inside a directory to descend further
    ent-type type-dir <> if false exit then
    ent-ext to cur-dir-ext
    ent-size to cur-dir-len

    \ Extract next path component up to next separator
    0 to comp-len
    begin
      p-pos p-len u< if
        iso-work wk-path-buf + p-pos + c@ sep? 0=
      else
        false
      then
    while
      comp-len h# ff u< if
        iso-work wk-path-buf + p-pos + c@
        iso-work wk-comp-buf + comp-len + c!
        comp-len 1+ to comp-len
      then
      p-pos 1+ to p-pos
    repeat

    search-dir 0= if false exit then

    \ Follow Rock Ridge symbolic link if encountered
    ent-type type-symlink = if
      sym-depth 8 u>= rr-link-len 0= or if false exit then
      sym-depth 1+ to sym-depth

      \ Save remaining path suffix temporarily past rr-link?
      \ Move remaining suffix right after new symlink target in wk-path-buf
      p-pos to rem-start
      p-len p-pos - to rem-len

      \ Decide base dir: absolute symlink restarts at root, relative stays in cur-dir
      iso-work wk-rr-link + c@ sep? if
        pvd-root-ext to ent-ext
        pvd-root-len to ent-size
      else
        cur-dir-ext to ent-ext
        cur-dir-len to ent-size
      then
      type-dir to ent-type

      \ Rebuild wk-path-buf = rr-link + remaining suffix (bounded to 511 B)
      rr-link-len rem-len + h# 1ff u> if
        h# 1ff rr-link-len - 0 max to rem-len
      then
      rem-len 0> if
        iso-work wk-path-buf + rem-start +
        iso-work wk-path-buf + rr-link-len +
        rem-len move
      then
      iso-work wk-rr-link + iso-work wk-path-buf + rr-link-len move
      rr-link-len rem-len + to p-len
      0 to p-pos
    then
  repeat
  true
;

\ -------------------------------------------------------------------------
\ Formatted decimal printing for `dir`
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

: print-iso-entry ( -- )
  ent-size .dec-size
  base @ >r d# 10 base !
  ent-date c@ d# 1900 + <# u#s u#> type
  r> base !
  h# 2d emit ent-date 1+ c@ .dec2
  h# 2d emit ent-date 2+ c@ .dec2 space
  ent-date 3 + c@ .dec2 h# 3a emit
  ent-date 4 + c@ .dec2 h# 3a emit
  ent-date 5 + c@ .dec2 space
  iso-work wk-ent-name + ent-name-len type
  ent-type type-dir = if h# 5c emit then
  ent-type type-symlink = if
    ."  -> " iso-work wk-rr-link + rr-link-len type
  then
  cr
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
0 value pr-lo
0 value pr-hi
0 value pr-sec

: probe ( offs.lo offs.hi ih -- flag )
  to pr-ih to pr-hi to pr-lo
  pr-ih ihandle>phandle " seek" rot find-method 0= if false exit then
  to pr-seek-xt
  pr-ih ihandle>phandle " read" rot find-method 0= if false exit then
  to pr-read-xt

  iso-blk-sz alloc-mem to pr-buf
  pr-buf 0= if false exit then

  d# 16 to pr-sec
  begin pr-sec d# 32 u< while
    pr-sec iso-blk-sz um* pr-lo pr-hi d+
    pr-seek-xt pr-ih call-package 0>= if
      pr-buf iso-blk-sz pr-read-xt pr-ih call-package iso-blk-sz = if
        pr-buf 1 vd-match? if
          pr-buf iso-blk-sz free-mem
          true exit
        then
        \ Stop early at VD terminator
        pr-buf h# ff vd-match? if
          d# 32 to pr-sec
        then
      else
        d# 32 to pr-sec
      then
    else
      d# 32 to pr-sec
    then
    pr-sec 1+ to pr-sec
  repeat
  pr-buf iso-blk-sz free-mem
  false
;

: open ( -- flag )
  0 to file-ext  0 to file-size  0 to file-pos
  false to is-dir?
  0 to sec-buf  -1 to sec-cached
  0 to vol-id-buf  0 to vol-id-len
  0 to open-path-buf  0 to open-path-len

  my-parent init-io 0= if false exit then
  io-seek-xt to inst-seek-xt
  io-read-xt to inst-read-xt

  iso-work-sz alloc-mem to iso-work
  iso-work 0= if false exit then

  mount-iso 0= if
    iso-work iso-work-sz free-mem 0 to iso-work
    false exit
  then

  \ Copy volume ID to per-instance storage
  mount-vol-len 0> if
    mount-vol-len alloc-mem to vol-id-buf
    vol-id-buf if
      mount-vol-buf vol-id-buf mount-vol-len move
      mount-vol-len to vol-id-len
    then
  then

  my-args resolve-path 0= if
    vol-id-buf ?dup if vol-id-len free-mem 0 to vol-id-buf 0 to vol-id-len then
    iso-work iso-work-sz free-mem 0 to iso-work
    false exit
  then

  ent-ext to file-ext
  ent-size to file-size
  ent-type type-dir = to is-dir?

  iso-work iso-work-sz free-mem 0 to iso-work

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

  \ Allocate per-instance 2048B sector cache buffer for files
  is-dir? 0= if
    iso-blk-sz alloc-mem to sec-buf
    sec-buf 0= if
      vol-id-buf ?dup if vol-id-len free-mem 0 to vol-id-buf then
      open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf then
      false exit
    then
  then
  true
;

: close ( -- )
  sec-buf ?dup if iso-blk-sz free-mem 0 to sec-buf then
  vol-id-buf ?dup if vol-id-len free-mem 0 to vol-id-buf 0 to vol-id-len then
  open-path-buf ?dup if open-path-len 1+ free-mem 0 to open-path-buf 0 to open-path-len then
;

\ ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  is-dir? if 2drop -1 exit then
  \ Special OpenBIOS seek(-1): seek to EOF
  over -1 = over -1 = and if
    2drop file-size to file-pos 0 exit
  then
  \ Reject > 4 GiB or past EOF
  0<> if drop -1 exit then
  dup file-size u> if drop -1 exit then
  to file-pos 0
;

\ ( -- pos.lo pos.hi )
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
0 value rd-sec
0 value rd-off
0 value rd-cnt

: read ( buf len -- actual )
  is-dir? if 2drop 0 exit then
  file-pos file-size u>= if 2drop 0 exit then
  file-size file-pos - min              \ clamp to remaining bytes
  to rd-rem to rd-dst
  0 to rd-got

  begin rd-rem 0> while
    file-pos d# 11 rshift file-ext + to rd-sec
    file-pos h# 7ff and to rd-off

    \ Fast path: aligned full-sector direct read(s) straight into caller buffer
    rd-off 0= rd-rem iso-blk-sz u>= and if
      rd-rem h# 7ff invert and to rd-cnt
      rd-sec iso-blk-sz um* inst-seek-xt my-parent call-package 0< if
        rd-got exit
      then
      rd-dst rd-cnt inst-read-xt my-parent call-package
      dup 0<= if drop rd-got exit then
      dup rd-dst + to rd-dst
      dup rd-got + to rd-got
      dup file-pos + to file-pos
      rd-rem swap - to rd-rem
    else
      \ Cached single-sector read for partial leading/trailing bytes
      rd-sec sec-cached <> if
        rd-sec iso-blk-sz um* inst-seek-xt my-parent call-package 0< if
          rd-got exit
        then
        sec-buf iso-blk-sz inst-read-xt my-parent call-package
        iso-blk-sz <> if rd-got exit then
        rd-sec to sec-cached
      then
      iso-blk-sz rd-off - rd-rem min to rd-cnt
      sec-buf rd-off + rd-dst rd-cnt move
      rd-dst rd-cnt + to rd-dst
      rd-got rd-cnt + to rd-got
      file-pos rd-cnt + to file-pos
      rd-rem rd-cnt - to rd-rem
    then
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

  iso-work-sz alloc-mem to iso-work
  iso-work 0= if 2drop exit then

  mount-iso 0= if
    iso-work iso-work-sz free-mem 0 to iso-work
    2drop exit
  then

  resolve-path 0= if
    iso-work iso-work-sz free-mem 0 to iso-work
    exit
  then
  ent-type type-dir <> if
    iso-work iso-work-sz free-mem 0 to iso-work
    exit
  then

  cr
  ent-ext to scan-lba
  ent-size to scan-rem
  begin scan-rem 0> while
    scan-lba iso-work wk-dir-sec + read-iso-sec 0= if
      0 to scan-rem
    else
      0 to scan-off
      begin
        scan-off iso-blk-sz u< if
          iso-work wk-dir-sec + scan-off + c@
        else
          0
        then
        dup 0>
      while
        >r
        iso-work wk-dir-sec + scan-off + decode-dir-rec
        print-iso-entry
        r> scan-off + to scan-off
      repeat
      drop
      scan-lba 1+ to scan-lba
      scan-rem iso-blk-sz u> if scan-rem iso-blk-sz - else 0 then to scan-rem
    then
  repeat

  iso-work iso-work-sz free-mem 0 to iso-work
;

: block-size ( -- size )
  iso-blk-sz
;

: volume-name ( -- str len )
  vol-id-buf vol-id-len
;

: get-path ( -- str len )
  open-path-buf open-path-len
;

: get-fstype ( -- str len )
  " ISO9660"
;

headerless

" register-fs-package" $find if
  execute
else
  2drop
then

end0
