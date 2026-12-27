\ tag: transfers of the Synopsys DesignWare I2C controller
\
\ Included by drivers for chips with this controller. Set i2c to the address
\ of the registers first. The bus timing has to be set up already.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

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

: (i2c-transfer) ( waddr wlen raddr rlen target -- ok? )
  >r to x-rlen to x-raddr to x-wlen to x-waddr
  r> i2c-start
  i2c-write if i2c-read else false then
  dup if drop int-stop int-stop ic-raw-intr i2c-wait then
  i2c-aborted? 0= and
  i2c-disable
;
