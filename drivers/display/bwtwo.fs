\ tag: driver for bwtwo, the monochrome display cards on SBus
\
\ This is for cards without FCode of their own. The card tells the kind of the
\ monitor, and that decides the resolution.
\
\ Only tested with a model for QEMU, not with a real card.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

-1 value regs
-1 value fb-addr
0 value xres
0 value yres

: map-in ( offset size -- virt ) >r my-space r> " map-in" $call-parent ;
: >reg ( offset size -- addr len )
  >r 0 my-address d+ my-space encode-phys r> encode-int encode+
;

\ The timing registers 14 to 1f, and then the clock for the control register
: timing-1600  ( -- a l ) " "(8b2803137b05342e000aff0121)" ;
: timing-ecl   ( -- a l ) " "(651e040c5e03a7230008ff0120)" ;
: timing-mono  ( -- a l ) " "(bb2b0313b003a6220105ff0120)" ;
: timing-76hz  ( -- a l ) " "(b727030fae03ae2a0109ff0124)" ;
: timing-66hz  ( -- a l ) " "(bb2b0414ae03a8240105ff0120)" ;

: status ( -- n ) regs h# 11 + c@ ;

: large? ( -- flag ) status h# 7f and h# 53 = ;

: timing ( -- addr len )
  large? if timing-1600 exit then
  status h# f and case
    3 of timing-ecl endof
    2 of timing-mono endof
    drop
    status h# 70 and dup h# 40 = swap h# 60 = or
    if timing-76hz else timing-66hz then
    exit
  endcase
;

: start-video ( -- )
  timing 1- 0 do                       ( addr )
    dup i + c@ regs h# 14 + i + c!
  loop
  d# 12 + c@ h# 40 or regs h# 10 + c!  \ clock, timing on, picture on
;

: bwtwo-install ( -- )
  fb-addr -1 = if
    regs -1 = if h# 400000 h# 20 map-in to regs then
    start-video
    h# 800000 xres yres * 8 / map-in dup to fb-addr
    encode-int " address" property
  then
  fb-addr to frame-buffer-adr
  xres " to openbios-video-width" evaluate
  yres " to openbios-video-height" evaluate
  default-font set-font
  xres yres over char-width / 4 - over char-height / 4 -
  fb1-install
;

: bwtwo-init ( -- )
  " bwtwo" device-name
  " display" device-type
  h# 0 h# 1000000 >reg " reg" property

  h# 400000 h# 20 map-in to regs
  large? if d# 1600 d# 1280 else d# 1152 d# 900 then to yres to xres
  xres encode-int " width" property
  yres encode-int " height" property
  xres 8 / encode-int " linebytes" property
  1 encode-int " depth" property
  h# b encode-int " cursorshift" property
  status 4 rshift 7 and encode-int " monitor-sense" property
  5 sbus-intr>cpu encode-int 0 encode-int encode+ " intr" property
  " SUNW" encode-string " manufacturer" property
  " ISO8859-1" encode-string " character-set" property

  ['] bwtwo-install is-install
;

bwtwo-init

end0
