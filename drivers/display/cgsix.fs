\ tag: driver for cgsix (GX), the accelerated 8 bit display cards on SBus
\
\ This is for cards without FCode of their own. It does not use the graphics
\ engine, but gives it a state in which it does not disturb. The timing of the
\ picture is left as it is, and the resolution is the one the card reports.
\
\ Only tested with a model for QEMU, not with a real card.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

-1 value dac
-1 value fhc                           \ with the thc one page later
-1 value fbc                           \ with the tec one page later
-1 value fb-addr
0 value xres
0 value yres

: map-in ( offset size -- virt ) >r my-space r> " map-in" $call-parent ;
: >reg ( offset size -- addr len )
  >r 0 my-address d+ my-space encode-phys r> encode-int encode+
;

: revision ( -- n ) fhc l@ d# 20 rshift h# f and ;

: resolution ( -- width height )
  fhc l@ d# 11 rshift 3 and case
    0 of d# 1024 d# 768 endof
    1 of d# 1152 d# 900 endof
    2 of d# 1280 d# 1024 endof
    >r d# 1600 d# 1280 r>
  endcase
;

\ The DAC is on the upper 8 bits of the bus
: dac! ( byte reg -- ) swap d# 24 lshift swap dac + l! ;
: dac-control! ( value index -- ) 0 dac! 8 dac! ;

external

: color! ( r g b index -- )
  0 dac!
  swap rot                             ( b g r )
  4 dac! 4 dac! 4 dac!
;

headerless

: start-dac ( -- )
  h# ff 4 dac-control!                 \ show all planes
  0 5 dac-control!                     \ no blinking
  h# 73 6 dac-control!                 \ palette, no overlay
  0 7 dac-control!                     \ no test
;

: wait-engine ( -- )
  d# 100 0 do
    fbc h# 10 + l@ h# 10000000 and 0= if leave then
    1 ms
  loop
;

: start-engine ( -- )
  h# ffe0ffe0 fhc h# 18fc + l!         \ cursor off the screen
  h# c 0 do 0 fbc h# 1000 + i + l! 4 +loop      \ no transformation

  \ Early chips have mistakes in their cache
  revision 5 < if
    fhc l@ h# 1800 and h# 3bb or
    revision 2 < if h# 10000 or then
    fhc l!
  then

  \ The mode must not be written right after it was read
  fbc 4 + l@ h# 37ff80 invert and h# 22b280 or
  wait-engine fbc 4 + l!               \ 8 bits, both ways to the first plane
  0 fbc 8 + l!                         \ no clipping
  0 fbc h# c0 + l!  0 fbc h# c4 + l!
  0 fbc h# e0 + l!  0 fbc h# e4 + l!
  xres 1- fbc h# f0 + l!  yres 1- fbc h# f4 + l!

  fhc h# 1818 + dup l@ h# 400 or swap l!        \ picture on
;

: cgsix-install ( -- )
  fb-addr -1 = if
    fbc -1 = if h# 700000 h# 2000 map-in to fbc then
    dac -1 = if h# 200000 h# 10 map-in to dac then
    start-dac start-engine
    h# 800000 xres yres * map-in dup to fb-addr
    encode-int " address" property
  then
  fb-addr to frame-buffer-adr
  xres " to openbios-video-width" evaluate
  yres " to openbios-video-height" evaluate
  xres " to line-bytes" evaluate
  8 " to depth-bits" evaluate
  default-font set-font
  xres yres over char-width / over char-height /
  fb8-install
;

: cgsix-init ( -- )
  " cgsix" device-name
  " display" device-type
  h# 0 h# 1000000 >reg " reg" property

  h# 300000 h# 2000 map-in to fhc
  resolution to yres to xres
  xres encode-int " width" property
  yres encode-int " height" property
  xres encode-int " linebytes" property
  xres encode-int " awidth" property
  \ Megabytes of memory, and whether there is a second buffer in it
  1 encode-int " vmsize" property
  0 encode-int " dblbuf" property
  8 encode-int " depth" property
  revision encode-int " chiprev" property
  h# 39 encode-int 0 encode-int encode+ " intr" property
  " SUNW" encode-string " manufacturer" property
  " ISO8859-1" encode-string " character-set" property

  ['] cgsix-install is-install
;

cgsix-init

end0
