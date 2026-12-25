\ tag: Maxim MAX98927 speaker amplifier
\
\ An amplifier for one speaker, which is on while the device is open. It gets
\ the sound from an I2S port, with 8 slots of 16 bits at 48 kHz, of which left
\ is the first and right the second. The property "channel" tells which one is
\ ours. The parent provides i2c-transfer.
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

: my-int ( str len -- n )
  get-my-property if 0 exit then
  decode-int nip nip
;

0 value target
0 value channel
create msg 4 allot

: amp! ( byte reg -- ok? )
  wbsplit msg c! msg 1+ c!  msg 2+ c!
  msg 3 0 0 target " i2c-transfer" $call-parent
;

: amp@ ( reg -- byte )
  wbsplit msg c! msg 1+ c!
  msg 2 msg 3 + 1 target " i2c-transfer" $call-parent
  if msg 3 + c@ else 0 then
;

\ The value and the register. What is not here has a good value after reset.
create settings
  h# 75 c, h# 14 c,                    \ warn when it gets too warm,
  h# 8c c, h# 15 c,                    \ and switch off
  h# 03 c, h# 18 c,                    \ listen to the slots 0 and 1
  h# ff c, h# 1c c,                    \ do not talk in any slot
  h# ff c, h# 1d c,
  h# 58 c, h# 20 c,                    \ 16 bits, a short pulse for each frame
  h# 00 c, h# 21 c,                    \ the other side has the clock
  h# 26 c, h# 22 c,                    \ 128 bits for each frame
  h# 08 c, h# 23 c,                    \ 48 kHz
  h# 88 c, h# 24 c,
  h# 01 c, h# 26 c,                    \ slot 0 is left, slot 1 is right
  h# 38 c, h# 36 c,                    \ volume
  h# 03 c, h# 37 c,                    \ no direct current
  h# 00 c, h# 3b c,                    \ sound comes from the port
  h# 05 c, h# 3c c,                    \ gain of the speaker
  h# 1c c, h# 40 c,                    \ voltage of the boost converter,
  h# 3e c, h# 42 c,                    \ and its largest current
  h# f7 c, h# 3f c,                    \ measure battery and temperature
  h# 04 c, h# 43 c,
  h# 00 c, h# 44 c,
  h# 24 c, h# 45 c,
  h# 06 c, h# 7f c,                    \ when the battery gets weak
  h# 08 c, h# 82 c,                    \ the boost follows the sound
  h# 01 c, h# 86 c,
  h# 01 c, h# 3a c,
here settings - constant /settings

external

: open ( -- flag )
  1 h# 100 amp! 0= if false exit then
  d# 10 ms
  /settings 0 ?do
    settings i + dup c@ swap 1+ c@ amp! 0= if false unloop exit then
  2 +loop
  channel 6 lshift h# 25 amp! 0= if false exit then
  1 h# ff amp!
;

: close ( -- ) 0 h# ff amp! drop  0 h# 3a amp! drop ;

headerless

\ amplifier0, amplifier1, ...
: set-alias ( -- )
  find-dev-xt 0= get-pkg-path-xt 0= or (property)-xt 0= or if exit then
  " /aliases" find-dev-xt execute 0= if exit then
  >r
  " amplifier0" r@ get-package-property if " amplifier0" else
    2drop " amplifier1"
  then
  active-pkg-xt execute get-pkg-path-xt execute encode-string
  2swap r> (property)-xt execute
;

: amp-probe ( -- )
  " amplifier" device-name
  " amplifier" device-type
  " MX98927" encode-string " compatible" property
  " reg" my-int to target
  " channel" my-int to channel
  set-alias
;

amp-probe

end0
