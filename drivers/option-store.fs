\ tag: options of coreboot in the flash
\
\ coreboot reads its options from the region SMMSTORE, which has the format
\ of the UEFI variables of edk2: the header of a firmware volume, the header
\ of the store, and one record behind the other. A changed variable gets a
\ new record, and the state of the old one tells that it is not valid any
\ more. That only needs bits that change from one to zero. When there is no
\ room left, the region is erased and written again with what is valid.
\
\ Variables of others in the same region are kept.
\
\ This is a part of nor-flash.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

d# 72 constant /volume-head
d# 28 constant /store-head
/volume-head /store-head + constant /os-head
h# 10000 constant /os-block            \ coreboot counts in these
d# 60 constant /var-head-max

\ States of a record. Each clears one more bit.
h# 7f constant VAR-HEAD                \ the header is complete
h# 3f constant VAR-ADDED               \ all is complete
h# fe constant VAR-REPLACING           \ masks
h# fd constant VAR-GONE

0 value os-offset                      \ of the region
0 value os-size
0 value os-end                         \ offset behind the last record
0 value /var-head

/os-head buffer: os-head
/var-head-max buffer: vh               \ header of the current record
0 value os-pos                         \ and its offset
d# 128 constant /os-name
/os-name 2* buffer: os-name            \ name of the option, in UTF-16
0 value os-nlen
/os-name 2* buffer: os-check
0 value os-found
0 value os-free
4 buffer: os-long

create coreboot-guid
  h# 1d c, h# 4c c, h# ae c, h# ce c, h# 5b c, h# 33 c, h# 85 c, h# 46 c,
  h# a4 c, h# a0 c, h# fc c, h# 4a c, h# 94 c, h# ee c, h# a0 c, h# 85 c,
create auth-store-guid
  h# 78 c, h# 2c c, h# f3 c, h# aa c, h# 7b c, h# 94 c, h# 9a c, h# 43 c,
  h# a1 c, h# 80 c, h# 2e c, h# 14 c, h# 4e c, h# c3 c, h# 77 c, h# 92 c,
create plain-store-guid
  h# 16 c, h# 36 c, h# cf c, h# dd c, h# 75 c, h# 32 c, h# 64 c, h# 41 c,
  h# 98 c, h# b6 c, h# fe c, h# 85 c, h# 70 c, h# 7f c, h# fe c, h# 7d c,
create volume-guid
  h# 8d c, h# 2b c, h# f1 c, h# ff c, h# 96 c, h# 76 c, h# 8b c, h# 4c c,
  h# a9 c, h# 85 c, h# 27 c, h# 47 c, h# 07 c, h# 5b c, h# 4f c, h# 50 c,

: aligned4 ( n -- n' ) 3 + 3 invert and ;
: le-w! ( u16 addr -- ) >r wbsplit r@ 1+ c! r> c! ;

: words-sum ( addr len -- u16 )
  0 -rot bounds ?do i le-w@ + 2 +loop h# ffff and
;

\ --- Headers ---

: volume-head? ( -- flag )
  os-head d# 16 + volume-guid d# 16 same-bytes?
  os-head d# 40 + " _FVH" drop 4 same-bytes? and
  os-head d# 32 + le-l@ os-size u<= and
  os-head d# 48 + le-w@ /volume-head = and
  os-head /volume-head words-sum 0= and
;

: store-head? ( -- flag )
  os-head /volume-head +
  dup auth-store-guid d# 16 same-bytes? if
    d# 60 to /var-head
  else
    dup plain-store-guid d# 16 same-bytes? 0= if drop false exit then
    d# 32 to /var-head
  then
  dup d# 20 + le-w@ h# fe5a <> if drop false exit then  \ formatted, healthy
  d# 16 + le-l@                        ( size )
  dup /store-head u<= over os-size /volume-head - u> or if drop false exit then
  os-offset /volume-head + + to os-end
  true
;

: store? ( -- flag )
  os-size 0= if false exit then
  os-head os-offset /os-head chip-read 0= if false exit then
  volume-head? if store-head? else false then
;

: make-head ( -- )
  os-head /os-head 0 fill
  volume-guid os-head d# 16 + d# 16 move
  os-size os-head d# 32 + le-l!
  " _FVH" os-head d# 40 + swap move
  h# e36 os-head d# 44 + le-l!         \ can be read and written, erased is 1
  /volume-head os-head d# 48 + le-w!
  2 os-head d# 55 + c!                 \ revision
  os-size /os-block / dup os-head d# 56 + le-l!
  /os-block os-head d# 60 + le-l!
  0 os-head /volume-head words-sum - h# ffff and os-head d# 50 + le-w!
  \ edk2 needs half of the blocks, and one more, to replace the store
  dup 2/ - 1- /os-block * /volume-head -
  os-head /volume-head +               ( size addr )
  /var-head d# 32 = if plain-store-guid else auth-store-guid then
  over d# 16 move
  tuck d# 16 + le-l!
  h# fe5a swap d# 20 + le-w!
;

\ --- Writing ---

0 value ow-buf
0 value ow-off
0 value ow-len

\ The driver writes units of 8 bytes, so take what is around it from the
\ flash. The result is read again.
: os-write ( addr offset len -- ok? )
  2dup + 7 + 7 invert and              ( addr offset len end )
  2 pick 7 invert and dup to ow-off - to ow-len
  ow-len alloc-mem to ow-buf
  ow-buf ow-off ow-len chip-read if
    -rot ow-off - ow-buf + rot move    ( )
    ow-buf ow-off ow-len chip-program
  else
    3drop false
  then                                 ( ok? )
  ow-len alloc-mem >r
  r@ ow-off ow-len chip-read and
  r@ ow-buf ow-len same-bytes? and
  r> ow-len free-mem
  ow-buf ow-len free-mem
;

\ From the end, so that the header is there as long as anything is
: os-erase ( -- ok? )
  true os-size begin dup while         ( ok? offset )
    /block - dup os-offset + chip-erase rot and swap
  repeat drop
;

\ Read in pieces, the region is larger than the buffers here
: os-blank? ( -- flag )
  os-offset os-size bounds ?do
    os-check i h# 80 chip-read 0= if false unloop exit then
    os-check h# 80 bounds do
      i c@ h# ff <> if unloop unloop false exit then
    loop
  h# 80 +loop
  true
;

: os-format ( -- ok? )
  os-size /os-block / 3 < if false exit then
  os-blank? 0= if os-erase 0= if false exit then then
  make-head
  os-head os-offset /os-head os-write
  if store? else false then
;

\ --- Records ---

: vh-name-size ( -- n ) vh /var-head + d# 24 - le-l@ ;
: vh-data-size ( -- n ) vh /var-head + d# 20 - le-l@ ;
: vh-guid ( -- addr ) vh /var-head + d# 16 - ;
: vh-state ( -- b ) vh 2+ c@ ;
: vh-size ( -- n ) /var-head vh-name-size + vh-data-size + aligned4 ;

\ Read the header at os-pos
: record? ( -- flag )
  os-pos /var-head + os-end u> if false exit then
  vh os-pos /var-head chip-read 0= if false exit then
  vh le-w@ h# 55aa <> if false exit then
  vh-name-size os-size u< vh-data-size os-size u< and if
    os-pos vh-size + os-end u<=
  else
    false
  then
;

: first-record ( -- ) os-offset /os-head + to os-pos ;
: next-record ( -- ) os-pos vh-size + to os-pos ;

: valid-state? ( -- flag )
  vh-state VAR-ADDED = vh-state VAR-ADDED VAR-REPLACING and = or
;

: this-name? ( -- flag )
  valid-state? 0= if false exit then
  vh-guid coreboot-guid d# 16 same-bytes? 0= if false exit then
  vh-name-size os-nlen <> if false exit then
  os-check os-pos /var-head + os-nlen chip-read 0= if false exit then
  os-check os-name os-nlen same-bytes?
;

: name! ( name name-len -- ok? )
  dup /os-name >= if 2drop false exit then
  os-name /os-name 2* 0 fill
  dup 1+ 2* to os-nlen
  0 ?do dup i + c@ os-name i 2* + c! loop drop true
;

\ The offset of the record, and of the free space. A record that was about to
\ be replaced counts if there is no new one.
: find-record ( -- )
  0 to os-found
  first-record begin record? while
    this-name? if
      vh-state VAR-ADDED = os-found 0= or if os-pos to os-found then
    then
    next-record
  repeat
  os-pos to os-free
;

: state! ( mask offset -- ok? )        \ clear bits
  2+ dup os-check swap 1 chip-read 0= if 2drop false exit then
  swap os-check c@ and os-check c!
  os-check swap 1 os-write
;

\ All records with the name, but not the one at an offset
: drop-records ( except -- ok? )
  true
  first-record begin record? while     ( except ok? )
    this-name? os-pos 3 pick <> and if VAR-GONE os-pos state! and then
    next-record
  repeat
  nip
;

\ --- Make room ---

0 value cp-buf
0 value cp-size
0 value cp-len

: os-compact ( -- ok? )
  os-end os-offset /os-head + - to cp-size
  cp-size alloc-mem to cp-buf
  0 to cp-len
  true
  first-record begin record? while     ( ok? )
    valid-state? if
      cp-buf cp-len + os-pos vh-size chip-read and
      cp-len vh-size + to cp-len
    then
    next-record
  repeat
  \ Do not erase anything that could not be read
  dup if drop os-erase then
  dup if drop os-head os-offset /os-head os-write then
  dup cp-len 0<> and if
    drop cp-buf os-offset /os-head + cp-len os-write
  then
  cp-buf cp-size free-mem
  find-record
;

: room? ( -- flag )
  os-free /var-head + os-nlen + 4 + aligned4 os-end u<=
;

\ The state is not written before the data, so that a record is complete or
\ not there after a loss of power
: add-record ( n -- ok? )
  os-long le-l!
  vh /var-head-max h# ff fill
  h# 55aa vh le-w!
  7 vh 4 + le-l!                       \ non-volatile, for boot and runtime
  os-nlen vh /var-head + d# 24 - le-l!
  4 vh /var-head + d# 20 - le-l!
  coreboot-guid vh-guid d# 16 move
  vh os-free /var-head os-write 0= if false exit then
  VAR-HEAD os-free state! 0= if false exit then
  os-name os-free /var-head + os-nlen os-write 0= if false exit then
  os-long os-free /var-head + os-nlen + 4 os-write 0= if false exit then
  VAR-ADDED os-free state!
;

\ --- For the setup screen ---

: option@ ( name name-len -- n true | false )
  name! 0= if false exit then
  store? 0= if false exit then
  find-record
  os-found dup if to os-pos record? then 0= if false exit then
  vh-data-size 4 <> if false exit then
  os-long os-pos /var-head + vh-name-size + 4 chip-read
  dup if drop os-long le-l@ true then
;

: (put-option) ( n -- ok? )
  store? 0= if os-format 0= if drop false exit then then
  find-record
  room? 0= if
    os-compact room? and 0= if drop false exit then
  then
  os-found if
    VAR-REPLACING os-found state! 0= if drop false exit then
  then
  add-record if os-free drop-records else false then
;

: option! ( n name name-len -- ok? )
  2dup option@ if                      ( n name name-len old )
    3 pick = if 3drop true exit then
  then
  name! 0= if drop false exit then
  chip-unlock 0= if drop false exit then
  (put-option) chip-lock
;

: option-clear ( name name-len -- ok? )
  name! 0= if false exit then
  store? 0= if true exit then
  chip-unlock 0= if false exit then
  0 drop-records chip-lock
;

\ Can options be stored?
: options? ( -- flag )
  chip-unlock dup if chip-lock then
;

: option-store-init ( -- )
  " (option@)" (find-xt) if exit then
  \ With more in that region, only a part of it is for the options
  " SMMSTORE_OPTIONS" find-region 0= if
    " SMMSTORE" find-region 0= if exit then
  then
  dup /os-block 1- and if 2drop exit then
  to os-size to os-offset
  " (option@)"     ['] option@      (is-user-word)
  " (option!)"     ['] option!      (is-user-word)
  " (option-clear)" ['] option-clear (is-user-word)
  " (options?)"    ['] options?     (is-user-word)
;
