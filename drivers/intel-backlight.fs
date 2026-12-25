\ tag: backlight and rotation of the screen on Intel laptops
\
\ For the graphics of the 100 to 300 series chips. The firmware has started
\ the screen, and has chosen how the panel gets its brightness. That is either
\ a number in a register of the panel, which we write through the AUX channel
\ of its eDP link, or a signal of which we change the part of the time that
\ the light is on.
\
\ The chip can also turn the picture, for laptops that can be folded.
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

" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt

h# c8250 constant pwm-control          \ bit 31: on
h# c8254 constant pwm-duty             \ period and time that the light is on

0 value regs

0 value bar

: find-bar ( register -- lo mid hi true | false )
  to bar
  " assigned-addresses" get-my-property if false exit then
  begin dup while
    decode-phys dup h# ff and bar = if
      4 roll drop 3 roll drop true exit
    then
    3drop decode-int drop decode-int drop
  repeat
  2drop false
;

: map-regs ( -- )
  h# 10 find-bar 0= if exit then
  h# 1000000 " pci-map-in" $call-parent to regs
;

: reg@ ( register -- n ) regs + rl@ ;
: reg! ( n register -- ) regs + rl! ;

\ -------------------------------------------------------------------------
\ The registers of the panel
\ -------------------------------------------------------------------------

h# 64010 constant aux-control          \ bit 31: busy, bits 24-20: size
h# 64014 constant aux-data

h# 721 constant panel-mode             \ bits 1-0 = 2: brightness is a register
h# 722 constant panel-level
h# 724 constant panel-bits             \ number of bits of the brightness

\ The answer is in aux-data. Its first byte is 0 if the panel did it.
: aux-send ( header size -- ok? )
  swap aux-data regs + rl!
  d# 20 lshift h# de0000ff or aux-control regs + rl!
  d# 10 0 do
    1 ms
    aux-control regs + rl@ dup h# 80000000 and 0= if
      h# 12000000 and 0=               \ no timeout, no error
      aux-data regs + rl@ d# 24 rshift 0= and
      unloop exit
    then
    drop
  loop
  false
;

\ A panel that is busy asks us to try again
: aux ( header size -- ok? )
  5 0 do
    2dup aux-send if 2drop true unloop exit then
  loop
  2drop false
;

: panel@ ( register -- byte )
  8 lshift h# 90000000 or 4 aux if
    aux-data regs + rl@ d# 16 rshift h# ff and
  else 0 then
;

: panel-level! ( n -- )
  d# 16 lshift aux-data 4 + regs + rl!
  panel-level 8 lshift h# 80000001 or 6 aux drop
;

\ -------------------------------------------------------------------------
\ Brightness
\ -------------------------------------------------------------------------

false value panel?                     \ is it a register of the panel?
0 value full                           \ the number for all of the light

: find-panel ( -- )
  panel-mode panel@ 3 and 2 <> if exit then
  panel-bits panel@ h# 1f and dup 8 d# 17 within 0= if drop exit then
  1 swap lshift 1- to full  true to panel?
;

: find-signal ( -- )
  pwm-control regs + rl@ h# 80000000 and 0= if exit then
  pwm-duty regs + rl@ d# 16 rshift h# ffff and to full
;

: level@ ( -- n )
  panel? if
    panel-level panel@ 8 lshift panel-level 1+ panel@ or
  else
    pwm-duty regs + rl@ h# ffff and
  then
;

: level! ( n -- )
  panel? if panel-level! else
    full d# 16 lshift or pwm-duty regs + rl!
  then
;

\ -------------------------------------------------------------------------
\ Rotation
\ -------------------------------------------------------------------------

\ The chip can turn a picture by 180 degrees as it is. For 90 degrees, the
\ picture has to be in tiles of 128 bytes by 32 lines, one in each page, and
\ the chip has to see the columns of tiles as rows. So there is a second
\ picture, in graphics memory that the firmware has left alone, and a second
\ view of its pages. A fence makes the tiles look like an ordinary picture to
\ the processor.

h# 70180 constant plane-control        \ bit 31: on, 12-10: tiles, 1-0: rotation
h# 70188 constant plane-stride
h# 70190 constant plane-size
h# 7019c constant plane-surface        \ writing it makes changes happen
h# 701a4 constant plane-offset
h# 70240 constant plane-watermark
h# 7027c constant plane-buffer
h# 100000 constant fence
h# 101008 constant gtt-flush
h# 800000 constant gtt

h# 1000 constant tiles-page            \ where the second picture is, and
h# 5000 constant view-page             \ its view for the screen

0 value aperture
0 value across                         \ size of the panel in pixels
0 value down
0 value tiles-x                        \ size of the second picture in tiles
0 value tiles-y
0 value tiles-made?
false value sideways?
create plane-saved 5 cells allot

: gtt@ ( page -- entry ) 3 lshift gtt + reg@ ;
: gtt! ( entry page -- ) 3 lshift gtt + 2dup reg! nip 0 swap 4 + reg! ;

: watermark ( -- blocks )
  across 4 * dup 4 * 9 rshift 1+  swap 9 rshift 1+ +
;

\ Is there memory that nothing else uses?
: tiles-fit? ( -- flag )
  \ On, and not in tiles. A literal with bit 31 set would be negative.
  plane-control reg@ d# 10 rshift h# 200007 and h# 200000 <> if
    false exit
  then
  plane-surface reg@ h# fffff000 and
  plane-stride reg@ h# 3ff and 6 lshift down * +
  tiles-page d# 12 lshift u> if false exit then
  tiles-x tiles-y * dup view-page tiles-page - u> if drop false exit then
  tiles-page gtt@ swap 0 ?do           ( entry )
    i d# 12 lshift over + tiles-page i + gtt@ <> if drop false unloop exit then
  loop
  dup 1 and 0= if drop false exit then
  \ The view must not replace pages that are in use
  view-page tiles-page - d# 12 lshift + view-page gtt@ <>
  plane-buffer reg@ dup d# 16 rshift h# 7ff and swap h# 7ff and -
  watermark 2* > and
;

: make-view ( -- )
  view-page tiles-page gtt@            ( page entry )
  tiles-x 0 do
    tiles-y 0 do
      tiles-y 1- i - tiles-x * j + d# 12 lshift over +
      2 pick gtt!
      swap 1+ swap
    loop
  loop
  2drop
  1 gtt-flush reg!
;

: make-tiles ( -- )
  true to tiles-made?
  plane-size reg@
  dup h# 1fff and 1+ to across  d# 16 rshift h# fff and 1+ to down
  down 4 * d# 127 + 7 rshift to tiles-x
  across d# 31 + 5 rshift to tiles-y
  tiles-fit? 0= if exit then
  h# 18 find-bar 0= if exit then
  h# 4000000 " pci-map-in" $call-parent
  tiles-page d# 12 lshift + to aperture
  make-view
;

: fence-on ( -- )
  0 fence reg!
  tiles-page tiles-x tiles-y * + 1- d# 12 lshift tiles-x 1- or  fence 4 + reg!
  tiles-page d# 12 lshift 3 or fence reg!
;

: plane! ( control stride offset watermark surface -- )
  >r plane-watermark reg! plane-offset reg! plane-stride reg! plane-control reg!
  r> plane-surface reg!
  d# 20 ms                             \ it happens with the next picture
;

: plane-back ( -- )
  sideways? 0= if exit then
  false to sideways?
  5 0 do plane-saved i cells + @ loop plane!
  0 fence reg!
;

external

: open  ( -- flag ) regs 0<> ;
: close ( -- ) ;

: get-brightness ( -- percent true | false )
  full 0= if false exit then
  level@ d# 100 * full 2/ + full / true
;

\ Never quite dark: how should anybody find the way back?
: set-brightness ( percent -- )
  full 0= if drop exit then
  2 max d# 100 min full * d# 100 / level!
;

\ The direction counts quarter turns. For 1 and 3 there is another picture
\ with its own size. It fails if the chip or the memory do not allow that.
: portrait ( direction -- address width height line-bytes true | false )
  tiles-made? 0= if make-tiles then
  aperture 0= if drop false exit then
  sideways? 0= if
    plane-control reg@ 3 invert and plane-saved !
    plane-stride reg@ plane-saved cell+ !
    plane-offset reg@ plane-saved 2 cells + !
    plane-watermark reg@ plane-saved 3 cells + !
    plane-surface reg@ plane-saved 4 cells + !
    fence-on
    aperture tiles-x 7 lshift down across max * 0 fill
  then
  true to sideways?
  plane-saved @ or h# 1000 or
  tiles-y
  tiles-y 5 lshift across -
  watermark h# 80014000 or
  view-page d# 12 lshift
  plane!
  aperture down across tiles-x 7 lshift true
;

\ 0 or 2
: landscape ( direction -- )
  plane-back
  plane-control reg@ dup h# 80000000 and 0= if 2drop exit then
  3 invert and or plane-control reg!
  plane-surface reg@ plane-surface reg!
;

headerless

: set-alias ( name-str name-len -- )
  active-pkg-xt execute get-pkg-path-xt execute encode-string 2swap
  " /aliases" find-dev-xt execute if
    (property)-xt execute
  else 2drop 2drop then
;

: backlight-probe ( -- )
  " display" device-name
  map-regs regs 0= if exit then
  " screen-rotation" set-alias
  find-panel full 0= if find-signal then
  full if " backlight" set-alias then
;

backlight-probe

end0
