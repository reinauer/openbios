\
\ OpenBIOS NTFS (New Technology File System) read-only filesystem package
\ (IEEE 1275-1994 FCode)
\
\ Supports:
\   - NTFS BPB validation ("NTFS    "), arbitrary sector/cluster/MFT/INDX sizes
\   - USA (Update Sequence Array) verification and sector-tail restoration
\     on both "FILE" MFT records and "INDX" index allocation buffers
\   - Resident and non-resident $DATA (0x80) attributes, multi-run data runs
\     with arbitrary-width unsigned lengths, signed deltaLCN offsets, sparse
\     zero runs (offBytes = 0), and initializedSize < dataSize tail zeroing
\   - Fragmented MFT records via resident/non-resident $ATTRIBUTE_LIST (0x20)
\   - Directory B-tree traversal and lookup over $INDEX_ROOT (0x90) and
\     $INDEX_ALLOCATION (0xa0) named "$I30" with UTF-16LE case-insensitive match
\   - dir with Windows FILETIME (1601) -> Unix UTC timestamp formatting
\   - volume-name (from MFT #3 $VOLUME_NAME 0x60), get-path, get-fstype ("NTFS")
\   - seek, tell, offset, read, load, block-size, register-fs-package
\
\ Copyright (C) 2026 Stefan Reinauer
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 1999 Free Software Foundation, Inc.
\   (GRUB fsys_ntfs.c by Samuel Leo)
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version3

headers

" ntfs-file-system" device-name

headerless

\ -------------------------------------------------------------------------
\ Constants
\ -------------------------------------------------------------------------

d# 512     constant ntfs-sec-sz
h# 454c4946 constant ntfs-file-magic    \ "FILE" little-endian
h# 58444e49 constant ntfs-indx-magic    \ "INDX" little-endian

h# 10      constant attr-std-info
h# 20      constant attr-attr-list
h# 30      constant attr-file-name
h# 60      constant attr-vol-name
h# 80      constant attr-data
h# 90      constant attr-idx-root
h# a0      constant attr-idx-alloc
h# ffff h# ffff wljoin constant ntfs-attr-end

h# 10000000 constant ntfs-dir-flag
d# 16      constant ntfs-max-depth

\ -------------------------------------------------------------------------
\ Per-instance open state
\ -------------------------------------------------------------------------

0 instance value inst-seek-xt
0 instance value inst-read-xt

0 instance value inst-bps
0 instance value inst-clus-sz
0 instance value inst-mft-sz
0 instance value inst-indx-sz
0 instance value inst-vcn-unit

0 instance value inst-mft0-buf

0 instance value inst-file-mft-lo
0 instance value inst-file-mft-hi
0 instance value inst-file-size-lo
0 instance value inst-file-size-hi
0 instance value inst-file-init-lo
0 instance value inst-file-init-hi
0 instance value inst-file-pos-lo
0 instance value inst-file-pos-hi
0 instance value inst-file-res?
0 instance value inst-is-dir?

0 instance value inst-vol-buf
0 instance value inst-vol-len
0 instance value inst-path-buf
0 instance value inst-path-len

\ -------------------------------------------------------------------------
\ Little-endian, 64-bit, and string helpers
\ -------------------------------------------------------------------------

: get-le16 ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: put-le16 ( u16 addr -- )
  over h# ff and over c!
  swap 8 rshift swap 1+ c!
;

: get-le32 ( addr -- u32 )
  dup get-le16 swap 2+ get-le16 wljoin
;

: get-le64 ( addr -- d.lo d.hi )
  dup get-le32 swap 4 + get-le32
  /n 8 = if d# 32 lshift or 0 then
;

\ Read 48-bit MFT record number (masking top 16-bit sequence number)
: get-mft-idx ( addr -- idx.lo idx.hi )
  dup get-le32 swap 4 + get-le16
  /n 8 = if d# 32 lshift or 0 then
;

\ Build 64-bit unsigned double from two 32-bit halves
: u32pair>d ( lo32 hi32 -- d.lo d.hi )
  /n 8 = if d# 32 lshift or 0 then
;

: /string ( addr len n -- addr+n len-n )
  tuck - >r + r>
;

: pow2? ( u -- flag )
  dup 0> swap dup 1- and 0= and
;

: du< ( lo1 hi1 lo2 hi2 -- flag )
  rot 2dup <> if u> nip nip else 2drop u< then
;

: du> ( lo1 hi1 lo2 hi2 -- flag )
  rot 2dup <> if u< nip nip else 2drop u> then
;

: du>= ( lo1 hi1 lo2 hi2 -- flag )
  du< 0=
;

\ Full 64-bit by 32-bit unsigned division: ( d.lo d.hi u -- q.lo q.hi rem )
: d64/u32-mod ( d.lo d.hi u -- q.lo q.hi rem )
  >r 0 r@ um/mod
  rot rot
  r> um/mod
  -rot
;

: d*u ( d.lo d.hi u -- r.lo r.hi )
  tuck * >r um* r> +
;

: utf16-upper ( c -- c' )
  dup h# 61 h# 7b within if h# 20 - exit then
  dup h# e0 h# ff within over h# f7 <> and if h# 20 - then
;

: utf16-cmp ( u16a u16n qa ql -- -1|0|1 )
  2 pick over min                       ( u16a u16n qa ql nmin )
  0 ?do
    3 pick i 2* + get-le16 utf16-upper
    2 pick i + c@ utf16-upper
    2dup <> if
      u< if -1 else 1 then
      >r 2drop 2drop r> unloop exit
    then
    2drop
  loop
  >r drop nip r>                        ( u16n ql )
  2dup = if 2drop 0 exit then
  u< if -1 else 1 then
;

\ Compare attr's UTF-16LE name against ASCII string (or unnamed when al=0)
0 value ane-attr

: attr-name-eq? ( attr na nl -- flag )
  rot to ane-attr
  ane-attr 9 + c@
  over <> if 2drop false exit then
  dup 0= if 2drop true exit then
  ane-attr dup h# 0a + get-le16 +       ( na nl u16a )
  swap 0 ?do
    dup i 2* + get-le16
    2 pick i + c@
    <> if 2drop false unloop exit then
  loop
  2drop true
;

\ -------------------------------------------------------------------------
\ Active volume work context
\ -------------------------------------------------------------------------

0 value v-ih
0 value v-seek-xt
0 value v-read-xt
0 value v-offs-lo
0 value v-offs-hi

0 value v-bps
0 value v-clus-sz
0 value v-mft-sz
0 value v-indx-sz
0 value v-vcn-unit
0 value v-mft0-buf

\ Scratch buffers for active MFT/attr/INDX helpers
0 value v-tmp-buf                       \ v-mft-sz (used inside read-mft-rec)

: save-inst-ctx ( -- )
  v-seek-xt to inst-seek-xt
  v-read-xt to inst-read-xt
  v-bps to inst-bps
  v-clus-sz to inst-clus-sz
  v-mft-sz to inst-mft-sz
  v-indx-sz to inst-indx-sz
  v-vcn-unit to inst-vcn-unit
  v-mft0-buf to inst-mft0-buf
;

: load-inst-ctx ( -- )
  my-parent to v-ih
  0 to v-offs-lo
  0 to v-offs-hi
  inst-seek-xt to v-seek-xt
  inst-read-xt to v-read-xt
  inst-bps to v-bps
  inst-clus-sz to v-clus-sz
  inst-mft-sz to v-mft-sz
  inst-indx-sz to v-indx-sz
  inst-vcn-unit to v-vcn-unit
  inst-mft0-buf to v-mft0-buf
;

: resolve-ih-io ( ih -- flag )
  dup 0= if drop false exit then
  dup to v-ih
  ihandle>phandle
  dup " seek" rot find-method if to v-seek-xt else drop false exit then
  " read" rot find-method if to v-read-xt else false exit then
  true
;

: dev-read-at ( buf len off.lo off.hi -- actual )
  v-offs-lo v-offs-hi d+
  v-seek-xt v-ih call-package -1 = if
    2drop -1 exit
  then
  v-read-xt v-ih call-package
;

\ -------------------------------------------------------------------------
\ USA (Update Sequence Array) verification and restoration
\ -------------------------------------------------------------------------

0 value usa-buf
0 value usa-off
0 value usa-cnt
0 value usa-usn
0 value usa-secs

: apply-usa ( buf size -- flag )
  9 rshift to usa-secs
  to usa-buf
  usa-secs 1 < if false exit then
  usa-buf 4 + get-le16 to usa-off
  usa-buf 6 + get-le16 to usa-cnt
  usa-off d# 40 <
  usa-cnt usa-secs 1+ <> or
  usa-off usa-cnt 2* + ntfs-sec-sz > or if
    false exit
  then
  usa-buf usa-off + get-le16 to usa-usn
  usa-secs 0 do
    usa-buf i 1+ ntfs-sec-sz * + 2 -   ( end-ptr )
    dup get-le16 usa-usn <> if
      drop false unloop exit
    then
    usa-buf usa-off + 2+ i 2* + get-le16
    swap put-le16
  loop
  true
;

\ -------------------------------------------------------------------------
\ Data-run decoder & attribute lookup / stream reader
\ -------------------------------------------------------------------------

create run-tmp 8 allot

0 value dr-ptr
0 value dr-hdr
0 value dr-lb
0 value dr-ob
0 value dr-neg?
0 value dr-clen-lo
0 value dr-clen-hi
0 value dr-dlcn-lo
0 value dr-dlcn-hi

: decode-run-u64 ( ptr len -- d.lo d.hi )
  run-tmp 8 0 fill
  d# 8 min run-tmp swap move
  run-tmp get-le64
;

: decode-run-s64 ( ptr len -- d.lo d.hi )
  dup 0= if 2drop 0 0 exit then
  d# 8 min                              ( ptr n )
  2dup + 1- c@ h# 80 and 0<> to dr-neg?
  run-tmp 8 dr-neg? if h# ff else 0 then fill
  run-tmp swap move
  run-tmp get-le64
  /n 8 = if
    drop dr-neg? if -1 else 0 then
  then
;

\ Decode one run entry at p: ( p -- next-p clen.lo clen.hi dlcn.lo dlcn.hi sparse? ok? )
: decode-run-step ( p -- next-p clen.lo clen.hi dlcn.lo dlcn.hi sparse? ok? )
  dup c@ to dr-hdr
  dr-hdr 0= if 1+ 0 0 0 0 true false exit then
  dr-hdr h# 0f and to dr-lb
  dr-hdr 4 rshift h# 0f and to dr-ob
  dr-lb 1 < dr-lb 8 > or dr-ob 8 > or if
    1+ 0 0 0 0 true false exit
  then
  1+ to dr-ptr
  dr-ptr dr-lb decode-run-u64 to dr-clen-hi to dr-clen-lo
  dr-ob 0= if
    dr-ptr dr-lb + dr-clen-lo dr-clen-hi 0 0 true true
  else
    dr-ptr dr-lb + dr-ob decode-run-s64 to dr-dlcn-hi to dr-dlcn-lo
    dr-ptr dr-lb + dr-ob +
    dr-clen-lo dr-clen-hi dr-dlcn-lo dr-dlcn-hi
    false true
  then
;

\ Scan a single MFT record for matching attribute covering target VCN
0 value sa-end
0 value sa-type
0 value sa-na
0 value sa-nl
0 value sa-vlo
0 value sa-vhi
0 value sa-cur
0 value sa-len

: scan-rec-attr ( rec type na nl tvcn.lo tvcn.hi -- attr true | false )
  to sa-vhi to sa-vlo to sa-nl to sa-na to sa-type
  dup v-mft-sz + to sa-end
  dup h# 14 + get-le16 + to sa-cur
  begin sa-cur d# 16 + sa-end u<= while
    sa-cur get-le32
    dup ntfs-attr-end = if drop false exit then
    sa-cur 4 + get-le32 to sa-len
    sa-len d# 16 < sa-cur sa-len + sa-end u> or if
      drop false exit
    then
    sa-type = if
      sa-cur sa-na sa-nl attr-name-eq? if
        sa-cur 8 + c@ 0= if
          sa-vlo sa-vhi or 0= if sa-cur true exit then
        else
          sa-vlo sa-vhi sa-cur h# 10 + get-le64 du>=
          sa-cur h# 18 + get-le64 sa-vlo sa-vhi du>= and if
            sa-cur true exit
          then
        then
      then
    then
    sa-cur sa-len + to sa-cur
  repeat
  false
;

\ Search direct non-resident runlist in an attribute and read/zero bytes at pos
0 value nr-attr
0 value nr-pos-lo
0 value nr-pos-hi
0 value nr-out
0 value nr-rem
0 value nr-done
0 value nr-init-lo
0 value nr-init-hi
0 value nr-tot-lo
0 value nr-tot-hi

0 value nr-vcn-lo
0 value nr-vcn-hi
0 value nr-inoffs
0 value nr-runp
0 value nr-runend
0 value nr-cvcn-lo
0 value nr-cvcn-hi
0 value nr-clcn-lo
0 value nr-clcn-hi
0 value nr-rlen-lo
0 value nr-rlen-hi
0 value nr-dlcn-lo
0 value nr-dlcn-hi
0 value nr-sparse?
0 value nr-rok?
0 value nr-chunk
0 value nr-avail-lo
0 value nr-avail-hi
0 value nr-got

: nr-run-bytes ( d.lo d.hi -- bytes )
  if drop h# 7fffffff else v-clus-sz * then
;

: read-nr-attr-runs ( attr pos.lo pos.hi out len init.lo init.hi -- actual )
  to nr-init-hi to nr-init-lo
  to nr-rem to nr-out
  to nr-pos-hi to nr-pos-lo
  to nr-attr
  0 to nr-done
  nr-attr h# 0c + get-le16 h# 4001 and 0<> if -1 exit then
  nr-attr 4 + get-le32 nr-attr + to nr-runend

  begin nr-rem 0> while
    nr-pos-lo nr-pos-hi nr-init-lo nr-init-hi du>= if
      nr-out nr-rem 0 fill
      nr-done nr-rem + to nr-done
      0 to nr-rem
    else
      nr-pos-lo nr-pos-hi v-clus-sz d64/u32-mod
      to nr-inoffs to nr-vcn-hi to nr-vcn-lo

      nr-attr h# 10 + get-le64 to nr-cvcn-hi to nr-cvcn-lo
      0 to nr-clcn-lo 0 to nr-clcn-hi
      nr-attr nr-attr h# 20 + get-le16 + to nr-runp
      false to nr-rok?

      begin nr-runp nr-runend u< nr-rok? 0= and while
        nr-runp decode-run-step
        0= if
          2drop 2drop drop to nr-runp
          nr-runend to nr-runp
        else
          to nr-sparse? to nr-dlcn-hi to nr-dlcn-lo
          to nr-rlen-hi to nr-rlen-lo to nr-runp
          nr-sparse? 0= if
            nr-clcn-lo nr-clcn-hi nr-dlcn-lo nr-dlcn-hi d+
            to nr-clcn-hi to nr-clcn-lo
          then
          nr-vcn-lo nr-vcn-hi nr-cvcn-lo nr-cvcn-hi du>=
          nr-vcn-lo nr-vcn-hi
          nr-cvcn-lo nr-cvcn-hi nr-rlen-lo nr-rlen-hi d+
          du< and if
            true to nr-rok?
          else
            nr-cvcn-lo nr-cvcn-hi nr-rlen-lo nr-rlen-hi d+
            to nr-cvcn-hi to nr-cvcn-lo
          then
        then
      repeat

      nr-rok? 0= if nr-done exit then

      \ Compute max bytes in this run from nr-pos and cap by (nr-init - nr-pos) and nr-rem
      nr-cvcn-lo nr-cvcn-hi nr-rlen-lo nr-rlen-hi d+
      nr-vcn-lo nr-vcn-hi d-
      v-clus-sz d*u nr-inoffs 0 d-      ( run-left.lo run-left.hi )
      nr-init-lo nr-init-hi nr-pos-lo nr-pos-hi d-
      2over 2over du> if 2swap then 2drop
      if drop nr-rem else nr-rem min then
      dup 0<= if drop nr-done exit then
      to nr-chunk

      nr-sparse? if
        nr-out nr-chunk 0 fill
      else
        nr-vcn-lo nr-vcn-hi nr-cvcn-lo nr-cvcn-hi d-
        nr-clcn-lo nr-clcn-hi d+
        v-clus-sz d*u nr-inoffs 0 d+
        nr-out nr-chunk 2swap dev-read-at
        nr-chunk <> if nr-done exit then
      then

      nr-out nr-chunk + to nr-out
      nr-done nr-chunk + to nr-done
      nr-rem nr-chunk - to nr-rem
      nr-pos-lo nr-pos-hi nr-chunk 0 d+ to nr-pos-hi to nr-pos-lo
    then
  repeat
  nr-done
;

\ Forward-referenced helper: read an MFT record via v-mft0-buf ($MFT $DATA)
0 value rm-idx-lo
0 value rm-idx-hi
0 value rm-buf
0 value rm-off-lo
0 value rm-off-hi
0 value rm-attr

\ Note: $MFT is always checked directly in v-mft0-buf (and if $MFT itself is
\ ever split via $ATTRIBUTE_LIST, we still have a non-recursive guard).
0 value rm-depth

: read-mft-rec-raw ( idx.lo idx.hi buf -- flag )
  to rm-buf to rm-idx-hi to rm-idx-lo
  rm-idx-lo rm-idx-hi v-mft-sz d*u to rm-off-hi to rm-off-lo
  v-mft0-buf attr-data 0 0
  rm-off-lo rm-off-hi v-clus-sz d64/u32-mod drop
  scan-rec-attr 0= if false exit then
  to rm-attr
  rm-attr 8 + c@ 0= if ." [RM2]" false exit then
  rm-attr rm-off-lo rm-off-hi rm-buf v-mft-sz
  rm-attr h# 38 + get-le64
  read-nr-attr-runs dup v-mft-sz <> if ." [RM3=" . ." ]" false exit then drop
  rm-buf get-le32 ntfs-file-magic <> if ." [RM4]" false exit then
  rm-buf v-mft-sz apply-usa 0= if ." [RM5]" false exit then
  rm-buf h# 16 + get-le16 1 and 0<>
;

\ Resolve attribute across base record OR $ATTRIBUTE_LIST (0x20)
0 value fa-rec
0 value fa-type
0 value fa-na
0 value fa-nl
0 value fa-vlo
0 value fa-vhi
0 value fa-extbuf
0 value fa-al-attr
0 value fa-al-buf
0 value fa-al-sz
0 value fa-al-cur
0 value fa-al-end
0 value fa-elen
0 value fa-enlen
0 value fa-eoff
0 value fa-best-ok?
0 value fa-best-vlo
0 value fa-best-vhi
0 value fa-best-mlo
0 value fa-best-mhi

0 value aln-ent

: attr-list-name-eq? ( ent na nl -- flag )
  rot to aln-ent
  aln-ent 6 + c@ over <> if 2drop false exit then
  dup 0= if 2drop true exit then
  aln-ent dup 7 + c@ +                  ( na nl u16a )
  swap 0 ?do
    dup i 2* + get-le16
    2 pick i + c@
    <> if 2drop false unloop exit then
  loop
  2drop true
;

: find-attr-ext ( base-rec type na nl tvcn.lo tvcn.hi ext-buf -- attr true | false )
  to fa-extbuf to fa-vhi to fa-vlo to fa-nl to fa-na to fa-type to fa-rec
  fa-rec fa-type fa-na fa-nl fa-vlo fa-vhi scan-rec-attr if
    true exit
  then

  fa-rec attr-attr-list 0 0 0 0 scan-rec-attr 0= if false exit then
  to fa-al-attr
  fa-al-attr 8 + c@ 0= if
    fa-al-attr h# 10 + get-le32 d# 65536 min to fa-al-sz
    fa-al-sz d# 26 < if false exit then
    fa-al-sz alloc-mem to fa-al-buf
    fa-al-buf 0= if false exit then
    fa-al-attr dup h# 14 + get-le16 + fa-al-buf fa-al-sz move
  else
    fa-al-attr h# 30 + get-le64 if drop d# 65536 else d# 65536 min then to fa-al-sz
    fa-al-sz d# 26 < if false exit then
    fa-al-sz alloc-mem to fa-al-buf
    fa-al-buf 0= if false exit then
    fa-al-attr 0 0 fa-al-buf fa-al-sz fa-al-attr h# 38 + get-le64
    read-nr-attr-runs fa-al-sz <> if
      fa-al-buf fa-al-sz free-mem false exit
    then
  then

  false to fa-best-ok?
  0 to fa-best-vlo 0 to fa-best-vhi
  0 to fa-best-mlo 0 to fa-best-mhi
  fa-al-buf to fa-al-cur
  fa-al-buf fa-al-sz + to fa-al-end

  begin fa-al-cur d# 26 + fa-al-end u<= while
    fa-al-cur 4 + get-le16 to fa-elen
    fa-elen d# 26 < fa-al-cur fa-elen + fa-al-end u> or if
      fa-al-end to fa-al-cur
    else
      fa-al-cur get-le32 fa-type = if
        fa-al-cur fa-na fa-nl attr-list-name-eq? if
          fa-al-cur 8 + get-le64      ( sv.lo sv.hi )
          2dup fa-vlo fa-vhi du> 0= if
            fa-best-ok? 0= if
              to fa-best-vhi to fa-best-vlo
              fa-al-cur h# 10 + get-mft-idx to fa-best-mhi to fa-best-mlo
              true to fa-best-ok?
            else
              2dup fa-best-vlo fa-best-vhi du>= if
                to fa-best-vhi to fa-best-vlo
                fa-al-cur h# 10 + get-mft-idx to fa-best-mhi to fa-best-mlo
              else
                2drop
              then
            then
          else
            2drop
          then
        then
      then
      fa-al-cur fa-elen + to fa-al-cur
    then
  repeat

  fa-al-buf fa-al-sz free-mem
  fa-best-ok? 0= if false exit then

  fa-best-mlo fa-best-mhi fa-extbuf read-mft-rec-raw 0= if false exit then
  fa-extbuf fa-type fa-na fa-nl fa-vlo fa-vhi scan-rec-attr
;

\ General stream reader across resident or multi-MFT non-resident attribute
0 value sr-rec
0 value sr-type
0 value sr-na
0 value sr-nl
0 value sr-pos-lo
0 value sr-pos-hi
0 value sr-out
0 value sr-rem
0 value sr-done
0 value sr-init-lo
0 value sr-init-hi
0 value sr-tot-lo
0 value sr-tot-hi
0 value sr-ext
0 value sr-attr
0 value sr-vlo
0 value sr-vhi
0 value sr-ioff
0 value sr-chunk
0 value sr-got

: read-attr-stream ( rec type na nl pos.lo pos.hi out len init.lo init.hi tot.lo tot.hi -- actual )
  to sr-tot-hi to sr-tot-lo
  to sr-init-hi to sr-init-lo
  to sr-rem to sr-out
  to sr-pos-hi to sr-pos-lo
  to sr-nl to sr-na to sr-type to sr-rec

  sr-pos-lo sr-pos-hi sr-tot-lo sr-tot-hi du>= if 0 exit then
  sr-tot-lo sr-tot-hi sr-pos-lo sr-pos-hi d-
  if drop sr-rem else sr-rem min then
  dup 0<= if drop 0 exit then
  to sr-rem

  v-mft-sz alloc-mem to sr-ext
  sr-ext 0= if 0 exit then
  0 to sr-done

  \ Check first whether stream is resident (VCN 0)
  sr-rec sr-type sr-na sr-nl 0 0 sr-ext find-attr-ext 0= if
    sr-ext v-mft-sz free-mem 0 exit
  then
  to sr-attr
  sr-attr 8 + c@ 0= if
    sr-attr h# 10 + get-le32
    sr-pos-lo - sr-rem min
    dup 0> if
      >r sr-attr dup h# 14 + get-le16 + sr-pos-lo + sr-out r@ move r>
      to sr-done
    else
      drop
    then
    sr-ext v-mft-sz free-mem sr-done exit
  then

  begin sr-rem 0> while
    sr-pos-lo sr-pos-hi sr-init-lo sr-init-hi du>= if
      sr-out sr-rem 0 fill
      sr-done sr-rem + to sr-done
      0 to sr-rem
    else
      sr-pos-lo sr-pos-hi v-clus-sz d64/u32-mod
      to sr-ioff to sr-vhi to sr-vlo
      sr-rec sr-type sr-na sr-nl sr-vlo sr-vhi sr-ext find-attr-ext 0= if
        sr-ext v-mft-sz free-mem sr-done exit
      then
      to sr-attr
      \ Cap chunk to the remaining bytes inside this attribute's VCN range
      sr-attr h# 18 + get-le64 1 0 d+
      sr-vlo sr-vhi d-
      v-clus-sz d*u sr-ioff 0 d-
      if drop sr-rem else sr-rem min then
      to sr-chunk
      sr-attr sr-pos-lo sr-pos-hi sr-out sr-chunk sr-init-lo sr-init-hi
      read-nr-attr-runs to sr-got
      sr-got 0<= if sr-ext v-mft-sz free-mem sr-done exit then
      sr-out sr-got + to sr-out
      sr-done sr-got + to sr-done
      sr-rem sr-got - to sr-rem
      sr-pos-lo sr-pos-hi sr-got 0 d+ to sr-pos-hi to sr-pos-lo
    then
  repeat
  sr-ext v-mft-sz free-mem
  sr-done
;

\ -------------------------------------------------------------------------
\ Volume mount (BPB + $MFT + $Volume)
\ -------------------------------------------------------------------------

0 value vm-buf
0 value vm-s8
0 value vm-mft-lo
0 value vm-mft-hi
0 value vm-ext
0 value vm-vbuf
0 value vm-vlen
0 value vm-attr

: signed-rec-sz ( u8 -- bytes )
  dup h# 80 and if
    h# 100 swap - 1 swap lshift
  else
    v-clus-sz *
  then
;

: mount-ntfs-volume ( offs.lo offs.hi ih vol-buf -- vol-len true | false )
  to vm-vbuf
  >r to v-offs-hi to v-offs-lo r>
  resolve-ih-io 0= if false exit then
  ntfs-sec-sz alloc-mem to vm-buf
  vm-buf 0= if false exit then

  vm-buf ntfs-sec-sz 0 0 dev-read-at ntfs-sec-sz <> if
    vm-buf ntfs-sec-sz free-mem false exit
  then

  vm-buf 3 + " NTFS    " comp 0<> if
    vm-buf ntfs-sec-sz free-mem false exit
  then

  vm-buf h# 0b + get-le16 dup to v-bps
  dup ntfs-sec-sz < over d# 4096 > or swap pow2? 0= or if
    vm-buf ntfs-sec-sz free-mem false exit
  then

  vm-buf h# 0d + c@ dup 0= over pow2? 0= or if
    drop vm-buf ntfs-sec-sz free-mem false exit
  then
  v-bps * dup to v-clus-sz
  dup d# 512 < swap d# 65536 > or if
    vm-buf ntfs-sec-sz free-mem false exit
  then

  vm-buf h# 30 + get-le64 to vm-mft-hi to vm-mft-lo
  vm-buf h# 40 + c@ signed-rec-sz dup to v-mft-sz
  dup d# 1024 < over d# 16384 > or swap pow2? 0= or if
    vm-buf ntfs-sec-sz free-mem false exit
  then

  vm-buf h# 44 + c@ ?dup if
    signed-rec-sz dup to v-indx-sz
    dup ntfs-sec-sz < over d# 16384 > or swap pow2? 0= or if
      vm-buf ntfs-sec-sz free-mem false exit
    then
  else
    v-clus-sz d# 16384 min to v-indx-sz
  then
  v-indx-sz v-clus-sz u>= if v-clus-sz else ntfs-sec-sz then to v-vcn-unit

  vm-buf ntfs-sec-sz free-mem

  v-mft-sz alloc-mem to v-mft0-buf
  v-mft0-buf 0= if false exit then

  v-mft0-buf v-mft-sz vm-mft-lo vm-mft-hi v-clus-sz d*u
  dev-read-at v-mft-sz <> if
    v-mft0-buf v-mft-sz free-mem 0 to v-mft0-buf false exit
  then
  v-mft0-buf get-le32 ntfs-file-magic <>
  v-mft0-buf v-mft-sz apply-usa 0= or if
    v-mft0-buf v-mft-sz free-mem 0 to v-mft0-buf false exit
  then

  \ Optionally extract $VOLUME_NAME from MFT #3 when vm-vbuf != 0
  0 to vm-vlen
  vm-vbuf 0<> if
    v-mft-sz alloc-mem to vm-ext
    vm-ext 0<> if
      3 0 vm-ext read-mft-rec-raw if
        vm-ext attr-vol-name 0 0 0 0 scan-rec-attr if
          to vm-attr
          vm-attr 8 + c@ 0= if
            vm-attr h# 10 + get-le32 2/ d# 127 min to vm-vlen
            vm-attr dup h# 14 + get-le16 +
            vm-vlen 0 ?do
              dup i 2* + get-le16 h# ff and vm-vbuf i + c!
            loop
            drop
          then
        then
      then
      vm-ext v-mft-sz free-mem
    then
  then
  vm-vlen true
;

\ -------------------------------------------------------------------------
\ Windows FILETIME (1601) -> Unix UTC timestamp formatting
\ -------------------------------------------------------------------------

here dup aligned swap - allot
create mdays-norm
  d# 31 c, d# 28 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
  d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
here dup aligned swap - allot
create mdays-leap
  d# 31 c, d# 29 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
  d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
here dup aligned swap - allot

0 value dt-sec
0 value dt-min
0 value dt-hr
0 value dt-days
0 value dt-yr
0 value dt-mo
0 value dt-diny
0 value dt-tbl

: leap-yr? ( yr -- flag )
  dup d# 400 mod 0= if drop true exit then
  dup d# 100 mod 0= if drop false exit then
  3 and 0=
;

: .2d ( n -- )
  base @ >r decimal
  dup d# 10 < if [char] 0 emit then
  0 <# #s #> type
  r> base !
;

: emit-filetime ( ft.lo ft.hi -- )
  d# 10000000 d64/u32-mod drop
  h# 9100 h# b610 wljoin 2 u32pair>d    \ 11644473600 seconds (1601 -> 1970)
  2over 2over du< if 2drop 2drop 0 0 else d- then
  d# 86400 d64/u32-mod to dt-sec drop to dt-days
  dt-sec d# 3600 / to dt-hr
  dt-sec d# 3600 mod d# 60 / to dt-min
  dt-sec d# 60 mod to dt-sec

  d# 1970 to dt-yr
  begin
    dt-yr leap-yr? if d# 366 else d# 365 then to dt-diny
    dt-days dt-diny >= while
    dt-days dt-diny - to dt-days
    dt-yr 1+ to dt-yr
  repeat

  dt-yr leap-yr? if mdays-leap else mdays-norm then to dt-tbl
  1 to dt-mo
  begin
    dt-tbl dt-mo 1- + c@
    dt-days over >= while
    dt-days swap - to dt-days
    dt-mo 1+ to dt-mo
  repeat
  drop

  base @ >r decimal
  dt-yr 0 <# #s #> type [char] - emit
  r> base !
  dt-mo .2d [char] - emit
  dt-days 1+ .2d space
  dt-hr .2d h# 3a emit
  dt-min .2d h# 3a emit
  dt-sec .2d space
;

\ -------------------------------------------------------------------------
\ B-tree directory traversal ($INDEX_ROOT 0x90 + $INDEX_ALLOCATION 0xa0)
\ -------------------------------------------------------------------------

0 value idx-dir-rec
0 value idx-mode                        \ 0 = lookup, 1 = dir listing
0 value idx-qname-a
0 value idx-qname-l
0 value idx-found?
0 value idx-found-mlo
0 value idx-found-mhi

\ Shared per-level state kept on data/return stack around recursive node calls
0 value ip-dir?

: idx-print-entry ( fn-addr -- )
  dup h# 41 + c@ 2 = if drop exit then   \ Skip DOS 8.3 alias
  dup h# 40 + c@ dup 0= if 2drop exit then
  over h# 42 + c@ [char] . = over 1 = and if 2drop exit then
  over h# 42 + c@ [char] $ = if 2drop exit then

  \ Check dir bit (0x10000000) in $FILE_NAME flags
  over h# 38 + get-le32 ntfs-dir-flag and 0<> to ip-dir?
  ip-dir? if
    0 0
  else
    over h# 30 + get-le64
  then
  base @ >r decimal
  <# #s #> dup d# 10 swap - 0 max spaces type space
  r> base !

  over h# 10 + get-le64 emit-filetime

  ( fn-addr nlen )
  swap h# 42 + swap
  0 do
    dup i 2* + get-le16 h# ff and emit
  loop
  drop
  ip-dir? if [char] \ emit then
  cr
;

\ Recursive worker walking INDEX_HEADER (at +0x10 of $INDEX_ROOT or +0x18 of INDX)
0 value idx-ia-init-lo
0 value idx-ia-init-hi
0 value idx-ia-tot-lo
0 value idx-ia-tot-hi

0 value wk-depth
0 value wk-cur
0 value wk-end
0 value wk-elen
0 value wk-klen
0 value wk-flags
0 value wk-cmp
0 value wk-sub
0 value wk-fn
0 value irs-buf
0 value irs-olo
0 value irs-ohi

: idx-read-subnode ( vlo vhi buf -- flag )
  to irs-buf
  v-vcn-unit d*u to irs-ohi to irs-olo
  idx-dir-rec attr-idx-alloc " $I30"
  irs-olo irs-ohi
  irs-buf v-indx-sz
  idx-ia-init-lo idx-ia-init-hi idx-ia-tot-lo idx-ia-tot-hi
  read-attr-stream v-indx-sz <> if false exit then
  irs-buf get-le32 ntfs-indx-magic <> if false exit then
  irs-buf v-indx-sz apply-usa
;

: walk-index-node ( ihdr limit-end -- )
  wk-depth ntfs-max-depth >= if 2drop exit then
  over dup get-le32 + to wk-cur
  swap dup 4 + get-le32 + min to wk-end

  begin wk-cur d# 16 + wk-end u<= idx-found? 0= and while
    wk-cur 8 + get-le16 to wk-elen
    wk-elen d# 16 < wk-cur wk-elen + wk-end u> or if
      wk-end to wk-cur
    else
      wk-cur h# 0a + get-le16 to wk-klen
      wk-cur h# 0c + c@ to wk-flags
      0 to wk-cmp

      wk-flags 2 and 0= wk-klen d# 66 >= and if
        wk-cur h# 10 + to wk-fn
        wk-fn h# 40 + c@
        dup 2* d# 66 + wk-klen <= if
          idx-mode 0= if
            wk-fn h# 42 + swap idx-qname-a idx-qname-l utf16-cmp to wk-cmp
            wk-cmp 0= if
              wk-cur get-mft-idx to idx-found-mhi to idx-found-mlo
              true to idx-found?
            then
          else
            drop
          then
        else
          drop
        then
      then

      idx-found? 0= if
        wk-flags 1 and 0<>
        idx-mode 1 = wk-flags 2 and 0<> or wk-cmp 0> or and if
          wk-elen d# 24 >= if
            wk-cur wk-elen + 8 - get-le64
            v-indx-sz alloc-mem to wk-sub
            wk-sub 0<> if
              wk-sub idx-read-subnode if
                wk-cur >r wk-end >r wk-elen >r wk-klen >r wk-flags >r wk-sub >r wk-depth >r
                wk-depth 1+ to wk-depth
                wk-sub h# 18 + wk-sub v-indx-sz + recurse
                r> to wk-depth r> to wk-sub r> to wk-flags r> to wk-klen r> to wk-elen r> to wk-end r> to wk-cur
              then
              wk-sub v-indx-sz free-mem
            else
              2drop
            then
          then
        then
      then

      idx-found? 0= if
        wk-flags 2 and 0<> if
          wk-end to wk-cur
        else
          idx-mode 1 = wk-klen d# 66 >= and if
            wk-cur h# 10 + idx-print-entry
          then
          wk-cur wk-elen + to wk-cur
        then
      then
    then
  repeat
;

0 value td-ir-attr
0 value td-ia-ext
0 value td-ia-attr
0 value td-ir-sz
0 value td-ir-buf

: traverse-dir ( dir-rec mode qa ql -- flag )
  to idx-qname-l to idx-qname-a to idx-mode to idx-dir-rec
  false to idx-found?
  0 to wk-depth
  0 to idx-ia-init-lo 0 to idx-ia-init-hi
  0 to idx-ia-tot-lo 0 to idx-ia-tot-hi

  v-mft-sz alloc-mem to td-ia-ext
  td-ia-ext 0= if false exit then

  idx-dir-rec attr-idx-root " $I30" 0 0 td-ia-ext find-attr-ext 0= if
    td-ia-ext v-mft-sz free-mem false exit
  then
  to td-ir-attr
  td-ir-attr 8 + c@ 0<> if
    td-ia-ext v-mft-sz free-mem false exit
  then

  \ Copy $INDEX_ROOT payload out of td-ia-ext/idx-dir-rec safely (since
  \ find-attr-ext for $INDEX_ALLOCATION below may reuse td-ia-ext)
  td-ir-attr h# 10 + get-le32 to td-ir-sz
  td-ir-sz d# 32 < if
    td-ia-ext v-mft-sz free-mem false exit
  then
  td-ir-sz alloc-mem to td-ir-buf
  td-ir-buf 0= if td-ia-ext v-mft-sz free-mem false exit then
  td-ir-attr dup h# 14 + get-le16 + td-ir-buf td-ir-sz move

  \ Probe optional $INDEX_ALLOCATION ("$I30") metadata (init/total sizes)
  idx-dir-rec attr-idx-alloc " $I30" 0 0 td-ia-ext find-attr-ext if
    to td-ia-attr
    td-ia-attr 8 + c@ 0<> if
      td-ia-attr h# 38 + get-le64 to idx-ia-init-hi to idx-ia-init-lo
      td-ia-attr h# 30 + get-le64 to idx-ia-tot-hi to idx-ia-tot-lo
    then
  then
  td-ia-ext v-mft-sz free-mem

  td-ir-buf h# 10 + td-ir-buf td-ir-sz + walk-index-node
  td-ir-buf td-ir-sz free-mem
  idx-mode 1 = if true else idx-found? then
;

\ -------------------------------------------------------------------------
\ Path resolution
\ -------------------------------------------------------------------------

0 value pr-addr
0 value pr-len
0 value pr-cur-mlo
0 value pr-cur-mhi
0 value pr-comp-a
0 value pr-comp-l
0 value pr-sep-i
0 value pr-rec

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

: resolve-ntfs-path ( addr len rec-buf -- mlo mhi is-dir? true | false )
  to pr-rec to pr-len to pr-addr
  5 to pr-cur-mlo 0 to pr-cur-mhi
  begin
    pr-cur-mlo pr-cur-mhi pr-rec read-mft-rec-raw 0= if false exit then
    next-path-comp to pr-comp-l to pr-comp-a
    pr-comp-l 0= if
      pr-cur-mlo pr-cur-mhi
      pr-rec h# 16 + get-le16 2 and 0<>
      true exit
    then
    pr-rec h# 16 + get-le16 2 and 0= if false exit then
    pr-rec 0 pr-comp-a pr-comp-l traverse-dir 0= if false exit then
    idx-found-mlo to pr-cur-mlo
    idx-found-mhi to pr-cur-mhi
  again
;

\ -------------------------------------------------------------------------
\ Scratch temporaries for public methods
\ -------------------------------------------------------------------------

0 value prb-ih
0 value prb-ok?

0 value op-rec
0 value op-ext
0 value op-attr
0 value op-dir?

0 value rd-buf
0 value rd-rem
0 value rd-rec
0 value rd-got

0 value dr-ih
0 value dr-pa
0 value dr-pl
0 value dr-rec
0 value dr-dir?

: free-open-state ( -- )
  inst-mft0-buf ?dup if inst-mft-sz free-mem 0 to inst-mft0-buf then
  inst-vol-buf ?dup if d# 128 free-mem 0 to inst-vol-buf then
  inst-path-buf ?dup if d# 256 free-mem 0 to inst-path-buf then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 / OpenBIOS filesystem package methods
\ -------------------------------------------------------------------------

external

\ Static method: ( offs.lo offs.hi ih -- flag )
: probe ( offs.lo offs.hi ih -- flag )
  to prb-ih
  false to prb-ok?
  0 to v-mft0-buf
  prb-ih 0 mount-ntfs-volume if
    drop
    v-mft0-buf ?dup if v-mft-sz free-mem 0 to v-mft0-buf then
    true to prb-ok?
  then
  prb-ok?
;

\ Instance method: ( -- flag )
: open ( -- flag )
  my-parent 0= if false exit then
  0 to inst-mft0-buf
  0 to inst-vol-buf
  0 to inst-path-buf
  0 to inst-vol-len
  0 to inst-path-len
  0 to inst-file-mft-lo
  0 to inst-file-mft-hi
  0 to inst-file-size-lo
  0 to inst-file-size-hi
  0 to inst-file-init-lo
  0 to inst-file-init-hi
  0 to inst-file-pos-lo
  0 to inst-file-pos-hi
  false to inst-file-res?
  false to inst-is-dir?

  d# 128 alloc-mem to inst-vol-buf
  d# 256 alloc-mem to inst-path-buf
  inst-vol-buf 0= inst-path-buf 0= or if
    free-open-state false exit
  then
  inst-vol-buf d# 128 0 fill
  inst-path-buf d# 256 0 fill

  0 0 my-parent inst-vol-buf mount-ntfs-volume 0= if
    free-open-state false exit
  then
  to inst-vol-len
  save-inst-ctx

  v-mft-sz alloc-mem to op-rec
  v-mft-sz alloc-mem to op-ext
  op-rec 0= op-ext 0= or if
    op-rec ?dup if v-mft-sz free-mem 0 to op-rec then
    op-ext ?dup if v-mft-sz free-mem 0 to op-ext then
    free-open-state false exit
  then

  my-args op-rec resolve-ntfs-path 0= if
    op-rec v-mft-sz free-mem
    op-ext v-mft-sz free-mem
    free-open-state false exit
  then
  to op-dir? to inst-file-mft-hi to inst-file-mft-lo

  op-dir? if
    true to inst-is-dir?
  else
    false to inst-is-dir?
    op-rec attr-data 0 0 0 0 op-ext find-attr-ext 0= if
      op-rec v-mft-sz free-mem
      op-ext v-mft-sz free-mem
      free-open-state false exit
    then
    to op-attr
    op-attr h# 0c + get-le16 h# 4001 and 0<> if
      op-rec v-mft-sz free-mem
      op-ext v-mft-sz free-mem
      free-open-state false exit
    then
    op-attr 8 + c@ 0= if
      true to inst-file-res?
      op-attr h# 10 + get-le32 dup to inst-file-size-lo to inst-file-init-lo
      0 to inst-file-size-hi 0 to inst-file-init-hi
    else
      false to inst-file-res?
      op-attr h# 30 + get-le64 to inst-file-size-hi to inst-file-size-lo
      op-attr h# 38 + get-le64 to inst-file-init-hi to inst-file-init-lo
    then
  then

  op-rec v-mft-sz free-mem
  op-ext v-mft-sz free-mem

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
  inst-file-pos-lo inst-file-pos-hi
  inst-file-size-lo inst-file-size-hi du>= if 2drop 0 exit then
  inst-file-size-lo inst-file-size-hi
  inst-file-pos-lo inst-file-pos-hi d-
  if drop else min then
  dup 0<= if 2drop 0 exit then
  to rd-rem to rd-buf

  load-inst-ctx
  v-mft-sz alloc-mem to rd-rec
  rd-rec 0= if 0 exit then
  inst-file-mft-lo inst-file-mft-hi rd-rec read-mft-rec-raw 0= if
    rd-rec v-mft-sz free-mem 0 exit
  then

  rd-rec attr-data 0 0
  inst-file-pos-lo inst-file-pos-hi
  rd-buf rd-rem
  inst-file-init-lo inst-file-init-hi
  inst-file-size-lo inst-file-size-hi
  read-attr-stream to rd-got

  rd-rec v-mft-sz free-mem
  rd-got 0> if
    inst-file-pos-lo inst-file-pos-hi rd-got 0 d+
    to inst-file-pos-hi to inst-file-pos-lo
  then
  rd-got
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
  0 to inst-file-pos-lo 0 to inst-file-pos-hi
  inst-file-size-lo read
;

\ Instance method: ( -- n )
: block-size ( -- n )
  d# 512
;

\ Instance method: ( -- addr len )
: volume-name ( -- addr len )
  inst-vol-len 0> if
    inst-vol-buf inst-vol-len
  else
    0 0
  then
;

\ Instance method: ( -- addr len )
: get-path ( -- addr len )
  inst-path-buf inst-path-len
;

\ Instance method: ( -- addr len )
: get-fstype ( -- addr len )
  " NTFS"
;

\ Static method: ( path-str path-len ih -- )
: dir ( path-str path-len ih -- )
  to dr-ih to dr-pl to dr-pa
  0 to v-mft0-buf
  0 0 dr-ih 0 mount-ntfs-volume 0= if
    v-mft0-buf ?dup if v-mft-sz free-mem 0 to v-mft0-buf then
    exit
  then
  drop
  v-mft-sz alloc-mem to dr-rec
  dr-rec 0<> if
    dr-pa dr-pl dr-rec resolve-ntfs-path if
      to dr-dir? 2drop
      dr-dir? if
        cr
        dr-rec 1 0 0 traverse-dir drop
      then
    then
    dr-rec v-mft-sz free-mem
  then
  v-mft0-buf ?dup if v-mft-sz free-mem 0 to v-mft0-buf then
;

headerless

" register-fs-package" $find if
  my-self swap execute
else
  2drop
then

end0
