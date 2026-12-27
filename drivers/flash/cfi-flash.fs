\ tag: parallel NOR flash driver (CFI, Intel command set)
\
\ The creator of the node sets the properties "address", "bank-width" and
\ "device-width" (in bytes).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" get-msecs" (find-xt) value get-msecs-xt

0 value base-adr
1 value bank-width
1 value device-width
0 value /block
0 value chip-size

: int-prop ( name name-len default -- n )
  >r get-my-property if r> exit then
  decode-int nip nip r> drop
;

\ One access to all chips next to each other
: bank@ ( offset -- data )
  base-adr +
  bank-width case
    1 of rb@ h# ff and endof
    2 of rw@ h# ffff and endof
    swap rl@ swap
  endcase
;

: bank! ( data offset -- )
  base-adr +
  bank-width case
    1 of rb! endof
    2 of rw! endof
    >r rl! r>
  endcase
;

\ The same byte for each of the chips
: all-chips ( byte -- data )
  0 bank-width 0 ?do 8 device-width * lshift over or device-width +loop
  nip
;

: command ( byte offset -- ) swap all-chips swap bank! ;
: array-mode ( -- ) h# ff 0 command ;
: clear-status ( -- ) h# 50 0 command ;

: chip-ready ( offset -- ok? )
  h# 80 all-chips swap                 ( ready offset )
  get-msecs-xt execute d# 5000 +       ( ready offset end )
  begin
    over bank@                         ( ready offset end status )
    dup 4 pick and 4 pick = if
      >r 3drop r>
      h# 3a all-chips and 0= dup 0= if clear-status then
      exit
    then
    drop dup get-msecs-xt execute - 0<
  until
  3drop clear-status false
;

: chip-read ( addr offset len -- ok? )
  rot swap                             ( offset addr len )
  over + swap ?do                      ( offset )
    dup base-adr + rb@ i c! 1+
  loop
  drop true
;

: data@ ( addr -- data )
  bank-width case
    1 of c@ endof
    2 of rw@ endof
    swap rl@ swap
  endcase
;

: chip-program ( addr offset len -- ok? )
  0 ?do                                ( addr offset )
    h# 40 over i + command
    over i + data@ over i + bank!
    dup i + chip-ready 0= if array-mode 2drop false unloop exit then
  bank-width +loop
  2drop array-mode true
;

: chip-erase ( offset -- ok? )
  h# 20 over command
  h# d0 over command
  chip-ready array-mode
;

: chip-unlock ( -- true ) true ;
: chip-lock ( -- ) ;

\ 3: Intel command set, with the widths of the bank and of the chips
: chip-efi ( -- address type )
  base-adr 3 bank-width 8 lshift or device-width d# 16 lshift or
;

fload nor-flash.fs

: query@ ( index -- byte ) bank-width * bank@ h# ff and ;

: chips? ( -- flag )
  h# 98 h# 55 bank-width * command
  h# 10 query@ ascii Q = h# 11 query@ ascii R = and h# 12 query@ ascii Y = and
  h# 13 query@ 1 = h# 14 query@ 0= and and
  dup if
    \ Only one size of blocks
    drop h# 2c query@ 1 =
    h# 2f query@ h# 30 query@ bwjoin 8 lshift
    bank-width device-width / * to /block
    1 h# 27 query@ lshift bank-width device-width / * to chip-size
  then
  array-mode
;

\ Without coreboot, the flash map is at the start of a block
: search-fmap ( -- ok? )
  chip-size 0 ?do
    i load-fmap if fmap-size chip-size = unloop exit then
  /block +loop
  false
;

: blank-block? ( offset -- flag )
  dup bank@ dup 0= swap h# ff all-chips = or 0= if drop false exit then
  dup bank@ swap true swap             ( first ok? offset )
  /block bounds do
    over i bank@ <> if drop false leave then
  bank-width +loop
  nip
;

\ Flash map with a block for itself, two for the NVRAM, and two or more for
\ the UEFI variables
: add-area ( name name-len offset size area -- )
  >r r@ 4 + le-l! r@ le-l! r> 8 + swap move
;

: make-fmap ( -- )
  chip-size /block 5 * < if ." The flash is too small" cr exit then
  5 0 do
    i /block * blank-block? 0= if
      ." The flash is not empty" cr unloop exit
    then
  loop
  5 0 do i /block * chip-erase drop loop
  h# 90 alloc-mem >r r@ h# 90 0 fill
  " __FMAP__" r@ swap move
  1 r@ 8 + c! 1 r@ 9 + c!
  chip-size r@ d# 18 + le-l!
  " OPENBIOS" r@ d# 22 + swap move
  2 r@ d# 54 + c!
  " OPENBIOS_NVRAM" /block /block 2* r@ /fmap-head + add-area
  " OPENBIOS_EFIVARS" /block 3 * /block 2* r@ /fmap-head + /fmap-area + add-area
  r@ 0 h# 90 chip-program r> h# 90 free-mem
  if ." Reset the machine to use it" else ." Error" then cr
;

: cfi-probe ( -- )
  " address" 0 int-prop dup to base-adr 0= if exit then
  " bank-width" 1 int-prop to bank-width
  " device-width" 1 int-prop to device-width
  get-msecs-xt 0= if exit then
  chips? 0= if exit then
  coreboot-fmap 0= if
    0 to fmap
    search-fmap 0= if
      0 to fmap
      " make-flash-map" ['] make-fmap (is-user-word)
      exit
    then
  then
  nor-flash-init
;

cfi-probe

end0
