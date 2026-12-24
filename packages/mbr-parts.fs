\ tag: MBR (Master Boot Record) partition support package
\
\ Parses DOS/PC Master Boot Record primary partitions (1..4) and chained
\ Extended Boot Record logical partitions (5+), including PReP boot
\ partitions (type 0x41). Partition 0 is the whole disk.
\
\ Copyright (C) 2004-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" mbr-parts" device-name

\ Per-instance state (isolated per open via IEEE 1275 instance data)
0 instance value seek-xt
0 instance value read-xt
0 instance value write-xt
0 instance value tell-xt
0 instance value offs-lo
0 instance value offs-hi
0 instance value size-lo
0 instance value size-hi
0 instance value part-type
0 instance value filesystem-ph

\ Scratch instance state during open
0 instance value mbr-buf
0 instance value arg-str
0 instance value arg-len
0 instance value ext-start
0 instance value cur-table

: parent-method ( str len -- xt | 0 )
  my-parent ?dup 0= if 2drop 0 exit then
  ihandle>phandle find-method 0= if
    0
  then
;

\ Unaligned little-endian 32-bit fetch (safe on strict-alignment CPUs)
: le-l@ ( addr -- u32 )
  dup c@
  over 1+ c@
  2 pick 2 + c@
  3 pick 3 + c@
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

: has-mbr-magic? ( buf -- flag )
  dup h# 1fe + c@ h# 55 =
  swap h# 1ff + c@ h# aa = and
;

: extended-type? ( type -- flag )
  dup 5 = over h# 0f = or swap h# 85 = or
;

: part-entry ( buf idx -- entry-addr )
  4 lshift h# 1be + +
;

\ Make sure at least one of the 4 primary partition entries is non-empty
\ (some CDs carry an empty 0x55AA table, e.g. MorphOS).
: has-valid-part? ( buf -- flag )
  false 4 0 do
    over i part-entry 4 + c@ 0<> or
  loop
  nip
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

: read-sector ( lba -- ok? )
  h# 200 um* seek-xt my-parent call-package drop
  mbr-buf h# 200 read-xt my-parent call-package h# 200 =
;

: select-entry ( base-lba entry -- ok? )
  dup 4 + c@                           ( base entry type )
  dup 0= over extended-type? or if
    2drop drop false exit
  then
  to part-type                         ( base entry )
  dup h# 0c + le-l@                    ( base entry count )
  dup 0= if
    2drop drop false exit
  then
  h# 200 um* to size-hi to size-lo     ( base entry )
  8 + le-l@ +                          ( abs-lba )
  h# 200 um* to offs-hi to offs-lo
  true
;

: select-whole-disk ( -- )
  0 to part-type
  0 to offs-lo 0 to offs-hi
  -1 to size-lo -1 1 rshift to size-hi
;

\ Choose default primary partition when parnum is omitted (CHRP: first active
\ bootable non-extended partition, else first valid non-extended partition).
: find-default-part ( -- idx | -1 )
  -1 4 0 do
    mbr-buf i part-entry
    dup c@ h# 80 =                     ( res entry active? )
    over 4 + c@ dup 0<> swap extended-type? 0= and and
    swap h# 0c + le-l@ 0<> and if
      dup 0< if drop i then
    then
  loop
  dup 0>= if exit then
  4 0 do
    mbr-buf i part-entry
    dup 4 + c@ dup 0<> swap extended-type? 0= and
    swap h# 0c + le-l@ 0<> and if
      dup 0< if drop i then
    then
  loop
;

\ Locate logical partition `parnum` (>= 5) by walking the EBR chain.
: find-logical-part ( parnum -- ok? )
  \ Find the primary extended partition container in LBA 0
  -1 4 0 do
    mbr-buf i part-entry 4 + c@ extended-type? if
      dup 0< if drop i then
    then
  loop
  dup 0< if 2drop false exit then

  mbr-buf swap part-entry 8 + le-l@
  dup 0= if 2drop false exit then
  dup to ext-start
  to cur-table

  5                                    ( target cur-part )
  false -rot                           ( found? target cur-part )
  begin
    2dup >=                            ( found? target cur-part cur<=target )
    3 pick 0= and                      ( ... and not found )
    over d# 64 < and                   ( ... and safety limit )
  while
    cur-table read-sector 0= if
      2drop exit                       ( false )
    then
    mbr-buf has-mbr-magic? 0= if
      2drop exit                       ( false )
    then
    2dup = if
      \ First EBR entry describes this logical partition
      cur-table mbr-buf 0 part-entry select-entry if
        rot drop true -rot
      else
        2drop exit                     ( false )
      then
    else
      \ Second EBR entry links to the next EBR relative to ext-start
      mbr-buf 1 part-entry
      dup 4 + c@ extended-type? 0= if
        drop 2drop exit                ( false )
      then
      8 + le-l@ dup 0= if
        drop 2drop exit                ( false )
      then
      ext-start + to cur-table
      1+
    then
  repeat
  2drop
;

external

\ ( block0 -- flag )
: probe ( block0 -- flag )
  dup has-mbr-magic? if
    has-valid-part?
  else
    drop false
  then
;

\ ( -- flag )
: open ( -- flag )
  my-parent 0= if false exit then
  0 to filesystem-ph
  0 to part-type
  " read" parent-method to read-xt
  " seek" parent-method to seek-xt
  " write" parent-method to write-xt
  " tell" parent-method to tell-xt

  read-xt 0= seek-xt 0= or if
    false exit
  then

  my-args parse-args                   ( parnum arg-str arg-len )
  to arg-len to arg-str                ( parnum )

  h# 200 alloc-mem dup 0= if
    nip exit
  then
  to mbr-buf                           ( parnum )

  0 read-sector 0= if
    drop mbr-buf h# 200 free-mem false exit
  then

  mbr-buf has-mbr-magic? 0= if
    drop mbr-buf h# 200 free-mem false exit
  then

  dup 0< if
    drop find-default-part
    dup 0< if
      drop mbr-buf h# 200 free-mem false exit
    then
    1+
  then

  ?dup if
    dup 5 < if
      0 swap 1- mbr-buf swap part-entry select-entry
    else
      find-logical-part
    then
  else
    select-whole-disk true
  then

  mbr-buf h# 200 free-mem
  0 to mbr-buf

  0= if
    false exit
  then

  \ If PReP boot partition (0x41), succeed immediately without FS probe
  part-type h# 41 = if
    offs-lo offs-hi seek-xt my-parent call-package drop
    true exit
  then

  \ Probe for a filesystem at this partition's offset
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
  h# 200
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
  2drop ." mbr-parts: Unable to determine filesystem" cr
;

headerless

" register-partition-package" $find if
  execute
else
  2drop
then

end0
