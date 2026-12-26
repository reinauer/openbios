\ tag: NS16550 / PC16550A serial UART driver
\
\ Shared parameterized FCode driver for NS16550-compatible UARTs across
\ x86, amd64, sparc64 (EBus su), and ppc (PReP). Parameterized via device
\ properties (reg, reg-shift, reg-io-width, io-base, address, mmio?, clock-frequency,
\ interrupts) for both PIO (ioc@/ioc!) and MMIO (rb@/rb!).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2003, 2004 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ NS16550 register offsets and bit definitions
\ -------------------------------------------------------------------------

0 constant ser-rbr                     \ Receive Buffer Register (RO, DLAB=0)
0 constant ser-thr                     \ Transmitter Holding Register (WO, DLAB=0)
1 constant ser-ier                     \ Interrupt Enable Register (DLAB=0)
2 constant ser-iir                     \ Interrupt Identification Register (RO)
2 constant ser-fcr                     \ FIFO Control Register (WO)
3 constant ser-lcr                     \ Line Control Register
4 constant ser-mcr                     \ Modem Control Register
5 constant ser-lsr                     \ Line Status Register
6 constant ser-msr                     \ Modem Status Register
7 constant ser-scr                     \ Scratch Register
0 constant ser-dll                     \ Divisor Latch LSB (DLAB=1)
1 constant ser-dlm                     \ Divisor Latch MSB (DLAB=1)

h# 01 constant lsr-dr                  \ Data Ready
h# 10 constant lsr-bi                  \ Break Interrupt
h# 20 constant lsr-thre                \ Transmitter Holding Register Empty

h# 03 constant lcr-8n1                 \ 8 data bits, no parity, 1 stop bit
h# 80 constant lcr-dlab                \ Divisor Latch Access Bit
h# 0f constant mcr-dtr-rts-out         \ DTR | RTS | OUT1 | OUT2

h# 3f8 constant def-ser-iobase
d# 1843200 constant def-ser-clock
d# 115200 constant def-ser-baud
8 constant ser-reg-size

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups for optional bus I/O words
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" ioc@" (find-xt) value ioc@-xt
" ioc!" (find-xt) value ioc!-xt
" active-package" (find-xt) value active-pkg-xt

: do-ioc@ ( port -- val )
  ioc@-xt ?dup if execute else drop 0 then
;

: do-ioc! ( val port -- )
  ioc!-xt ?dup if execute else 2drop then
;

\ -------------------------------------------------------------------------
\ Per-instance UART state
\ -------------------------------------------------------------------------

def-ser-iobase instance value uart-base
false instance value uart-mmio?
0 instance value uart-shift
false instance value uart-32bit?       \ registers need 32-bit accesses
def-ser-clock instance value uart-clk
def-ser-baud instance value uart-baud
false instance value uart-abort?

\ Global snapshot for alarm-driven break polling (runs with arbitrary my-self)
0 value abort-uart-base
false value abort-uart-mmio?
0 value abort-uart-shift
false value abort-uart-32bit?

\ -------------------------------------------------------------------------
\ Property inspection helpers
\ -------------------------------------------------------------------------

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

0 value pb-acc
false value pb-any?

\ Parse leading decimal baud rate from e.g. "9600,8,n,1,-"
: parse-baud ( str len -- baud true | false )
  0 to pb-acc
  false to pb-any?
  begin dup 0> while
    over c@                            ( str len ch )
    dup h# 30 >= over h# 39 <= and if
      h# 30 -
      pb-acc d# 10 * + to pb-acc
      true to pb-any?
      1- swap 1+ swap
    else
      drop 2drop
      pb-acc pb-any? if true else drop false then
      exit
    then
  repeat
  2drop
  pb-acc pb-any? if true else drop false then
;

: opt-baud? ( -- baud true | false )
  " /options" find-package 0= if false exit then
  " ttya-mode" rot get-package-property if false exit then
  decode-string 2swap 2drop
  parse-baud
;

\ -------------------------------------------------------------------------
\ Parameterized register accessors
\ -------------------------------------------------------------------------

: uart-reg-addr ( reg# -- addr )
  uart-shift lshift uart-base +
;

: uart-reg@ ( reg# -- val )
  uart-reg-addr
  uart-mmio? if
    uart-32bit? if rl@ else rb@ then
  else
    do-ioc@
  then
  h# ff and
;

: uart-reg! ( val reg# -- )
  uart-reg-addr
  uart-mmio? if
    uart-32bit? if swap h# ff and swap rl! else rb! then
  else
    do-ioc!
  then
;

: uart-charav? ( -- flag )
  ser-lsr uart-reg@ lsr-dr and 0<>
;

: uart-getchar ( -- ch )
  begin uart-charav? until
  ser-rbr uart-reg@ h# ff and
;

: uart-putchar ( ch -- )
  dup h# 0a = if
    h# 0d recurse
  then
  h# 10000 0 do
    ser-lsr uart-reg@ lsr-thre and if leave then
  loop
  ser-thr uart-reg!
;

: uart-init-line ( -- )
  uart-clk uart-baud d# 16 * /
  dup 1 < if drop 1 then               ( divisor )

  lcr-dlab lcr-8n1 or ser-lcr uart-reg!
  dup 8 rshift h# ff and ser-dlm uart-reg!
  h# ff and ser-dll uart-reg!
  lcr-8n1 ser-lcr uart-reg!
  0 ser-ier uart-reg!
  h# 07 ser-fcr uart-reg!               \ enable & clear 16550 FIFOs
  mcr-dtr-rts-out ser-mcr uart-reg!

  \ Drain any stale RX characters
  d# 10 0 do
    ser-lsr uart-reg@ 0= if leave then
    ser-rbr uart-reg@ drop
  loop
;

: reg-iobase? ( -- addr true | false )
  cur-phandle ?dup 0= if false exit then
  " reg" rot get-package-property if false exit then
  dup d# 12 = if
    \ 2-cell phys + 1-cell size (e.g. SPARC64 EBus: phys.hi=0x14, phys.lo=0x3f8, size=8)
    decode-int drop decode-int nip nip true exit
  then
  dup 8 >= if
    \ 1-cell phys + 1-cell size (e.g. ISA: phys=0x3f8, size=8)
    decode-int nip nip true exit
  then
  2drop false
;

: uart-configure ( -- )
  " reg-shift" prop-int? if to uart-shift else 0 to uart-shift then
  " reg-io-width" prop-int? if 4 = else false then to uart-32bit?
  " clock-frequency" prop-int? if
    dup 0> if to uart-clk else drop def-ser-clock to uart-clk then
  else
    def-ser-clock to uart-clk
  then

  " baud" prop-int? if
    to uart-baud
  else
    opt-baud? if to uart-baud else def-ser-baud to uart-baud then
  then

  " mmio?" prop-int? if
    0<> to uart-mmio?
  else
    " address" prop-int? if
      h# 10000 u>= to uart-mmio?
    else
      false to uart-mmio?
    then
  then

  " address" prop-int? if
    to uart-base
  else
    " io-base" prop-int? if
      to uart-base
    else
      uart-mmio? if
        my-self if
          my-address my-space ser-reg-size " map-in" $call-parent
        else
          def-ser-iobase
        then
        to uart-base
      else
        reg-iobase? 0= if
          my-self if
            my-address ?dup 0= if def-ser-iobase then
          else
            def-ser-iobase
          then
        then
        to uart-base
      then
    then
  then
;

: abort-uart-reg@ ( reg# -- val )
  abort-uart-shift lshift abort-uart-base +
  abort-uart-mmio? if
    abort-uart-32bit? if rl@ else rb@ then
  else
    do-ioc@
  then
;

\ Break-interrupt polling hook for install-abort
: serial-abort-poll ( -- )
  abort-uart-base 0= if exit then
  ser-lsr abort-uart-reg@ lsr-bi and if
    ser-rbr abort-uart-reg@ drop
    user-abort
  then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 serial package methods
\ -------------------------------------------------------------------------

external

\ Without a port, the bus floats. That would look like a break that never
\ ends, and like a key that is always pressed.
: open ( -- flag )
  uart-configure
  ser-lsr uart-reg@ h# ff = if false exit then
  uart-init-line
  false to uart-abort?
  true
;

: close ( -- )
  uart-abort? if
    ['] serial-abort-poll 0 alarm
    false to uart-abort?
    0 to abort-uart-base
  then
;

: read ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  uart-charav? 0= if 2drop -2 exit then
  0 -rot bounds ?do
    uart-charav? 0= if leave then
    uart-getchar i c!
    1+
  loop
;

: write ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  dup -rot bounds ?do
    i c@ uart-putchar
  loop
;

: install-abort ( -- )
  uart-abort? if exit then
  uart-base to abort-uart-base
  uart-mmio? to abort-uart-mmio?
  uart-shift to abort-uart-shift
  uart-32bit? to abort-uart-32bit?
  true to uart-abort?
  ['] serial-abort-poll d# 100 alarm
;

: remove-abort ( -- )
  uart-abort? 0= if exit then
  ['] serial-abort-poll 0 alarm
  false to uart-abort?
  0 to abort-uart-base
;

: selftest ( -- fail-code )
  uart-configure
  uart-base 0= if 1 exit then
  ser-lsr uart-reg@ h# ff = if 2 exit then
  ser-scr uart-reg@ >r
  h# 55 ser-scr uart-reg!
  ser-scr uart-reg@ h# 55 =
  h# aa ser-scr uart-reg!
  ser-scr uart-reg@ h# aa = and
  r> ser-scr uart-reg!
  if 0 else 3 then
;

headerless

\ -------------------------------------------------------------------------
\ Device node property initialization
\ -------------------------------------------------------------------------

: pc-serial-init ( -- )
  " name" has-prop? 0= if
    " serial" device-name
  then
  " serial" device-type
  " compatible" has-prop? 0= if
    " pnpPNP,501" encode-string " compatible" property
  then

  " clock-frequency" has-prop? 0= if
    def-ser-clock encode-int " clock-frequency" property
  then

  " reg" has-prop? 0= if
    my-self if
      my-address ?dup 0= if def-ser-iobase then
      my-space ser-reg-size reg
    else
      def-ser-iobase encode-int ser-reg-size encode-int encode+ " reg" property
    then
  then

  " interrupts" has-prop? 0= if
    " intr" prop-int? 0= if 1 then
    encode-int " interrupts" property
  then

  uart-configure
  uart-init-line
;

pc-serial-init

end0
