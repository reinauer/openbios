\ tag: backlight of the screen on Intel laptops
\
\ For the graphics of the 100 to 300 series chips. The firmware has started
\ the screen, and has chosen how the panel gets its brightness. That is either
\ a number in a register of the panel, which we write through the AUX channel
\ of its eDP link, or a signal of which we change the part of the time that
\ the light is on.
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

: map-regs ( -- )
  " assigned-addresses" get-my-property if exit then
  decode-phys >r >r >r 2drop r> r> r>  ( lo mid hi )
  dup h# ff and h# 10 <> if 3drop exit then
  h# 100000 " pci-map-in" $call-parent to regs
;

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

external

: open  ( -- flag ) full 0<> ;
: close ( -- ) ;

: get-brightness ( -- percent true | false )
  full 0= if false exit then
  level@ d# 100 * full 2/ + full / true
;

\ Never quite dark: how should anybody find the way back?
: set-brightness ( percent -- )
  2 max d# 100 min full * d# 100 / level!
;

headerless

: backlight-probe ( -- )
  " display" device-name
  map-regs regs 0= if exit then
  find-panel full 0= if find-signal then
  full 0= if exit then
  " /aliases" find-dev-xt execute if
    >r
    active-pkg-xt execute get-pkg-path-xt execute encode-string
    " backlight" r> (property)-xt execute
  then
;

backlight-probe

end0
