\ tag: ARM PrimeCell PL011 serial UART driver
\
\ Shared parameterized FCode driver for ARM PL011 UARTs across arm and
\ arm64 (QEMU virt, SBSA, and coreboot platforms). Parameterized via
\ device properties (address, reg, clock-frequency, baud).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ PL011 register offsets and bit definitions
\ -------------------------------------------------------------------------

h# 000 constant pl011-dr               \ Data Register
h# 004 constant pl011-rsr              \ Receive Status / Error Clear
h# 018 constant pl011-fr               \ Flag Register
h# 024 constant pl011-ibrd             \ Integer Baud Rate Divisor
h# 028 constant pl011-fbrd             \ Fractional Baud Rate Divisor
h# 02c constant pl011-lcr-h            \ Line Control Register
h# 030 constant pl011-cr               \ Control Register
h# 038 constant pl011-imsc             \ Interrupt Mask Set/Clear
h# 044 constant pl011-icr              \ Interrupt Clear Register
h# fe0 constant pl011-periphid0        \ Peripheral ID 0 (0x11)

h# 010 constant fr-rxfe                \ RX FIFO Empty
h# 020 constant fr-txff                \ TX FIFO Full
h# 400 constant dr-be                  \ Break Error bit in UARTDR

h# 070 constant lcr-8n1-fifo           \ 8N1 + FIFO enable
h# 301 constant cr-en-tx-rx            \ UARTEN | TXE | RXE

h# 09000000 constant def-pl011-base
d# 24000000 constant def-pl011-clk
d# 115200 constant def-pl011-baud
h# 1000 constant pl011-reg-size

headerless

\ -------------------------------------------------------------------------
\ Property inspection helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package" (find-xt) value active-pkg-xt

def-pl011-base instance value uart-base
def-pl011-clk instance value uart-clk
def-pl011-baud instance value uart-baud
false instance value uart-abort?

0 value abort-uart-base

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if
    2drop false exit
  then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if
    2drop false exit
  then
  get-package-property if
    false exit
  then
  dup 4 >= if
    decode-int nip nip true
  else
    2drop false
  then
;

\ -------------------------------------------------------------------------
\ Register accessors (32-bit MMIO)
\ -------------------------------------------------------------------------

: pl011@ ( offset -- val )
  uart-base + rl@
;

: pl011! ( val offset -- )
  uart-base + rl!
;

: pl011-charav? ( -- flag )
  pl011-fr pl011@ fr-rxfe and 0=
;

: pl011-getchar ( -- ch )
  begin pl011-charav? until
  pl011-dr pl011@ h# ff and
;

: pl011-putchar ( ch -- )
  dup h# 0a = if
    h# 0d recurse
  then
  h# 10000 0 do
    pl011-fr pl011@ fr-txff and 0= if leave then
  loop
  pl011-dr pl011!
;

: pl011-configure ( -- )
  " address" prop-int? if
    to uart-base
  else
    def-pl011-base to uart-base
  then
  " clock-frequency" prop-int? if
    dup 0> if to uart-clk else drop def-pl011-clk to uart-clk then
  else
    def-pl011-clk to uart-clk
  then
  " baud" prop-int? if
    dup 0> if to uart-baud else drop def-pl011-baud to uart-baud then
  else
    def-pl011-baud to uart-baud
  then
;

: pl011-init-hw ( -- )
  \ Mask interrupts and enable 8N1 FIFO TX/RX
  0 pl011-imsc pl011!
  h# 7ff pl011-icr pl011!
  lcr-8n1-fifo pl011-lcr-h pl011!
  cr-en-tx-rx pl011-cr pl011!
;

: pl011-abort-poll ( -- )
  abort-uart-base 0= if exit then
  abort-uart-base pl011-fr + rl@ fr-rxfe and 0= if
    abort-uart-base pl011-rsr + rl@ h# 04 and if
      0 abort-uart-base pl011-rsr + rl!
      abort-uart-base pl011-dr + rl@ drop
      user-abort
    then
  then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 serial package methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  pl011-configure
  pl011-init-hw
  false to uart-abort?
  true
;

: close ( -- )
  uart-abort? if
    ['] pl011-abort-poll 0 alarm
    false to uart-abort?
    0 to abort-uart-base
  then
;

: read ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  pl011-charav? 0= if 2drop -2 exit then
  0 -rot bounds ?do
    pl011-charav? 0= if leave then
    pl011-getchar i c!
    1+
  loop
;

: write ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  dup -rot bounds ?do
    i c@ pl011-putchar
  loop
;

: install-abort ( -- )
  uart-abort? if exit then
  uart-base to abort-uart-base
  true to uart-abort?
  ['] pl011-abort-poll d# 100 alarm
;

: remove-abort ( -- )
  uart-abort? 0= if exit then
  ['] pl011-abort-poll 0 alarm
  false to uart-abort?
  0 to abort-uart-base
;

: selftest ( -- fail-code )
  pl011-configure
  uart-base 0= if 1 exit then
  pl011-periphid0 pl011@ h# ff and h# 11 <> if 2 exit then
  0
;

headerless

\ -------------------------------------------------------------------------
\ Device node property initialization
\ -------------------------------------------------------------------------

: pl011-init ( -- )
  " name" has-prop? 0= if
    " serial" device-name
  then
  " serial" device-type
  " compatible" has-prop? 0= if
    " arm,pl011" encode-string
    " arm,primecell" encode-string encode+
    " compatible" property
  then

  " clock-frequency" has-prop? 0= if
    def-pl011-clk encode-int " clock-frequency" property
  then

  pl011-configure
  pl011-init-hw
;

pl011-init

end0
