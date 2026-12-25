\ tag: Intel SPI flash controller driver
\
\ The controller is a part of the LPC bridge from the ICH9 on, with its
\ registers in the root complex register block. Since the 100 series it is a
\ PCI function of its own. With a flash descriptor in the chip the controller
\ makes the commands itself (hardware sequencing). Otherwise we choose from a
\ menu of commands (software sequencing); this needs the older controllers.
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

0 value spi                            \ virtual address of the registers
0 value spi-phys
false value own-function?
h# 1000 value /block

h# 04 constant hsfs
h# 06 constant hsfc
h# 08 constant faddr
h# 10 constant fdata
h# 90 constant ssfs                    \ with SSFC in the upper 3 bytes
h# 94 constant preop
h# 96 constant optype
h# 98 constant opmenu

h# dc constant bios-cntl

: spi-l@ ( reg -- u32 ) spi + rl@ ;
: spi-l! ( u32 reg -- ) spi + rl! ;
: spi-w@ ( reg -- u16 ) spi + rw@ h# ffff and ;
: spi-w! ( u16 reg -- ) spi + rw! ;

: bridge-l@ ( reg -- u32 ) my-space + " config-l@" $call-parent ;

: spi-wait ( mask value reg timeout -- ok? )
  get-msecs-xt execute + >r            ( mask value reg  R: end )
  begin
    dup spi-w@ 3 pick and 2 pick = if r> 2drop 2drop true exit then
    get-msecs-xt execute r@ - 0>
  until
  r> 2drop 2drop false
;

\ The data registers can only be accessed as 32-bit words
: fdata@ ( addr len -- )
  0 ?do
    fdata i 3 invert and + spi-l@ i 3 and 3 lshift rshift
    over i + c!
  loop
  drop
;

: fdata! ( addr len -- )
  0 ?do
    dup i + >r r@ c@ r@ 1+ c@ r@ 2+ c@ r> 3 + c@ bljoin
    fdata i + spi-l!
  4 +loop
  drop
;

\ -------------------------------------------------------------------------
\ Hardware sequencing
\ -------------------------------------------------------------------------

0 constant hw-read
2 constant hw-program
3 constant hw-erase

: hw-start ( cycle offset len -- ok? )
  h# 20 0 hsfs d# 5000 spi-wait 0= if 3drop false exit then
  7 hsfs spi-w!
  swap faddr spi-l!                    ( cycle len )
  1- 8 lshift swap 2* or 1 or hsfc spi-w!
  true
;

: hw-cycle ( cycle offset len -- ok? )
  hw-start 0= if false exit then
  1 1 hsfs d# 5000 spi-wait
  hsfs spi-w@ 2 and 0= and
  7 hsfs spi-w!
;

\ -------------------------------------------------------------------------
\ Software sequencing
\ -------------------------------------------------------------------------

h# 20 value erase-op

\ The kind of a command: bit 0: write, bit 1: with an address
: our-menu ( -- )
  h# 5006 preop spi-w!
  h# 02 h# 03 erase-op h# 05 bljoin opmenu spi-l!
  h# 9f h# 06 h# d8 h# 0b bljoin opmenu 4 + spi-l!
  h# b43b optype spi-w!
;

: menu-index ( opcode -- index true | false )
  8 0 do
    i 3 and 3 lshift opmenu i 4 and + spi-l@ swap rshift h# ff and
    over = if drop i true unloop exit then
  loop
  drop false
;

\ Bit 0 of the flags: enable writing with a prefix command first
: sw-cycle ( opcode offset len flags -- ok? )
  >r rot menu-index 0= if r> 3drop false exit then ( offset len index )
  1 0 ssfs d# 5000 spi-wait 0= if r> 2drop 2drop false exit then
  rot faddr spi-l!                     ( len index )
  4 lshift 2 or r> 1 and if
    4 or
    preop spi-w@ h# ff and 6 <> if 8 or then
  then                                 ( len ctl )
  swap ?dup if 1- 8 lshift or h# 4000 or then
  8 lshift h# 1c or ssfs spi-l!
  4 4 ssfs d# 5000 spi-wait
  ssfs spi-w@ 8 and 0= and
  ssfs spi-l@ h# ff invert and h# 1c or ssfs spi-l!
;

\ Wait until the chip is not busy
: chip-ready ( -- ok? )
  get-msecs-xt execute d# 5000 +       ( end )
  begin
    5 0 1 0 sw-cycle 0= if drop false exit then
    fdata spi-l@ 1 and 0= if drop true exit then
    dup get-msecs-xt execute - 0<
  until
  drop false
;

\ -------------------------------------------------------------------------
\ The interface for nor-flash.fs
\ -------------------------------------------------------------------------

false value hw?

\ At most 64 bytes, and not across the end of a page
: part ( offset len -- offset len part )
  h# 100 2 pick h# ff and - over min h# 40 min
;

: read-part ( offset len -- ok? )
  hw? if hw-read -rot hw-cycle else 3 -rot 0 sw-cycle then
;

: program-part ( offset len -- ok? )
  hw? if
    hw-program -rot hw-cycle
  else
    2 -rot 1 sw-cycle if chip-ready else false then
  then
;

: chip-read ( addr offset len -- ok? )
  begin dup 0> while
    part >r                            ( addr offset len  R: part )
    over r@ read-part 0= if r> 2drop 2drop false exit then
    2 pick r@ fdata@
    r@ - rot r@ + rot r> + rot
  repeat
  3drop true
;

: chip-program ( addr offset len -- ok? )
  begin dup 0> while
    part >r
    2 pick r@ fdata!
    over r@ program-part 0= if r> 2drop 2drop false exit then
    r@ - rot r@ + rot r> + rot
  repeat
  3drop true
;

: chip-erase ( offset -- ok? )
  hw? if
    hw-erase swap 1 hw-cycle
  else
    erase-op swap 0 1 sw-cycle if chip-ready else false then
  then
;

0 value old-cntl

\ These also run without an instance, when the settings change
0 value config-b@-xt
0 value config-b!-xt
0 value cntl-reg

: bios-cntl@ ( -- b ) cntl-reg config-b@-xt execute ;
: bios-cntl! ( b -- ) cntl-reg config-b!-xt execute ;

: find-cntl ( -- ok? )
  my-space bios-cntl + to cntl-reg
  " config-b@" my-parent ihandle>phandle find-method 0= if false exit then
  to config-b@-xt
  " config-b!" my-parent ihandle>phandle find-method 0= if false exit then
  to config-b!-xt
  true
;

\ Firmware can prevent this, then the bit does not stay
: chip-unlock ( -- ok? )
  bios-cntl@ dup to old-cntl
  1 or bios-cntl!
  bios-cntl@ 1 and 0<>
;

: chip-lock ( -- ) old-cntl bios-cntl! ;

\ 1: hardware sequencing, 2: software sequencing with the erase command
: chip-efi ( -- registers type ) spi-phys hw? if 1 else erase-op 8 lshift 2 or then ;

fload nor-flash.fs

\ -------------------------------------------------------------------------
\ Probing
\ -------------------------------------------------------------------------

\ The LPC bridges with this register layout: ICH9, ICH10, 5 to 9 series
: ich-bridge? ( device-id -- flag )
  dup h# 2910 h# 2920 within
  over h# 3a10 h# 3a20 within or
  over h# 3b00 h# 3b20 within or
  over h# 1c40 h# 1c60 within or
  over h# 1e40 h# 1e60 within or
  over h# 8c40 h# 8c60 within or
  over h# 9c40 h# 9c60 within or
  over h# 8cc0 h# 8ce0 within or
  swap h# 9cc0 h# 9ce0 within or
;

: spi-address ( -- phys | 0 )
  own-function? if
    h# 10 bridge-l@ h# f invert and exit
  then
  0 bridge-l@ lwsplit ich-bridge? swap h# 8086 = and 0= if 0 exit then
  h# f0 bridge-l@ dup 1 and if h# 3fff invert and h# 3800 + else drop 0 then
;

: spi-probe ( -- )
  get-msecs-xt 0= if exit then
  find-cntl 0= if exit then
  \ Not all of these functions have a class code, but the bridges do
  8 bridge-l@ d# 24 rshift 6 <> to own-function?
  spi-address dup to spi-phys 0= if exit then
  spi-phys 0 my-space h# 82000000 or h# 200 " pci-map-in" $call-parent
  to spi
  \ The BIOS region is never empty
  0 spi-l@ dup 0= swap h# ffff dup wljoin = or if exit then

  hsfs spi-w@ h# 4000 and 0<> to hw?
  own-function? hw? 0= and if exit then
  hw? if
    own-function? 0= if
      hsfs spi-w@ 3 rshift 3 and case
        0 of h# 100 endof
        1 of h# 1000 endof
        2 of h# 2000 endof
        h# 10000 swap
      endcase
      to /block
    then
  else
    find-dev-xt ?dup if
      >r " /firmware/coreboot" r> execute if
        to cb-ph
        " flash-erase-size" cb-int " flash-erase-command" cb-int
        2dup 0<> swap 0<> and if to erase-op to /block else 2drop then
      then
    then
    hsfs spi-w@ h# 8000 and 0= if our-menu then
  then

  coreboot-fmap if nor-flash-init then
;

spi-probe

end0
