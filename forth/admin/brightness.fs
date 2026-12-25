\ tag: brightness of the screen and the keyboard, and the keys for it
\
\ Laptops have keys for the brightness and for the volume. The driver of the
\ keyboard gives them to hot-key. The devices with the aliases "backlight"
\ and "keyboard-light" have the methods get-brightness and set-brightness.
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

: hot-key ( scancode -- )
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
