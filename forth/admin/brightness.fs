\ tag: screen and keyboard of laptops: brightness, keys and rotation
\
\ Laptops have keys for the brightness and for the volume. The driver of the
\ keyboard gives them to hot-key. The devices with the aliases "backlight"
\ and "keyboard-light" have the methods get-brightness and set-brightness.
\ What was chosen with the keys is kept for the next start.
\
\ Some laptops can be folded, and stand on their edges then. The picture is
\ turned if the device "screen-rotation" can do that, and if there is a sensor
\ that tells which way is up.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: (light@) ( alias-str alias-len -- percent true | false )
  open-dev dup 0= if exit then
  >r " get-brightness" r@ $call-method r> close-dev
;

: (light!) ( percent alias-str alias-len -- )
  open-dev dup 0= if 2drop exit then
  >r " set-brightness" r@ $call-method r> close-dev
;

: (light+) ( n alias-str alias-len -- )
  2dup (light@) 0= if 3drop exit then
  3 roll + 0 max d# 100 min -rot (light!)
;

: screen-light   ( percent -- ) s" backlight" (light!) ;
: keyboard-light ( percent -- ) s" keyboard-light" (light!) ;

: (ec-switches) ( -- n )
  s" keyboard-light" open-dev dup 0= if exit then
  >r " switches" r@ ['] $call-method catch if 3drop 1 then r> close-dev
;

\ A computer that cannot tell has an open lid
: lid-open?    ( -- flag )
  s" keyboard-light" open-dev dup 0= if drop true exit then close-dev
  (ec-switches) 1 and 0<>
;
: tablet-mode? ( -- flag ) (ec-switches) 2 and 0<> ;

s" true" s" auto-rotate?" bool-config

0 value screen-direction               \ quarter turns of the picture
true value (portrait-ok?)              \ not known to fail

create (landscape) 4 cells allot       \ the picture that is not sideways

: (picture!) ( address width height line-bytes -- )
  to line-bytes
  dup to screen-height to openbios-video-height
  dup to screen-width to openbios-video-width
  to frame-buffer-adr
;

\ For 1 and 3, the picture has another size. Only the boot menu can handle
\ that, and has to go back before anybody else uses the screen.
: turn-screen ( direction -- )
  dup screen-direction = if drop exit then
  s" screen-rotation" open-dev dup 0= if 2drop exit then
  >r
  dup 1 and if
    dup " portrait" r@ $call-method if ( direction addr w h stride )
      screen-direction 1 and 0= if
        frame-buffer-adr (landscape) !
        screen-width (landscape) cell+ !
        screen-height (landscape) 2 cells + !
        line-bytes (landscape) 3 cells + !
      then
      (picture!) to screen-direction
    else
      drop false to (portrait-ok?)
    then
  else
    dup " landscape" r@ $call-method
    screen-direction 1 and if
      4 0 do (landscape) i cells + @ loop (picture!)
    then
    to screen-direction
  then
  r> close-dev
;

\ Which side is up? It does not change if the screen is lying on a table, or
\ between two directions. As a laptop, it is always the right way up.
: (wanted-direction) ( -- direction )
  tablet-mode? 0= if 0 exit then
  s" keyboard-light" open-dev dup 0= if drop screen-direction exit then
  >r " gravity" r@ ['] $call-method catch if 3drop false then r> close-dev
  0= if screen-direction exit then
  drop                                 ( x y )
  over abs over abs - dup abs 800 < if 3drop screen-direction exit then
  0> if
    drop dup abs 1800 < if drop screen-direction exit then
    0< if 3 else 1 then
  else
    nip dup abs 1800 < if drop screen-direction exit then
    0< if 2 else 0 then
  then
;

\ Does somebody who can handle it have to turn the picture sideways, or back?
: (turn-sideways?) ( -- flag )
  auto-rotate? (portrait-ok?) and 0= if false exit then
  (wanted-direction) screen-direction xor 1 and 0<>
;

: (follow-direction) ( -- ) (wanted-direction) turn-screen ;

\ Everything else needs no help
: (auto-turn) ( -- )
  auto-rotate? 0= if exit then
  (wanted-direction) dup screen-direction xor 1 and if drop else turn-screen then
;


: (start-auto-turn) ( -- )
  s" screen-rotation" open-dev dup 0= if drop exit then close-dev
  s" keyboard-light" open-dev dup 0= if drop exit then
  >r " gravity" r@ ['] $call-method catch if 3drop false then
  r> close-dev
  if 3drop ['] (auto-turn) d# 500 alarm then
;

\ --- what the keys have changed ---

s" -1"       s" screen-brightness"    int-config    \ percent, or -1
s" -1"       s" keyboard-brightness"  int-config

: (keep-number) ( n name-str name-len -- )
  rot pocket todecstr 2swap ($setenv)
;

0 value (keep-levels-xt)

\ This runs when no such key was pressed for a while. Writing to the flash
\ for every step would take long, and wear it out.
: (keep-levels) ( -- )
  (keep-levels-xt) 0 alarm
  s" backlight" (light@) if s" screen-brightness" (keep-number) then
  s" keyboard-light" (light@) if s" keyboard-brightness" (keep-number) then
[IFDEF] CONFIG_SOUND
  snd-volume dup 0< if drop else
    s" sound-volume" (keep-number) -1 to snd-volume
  then
[THEN]
  (flush-nvram)
;
' (keep-levels) to (keep-levels-xt)

: (restore-levels) ( -- )
  screen-brightness dup 0< if drop else screen-light then
  keyboard-brightness dup 0< if drop else keyboard-light then
;

: hot-key ( scancode -- )
  (keep-levels-xt) d# 2000 alarm
  case
    14 of d# -10 s" backlight" (light+) endof
    15 of d#  10 s" backlight" (light+) endof
    17 of d# -10 s" keyboard-light" (light+) endof
    18 of d#  10 s" keyboard-light" (light+) endof
[IFDEF] CONFIG_SOUND
    20 of sound-mute endof
    2e of d# -10 sound-louder endof
    30 of d#  10 sound-louder endof
[THEN]
  endcase
;
