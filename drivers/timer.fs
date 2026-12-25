\ tag: Intel 8254 PIT timer and delay driver
\
\ Shared parameterized FCode driver for Intel 8254 Programmable Interval
\ Timer (channel 2 + Port B gate/output) on x86, amd64, and PowerPC PReP.
\ Provides setup-timers, udelay, mdelay, ndelay, and pit-get-msecs,
\ exposes a standard IEEE 1275 timer device node, and wires (get-msecs)
\ when configured as system clock.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2004 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ 8254 PIT register offsets, Port B bits, and clock constants
\ -------------------------------------------------------------------------

h# 40 constant def-pit-base
2     constant pit-reg-timer2          \ Timer 2 counter port (0x42)
3     constant pit-reg-mode            \ Mode/Command port (0x43)
h# 61 constant def-pit-portb           \ System Control Port B (0x61)

h# 80 constant timer2-sel              \ Select counter 2
h# 00 constant latch-count             \ Counter latch command
h# 30 constant word-access             \ Read/write LSB then MSB
h# 00 constant pit-mode0               \ Mode 0: interrupt on terminal count
h# 00 constant binary-count            \ 16-bit binary counter

h# 01 constant ppcb-t2gate             \ Timer 2 gate enable
h# 02 constant ppcb-spkr               \ Speaker data enable
h# 20 constant ppcb-t2out              \ Timer 2 output status

d# 1193180 constant def-pit-clock      \ 1.193180 MHz input clock
d# 50000   constant max-udelay-chunk   \ Keep 16-bit PIT count < 65536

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
\ Parameterized hardware configuration & 64-bit tick accumulator
\ -------------------------------------------------------------------------

def-pit-base  value pit-base
def-pit-portb value pit-portb
false         value pit-mmio?
0             value pit-shift
def-pit-clock value pit-clock
d# 1193       value pit-ticks-per-ms

0 value pit-ticks-lo
0 value pit-ticks-hi
0 value pit-last                       \ Counter value already accounted for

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

: reg-iobase? ( -- addr true | false )
  cur-phandle ?dup 0= if false exit then
  " reg" rot get-package-property if false exit then
  dup d# 12 = if
    decode-int drop decode-int nip nip true exit
  then
  dup 8 >= if
    decode-int nip nip true exit
  then
  2drop false
;

\ -------------------------------------------------------------------------
\ Register accessors
\ -------------------------------------------------------------------------

: pit-reg@ ( reg# -- val )
  pit-shift lshift pit-base +
  pit-mmio? if rb@ else do-ioc@ then
  h# ff and
;

: pit-reg! ( val reg# -- )
  pit-shift lshift pit-base +
  pit-mmio? if rb! else do-ioc! then
;

: portb@ ( -- val )
  pit-portb
  pit-mmio? if rb@ else do-ioc@ then
  h# ff and
;

: portb! ( val -- )
  pit-portb
  pit-mmio? if rb! else do-ioc! then
;

: timer2@ ( -- val )      pit-reg-timer2 pit-reg@ ;
: timer2! ( val -- )      pit-reg-timer2 pit-reg! ;
: pit-mode! ( val -- )    pit-reg-mode   pit-reg! ;

\ -------------------------------------------------------------------------
\ PIT timer operations (drivers/timer.c)
\ -------------------------------------------------------------------------

: pit-enable-gate ( -- )
  portb@ ppcb-spkr invert and ppcb-t2gate or portb!
;

: latch-timer2 ( -- ticks )
  timer2-sel latch-count or pit-mode!
  timer2@ timer2@ bwjoin
;

\ Add the time since the last call. The counter is never stopped for this:
\ it counts down and wraps, so calls may be up to 54 ms apart.
: pit-account ( -- )
  latch-timer2 pit-last over - h# ffff and
  swap to pit-last
  0 pit-ticks-lo pit-ticks-hi d+
  to pit-ticks-hi to pit-ticks-lo
;

: load-timer2 ( ticks -- )
  pit-account
  dup to pit-last
  pit-enable-gate
  timer2-sel word-access or pit-mode0 or binary-count or pit-mode!
  dup h# ff and timer2!
  8 rshift h# ff and timer2!
;

: pit-udelay-chunk ( usecs -- )
  pit-ticks-per-ms * d# 1000 /
  dup 0<= if drop exit then
  dup h# ffff > if drop h# ffff then
  load-timer2
  h# 100000 0 do
    portb@ ppcb-t2out and if leave then
  loop
;

: pit-configure ( -- )
  " reg-shift" prop-int? if to pit-shift else 0 to pit-shift then
  " clock-frequency" prop-int? if
    dup 0> if to pit-clock else drop def-pit-clock to pit-clock then
  else
    def-pit-clock to pit-clock
  then
  pit-clock d# 1000 / dup 1 < if drop 1 then to pit-ticks-per-ms

  " mmio?" prop-int? if
    0<> to pit-mmio?
  else
    " address" prop-int? if
      h# 10000 u>= to pit-mmio?
    else
      false to pit-mmio?
    then
  then

  " address" prop-int? if
    to pit-base
  else
    " io-base" prop-int? if
      to pit-base
    else
      reg-iobase? 0= if
        my-self if
          my-address ?dup 0= if def-pit-base then
        else
          def-pit-base
        then
      then
      to pit-base
    then
  then

  " portb" prop-int? if
    to pit-portb
  else
    def-pit-portb to pit-portb
  then
;

\ -------------------------------------------------------------------------
\ Public timer words & IEEE 1275 device methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  true
;

: close ( -- )
;

: setup-timers ( -- )
  \ Initialize PIT timer 2 in mode 0 with max count (0 = 65536)
  pit-enable-gate
  timer2-sel word-access or pit-mode0 or binary-count or pit-mode!
  0 timer2!
  0 timer2!
  0 to pit-last
;

: udelay ( usecs -- )
  begin dup 0> while
    dup max-udelay-chunk min           ( rem chunk )
    dup pit-udelay-chunk
    -
  repeat
  drop
;

: mdelay ( msecs -- )
  dup 0<= if drop exit then
  0 ?do
    d# 1000 udelay
  loop
;

: ndelay ( nsecs -- )
  dup 0<= if drop exit then
  d# 999 + d# 1000 / udelay
;

: pit-get-msecs ( -- msecs )
  pit-account
  pit-ticks-lo pit-ticks-hi pit-ticks-per-ms um/mod nip
;

headerless

\ -------------------------------------------------------------------------
\ Device node & system timer hook initialization
\ -------------------------------------------------------------------------

: pit-publish-words ( -- )
  " setup-timers"  ['] setup-timers  (is-user-word)
  " udelay"        ['] udelay        (is-user-word)
  " mdelay"        ['] mdelay        (is-user-word)
  " ndelay"        ['] ndelay        (is-user-word)
  " pit-get-msecs" ['] pit-get-msecs (is-user-word)
;

: timer-init ( -- )
  " name" has-prop? 0= if
    " timer" device-name
  then
  " device_type" has-prop? 0= if
    " timer" device-type
  then

  pit-configure

  " reg" has-prop? 0= if
    pit-base encode-int 4 encode-int encode+ " reg" property
  then
  " clock-frequency" has-prop? 0= if
    pit-clock encode-int " clock-frequency" property
  then

  setup-timers
  pit-publish-words

  \ Wire Forth (get-msecs) defer only if requested via system-clock? property
  " system-clock?" prop-int? if
    0<> if
      " (get-msecs)" $find if
        drop
        " ['] pit-get-msecs to (get-msecs)" evaluate
      else
        2drop
      then
    then
  then
;

timer-init

end0
