\ tag: display output of the StarFive JH7110
\
\ HDMI of the VisionFive 2 and boards like it: a Verisilicon DC8200 display
\ controller, and an HDMI transmitter with a PHY from Innosilicon. The driver
\ also turns on what they need: two supplies of the power management chip, a
\ power domain, clocks, resets and pins.
\
\ The node has the property "frame-memory" with the address and the size of
\ memory for the picture. It has to be below 4 GiB. The controller does not
\ look into the caches of the CPU, so the CPU writes the picture through the
\ window that bypasses them.
\
\ The mode is the preferred one of the monitor, if it can be shown.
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

: (set-val) ( val str len -- )
  $find if
    " (to)" (find-xt) ?dup if execute else 2drop then
  else
    2drop drop
  then
;

" setup-video" (find-xt) value setup-video-xt

h# 02010000 constant l2-cache
h# 12050000 constant i2c5
h# 13020000 constant syscrg
h# 13040000 constant sysgpio
h# 17030000 constant pmu
h# 29400000 constant dc8200
h# 29590000 constant hdmi
h# 295c0000 constant voutcrg

\ From cached memory to the same memory without caches
h# 4 d# 32 lshift constant uncached

: bits-on  ( mask addr -- ) tuck rl@ or swap rl! ;
: bits-off ( mask addr -- ) tuck rl@ swap invert and swap rl! ;

\ Wait until one of the bits is set
: wait-bits ( mask addr -- ok? )
  get-msecs d# 100 + >r
  begin
    2dup rl@ and if 2drop r> drop true exit then
    get-msecs r@ - 0>
  until
  2drop r> drop false
;

\ -------------------------------------------------------------------------
\ Supplies, from the AXP15060 on the fifth I2C bus. The bits 0 to 4 of a
\ register switch the outputs ALDO1 to ALDO5.
\ -------------------------------------------------------------------------

fload ../i2c/i2c-dw-transfer.fs

h# 36 constant pmic
h# 11 constant pmic-switches
h# 21 constant pmic-aldo3              \ 0.7 V, and 0.1 V for each step
h# 23 constant pmic-aldo5

2 alloc-mem value pmic-buf

: pmic@ ( reg -- byte true | false )
  pmic-buf c!
  pmic-buf 1 pmic-buf 1+ 1 pmic (i2c-transfer)
  dup if pmic-buf 1+ c@ swap then
;

: pmic! ( byte reg -- ok? )
  pmic-buf c! pmic-buf 1+ c!
  pmic-buf 2 0 0 pmic (i2c-transfer)
;

\ Turn an output on, unless it is. The voltage is only changed while it is off.
: supply-on ( steps reg mask -- ok? )
  pmic-switches pmic@ 0= if 3drop false exit then
  2dup and if 2drop 2drop true exit then
  or >r                                ( steps reg  R: switches )
  dup pmic@ 0= if r> drop 2drop false exit then
  h# e0 and rot or swap pmic! 0= if r> drop false exit then
  r> pmic-switches pmic!
;

: supplies-on ( -- )
  i2c5 to i2c
  ic-comp-type i2c@ h# 44570140 <> if exit then
  d# 11 pmic-aldo3 h# 04 supply-on     \ 1.8 V
  d#  2 pmic-aldo5 h# 10 supply-on     \ 0.9 V
  and 0= if ." HDMI: no answer from the power management chip" cr then
  d# 2 ms
;

\ -------------------------------------------------------------------------
\ Power domain, clocks and resets
\ -------------------------------------------------------------------------

h# 10 constant vout-domain

: domain-on ( -- ok? )
  vout-domain pmu h# 80 + rl@ and if true exit then
  vout-domain pmu h# 0c + rl!
  h# ff pmu h# 44 + rl!
  h# 05 pmu h# 44 + rl!
  h# 50 pmu h# 44 + rl!
  vout-domain pmu h# 80 + wait-bits
;

: clock-on ( n crg -- ) swap 4 * + h# 80000000 swap bits-on ;

: (release) ( n assert status -- )
  2 pick d# 32 / 4 * tuck + >r +       ( n assert  R: status )
  1 rot d# 31 and lshift swap          ( mask assert )
  2dup bits-off drop
  r> wait-bits drop
;

: sys-release  ( n -- ) syscrg h# 2f8 + syscrg h# 308 + (release) ;
: vout-release ( n -- ) voutcrg h# 48 + voutcrg h# 4c + (release) ;

: clocks-on ( -- )
  d# 60 syscrg clock-on                \ the way to the memory
  d# 26 sys-release
  d# 58 syscrg clock-on                \ the clock for all of them
  d# 62 syscrg clock-on
  d# 61 syscrg clock-on
  d# 63 syscrg clock-on
  d# 43 sys-release
  h# 7000000 voutcrg d# 28 + bits-off  \ no pixel clock from the PHY yet
  d# 18 d# 15 do i voutcrg clock-on loop       \ HDMI
  9 vout-release
  8 4 do i voutcrg clock-on loop               \ DC8200
  0 vout-release 1 vout-release 2 vout-release
;

\ -------------------------------------------------------------------------
\ Pins: each has a byte that says what enables the output, one for the
\ output, and each input signal has one with the number of the pin plus 2.
\ -------------------------------------------------------------------------

: gpio-byte! ( byte index table -- )
  sysgpio + swap
  dup 3 invert and rot +               ( byte index addr )
  swap 3 and 8 * swap >r               ( byte shift  R: addr )
  h# ff over lshift r@ rl@ swap invert and
  -rot lshift or r> rl!
;

: pad! ( n pin -- )
  4 * sysgpio h# 120 + + >r
  h# 19 r@ bits-off r> bits-on         \ input, pull up and pull down
;

: pins-on ( -- )
  9 0 pad!  9 1 pad!  1 d# 15 pad!
  2 6 h# 80 gpio-byte!  d# 11 0 h# 40 gpio-byte!  3 0 0 gpio-byte!
  3 7 h# 80 gpio-byte!  d# 12 1 h# 40 gpio-byte!  4 1 0 gpio-byte!
  1 d# 15 0 gpio-byte!  d# 17 8 h# 80 gpio-byte!
;

\ -------------------------------------------------------------------------
\ Modes
\ -------------------------------------------------------------------------

fload edid.fs

0 value frame-memory
0 value frame-size

: mode-fits? ( -- flag )
  m-khz d# 25000 d# 297000 between
  m-width 7 and 0= and
  m-width m-height * 4 * frame-size <= and
  m-vblank d# 256 < and                \ the size of a register
;

\ -------------------------------------------------------------------------
\ HDMI. The registers have 8 bits, and are 4 bytes apart.
\ -------------------------------------------------------------------------

: hdmi@ ( reg -- byte ) 4 * hdmi + rl@ h# ff and ;
: hdmi! ( byte reg -- ) 4 * hdmi + rl! ;
: hdmi-w! ( u16 reg -- ) >r wbsplit r@ 1+ hdmi! r> hdmi! ;

: hdmi-wait ( mask reg -- ok? ) 4 * hdmi + wait-bits ;

\ Without a mode, the clock for the registers drives the bus to the monitor:
\ 49.5 MHz / 4 / 124 is 100 kHz.
: ddc-start ( -- )
  h# 75 0 hdmi!
  d# 1 ms
  d# 124 h# 4b hdmi-w!
  0 h# c0 hdmi!                        \ no interrupts
;

: monitor? ( -- flag ) h# 80 h# c8 hdmi-wait ;

: read-edid ( addr -- ok? )
  4 h# c1 hdmi!
  0 h# 4f hdmi!                        \ from the start of the buffer
  0 h# 4e hdmi!
  0 h# 4d hdmi!                        \ this starts it
  4 h# c1 hdmi-wait 0= if drop false exit then
  /edid bounds do h# 50 hdmi@ i c! loop
  4 h# c1 hdmi!
  true
;

\ The first PLL multiplies 24 MHz. Its output is divided by the same number
\ for pixels and for the characters of HDMI. Each number has values for the
\ registers 1a4 to 1a6. The PLL works from 1.5 to 3 GHz.
create pll-dividers
  d# 96 c, h# 2f c, h# 6c c, h# 64 c,
  d# 80 c, h# 3a c, h# 6a c, h# 64 c,
  d# 48 c, h# 2a c, h# 4c c, h# 42 c,
  d# 32 c, h# 1a c, h# 41 c, h# 64 c,
  d# 24 c, h# 25 c, h# 03 c, h# 64 c,
  d# 16 c, h# 15 c, h# 41 c, h# 42 c,
  d#  8 c, h# 05 c, h# 01 c, h# 42 c,

: find-dividers ( khz -- addr )
  pll-dividers
  begin 2dup c@ * d# 3000000 > while 4 + repeat
  nip
;

: pre-pll! ( khz -- )
  dup find-dividers >r
  r@ c@ * d# 24000 /mod                ( remainder n )
  1 h# 1a1 hdmi!
  dup h# ff and h# 1a3 hdmi!
  8 rshift over if h# c0 else h# f0 then or h# 1a2 hdmi!
  d# 24 lshift d# 24000 /              ( fraction )
  lbsplit drop h# 1d1 hdmi! h# 1d2 hdmi! h# 1d3 hdmi!
  r@ 1+ c@ h# 1a4 hdmi!
  r@ 2+ c@ h# 1a5 hdmi!
  r> 3 + c@ h# 1a6 hdmi!
;

\ The second PLL is for the serial output: divider, factor, divider behind it
: post-pll! ( khz -- )
  dup d# 25200 <= if drop 1 d# 80 d# 13 else
  dup d# 33750 <= if drop 1 d# 40 d# 11 else
  d# 241700 <= if 1 d# 20 1 else 4 d# 20 0 then then then
  dup h# 1ad hdmi!
  if h# 0e else h# 02 then >r
  h# 1ac hdmi! h# 1ab hdmi!
  r> h# 1aa hdmi!
;

: plls-on ( -- ok? )
  h# 1b0 hdmi@ 4 or h# 1b0 hdmi!
  h# 0f h# 1cc hdmi!
  1 h# 1a0 hdmi!
  h# 0f h# 1aa hdmi!
  m-khz pre-pll!
  m-khz post-pll!
  0 h# 1a0 hdmi!
  1 h# 1a9 hdmi-wait 1 h# 1af hdmi-wait and
;

: hdmi-timing! ( -- )
  m-htotal            h# 09 hdmi-w!
  m-hblank            h# 0b hdmi-w!
  m-hblank m-hfront - h# 0d hdmi-w!
  m-hsync             h# 0f hdmi-w!
  m-vtotal            h# 11 hdmi-w!
  m-vblank            h# 13 hdmi!
  m-vblank m-vfront - h# 14 hdmi!
  m-vsync             h# 15 hdmi!
  1 m-hpos? if 4 or then m-vpos? if 8 or then h# 08 hdmi!
;

: hdmi-on ( -- ok? )
  plls-on 0= if false exit then
  7 h# 1b4 hdmi!
  h# 71 h# 1be hdmi!
  \ Stronger edges for fast signals
  m-khz d# 148000 >= if 2 h# 22 else 0 0 then
  h# 1c0 hdmi! h# 1bf hdmi!
  h# 63 0 hdmi!
  hdmi-timing!
  h# 61 0 hdmi!
  h# 8f h# 1b2 hdmi!
  0 h# ce hdmi!
  1 h# ce hdmi!
  true
;

\ -------------------------------------------------------------------------
\ Display controller, with the first plane on the first output
\ -------------------------------------------------------------------------

: dc! ( n reg -- ) dc8200 + rl! ;
: dc-size ( -- n ) m-height d# 15 lshift m-width or ;

: sync! ( positive? start len reg -- )
  >r over + d# 15 lshift or
  h# 40000000 or swap 0= if h# 80000000 or then
  r> dc!
;

: dc-off ( -- )
  9 dc8200 h# 1ccc + bits-off
  h# 1000 dc8200 h# 1418 + bits-off
  1 h# 2518 dc!
;

: dc-on ( -- )
  \ The pixel clock comes from the PHY
  h# 1000000 voutcrg d# 28 + bits-on

  0                              h# 1518 dc!
  5 d# 26 lshift                 h# 1518 dc!       \ X8R8G8B8
  frame-memory                   h# 1400 dc!
  m-width 4 *                    h# 1408 dc!
  0                              h# 24d8 dc!
  dc-size                        h# 24e0 dc!
  dc-size                        h# 1810 dc!
  2                              h# 2510 dc!       \ do not blend
  h# 2000                        h# 1cc0 dc!
  h# 3000                        h# 1cc0 dc!       \ use it

  m-htotal d# 16 lshift m-width or  h# 1430 dc!
  m-vtotal d# 16 lshift m-height or h# 1440 dc!
  m-hpos? m-width m-hfront + m-hsync h# 1438 sync!
  m-vpos? m-height m-vfront + m-vsync h# 1448 sync!
  0                              h# 1410 dc!       \ do not dither
  8 dc8200 h# 1cd0 + bits-off
  5                              h# 14b8 dc!       \ RGB with 24 bits
  h# 111                         h# 1418 dc!
  h# 1111                        h# 1418 dc!
  1                              h# 1ccc dc!
  1                              h# 2518 dc!
;

\ -------------------------------------------------------------------------
\ Display device
\ -------------------------------------------------------------------------

0 value frame                          \ for the CPU
0 value open-count

\ What is in the cache must not end up on the screen later
: clear-frame ( -- )
  frame-memory frame-size bounds ?do
    i 4 rshift l2-cache h# 240 + rl!
  h# 40 +loop
  frame m-width m-height * 4 * erase
;

external

: color! ( r g b index -- ) 2drop 2drop ;

: dimensions ( -- width height ) m-width m-height ;

: selftest ( -- fail-code )
  frame 0= if 1 exit then
  frame rl@ >r
  h# 12345678 frame rl!
  frame rl@
  r> frame rl!
  h# 12345678 = if 0 else 2 then
;

headerless

: display-install ( -- )
  open-count 0= if
    frame to frame-buffer-adr
    default-font set-font
    m-width m-height over char-width / over char-height /
    fb8-install
  then
  open-count 1+ to open-count
;

: display-remove ( -- )
  open-count 1- 0 max to open-count
;

: find-frame ( -- ok? )
  " frame-memory" get-my-property if false exit then
  decode-int to frame-memory
  decode-int to frame-size
  2drop true
;

: start-display ( -- ok? )
  domain-on 0= if ." HDMI: no power" cr false exit then
  clocks-on
  pins-on
  supplies-on
  ddc-start
  monitor? 0= if false exit then
  ['] read-edid ['] mode-fits? edid-mode? 0= if default-mode then
  frame-memory uncached + to frame
  clear-frame
  dc-off
  hdmi-on 0= if ." HDMI: no clock" cr false exit then
  dc-on
  true
;

: publish-display ( -- )
  " display" device-type
  " starfive,jh7110-display" encode-string " compatible" property
  m-width      encode-int " width"     property
  m-height     encode-int " height"    property
  d# 32        encode-int " depth"     property
  m-width 4 *  encode-int " linebytes" property
  frame d# 32 rshift encode-int frame encode-int encode+ " address" property

  setup-video-xt ?dup if execute then
  m-width     " openbios-video-width"  (set-val)
  m-height    " openbios-video-height" (set-val)
  d# 32       " depth-bits"            (set-val)
  m-width 4 * " line-bytes"            (set-val)
  frame to frame-buffer-adr

  ['] display-install is-install
  ['] display-remove  is-remove
;

: display-probe ( -- )
  " display" device-name
  dc8200 0 encode-phys 0 encode-int encode+ h# 2900 encode-int encode+
  " reg" property
  find-frame 0= if exit then
  start-display if publish-display then
;

display-probe

end0
