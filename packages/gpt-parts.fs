\ tag: UEFI GPT (GUID Partition Table) support package
\
\ Parses UEFI GUID Partition Tables (Protective MBR + LBA 1 "EFI PART"
\ header with IEEE 802.3 CRC32 verification and 64-bit LBA partition
\ entries), supporting 512-byte and 4096-byte sectors on both 32-bit
\ and 64-bit architectures.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" gpt-parts" device-name

\ Unsigned 32-bit constants built via wljoin so bit 31 is never sign-extended
\ on 64-bit targets (IEEE 1275 P1275.6 b(lit) sign-extends 32-bit literals).
h# ffff h# ffff wljoin constant u32-mask
h# 8320 h# edb8 wljoin constant crc32-poly

\ Per-instance state (isolated per open via IEEE 1275 instance data)
0 instance value seek-xt
0 instance value read-xt
0 instance value write-xt
0 instance value tell-xt
0 instance value blksize
0 instance value offs-lo
0 instance value offs-hi
0 instance value size-lo
0 instance value size-hi
0 instance value part-type
0 instance value filesystem-ph

\ Scratch instance state during open
0 instance value arg-str
0 instance value arg-len
0 instance value part-lba-lo
0 instance value part-lba-hi
0 instance value first-lba-lo
0 instance value first-lba-hi
0 instance value last-lba-lo
0 instance value last-lba-hi
0 instance value num-entries
0 instance value entry-size
0 instance value is-prep?

: parent-method ( str len -- xt | 0 )
  my-parent ?dup 0= if 2drop 0 exit then
  ihandle>phandle find-method 0= if
    0
  then
;

\ Unaligned little-endian 32-bit unsigned fetch (safe on strict-alignment CPUs)
: le-l@ ( addr -- u32 )
  dup c@
  over 1+ c@
  2 pick 2 + c@
  3 pick 3 + c@
  bljoin nip
;

\ Unaligned little-endian 64-bit unsigned fetch as a native double (lo hi).
\ On 32-bit cells: ( u32.lo u32.hi ). On 64-bit cells: ( u64 0 ).
: le64@ ( addr -- d.lo d.hi )
  dup le-l@ swap 4 + le-l@
  /n 8 = if
    d# 32 lshift or 0
  then
;

\ Multiply native unsigned double by single unsigned integer
: d*u ( d.lo d.hi u -- res.lo res.hi )
  tuck * >r
  um* r> +
;

\ Unsigned double comparison: d1 > d2
: du> ( d1.lo d1.hi d2.lo d2.hi -- flag )
  rot swap                             ( d1.lo d2.lo d1.hi d2.hi )
  2dup <> if
    u> nip nip exit
  then
  2drop u>
;

\ IEEE 802.3 CRC32 (bit-by-bit, 32-bit unsigned on both 32-bit and 64-bit)
: crc32-byte ( crc byte -- crc' )
  xor
  8 0 do
    dup 1 and if
      1 rshift crc32-poly xor
    else
      1 rshift
    then
  loop
;

: crc32 ( addr len -- crc )
  u32-mask -rot
  bounds ?do
    i c@ crc32-byte
  loop
  u32-mask xor
;

\ Check Protective MBR: 0x55AA signature and at least one entry with type 0xEE
: protective-mbr? ( block0 -- flag )
  dup h# 1fe + c@ h# 55 <> if drop false exit then
  dup h# 1ff + c@ h# aa <> if drop false exit then
  false 4 0 do
    over i 4 lshift h# 1c2 + + c@ h# ee = or
  loop
  nip
;

\ Validate a GPT header buffer read from LBA 1.
: gpt-header-valid? ( hdr blksize -- ok? )
  over " EFI PART" comp 0<> if
    2drop false exit
  then
  over h# 0c + le-l@                   ( hdr blksize hdr-size )
  dup d# 92 < over 3 pick > or if
    2drop drop false exit
  then
  nip                                  ( hdr hdr-size )
  over h# 50 + le-l@ 0= if             \ NumberOfPartitionEntries > 0
    2drop false exit
  then
  over h# 54 + le-l@                   \ SizeOfPartitionEntry in [128..4096]
  dup d# 128 < swap h# 1000 > or if
    2drop false exit
  then
  \ Verify IEEE 802.3 HeaderCRC32 over hdr-size bytes with +0x10..+0x13 zeroed
  over h# 10 + le-l@                   ( hdr hdr-size stored-crc )
  2 pick h# 10 + 4 0 fill
  -rot crc32                           ( stored-crc calc-crc )
  =
;

: detect-blksize ( ih -- size )
  dup ihandle>phandle " block-size" rot find-method if
    swap call-package
    dup h# 200 < over h# 1000 > or if drop h# 200 then
  else
    drop h# 200
  then
;

: digit? ( c -- flag )
  h# 30 - dup 0>= swap d# 9 <= and
;

\ Parse unsigned decimal integer string: ( str len -- u true | false )
: parse-dec ( str len -- u true | false )
  dup 0= if 2drop false exit then
  true -rot 0 >r                       ( ok? addr len  R: acc )
  begin dup 0> 3 pick and while
    over c@ h# 30 -
    dup 0< over d# 9 > or if
      drop rot drop false -rot
    else
      r> d# 10 * + >r
      swap 1+ swap 1-
    then
  repeat
  2drop r> swap
  dup 0= if nip then
;

\ Accepted argument syntax: [(id)][,][filespec]
\ Returns ( parnum arg-str arg-len ), where parnum = -1 if omitted.
: parse-args ( str len -- parnum arg-str arg-len )
  dup 0= if -1 -rot exit then
  over c@ dup digit? swap h# 2c = or if
    h# 2c left-parse-string            ( arg-str arg-len par-str par-len )
    parse-dec if
      -rot
    else
      -1 -rot
    then
  else
    -1 -rot
  then
;

\ Compare 16-byte GUID at `addr` against 4 little-endian 32-bit words
: guid-match? ( addr w0 w1 w2 w3 -- flag )
  >r >r >r >r                          ( addr  R: w3 w2 w1 w0 )
  dup le-l@ r> =
  over 4 + le-l@ r> = and
  over 8 + le-l@ r> = and
  swap h# 0c + le-l@ r> = and
;

: guid-zero? ( addr -- flag )
  0 0 0 0 guid-match?
;

\ EFI System Partition: C12A7328-F81F-11D2-BA4B-00A0C93EC93B
: guid-esp? ( addr -- flag )
  h# 7328 h# c12a wljoin
  h# f81f h# 11d2 wljoin
  h# 4bba h# a000 wljoin
  h# 3ec9 h# 3bc9 wljoin
  guid-match?
;

\ PowerPC PReP Boot: 9E1A2D38-C612-4316-AA26-8B49521E5A8B
: guid-prep? ( addr -- flag )
  h# 2d38 h# 9e1a wljoin
  h# c612 h# 4316 wljoin
  h# 26aa h# 498b wljoin
  h# 1e52 h# 8b5a wljoin
  guid-match?
;

\ Read GPT partition entry `idx` (0-based, 128 bytes) into `buf`
: read-gpt-entry ( idx buf -- ok? )
  swap entry-size um*                  ( buf byte-off.lo byte-off.hi )
  part-lba-lo part-lba-hi blksize d*u  ( buf byte-off.lo byte-off.hi tbl.lo tbl.hi )
  d+                                   ( buf abs.lo abs.hi )
  seek-xt my-parent call-package drop
  d# 128 read-xt my-parent call-package d# 128 =
;

\ Validate and load partition geometry from 128-byte GPT entry buffer
: select-gpt-entry ( entry -- ok? )
  dup guid-zero? if drop false exit then
  dup h# 20 + le64@                    ( entry start.lo start.hi )
  2 pick h# 28 + le64@                 ( entry start.lo start.hi end.lo end.hi )
  \ Verify start <= end
  3 pick 3 pick 3 pick 3 pick du> if
    2drop 2drop drop false exit
  then
  \ Verify start >= first-usable and end <= last-usable
  first-lba-lo first-lba-hi 5 pick 5 pick du> if
    2drop 2drop drop false exit
  then
  2dup last-lba-lo last-lba-hi du> if
    2drop 2drop drop false exit
  then
  \ size = (end - start + 1) * blksize
  2over d- 1 0 d+ blksize d*u to size-hi to size-lo
  \ offs = start * blksize
  blksize d*u to offs-hi to offs-lo
  dup guid-prep? dup to is-prep? if
    drop h# 41 to part-type
  else
    guid-esp? if h# ef else 0 then to part-type
  then
  true
;

\ Scan GPT entries for default bootable partition when parnum <= 0:
\ Pass 1: PReP GUID, EFI System Partition GUID, or Legacy BIOS Bootable bit 2.
\ Pass 2: First non-empty valid partition entry.
: find-default-gpt ( entry-buf -- ok? )
  false num-entries 0 do               ( buf found? )
    dup 0= if
      over i swap read-gpt-entry if
        over dup guid-zero? 0= if
          dup guid-prep?
          over guid-esp? or
          swap h# 30 + c@ 4 and 0<> or if
            over select-gpt-entry if
              drop true
            then
          then
        else
          drop
        then
      then
    then
  loop
  dup if nip exit then
  num-entries 0 do                     ( buf found? )
    dup 0= if
      over i swap read-gpt-entry if
        over select-gpt-entry if
          drop true
        then
      then
    then
  loop
  nip
;

: select-whole-disk ( -- )
  0 to offs-lo 0 to offs-hi
  -1 to size-lo -1 1 rshift to size-hi
;

external

\ ( block0 -- flag )
: probe ( block0 -- flag )
  protective-mbr? 0= if
    false exit
  then
  my-self 0= if
    true exit
  then
  \ Verify LBA 1 actually holds a valid "EFI PART" GPT header so hybrid or
  \ stray 0xEE MBRs fall through cleanly to mbr-parts.
  my-self detect-blksize               ( bsz )
  dup alloc-mem dup 0= if
    nip exit
  then                                 ( bsz hdr )
  over 0 " seek" my-self $call-method drop
  dup 2 pick " read" my-self $call-method
  2 pick = if
    dup 2 pick gpt-header-valid?
  else
    false
  then                                 ( bsz hdr ok? )
  -rot swap free-mem
;

\ ( -- flag )
: open ( -- flag )
  my-parent 0= if false exit then
  0 to filesystem-ph
  0 to part-type
  false to is-prep?
  " read" parent-method to read-xt
  " seek" parent-method to seek-xt
  " write" parent-method to write-xt
  " tell" parent-method to tell-xt

  read-xt 0= seek-xt 0= or if
    false exit
  then

  my-parent detect-blksize to blksize

  my-args parse-args                   ( parnum arg-str arg-len )
  to arg-len to arg-str                ( parnum )

  \ Read and validate GPT header at LBA 1
  blksize alloc-mem dup 0= if
    nip exit
  then                                 ( parnum hdr )
  blksize 0 seek-xt my-parent call-package drop
  dup blksize read-xt my-parent call-package blksize <> if
    blksize free-mem drop false exit
  then
  dup blksize gpt-header-valid? 0= if
    blksize free-mem drop false exit
  then

  dup h# 28 + le64@ to first-lba-hi to first-lba-lo
  dup h# 30 + le64@ to last-lba-hi to last-lba-lo
  dup h# 48 + le64@ to part-lba-hi to part-lba-lo
  dup h# 50 + le-l@ d# 1024 min to num-entries
  dup h# 54 + le-l@ to entry-size
  blksize free-mem                     ( parnum )

  d# 128 alloc-mem dup 0= if
    nip exit
  then                                 ( parnum entry-buf )

  over 0= if
    nip select-whole-disk true         ( entry-buf ok? )
  else
    over 0> if
      swap 1- dup num-entries u>= if   ( entry-buf idx )
        drop d# 128 free-mem false exit
      then
      over read-gpt-entry if           ( entry-buf )
        dup select-gpt-entry
      else
        false
      then
    else
      nip dup find-default-gpt         ( entry-buf ok? )
    then
  then

  swap d# 128 free-mem                 ( ok? )
  0= if
    false exit
  then

  \ PReP boot partition skips filesystem probing
  is-prep? if
    offs-lo offs-hi seek-xt my-parent call-package drop
    true exit
  then

  \ Probe for a filesystem at this partition's byte offset
  offs-lo offs-hi my-parent " find-filesystem" $call-parent
  ?dup if
    dup to filesystem-ph
    arg-len 0> if
      arg-str arg-len rot interpose
    else
      drop
    then
  then

  offs-lo offs-hi seek-xt my-parent call-package drop
  true
;

\ ( -- )
: close ( -- )
;

\ ( -- type offs.lo offs.hi size.lo size.hi )
: get-info ( -- type offs.lo offs.hi size.lo size.hi )
  part-type offs-lo offs-hi size-lo size-hi
;

\ ( -- block-size )
: block-size ( -- size )
  blksize
;

\ ( d.rel -- d.abs )
: offset ( d.rel -- d.abs )
  offs-lo offs-hi d+
;

\ ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  2dup size-lo size-hi du> if
    2drop -1 exit
  then
  offs-lo offs-hi d+
  seek-xt my-parent call-package
;

\ ( -- pos.lo pos.hi )
: tell ( -- pos.lo pos.hi )
  tell-xt ?dup if
    my-parent call-package
    offs-lo offs-hi d-
  else
    0 0
  then
;

\ ( buf len -- actual )
: read ( buf len -- actual )
  read-xt my-parent call-package
;

\ ( buf len -- actual )
: write ( buf len -- actual )
  write-xt ?dup if
    my-parent call-package
  else
    2drop -1
  then
;

\ ( addr -- size )
: load ( addr -- size )
  " (load-dev)" $find if
    my-self swap execute
  else
    2drop drop 0
  then
;

\ ( path-str path-len -- )
: dir ( path-str path-len -- )
  filesystem-ph ?dup if
    " dir" rot find-method if
      my-self swap execute
      exit
    then
  then
  2drop ." gpt-parts: Unable to determine filesystem" cr
;

headerless

" register-partition-package" $find if
  execute
else
  2drop
then

end0
