\ tag: common part of the NOR flash drivers
\
\ Finds the regions for our settings in the flash map (FMAP), and keeps the
\ NVRAM of packages/nvram.fs in one of them. Nothing outside of these regions
\ is ever written.
\
\ A driver loads this file after defining
\   chip-read    ( addr offset len -- ok? )
\   chip-program ( addr offset len -- ok? )  offset and len are multiples of 8
\   chip-erase   ( offset -- ok? )           erases one block
\   chip-unlock  ( -- ok? )                  before the first of these two
\   chip-lock    ( -- )                      after the last of them
\   chip-efi     ( -- registers type )       for lib/efi/runtime/flash.c
\   /block                                   size of an erase block
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

" find-dev" (find-xt) value find-dev-xt

: le-w@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: le-l@ ( addr -- u32 ) dup le-w@ swap 2+ le-w@ wljoin ;
: le-l! ( u32 addr -- )
  >r lbsplit r@ 3 + c! r@ 2+ c! r@ 1+ c! r> c!
;

: same-bytes? ( addr1 addr2 len -- flag ) comp 0= ;

\ -------------------------------------------------------------------------
\ Flash map
\ -------------------------------------------------------------------------

d# 56 constant /fmap-head
d# 42 constant /fmap-area
d# 256 constant max-areas

0 value fmap                           \ copy of the flash map, or 0
0 value fmap-areas

: fmap-size ( -- size ) fmap d# 18 + le-l@ ;

: fmap-head? ( addr -- flag )
  dup " __FMAP__" drop 8 same-bytes?
  swap d# 54 + le-w@ max-areas <= and
;

\ Take over the flash map at an offset of the chip
: load-fmap ( offset -- ok? )
  /fmap-head alloc-mem                 ( offset head )
  2dup swap /fmap-head chip-read if dup fmap-head? else false then
  0= if /fmap-head free-mem drop false exit then
  dup d# 54 + le-w@ to fmap-areas
  /fmap-head free-mem                  ( offset )
  fmap-areas /fmap-area * /fmap-head + dup alloc-mem to fmap
  ( offset size ) fmap -rot chip-read
  dup 0= if 0 to fmap then
;

0 value cb-ph

: cb-int ( name name-len -- n | 0 )
  cb-ph get-package-property if 0 exit then
  decode-int nip nip
;

\ coreboot tells where the flash map is. Reading it with our driver proves
\ that both agree about the offsets in the chip.
: coreboot-fmap ( -- ok? )
  find-dev-xt 0= if false exit then
  " /firmware/coreboot" find-dev-xt execute 0= if false exit then
  to cb-ph
  " flash-size" cb-int dup 0= if exit then
  " fmap-offset" cb-int load-fmap 0= if drop false exit then
  fmap-size =
;

\ Compare names of up to 32 characters, padded with zeros
: area-name? ( name name-len area -- flag )
  8 + >r
  dup d# 32 < if r@ over + c@ else 0 then
  if r> 3drop false exit then
  r> swap same-bytes?
;

\ A region that starts and ends at an erase block. Settings need at least
\ two blocks, so that the old copy is there until the new one is complete.
: find-region ( name name-len -- offset size true | false )
  fmap 0= if 2drop false exit then
  fmap-areas 0 ?do
    2dup fmap /fmap-head + i /fmap-area * + dup >r area-name? if
      2drop r@ le-l@ r> 4 + le-l@      ( offset size )
      2dup or /block 1- and 0=
      over /block 2* >= and
      2 pick 2 pick + fmap-size <= and
      dup 0= if nip nip then
      unloop exit
    then
    r> drop
  loop
  2drop false
;

\ -------------------------------------------------------------------------
\ NVRAM. Each change goes to the next free slot of the region. The slot with
\ the highest sequence number and a correct checksum is the valid one.
\
\ Header: "OBNV", sequence number, length of the data, CRC-32 of the first
\ 12 bytes and the data
\ -------------------------------------------------------------------------

h# 2000 constant /slot
h# 10 constant /head
/slot /head - constant /nv

0 value nv-offset
0 value nv-slots
-1 value nv-slot                       \ the valid one
0 value nv-seq
0 value nv-now                         \ copy of the valid slot
0 value nv-new
0 value nv-check                       \ for reading back
false value nv-lost?                   \ was there something we can not read?

: nv-read ( addr offset len -- ok? )
  chip-read dup 0= if true to nv-lost? then
;

h# 8320 h# edb8 wljoin constant crc-poly

: crc-add ( crc addr len -- crc' )
  bounds ?do
    i c@ xor
    8 0 do dup 1 and swap 1 rshift swap if crc-poly xor then loop
  loop
;

: slot-crc ( addr -- crc )
  >r h# ffff dup wljoin
  r@ d# 12 crc-add
  r> /head + /nv crc-add
  h# ffff dup wljoin xor
;

: slot>offset ( slot -- offset ) /slot * nv-offset + ;
: slot-head? ( addr -- flag )
  dup " OBNV" drop 4 same-bytes? swap 8 + le-l@ /nv = and
;

0 value sl-best
0 value sl-seq

\ The slot with the highest sequence number up to a limit
: newest-slot ( limit -- slot | -1 )
  -1 to sl-best 0 to sl-seq
  nv-slots 0 ?do
    nv-check i slot>offset /head nv-read if
      nv-check slot-head? if
        nv-check 4 + le-l@             ( limit seq )
        2dup u>= over sl-seq u>= and if
          to sl-seq i to sl-best
        else
          drop
        then
      then
    then
  loop
  drop sl-best
;

: load-slot ( slot -- ok? )
  nv-now swap slot>offset /slot nv-read
  nv-now slot-head? and
  nv-now slot-crc nv-now d# 12 + le-l@ = and
;

: find-slot ( -- )
  -1 to nv-slot 0 to nv-seq
  h# ffff dup wljoin
  begin newest-slot dup -1 <> while    ( slot )
    dup load-slot if
      to nv-slot sl-seq to nv-seq exit
    then
    drop sl-seq dup 0= if drop exit then
    1-
  repeat
  drop
;

: blank? ( offset len -- flag )
  >r nv-check swap r@ chip-read 0= if r> drop false exit then
  true nv-check r> bounds ?do
    i c@ h# ff <> if drop false leave then
  loop
;

: slot-block ( slot -- offset ) slot>offset /block 1- invert and ;

\ Make a slot empty, but not at the cost of the valid one
: clear-slot ( slot -- ok? )
  dup slot>offset /slot blank? if drop true exit then
  dup slot>offset over slot-block <> if drop false exit then
  nv-slot -1 <> if
    dup slot-block nv-slot slot-block = if drop false exit then
  then
  slot>offset true swap                ( ok? offset )
  /slot bounds do i chip-erase and /block +loop
;

: write-slot ( slot -- ok? )
  dup clear-slot 0= if drop false exit then
  slot>offset >r                       ( R: offset )
  nv-new /head + r@ /head + /nv chip-program 0= if r> drop false exit then
  nv-new r@ /head chip-program 0= if r> drop false exit then
  nv-check r> /slot chip-read
  nv-check nv-new /slot same-bytes? and
;

: save-slot ( -- ok? )
  chip-unlock 0= if false exit then
  nv-slot
  nv-slots 0 ?do                       ( slot )
    1+ dup nv-slots >= if drop 0 then
    dup nv-slot <> if
      dup write-slot if
        to nv-slot
        nv-new nv-now to nv-new to nv-now
        chip-lock true unloop exit
      then
    then
  loop
  drop chip-lock false
;

\ An empty "common" partition, see packages/nvram.fs
: empty-nvram ( buf -- )
  dup /nv 0 fill
  h# 70 over c!
  /nv d# 16 / wbsplit 2 pick 2+ c! over 3 + c!
  " common" 2 pick 4 + swap move
  0 over d# 16 bounds do
    i c@ + dup h# ff > if h# ff - then
  loop
  swap 1+ c!
;

: nor-nvram-size ( -- size ) /nv ;

: nor-nvram-get ( buf -- )
  nv-slot -1 = if empty-nvram else nv-now /head + swap /nv move then
;

\ Without the old settings, the new ones would only be the defaults
: nor-nvram-put ( buf -- )
  nv-lost? if
    drop ." The settings could not be read, so changes are not saved" cr exit
  then
  nv-slot -1 <> if
    dup nv-now /head + /nv same-bytes? if drop exit then
  then
  nv-new /head + /nv move
  " OBNV" nv-new swap move
  nv-seq 1+ dup nv-new 4 + le-l!
  /nv nv-new 8 + le-l!
  nv-new slot-crc nv-new d# 12 + le-l!
  save-slot if
    to nv-seq
  else
    drop ." The settings could not be written to the flash" cr
  then
;

\ For persistent UEFI variables, see lib/efi/runtime/flash.c. The flash has
\ to stay writable for the operating system. If that does not work, this is
\ an error, and not the same as a flash without such a region.
: nor-efi-region ( -- registers type offset size block true | false )
  " OPENBIOS_EFIVARS" find-region 0= if false exit then
  chip-unlock 0= if -1 throw then
  chip-efi 2swap /block true
;

: nor-nvram-lost? ( -- flag ) nv-lost? ;

: nor-nvram-init ( -- )
  " (arch-nvram-size)" (find-xt) if exit then
  " OPENBIOS_NVRAM" find-region 0= if exit then
  /slot / to nv-slots to nv-offset
  /slot alloc-mem to nv-now
  /slot alloc-mem to nv-new
  /slot alloc-mem to nv-check
  find-slot
  " (arch-nvram-size)" ['] nor-nvram-size (is-user-word)
  " (arch-nvram-get)"  ['] nor-nvram-get  (is-user-word)
  " (arch-nvram-put)"  ['] nor-nvram-put  (is-user-word)
  " (nvram-lost?)"     ['] nor-nvram-lost? (is-user-word)
;

\ The node. It only reads; the settings are changed with setenv.
: nor-size ( -- size ) fmap-size ;

: nor-flash-node ( -- )
  " (flash-size)" (find-xt) if exit then
  " (flash-size)" ['] nor-size  (is-user-word)
  " (flash-read)" ['] chip-read (is-user-word)
  new-device
    " flash" device-name
    /block encode-int " erase-size" property
    fmap-size encode-int " size" property
    " 0 instance value flash-pos" evaluate
    " external" evaluate
    " : open 0 to flash-pos true ;" evaluate
    " : close ;" evaluate
    " : size (flash-size) ;" evaluate
    " : seek 0<> over (flash-size) u> or if drop -1 exit then to flash-pos 0 ;" evaluate
    " : read (flash-size) flash-pos - min tuck flash-pos swap (flash-read) 0= if drop -1 exit then dup flash-pos + to flash-pos ;" evaluate
    " headerless" evaluate
  finish-device
;

fload option-store.fs

: nor-flash-init ( -- )
  fmap 0= if exit then
  nor-flash-node
  nor-nvram-init
  option-store-init
  " (efi-flash)" (find-xt) 0= if
    " (efi-flash)" ['] nor-efi-region (is-user-word)
  then
;
