\ tag: Synopsys DesignWare I2C controller driver
\
\ The I2C controllers of Intel chips since the 100 series. The firmware has
\ set up the bus timing. The ACPI tables tell which devices are on a bus; we
\ make a node for those that speak HID over I2C, such as touch screens and
\ touchpads, for amplifiers, and for the security chip of Google. The method
\ for them is
\
\   i2c-transfer ( waddr wlen raddr rlen target -- ok? )
\
\ which writes wlen bytes, and then reads rlen bytes after a repeated start.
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

" (acpi-rsdp)"        (find-xt) value acpi-rsdp-xt
" eval-fcode-module"  (find-xt) value eval-module-xt

h# 00 constant ic-con
h# 04 constant ic-tar
h# 10 constant ic-data-cmd
h# 30 constant ic-intr-mask
h# 34 constant ic-raw-intr
h# 40 constant ic-clr-intr
h# 6c constant ic-enable
h# 70 constant ic-status
h# 78 constant ic-rxflr
h# 80 constant ic-tx-abrt
h# 9c constant ic-enable-status
h# fc constant ic-comp-type

h# 100 constant cmd-read
h# 200 constant cmd-stop
h# 400 constant cmd-restart

h# 040 constant int-tx-abrt
h# 200 constant int-stop

0 value i2c                            \ virtual address of the registers

: i2c@ ( reg -- u32 ) i2c + rl@ ;
: i2c! ( u32 reg -- ) i2c + rl! ;

0 value wait-end

\ Wait until (reg AND mask) = value
: i2c-wait ( mask value reg -- ok? )
  get-msecs d# 100 + to wait-end
  begin
    dup i2c@ 3 pick and 2 pick = if 3drop true exit then
    get-msecs wait-end - 0>
  until
  3drop false
;

: i2c-disable ( -- )
  0 ic-enable i2c!
  1 0 ic-enable-status i2c-wait drop
;

: i2c-start ( target -- )
  i2c-disable
  h# 65 ic-con i2c!                    \ master, fast mode, 7-bit addresses
  ic-tar i2c!
  0 ic-intr-mask i2c!
  ic-clr-intr i2c@ drop
  1 ic-enable i2c!
;

: i2c-aborted? ( -- flag ) ic-raw-intr i2c@ int-tx-abrt and 0<> ;

: i2c-cmd ( n -- ok? )
  2 2 ic-status i2c-wait 0= if drop false exit then
  ic-data-cmd i2c!
  i2c-aborted? 0=
;

: i2c-byte ( -- byte true | false )
  get-msecs d# 100 +
  begin
    ic-rxflr i2c@ if drop ic-data-cmd i2c@ h# ff and true exit then
    i2c-aborted? if drop false exit then
    dup get-msecs - 0<
  until
  drop false
;

0 value x-waddr
0 value x-wlen
0 value x-raddr
0 value x-rlen

: i2c-write ( -- ok? )
  x-wlen 0 ?do
    x-waddr i + c@
    i 1+ x-wlen = x-rlen 0= and if cmd-stop or then
    i2c-cmd 0= if false unloop exit then
  loop
  true
;

: i2c-read ( -- ok? )
  x-rlen 0 ?do
    cmd-read
    i 0= x-wlen 0<> and if cmd-restart or then
    i 1+ x-rlen = if cmd-stop or then
    i2c-cmd 0= if false unloop exit then
    i2c-byte 0= if false unloop exit then
    x-raddr i + c!
  loop
  true
;

external

: open  ( -- flag ) true ;
: close ( -- ) ;

: decode-unit ( str len -- target ) base @ >r hex $number if 0 then r> base ! ;
: encode-unit ( target -- str len ) base @ >r hex (u.) r> base ! ;

: i2c-transfer ( waddr wlen raddr rlen target -- ok? )
  >r to x-rlen to x-raddr to x-wlen to x-waddr
  r> i2c-start
  i2c-write if i2c-read else false then
  dup if drop int-stop int-stop ic-raw-intr i2c-wait then
  i2c-aborted? 0= and
  i2c-disable
;

headerless

\ -------------------------------------------------------------------------
\ Find the devices in the ACPI tables. A device with HID over I2C has the
\ compatible ID PNP0C50, a resource with its address and the path of the bus,
\ and a method that returns the number of the register with its descriptor.
\ The code of the method is not executed, only searched.
\ -------------------------------------------------------------------------

: le-w@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: le-l@ ( addr -- u32 ) dup le-w@ swap 2+ le-w@ wljoin ;

\ The firmware calls the buses I2C0 to I2C5
: bus-number ( -- n )
  my-space 8 rshift 7 and
  my-space d# 11 rshift h# 1f and h# 19 = if
    1 = if 5 else 4 then
  then
;

0 value m-addr
0 value m-len

: $search ( addr len str strlen -- addr' true | false )
  to m-len to m-addr
  m-len - 1+ 0 max bounds ?do
    i m-addr m-len comp 0= if i true unloop exit then
  loop
  false
;

0 value dev-start
0 value dev-end

\ The encoded length after an opcode
: pkg-length ( addr -- n )
  dup c@ dup 6 rshift                  ( addr lead count )
  dup 0= if drop nip h# 3f and exit then
  swap h# f and swap 1+ 1 ?do          ( addr n )
    over i + c@ i 8 * 4 - lshift +
  loop
  nip
;

\ The device that the resource at addr belongs to
: enclosing-device ( addr table-start -- ok? )
  over h# 200 - max swap               ( first addr )
  begin 2dup < while
    1-
    dup c@ h# 5b = over 1+ c@ h# 82 = and if
      nip dup to dev-start
      2+ dup pkg-length + to dev-end
      true exit
    then
  repeat
  2drop false
;

\ "if (function == 1) return the register"
: hid-register ( -- reg )
  dev-start dev-end over - " "(93 61 01 a4)" $search 0= if 1 exit then
  4 + dup c@ case
    h# 0a of 1+ c@ endof
    h# 0b of 1+ le-w@ endof
    0 of drop 0 endof
    nip 1 swap
  endcase
;

: our-bus? ( path -- flag )
  begin dup c@ while 1+ repeat         \ the end of the path
  dup 1- c@ [char] 0 - bus-number =
  swap 4 - " I2C" comp 0= and
;

0 value res                            \ the resource with the address

: dev-has? ( str len -- flag )
  dev-start dev-end over - 2swap $search dup if nip then
;

\ The node of a device with a number that its driver has to know
: make-node ( driver-name len value property-name len -- )
  eval-module-xt 0= if 2drop drop 2drop exit then
  new-device
    rot encode-int 2swap property
    res h# 10 + le-w@ encode-int " reg" property
    eval-module-xt execute
  finish-device
;

\ The name for people tells which side an amplifier is for: 2 is both
: amp-channel ( -- n )
  " Left" dev-has? if 0 exit then
  " Right" dev-has? if 1 else 2 then
;

: make-i2c-node ( -- )
  " PNP0C50" dev-has? if
    " i2c-hid" hid-register " hid-descr-addr" make-node exit
  then
  " MX98927" dev-has? if
    " max98927" amp-channel " channel" make-node exit
  then
  " GOOG0005" dev-has? if
    " tpm-gsc" 0 " locality" make-node
  then
;

: scan-table ( addr -- )
  dup 4 + le-l@ over + over h# 24 +    ( table end start )
  ?do
    i c@ h# 8e = if
      i 5 + c@ 1 = i 1+ le-w@ h# 13 h# 60 within and if
        i h# 12 + our-bus? if
          i over enclosing-device if
            i to res make-i2c-node
          then
        then
      then
    then
  loop
  drop
;

: scan-acpi ( -- )
  acpi-rsdp-xt 0= if exit then
  acpi-rsdp-xt execute ?dup 0= if exit then
  h# 10 + le-l@ ?dup 0= if exit then   ( rsdt )
  dup 4 + le-l@ h# 24 ?do
    dup i + le-l@                      ( rsdt table )
    dup " SSDT" comp 0= if dup scan-table then
    dup " FACP" comp 0= if dup h# 28 + le-l@ ?dup if scan-table then then
    drop
  4 +loop
  drop
;

: i2c-map ( -- )
  " assigned-addresses" get-my-property if exit then
  decode-phys >r >r >r 2drop r> r> r>  ( lo mid hi )
  h# 100 " pci-map-in" $call-parent to i2c
;

: i2c-probe ( -- )
  i2c-map
  i2c 0= if exit then
  ic-comp-type i2c@ h# 44570140 <> if exit then
  " i2c" device-name
  " i2c" device-type
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  scan-acpi
;

i2c-probe

end0
