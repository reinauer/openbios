\ tag: Zilog Z8530 ESCC dual-channel serial and Sun keyboard driver
\
\ Shared parameterized FCode driver for Zilog Z8530 SCC across PowerPC
\ MacIO (escc / escc-legacy ch-a / ch-b) and SPARC32 obio (zs serial and
\ Sun Type 4/5 keyboard). Parameterized via device properties (address,
\ AAPL,address, reg, data-offset, chan-stride, clock-frequency, mmio?,
\ keyboard) and open arguments (:a / :b).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver: drivers/escc.c
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ Z8530 SCC register and clock constants
\ -------------------------------------------------------------------------

d# 3686400 constant escc-clk-mac
d# 4915200 constant escc-clk-sun
d# 16      constant escc-clk-div
d# 9600    constant def-escc-baud
d# 1200    constant sun-kbd-baud
8          constant zs-reg-size

\ Write Register 3
h# 01 constant wr3-rx-enab

\ Write Register 4
h# 40 constant wr4-x16clk

\ Write Register 5
h# 02 constant wr5-rts
h# 08 constant wr5-tx-enab
h# 80 constant wr5-dtr

\ Write Register 9
h# 40 constant wr9-reset-b
h# 80 constant wr9-reset-a

\ Write Register 11
h# 50 constant wr11-rx-tx-brg           \ both clocks from the baud rate generator

\ Write Register 14
h# 01 constant wr14-brenab
h# 02 constant wr14-brsrc

\ Read Register 0
h# 01 constant rr0-rx-avail
h# 04 constant rr0-tx-empty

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
" power-key" (find-xt) value power-key-xt

: do-ioc@ ( port -- val )
  ioc@-xt ?dup if execute else drop 0 then
;

: do-ioc! ( val port -- )
  ioc!-xt ?dup if execute else 2drop then
;

\ -------------------------------------------------------------------------
\ Per-instance ESCC channel state
\ -------------------------------------------------------------------------

0 instance value scc-ctrl
0 instance value scc-data
true instance value scc-mmio?
2 instance value scc-data-off
4 instance value scc-chan-stride
0 instance value scc-chan-idx           \ 0 = ch-b, 1 = ch-a
escc-clk-mac instance value scc-clk
def-escc-baud instance value scc-baud
h# ff instance value scc-mask           \ of the data bits
3 instance value scc-bits               \ for 5, 7, 6 and 8 data bits: 0 to 3
4 instance value scc-stop               \ stop bits and parity as in register 4
false instance value scc-sun-kbd?
0 instance value scc-shiftstate
false instance value scc-abort?
d# 16 instance buffer: scc-fifo
0 instance value scc-fifo-head
0 instance value scc-fifo-tail
0 instance value scc-fifo-cnt

\ Global snapshot for alarm-driven break/abort polling
0 value abort-scc-ctrl
0 value abort-scc-data
true value abort-scc-mmio?

\ -------------------------------------------------------------------------
\ Sun keyboard scancode tables (128 entries each)
\ -------------------------------------------------------------------------

create sunkbd-normal
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 31 c, h# 32 c, h# 33 c, h# 34 c, h# 35 c, h# 36 c, h# 37 c, h# 38 c,
  h# 39 c, h# 30 c, h# 2d c, h# 3d c, 0 c, 8 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 9 c,
  h# 71 c, h# 77 c, h# 65 c, h# 72 c, h# 74 c, h# 79 c, h# 75 c, h# 69 c,
  h# 6f c, h# 70 c, h# 5b c, h# 5d c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 61 c, h# 73 c, h# 64 c, h# 66 c, h# 67 c, h# 68 c, h# 6a c, h# 6b c,
  h# 6c c, h# 3b c, h# 27 c, h# 5c c, d# 13 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 7a c, h# 78 c, h# 63 c, h# 76 c, h# 62 c, h# 6e c, h# 6d c, h# 2c c,
  h# 2e c, h# 2f c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 20 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c,

create sunkbd-shifted
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 21 c, h# 40 c, h# 23 c, h# 24 c, h# 25 c, h# 5e c, h# 26 c, h# 2a c,
  h# 28 c, h# 29 c, h# 5f c, h# 2b c, 0 c, 8 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 9 c,
  h# 51 c, h# 57 c, h# 45 c, h# 52 c, h# 54 c, h# 59 c, h# 55 c, h# 49 c,
  h# 4f c, h# 50 c, h# 7b c, h# 7d c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 41 c, h# 53 c, h# 44 c, h# 46 c, h# 47 c, h# 48 c, h# 4a c, h# 4b c,
  h# 4c c, h# 3a c, h# 22 c, h# 7c c, d# 13 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 5a c, h# 58 c, h# 43 c, h# 56 c, h# 42 c, h# 4e c, h# 4d c, h# 3c c,
  h# 3e c, h# 3f c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 20 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c,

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

: str=? ( a1 l1 a2 l2 -- flag )
  rot over <> if 2drop drop false exit then
  comp 0=
;

0 value pb-acc
false value pb-any?

: parse-baud ( str len -- baud true | false )
  0 to pb-acc
  false to pb-any?
  begin dup 0> while
    over c@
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

: mode-field ( str len -- str' len' char )
  ascii , left-parse-string if c@ else drop 0 then
;

: set-data-bits ( char -- )
  ascii 0 - dup 5 9 within 0= if drop exit then
  1 over lshift 1- to scc-mask
  5 - " "(00020103)" drop + c@ to scc-bits
;

\ "9600,8,n,1,-": speed, data bits, parity, stop bits. There is no handshake.
: opt-mode ( -- )
  " /options" find-package 0= if exit then >r
  scc-chan-idx if " ttya-mode" else " ttyb-mode" then
  r> get-package-property if exit then
  decode-string 2swap 2drop
  ascii , left-parse-string parse-baud if ?dup if to scc-baud then then
  mode-field set-data-bits
  mode-field case
    ascii e of 3 endof
    ascii o of 1 endof
    0 swap
  endcase                              ( str len parity )
  >r ascii , left-parse-string 2swap 2drop
  dup 3 = if 2drop 8 else if c@ ascii 2 = if h# c else 4 then else drop 4 then then
  r> or to scc-stop
;

\ -------------------------------------------------------------------------
\ Register accessors
\ -------------------------------------------------------------------------

: ctrl-c@ ( -- val )
  scc-mmio? if scc-ctrl rb@ else scc-ctrl do-ioc@ then
  h# ff and
;

: ctrl-c! ( val -- )
  scc-mmio? if scc-ctrl rb! else scc-ctrl do-ioc! then
;

: data-c@ ( -- val )
  scc-mmio? if scc-data rb@ else scc-data do-ioc@ then
  scc-mask and
;

: data-c! ( val -- )
  scc-mmio? if scc-data rb! else scc-data do-ioc! then
;

: wr! ( val reg# -- )
  ctrl-c! ctrl-c!
;

\ -------------------------------------------------------------------------
\ Z8530 UART operations
\ -------------------------------------------------------------------------

: escc-charav? ( -- flag )
  scc-ctrl 0= if false exit then
  ctrl-c@ rr0-rx-avail and 0<>
;

: escc-getchar ( -- ch )
  begin escc-charav? until
  data-c@ h# ff and
;

: escc-putchar ( ch -- )
  scc-ctrl 0= if drop exit then
  dup h# 0a = if
    h# 0d recurse
  then
  h# 10000 0 do
    ctrl-c@ rr0-tx-empty and if leave then
  loop
  data-c!
;

\ BPS_TO_BRG(bps, freq) = ((freq + bps) / (2 * bps)) - 2
: escc-bps>brg ( baud clk -- brg )
  escc-clk-div /                       ( baud freq )
  over +                               ( baud freq+bps )
  swap 2* / 2 -
  dup 0< if drop 0 then
;

: escc-init-line ( -- )
  scc-ctrl 0= if exit then
  scc-chan-idx if wr9-reset-a else wr9-reset-b then 9 wr!
  scc-stop wr4-x16clk or 4 wr!
  wr11-rx-tx-brg d# 11 wr!

  scc-baud scc-clk escc-bps>brg
  dup h# ff and d# 12 wr!
  8 rshift h# ff and d# 13 wr!
  wr14-brsrc wr14-brenab or d# 14 wr!

  scc-bits 6 lshift wr3-rx-enab or 3 wr!
  scc-bits 5 lshift wr5-rts or wr5-tx-enab or wr5-dtr or 5 wr!
  \ Empty the receiver. QEMU may not look for input before this is done.
  data-c@ drop
;

\ -------------------------------------------------------------------------
\ Sun Type 4/5 keyboard FIFO & input translation (SPARC32 zs@0,0)
\ -------------------------------------------------------------------------

: scc-fifo-reset ( -- )
  0 to scc-fifo-head
  0 to scc-fifo-tail
  0 to scc-fifo-cnt
;

: scc-fifo-push ( ch -- )
  scc-fifo-cnt d# 16 >= if drop exit then
  scc-fifo scc-fifo-tail + c!
  scc-fifo-tail 1+ d# 15 and to scc-fifo-tail
  scc-fifo-cnt 1+ to scc-fifo-cnt
;

: scc-fifo-pop ( -- ch )
  scc-fifo-cnt 0<= if 0 exit then
  scc-fifo scc-fifo-head + c@
  scc-fifo-head 1+ d# 15 and to scc-fifo-head
  scc-fifo-cnt 1- to scc-fifo-cnt
;

: scc-fifo-push-csi ( ch -- )
  h# 1b scc-fifo-push
  h# 5b scc-fifo-push
  scc-fifo-push
;

: scc-fifo-push-del ( -- )
  h# 1b scc-fifo-push
  h# 5b scc-fifo-push
  h# 33 scc-fifo-push
  h# 7e scc-fifo-push
;

: sunkbd-translate ( scancode -- )
  dup d# 99  = if scc-shiftstate 1 or to scc-shiftstate drop exit then
  dup d# 110 = if scc-shiftstate 2 or to scc-shiftstate drop exit then
  dup d# 227 = if scc-shiftstate 1 invert and to scc-shiftstate drop exit then
  dup d# 238 = if scc-shiftstate 2 invert and to scc-shiftstate drop exit then
  dup h# 80 and if drop exit then
  h# 7f and
  case
    h# 14 of h# 41 scc-fifo-push-csi exit endof   \ Up:      ESC [ A
    h# 45 of h# 41 scc-fifo-push-csi exit endof   \ KP Up:   ESC [ A
    h# 1b of h# 42 scc-fifo-push-csi exit endof   \ Down:    ESC [ B
    h# 71 of h# 42 scc-fifo-push-csi exit endof   \ KP Down: ESC [ B
    h# 1c of h# 43 scc-fifo-push-csi exit endof   \ Right:   ESC [ C
    h# 5d of h# 43 scc-fifo-push-csi exit endof   \ KP Right:ESC [ C
    h# 18 of h# 44 scc-fifo-push-csi exit endof   \ Left:    ESC [ D
    h# 5b of h# 44 scc-fifo-push-csi exit endof   \ KP Left: ESC [ D
    h# 34 of h# 48 scc-fifo-push-csi exit endof   \ Home:    ESC [ H
    h# 44 of h# 48 scc-fifo-push-csi exit endof   \ KP Home: ESC [ H
    h# 4a of h# 46 scc-fifo-push-csi exit endof   \ End:     ESC [ F
    h# 70 of h# 46 scc-fifo-push-csi exit endof   \ KP End:  ESC [ F
    h# 42 of scc-fifo-push-del exit endof         \ Delete:  ESC [ 3 ~
    h# 32 of scc-fifo-push-del exit endof         \ KP Del:  ESC [ 3 ~
    h# 30 of power-key-xt ?dup if execute then exit endof
    dup scc-shiftstate if
      sunkbd-shifted
    else
      sunkbd-normal
    then
    + c@ ?dup if scc-fifo-push then
  endcase
;

: sunkbd-dataready? ( -- flag )
  scc-fifo-cnt 0> if true exit then
  begin escc-charav? while
    data-c@ h# ff and sunkbd-translate
    scc-fifo-cnt 0> if true exit then
  repeat
  false
;

: sunkbd-readdata ( -- ch )
  begin sunkbd-dataready? until
  scc-fifo-pop
;

\ -------------------------------------------------------------------------
\ Parameterized configuration (MacIO ch-a/ch-b vs SPARC32 zs)
\ -------------------------------------------------------------------------

: macio-reg-offsets? ( -- ctrl-off data-off true | false )
  cur-phandle ?dup 0= if false exit then
  " reg" rot get-package-property if false exit then
  dup d# 16 >= if
    \ MacIO ch-a/ch-b reg: [ctrl-off 1 data-off 1 ...]
    decode-int >r                      ( prop len  R: ctrl-off )
    decode-int drop                    ( prop len )
    decode-int                         ( prop len data-off )
    nip nip r> swap true exit
  then
  2drop false
;

: detect-macio? ( -- flag )
  cur-phandle ?dup 0= if false exit then
  " name" rot get-package-property if false exit then
  decode-string 2swap 2drop
  2dup " ch-a" str=? if 2drop true exit then
  " ch-b" str=?
;

: escc-configure ( -- )
  " mmio?" prop-int? if
    0<> to scc-mmio?
  else
    true to scc-mmio?
  then

  " keyboard" has-prop? to scc-sun-kbd?

  detect-macio? if
    escc-clk-mac to scc-clk
    " name" cur-phandle get-package-property 0= if
      decode-string 2swap 2drop
      " ch-a" str=? if 1 else 0 then
    else
      0
    then
    to scc-chan-idx

    macio-reg-offsets? if
      over - to scc-data-off           ( ctrl-off )
      " AAPL,address" prop-int? if
        nip to scc-ctrl
      else
        " address" prop-int? if
          nip to scc-ctrl
        else
          my-self if
            my-space 1 " map-in" $call-parent to scc-ctrl
          else
            drop 0 to scc-ctrl
          then
        then
      then
    else
      " AAPL,address" prop-int? if
        to scc-ctrl
      else
        " address" prop-int? if
          to scc-ctrl
        else
          0 to scc-ctrl
        then
      then
      h# 10 to scc-data-off
    then
  else
    \ SPARC32 obio zs: channel B at +0, channel A at +4, data at ctrl+2
    escc-clk-sun to scc-clk
    " data-offset" prop-int? if to scc-data-off else 2 to scc-data-off then
    " chan-stride" prop-int? if to scc-chan-stride else 4 to scc-chan-stride then

    " address" prop-int? if
      to scc-ctrl
    else
      my-self if
        my-address my-space zs-reg-size " map-in" $call-parent
        to scc-ctrl
      else
        0 to scc-ctrl
      then
    then

    \ Select channel A if keyboard property or :a argument
    0 to scc-chan-idx
    scc-sun-kbd? if
      1 to scc-chan-idx
    else
      my-self if
        my-args dup 0> if
          drop c@ h# 61 = if 1 to scc-chan-idx then
        else
          2drop
        then
      then
    then
    scc-chan-idx if
      scc-ctrl scc-chan-stride + to scc-ctrl
    then
  then

  " data-offset" prop-int? if to scc-data-off then
  " clock-frequency" prop-int? if
    dup 0> if to scc-clk else drop then
  then
  " baud" prop-int? if
    to scc-baud
  else
    scc-sun-kbd? if sun-kbd-baud to scc-baud else opt-mode then
  then

  scc-ctrl scc-data-off + to scc-data
;

: escc-abort-poll ( -- )
  abort-scc-ctrl 0= if exit then
  abort-scc-mmio? if
    abort-scc-ctrl rb@
  else
    abort-scc-ctrl do-ioc@
  then
  \ Check Z8530 RR0 Break/Abort bit (0x80)
  h# 80 and if
    abort-scc-mmio? if
      abort-scc-data rb@
    else
      abort-scc-data do-ioc@
    then
    drop
    user-abort
  then
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 package methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  escc-configure
  0 to scc-shiftstate
  scc-fifo-reset
  false to scc-abort?
  \ Nobody else may have set the speed of the keyboard line
  escc-init-line
  true
;

: close ( -- )
  scc-abort? if
    ['] escc-abort-poll 0 alarm
    false to scc-abort?
    0 to abort-scc-ctrl
  then
;

: read ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  scc-sun-kbd? if
    sunkbd-dataready? 0= if 2drop -2 exit then
    0 -rot bounds ?do
      sunkbd-dataready? 0= if leave then
      sunkbd-readdata i c!
      1+
    loop
  else
    escc-charav? 0= if 2drop -2 exit then
    0 -rot bounds ?do
      escc-charav? 0= if leave then
      escc-getchar i c!
      1+
    loop
  then
;

: write ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  scc-sun-kbd? if nip exit then
  dup -rot bounds ?do
    i c@ escc-putchar
  loop
;

\ Set up the line again after another program has used the chip
: restart-line ( -- )
  0 to scc-shiftstate
  scc-fifo-reset
  escc-init-line
;

: install-abort ( -- )
  scc-abort? scc-sun-kbd? or if exit then
  scc-ctrl to abort-scc-ctrl
  scc-data to abort-scc-data
  scc-mmio? to abort-scc-mmio?
  true to scc-abort?
  ['] escc-abort-poll d# 100 alarm
;

: remove-abort ( -- )
  scc-abort? 0= if exit then
  ['] escc-abort-poll 0 alarm
  false to scc-abort?
  0 to abort-scc-ctrl
;

: selftest ( -- fail-code )
  escc-configure
  scc-ctrl 0= scc-data 0= or if 1 exit then
  ctrl-c@ h# ff = if 2 exit then
  scc-sun-kbd? 0= if
    false
    h# 10000 0 do
      ctrl-c@ rr0-tx-empty and if drop true leave then
    loop
    0= if 3 exit then
  then
  0
;

headerless

\ -------------------------------------------------------------------------
\ Node initialization
\ -------------------------------------------------------------------------

: escc-driver-init ( -- )
  " name" has-prop? 0= if
    " zs" device-name
  then
  " device_type" has-prop? 0= if
    " serial" device-type
  then
  escc-configure
  scc-sun-kbd? 0= scc-ctrl 0<> and if
    escc-init-line
  then
;

escc-driver-init

end0
