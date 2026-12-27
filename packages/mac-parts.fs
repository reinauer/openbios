\ tag: Apple Partition Map (mac-parts) support package
\
\ Parses Macintosh Driver Descriptor Maps (magic 0x4552 'ER') and Apple
\ Partition Map entries (magic 0x504d 'PM'), implementing CHRP PowerPC
\ bootable partition selection with Apple Open Firmware fallback
\ ("Apple_Boot", "Apple_Bootstrap", "Apple_HFS", "DOS_FAT_") and "%BOOT"
\ raw bootcode support.
\
\ Copyright (C) 2004-2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS implementation:
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" mac-parts" device-name

h# 4552 constant desc-map-sig          \ 'ER'
h# 504d constant desc-part-sig         \ 'PM'

\ pmPartStatus bit masks (Inside Macintosh Vol V)
h# 01 constant kPartValid
h# 02 constant kPartAllocated
h# 08 constant kPartBootValid
h# 10 constant kPartReadable
h# 13 constant kPartUsable             \ Valid | Allocated | Readable
h# 1b constant kPartBootable           \ Valid | Allocated | BootValid | Readable

\ Per-instance state (isolated per open via IEEE 1275 instance data)
0 instance value seek-xt
0 instance value read-xt
0 instance value write-xt
0 instance value tell-xt
0 instance value offs-lo
0 instance value offs-hi
0 instance value size-lo
0 instance value size-hi
0 instance value bootcode-addr
0 instance value bootcode-entry
0 instance value blksize
0 instance value filesystem-ph

\ Scratch instance state during open
0 instance value arg-str
0 instance value arg-len
0 instance value want-bootcode?
0 instance value par-buf
0 instance value map-cnt
0 instance value chrp-par
0 instance value apple-par
0 instance value sel-buf
0 instance value sel-len
0 instance value dev-blks

: parent-method ( str len -- xt | 0 )
  my-parent ?dup 0= if 2drop 0 exit then
  ihandle>phandle find-method 0= if
    0
  then
;

\ Unaligned big-endian 16-bit and 32-bit unsigned fetches
: be-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ swap bwjoin
;

: be-l@ ( addr -- u32 )
  dup 3 + c@
  over 2 + c@
  2 pick 1+ c@
  3 pick c@
  bljoin nip
;

\ Unsigned double comparison: d1 > d2
: du> ( d1.lo d1.hi d2.lo d2.hi -- flag )
  rot swap                             ( d1.lo d2.lo d1.hi d2.hi )
  2dup <> if
    u> nip nip exit
  then
  2drop u>
;

: $= ( a1 l1 a2 l2 -- equal? )
  rot over <> if
    2drop drop false exit
  then
  comp 0=
;

\ Length of NUL-terminated string bounded by `max`
: cstr-len ( addr max -- len )
  0 -rot                               ( len addr max )
  begin dup 0> while
    over c@ 0= if
      2drop exit
    then
    rot 1+ -rot
    swap 1+ swap 1-
  repeat
  2drop
;

: cstr= ( cstr max str len -- equal? )
  2swap over swap cstr-len             ( str len cstr clen )
  $=
;

: ascii-lower ( c -- c' )
  dup h# 41 >= over h# 5a <= and if
    h# 20 +
  then
;

\ Case-insensitive comparison of NUL-terminated field against lowercase string
: cstr-ci= ( cstr max str len -- equal? )
  2swap over swap cstr-len             ( str len cstr clen )
  rot over <> if                       ( str cstr clen )
    2drop drop false exit
  then
  true -rot                            ( str ok? cstr clen )
  0 ?do                                ( str ok? cstr )
    over i + c@ ascii-lower
    over i + c@ ascii-lower <> if
      swap drop false swap
    then
  loop
  drop nip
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

\ Read `len` bytes from parent at 64-bit byte offset (off.lo off.hi) into `buf`
: parent-read-at ( buf len off.lo off.hi -- ok? )
  seek-xt my-parent call-package drop
  dup >r read-xt my-parent call-package r> =
;

\ Read 144 bytes (covering through pmProcessor at +0x78..+0x87) of partition `idx`
: read-apm-entry ( idx -- ok? )
  blksize um*                          ( off.lo off.hi )
  par-buf h# 90 2swap parent-read-at
;

: apple-fallback-type? ( type-addr -- flag )
  dup d# 32 " Apple_Boot" cstr=
  over d# 32 " Apple_Bootstrap" cstr= or
  over d# 32 " Apple_HFS" cstr= or
  swap d# 32 " DOS_FAT_" cstr= or
;

\ Scan APM entries 1..map-cnt for CHRP PowerPC bootable partition and Apple OF
\ fallback partition ("Apple_Boot", "Apple_Bootstrap", "Apple_HFS", "DOS_FAT_").
: scan-apm-defaults ( -- )
  -1 to chrp-par
  -1 to apple-par
  map-cnt d# 256 min 1+ 1 ?do
    i read-apm-entry if
      par-buf be-w@ desc-part-sig =
      par-buf h# 0c + be-l@ 0<> and if
        \ Record first Apple OF fallback partition
        apple-par 0< if
          par-buf h# 30 + apple-fallback-type? if
            i to apple-par
          then
        then
        \ Check CHRP-compliant bootable PowerPC partition
        par-buf h# 58 + be-l@ kPartBootable and kPartBootable = if
          par-buf h# 78 + d# 16 " powerpc" cstr-ci= if
            i to chrp-par
          then
        then
      then
    then
  loop
;

\ Store "<parnum>" or "<parnum>,<argstr>" in "selected-partition-args" property
: set-selected-args ( parnum -- )
  base @ >r decimal
  0 <# #s #>                           ( num-str num-len )
  r> base !
  arg-len 0> if
    dup 1+ arg-len + to sel-len
    sel-len alloc-mem to sel-buf
    sel-buf 0= if 2drop exit then
    dup >r
    sel-buf swap move
    h# 2c sel-buf r@ + c!
    arg-str sel-buf r> + 1+ arg-len move
    sel-buf sel-len encode-string " selected-partition-args" property
    sel-buf sel-len free-mem
    0 to sel-buf
  else
    encode-string " selected-partition-args" property
  then
;

\ Try opening candidate partition `parnum` (1-based). Returns true on success.
: try-partition ( parnum -- ok? )
  dup 1 < over map-cnt > or if
    drop false exit
  then
  dup read-apm-entry 0= if
    drop false exit
  then
  par-buf be-w@ desc-part-sig <> if
    drop false exit
  then

  par-buf h# 08 + be-l@ blksize um* to offs-hi to offs-lo
  par-buf h# 0c + be-l@ blksize um* to size-hi to size-lo

  want-bootcode? if
    drop
    par-buf h# 60 + be-l@              ( pmBootSize )
    dup 0= if drop false exit then
    0 to size-hi to size-lo
    \ Adjust offset so 0 = start of bootcode
    par-buf h# 5c + be-l@ blksize um*
    offs-lo offs-hi d+ to offs-hi to offs-lo
    par-buf h# 64 + be-l@ to bootcode-addr
    par-buf h# 6c + be-l@ to bootcode-entry
    offs-lo offs-hi seek-xt my-parent call-package drop
    true exit
  then

  \ Probe for a filesystem at this partition's byte offset
  offs-lo offs-hi my-parent " find-filesystem" $call-parent
  ?dup if                              ( parnum ph )
    dup to filesystem-ph
    swap set-selected-args             ( ph )
    arg-len 0> if
      arg-str arg-len rot interpose
    else
      drop
    then
    offs-lo offs-hi seek-xt my-parent call-package drop
    true exit
  then

  drop
  offs-lo offs-hi seek-xt my-parent call-package drop
  \ Valid partition without a filesystem: succeed only if no filename requested
  arg-len 0=
;

external

\ ( block0 -- flag )
: probe ( block0 -- flag )
  be-w@ desc-map-sig =
;

\ ( -- flag )
: open ( -- flag )
  my-parent 0= if false exit then
  0 to filesystem-ph
  0 to bootcode-addr
  0 to bootcode-entry
  " read" parent-method to read-xt
  " seek" parent-method to seek-xt
  " write" parent-method to write-xt
  " tell" parent-method to tell-xt

  read-xt 0= seek-xt 0= or if
    false exit
  then

  my-args parse-args                   ( parnum arg-str arg-len )
  to arg-len to arg-str                ( parnum )
  arg-str arg-len " %BOOT" $= to want-bootcode?

  h# 90 alloc-mem dup 0= if
    nip exit
  then
  to par-buf                           ( parnum )

  \ Read Driver Descriptor Map (block 0, first 16 bytes suffice)
  par-buf d# 16 0 0 parent-read-at 0= if
    drop par-buf h# 90 free-mem false exit
  then
  par-buf be-w@ desc-map-sig <> if
    drop par-buf h# 90 free-mem false exit
  then

  par-buf 2 + be-w@ to blksize
  par-buf 4 + be-l@ to dev-blks

  \ Partition maps on hybrid CDs may use 512-byte APM blocks despite a 2048-byte
  \ sbBlockSize: check for 'PM' at byte 512.
  blksize h# 200 <> if
    par-buf 2 h# 200 0 parent-read-at if
      par-buf be-w@ desc-part-sig = if
        h# 200 to blksize
      then
    then
  then

  blksize 0= if
    drop par-buf h# 90 free-mem false exit
  then

  \ Verify partition map block 1 starts with 'PM' and grab pmMapBlkCnt
  1 read-apm-entry 0= if
    drop par-buf h# 90 free-mem false exit
  then
  par-buf be-w@ desc-part-sig <> if
    drop par-buf h# 90 free-mem false exit
  then
  par-buf 4 + be-l@ to map-cnt

  \ Per CHRP bindings, partition 0 selects the whole disk
  dup 0= if
    drop
    0 to offs-lo 0 to offs-hi
    dev-blks blksize um* to size-hi to size-lo
    par-buf h# 90 free-mem 0 to par-buf
    0 0 seek-xt my-parent call-package drop
    true exit
  then

  dup 0< if
    \ Omitted partition number: try CHRP PowerPC bootable, then Apple OF fallback
    drop scan-apm-defaults
    false
    chrp-par 0> if
      chrp-par try-partition or
    then
    dup 0= apple-par 0> and apple-par chrp-par <> and if
      drop apple-par try-partition
    then
  else
    try-partition
  then

  par-buf h# 90 free-mem 0 to par-buf
;

\ ( -- )
: close ( -- )
;

\ ( -- type offs.lo offs.hi size.lo size.hi )
: get-info ( -- type offs.lo offs.hi size.lo size.hi )
  -1 offs-lo offs-hi size-lo size-hi
;

\ ( -- size entry addr )
: get-bootcode-info ( -- size entry addr )
  size-lo bootcode-entry bootcode-addr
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
  \ On PPC Mac, the first partition chosen according to CHRP may not contain a FS
  filesystem-ph ?dup if
    " dir" rot find-method if
      my-self swap execute
      exit
    then
  then
  2drop ." mac-parts: Unable to determine filesystem" cr
;

headerless

" register-partition-package" $find if
  execute
else
  2drop
then

end0
