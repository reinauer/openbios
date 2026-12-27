\ tag: ADB (Apple Desktop Bus) bus, keyboard, and mouse driver
\
\ FCode driver for the Apple Desktop Bus (ADB) host controller abstraction,
\ device enumeration and relocation (addresses 1..7 -> 8..14), keyboard
\ scancode/modifier/VT100 translation, and mouse child nodes. Works with both
\ C-backed and FCode VIA-CUDA / VIA-PMU controllers via (adb-req).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C drivers (drivers/adb_bus.c, adb_kbd.c,
\ adb_mouse.c, kbd.c):
\   Copyright (C) 2005 Jocelyn Mayer
\   Copyright (C) 2005 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ ADB bus & keyboard constants (adb_bus.h, kbd.h)
\ -------------------------------------------------------------------------

8       constant adb-buf-size

h# 00   constant adb-send-reset
h# 01   constant adb-flush
h# 08   constant adb-listen
h# 0c   constant adb-talk

1       constant adb-dev-protect
2       constant adb-dev-kbd
3       constant adb-dev-mouse
4       constant adb-dev-abs
5       constant adb-dev-modem
6       constant adb-dev-res
7       constant adb-dev-misc

h# 00   constant adb-chaddr
h# fe   constant adb-chaddr-nocoll

h# 01   constant kbd-mod-shift
h# 02   constant kbd-mod-ctrl
h# 04   constant kbd-mod-alt
h# 08   constant kbd-mod-cmd
h# 10   constant kbd-mod-opt

h# 01   constant kbd-lck-caps
h# 02   constant kbd-lck-numl

0       constant kbd-t-reg
1       constant kbd-t-caps
2       constant kbd-t-numl
3       constant kbd-t-seq
4       constant kbd-t-lmod
5       constant kbd-t-rmod
6       constant kbd-t-lock
h# ff   constant kbd-t-none

headerless

\ -------------------------------------------------------------------------
\ Optional firmware word lookups
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"    (find-xt) value active-pkg-xt
" active-package!"   (find-xt) value active-pkg!-xt
" find-dev"          (find-xt) value find-dev-xt
" (property)"        (find-xt) value (property)-xt
" (is-user-word)"    (find-xt) value is-user-word-xt
" get-package-path"  (find-xt) value get-pkg-path-xt

\ -------------------------------------------------------------------------
\ Bus & keyboard runtime state
\ -------------------------------------------------------------------------

0  value adb-ctrl-ph
0  value adb-bus-ph
0  value adb-kbd-addr
0  value adb-mouse-addr
0  value adb-#events
0  value adb-lmod
0  value adb-rmod
0  value adb-locks
0  value adb-seq-len

create adb-tx-buf   d# 16 allot
create adb-rx-buf   d# 16 allot
create adb-enum-buf d# 8 allot
create adb-seq-buf  d# 16 allot
create adb-keytable d# 32 allot
create adb-events   d# 64 allot          \ key codes that nobody has read yet
create adb-addrs    d# 16 allot
create adb-path-buf d# 96 allot

\ -------------------------------------------------------------------------
\ Package / property helpers (safe when my-self is 0 or parent instance)
\ -------------------------------------------------------------------------

: pkg-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if
    execute ?dup if exit then
  then
  my-self ?dup if ihandle>phandle else 0 then
;

: inst-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  pkg-phandle
;

: set-active-pkg ( ph -- )
  active-pkg!-xt ?dup if execute else drop then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if
    execute
  else
    2drop false
  then
;

: set-node-prop ( prop-addr prop-len name-str name-len ph -- )
  (property)-xt ?dup if
    execute
  else
    drop 2drop 2drop
  then
;

: set-alias ( path-str path-len alias-str alias-len -- )
  " /aliases" do-find-dev if
    >r 2swap encode-string 2swap r> set-node-prop
  else
    2drop 2drop
  then
;

: has-prop? ( str len -- flag )
  pkg-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: prop-str= ( val-str val-len prop-str prop-len ph -- flag )
  get-package-property if 2drop false exit then
  decode-string 2swap 2drop
  rot over <> if 3drop false else comp 0= then
;

: find-ctrl-ph ( -- ph | 0 )
  adb-ctrl-ph ?dup if exit then
  " via-pmu" " /aliases" do-find-dev if
    get-package-property 0= if
      decode-string 2swap 2drop
      do-find-dev if dup to adb-ctrl-ph exit then
    then
  else
    2drop
  then
  " via-cuda" " /aliases" do-find-dev if
    get-package-property 0= if
      decode-string 2swap 2drop
      do-find-dev if dup to adb-ctrl-ph exit then
    then
  else
    2drop
  then
  my-self if
    my-parent ?dup if ihandle>phandle exit then
  then
  0
;

: adb-call-req ( snd-buf snd-len rcv-buf -- rcv-len )
  find-ctrl-ph ?dup if
    " (adb-req)" rot find-method if
      execute exit
    then
  then
  " (adb-req)" $find if
    execute exit
  then
  2drop 2drop drop -1
;

\ -------------------------------------------------------------------------
\ ADB wire protocol helpers
\ -------------------------------------------------------------------------

0 value ac-cmd
0 value ac-reg
0 value ac-buf
0 value ac-len
0 value ac-addr

: adb-cmd ( addr cmd reg buf len -- rlen )
  to ac-len to ac-buf to ac-reg to ac-cmd to ac-addr

  ac-cmd adb-listen <> ac-len 0<> and if -1 exit then
  ac-cmd adb-listen = if
    ac-len 2 < ac-len 8 > or ac-buf 0= or if -1 exit then
  then
  ac-cmd adb-talk = ac-cmd adb-listen = or ac-reg 3 > and if -1 exit then

  adb-tx-buf d# 16 0 fill
  ac-cmd case
    adb-send-reset of adb-send-reset adb-tx-buf c! endof
    adb-flush      of ac-addr 4 lshift adb-flush or adb-tx-buf c! endof
    adb-listen     of
      ac-addr 4 lshift adb-listen or ac-reg or adb-tx-buf c!
      ac-buf adb-tx-buf 1+ ac-len move
    endof
    adb-talk       of ac-addr 4 lshift adb-talk or ac-reg or adb-tx-buf c! endof
    drop -1 exit
  endcase

  adb-rx-buf adb-buf-size 0 fill
  adb-tx-buf ac-len 1+ adb-rx-buf adb-call-req
  dup 2 >= over 8 <= and if
    ac-buf if
      adb-rx-buf ac-buf 2 pick move
    then
    exit
  then
  dup 0= if exit then
  drop -1
;

: adb-bus-reset ( -- flag )
  0 adb-send-reset 0 0 0 adb-cmd 0>=
;

: adb-dev-flush ( addr -- flag )
  adb-flush 0 0 0 adb-cmd 0>=
;

: adb-reg-get ( addr reg buf -- rlen )
  >r adb-talk swap r> 0 adb-cmd
;

: adb-reg-set ( addr reg buf len -- rlen )
  >r >r adb-listen swap r> r> adb-cmd
;

\ -------------------------------------------------------------------------
\ VT100 escape sequences (reversed so popping from end emits in order)
\ -------------------------------------------------------------------------

: seq-store ( str len -- )
  d# 15 min to adb-seq-len
  adb-seq-len 0 ?do
    dup i + c@ adb-seq-buf i + c!
  loop
  drop
;

: load-vt100-seq ( id -- )
  case
    d# 0  of " A["   endof  \ UP: ESC [ A
    d# 1  of " B["   endof  \ DOWN
    d# 2  of " C["   endof  \ RIGHT
    d# 3  of " D["   endof  \ LEFT
    d# 4  of " ~5["  endof  \ PAGE UP
    d# 5  of " ~6["  endof  \ PAGE DOWN
    d# 6  of " ~3["  endof  \ DELETE
    d# 7  of " HO"   endof  \ HOME
    d# 8  of " FO"   endof  \ END
    d# 9  of " ~2["  endof  \ HELP
    d# 10 of " PO"   endof  \ F1
    d# 11 of " QO"   endof  \ F2
    d# 12 of " RO"   endof  \ F3
    d# 13 of " SO"   endof  \ F4
    d# 14 of " ~15[" endof  \ F5
    d# 15 of " ~17[" endof  \ F6
    d# 16 of " ~18[" endof  \ F7
    d# 17 of " ~19[" endof  \ F8
    d# 18 of " ~20[" endof  \ F9
    d# 19 of " ~21[" endof  \ F10
    d# 20 of " ~23[" endof  \ F11
    d# 21 of " ~24[" endof  \ F12
    d# 22 of " ~25[" endof  \ F13
    d# 23 of " ~26[" endof  \ F14
    d# 24 of " ~28[" endof  \ F15
    d# 25 of " ~29[" endof  \ F16
    " " rot
  endcase
  dup if
    seq-store
    h# 1b adb-seq-buf adb-seq-len + c!
    adb-seq-len 1+ to adb-seq-len
  else
    2drop
    0 to adb-seq-len
  then
;

\ -------------------------------------------------------------------------
\ Compact US ADB keymap (128 entries x 4 bytes: norm, shift, ctrl, type)
\ -------------------------------------------------------------------------

create adb-keymap
  \ 0x00..0x0f: A S D F H G Z X C V ` B Q W E R
  h# 61 c, h# 41 c, h# 01 c, 1 c,
  h# 73 c, h# 53 c, h# 13 c, 1 c,
  h# 64 c, h# 44 c, h# 04 c, 1 c,
  h# 66 c, h# 46 c, h# 06 c, 1 c,
  h# 68 c, h# 48 c, h# 08 c, 1 c,
  h# 67 c, h# 47 c, h# 07 c, 1 c,
  h# 7a c, h# 5a c, h# 1a c, 1 c,
  h# 78 c, h# 58 c, h# 18 c, 1 c,
  h# 63 c, h# 43 c, h# 03 c, 1 c,
  h# 76 c, h# 56 c, h# 16 c, 1 c,
  h# 60 c, h# 40 c, h# 00 c, 1 c,
  h# 62 c, h# 42 c, h# 02 c, 1 c,
  h# 71 c, h# 51 c, h# 11 c, 1 c,
  h# 77 c, h# 57 c, h# 17 c, 1 c,
  h# 65 c, h# 45 c, h# 05 c, 1 c,
  h# 72 c, h# 52 c, h# 12 c, 1 c,
  \ 0x10..0x1f: Y T 1 2 3 4 6 5 = 9 7 - 8 0 ] O
  h# 79 c, h# 59 c, h# 19 c, 1 c,
  h# 74 c, h# 54 c, h# 14 c, 1 c,
  h# 31 c, h# 21 c, h# ff c, 1 c,
  h# 32 c, h# 40 c, h# 00 c, 1 c,
  h# 33 c, h# 23 c, h# ff c, 1 c,
  h# 34 c, h# 24 c, h# ff c, 1 c,
  h# 36 c, h# 5e c, h# 1e c, 1 c,
  h# 35 c, h# 25 c, h# ff c, 1 c,
  h# 3d c, h# 2b c, h# ff c, 1 c,
  h# 39 c, h# 28 c, h# ff c, 1 c,
  h# 37 c, h# 26 c, h# ff c, 1 c,
  h# 2d c, h# 5f c, h# 1f c, 1 c,
  h# 38 c, h# 2a c, h# ff c, 1 c,
  h# 30 c, h# 29 c, h# ff c, 1 c,
  h# 5d c, h# 7d c, h# ff c, 1 c,
  h# 6f c, h# 4f c, h# 0f c, 1 c,
  \ 0x20..0x2f: U [ I P CR L J ' K ; \ , / N M .
  h# 75 c, h# 55 c, h# 15 c, 1 c,
  h# 5b c, h# 7b c, h# ff c, 1 c,
  h# 69 c, h# 49 c, h# 09 c, 1 c,
  h# 70 c, h# 50 c, h# 10 c, 1 c,
  h# 0d c, h# 0d c, h# 0d c, 0 c,
  h# 6c c, h# 4c c, h# 0c c, 1 c,
  h# 6a c, h# 4a c, h# 0a c, 1 c,
  h# 27 c, h# 22 c, h# ff c, 1 c,
  h# 6b c, h# 4b c, h# 0b c, 1 c,
  h# 3b c, h# 3a c, h# ff c, 1 c,
  h# 5c c, h# 7c c, h# ff c, 1 c,
  h# 2c c, h# 3c c, h# ff c, 1 c,
  h# 2f c, h# 3f c, h# ff c, 1 c,
  h# 6e c, h# 4e c, h# 0e c, 1 c,
  h# 6d c, h# 4d c, h# 0d c, 1 c,
  h# 2e c, h# 3e c, h# ff c, 1 c,
  \ 0x30..0x3f: Tab Space <> BS - ESC Ctrl Cmd LShft Caps Opt Left Right Down Up -
  h# 09 c, h# 09 c, h# 09 c, 0 c,
  h# 20 c, h# 20 c, h# 20 c, 0 c,
  h# 3c c, h# 3e c, h# ff c, 1 c,
  h# 08 c, h# 08 c, h# 08 c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 1b c, h# 1b c, h# 1b c, 0 c,
  kbd-mod-ctrl  c, 0 c, 0 c, 4 c,
  kbd-mod-cmd   c, 0 c, 0 c, 4 c,
  kbd-mod-shift c, 0 c, 0 c, 4 c,
  kbd-lck-caps  c, 0 c, 0 c, 6 c,
  kbd-mod-opt   c, 0 c, 0 c, 4 c,
  d# 3  c, 0 c, 0 c, 3 c,
  d# 2  c, 0 c, 0 c, 3 c,
  d# 1  c, 0 c, 0 c, 3 c,
  d# 0  c, 0 c, 0 c, 3 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  \ 0x40..0x4f: - KP. - KP* - KP+ - Clear - - - KP/ KPEnt - KP- -
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 7f c, h# 2e c, h# ff c, 2 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 2a c, h# 2a c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 2b c, h# 2b c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 7f c, h# 7f c, h# 7f c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 2f c, h# 2f c, h# ff c, 0 c,
  h# 0d c, h# 0d c, h# 0d c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 2d c, h# 2d c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  \ 0x50..0x5f: - KP= KP0..KP5 KP6 KP7 - KP8 KP9 - KP/ -
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 3d c, h# 3d c, h# ff c, 0 c,
  h# ff c, h# 30 c, h# ff c, 2 c,
  h# ff c, h# 31 c, h# ff c, 2 c,
  h# ff c, h# 32 c, h# ff c, 2 c,
  h# ff c, h# 33 c, h# ff c, 2 c,
  h# ff c, h# 34 c, h# ff c, 2 c,
  h# ff c, h# 35 c, h# ff c, 2 c,
  h# ff c, h# 36 c, h# ff c, 2 c,
  h# ff c, h# 37 c, h# ff c, 2 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, h# 38 c, h# ff c, 2 c,
  h# ff c, h# 39 c, h# ff c, 2 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# 2f c, h# 2f c, h# 2f c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  \ 0x60..0x6f: F5 F6 F7 F3 F8 F9 - F11 - F13 - F14 - F10 - F12
  d# 14 c, 0 c, 0 c, 3 c,
  d# 15 c, 0 c, 0 c, 3 c,
  d# 16 c, 0 c, 0 c, 3 c,
  d# 12 c, 0 c, 0 c, 3 c,
  d# 17 c, 0 c, 0 c, 3 c,
  d# 18 c, 0 c, 0 c, 3 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  d# 20 c, 0 c, 0 c, 3 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  d# 22 c, 0 c, 0 c, 3 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  d# 23 c, 0 c, 0 c, 3 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  d# 19 c, 0 c, 0 c, 3 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  d# 21 c, 0 c, 0 c, 3 c,
  \ 0x70..0x7f: - F15 Help Home PgUp Del F4 End F2 PgDn F1 RShft ROpt RCtrl - Power
  h# ff c, h# ff c, h# ff c, h# ff c,
  d# 24 c, 0 c, 0 c, 3 c,
  d# 9  c, 0 c, 0 c, 3 c,
  d# 7  c, 0 c, 0 c, 3 c,
  d# 4  c, 0 c, 0 c, 3 c,
  d# 6  c, 0 c, 0 c, 3 c,
  d# 13 c, 0 c, 0 c, 3 c,
  d# 8  c, 0 c, 0 c, 3 c,
  d# 11 c, 0 c, 0 c, 3 c,
  d# 5  c, 0 c, 0 c, 3 c,
  d# 10 c, 0 c, 0 c, 3 c,
  kbd-mod-shift c, 0 c, 0 c, 5 c,
  kbd-mod-opt   c, 0 c, 0 c, 5 c,
  kbd-mod-ctrl  c, 0 c, 0 c, 5 c,
  h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, h# ff c, h# ff c, h# ff c,

0 value km-ent
0 value km-up?
0 value km-mod
0 value km-type

: adb-xlate-key ( keycode up? -- ch | -1 | -2 )
  to km-up?
  h# 7f and 4 * adb-keymap + to km-ent
  km-ent 3 + c@ to km-type
  km-type
  case
    kbd-t-none of -1 endof

    kbd-t-lmod of
      km-ent c@
      km-up? if invert adb-lmod and else adb-lmod or then
      to adb-lmod
      -2
    endof

    kbd-t-rmod of
      km-ent c@
      km-up? if invert adb-rmod and else adb-rmod or then
      to adb-rmod
      -2
    endof

    kbd-t-lock of
      km-up? 0= if
        km-ent c@ adb-locks xor to adb-locks
      then
      -2
    endof

    kbd-t-seq of
      km-up? if -1 exit then
      km-ent c@ load-vt100-seq
      adb-seq-len 0> if
        adb-seq-len 1- to adb-seq-len
        adb-seq-buf adb-seq-len + c@
      else
        -1
      then
    endof

    \ Regular / Caps / NumLock character entry
    drop
    km-up? if -1 exit then
    adb-lmod adb-rmod or
    km-type kbd-t-caps = if
      adb-locks kbd-lck-caps and 0<> if kbd-mod-shift xor then
    then
    km-type kbd-t-numl = if
      adb-locks kbd-lck-numl and 0<> if kbd-mod-shift xor then
    then
    to km-mod
    km-mod kbd-mod-ctrl and if
      km-ent 2 + c@ dup h# ff = if drop -1 then exit
    then
    km-mod kbd-mod-shift and if
      km-ent 1+ c@ dup h# ff = if drop -1 then exit
    then
    km-ent c@ dup h# ff = if drop -1 then
    0
  endcase
;

\ ADB key code -> USB key code. The key map has the order of the USB codes
\ for every keyboard.
create adb-usb-keys
  \ 0x00
  h# 04 c, h# 16 c, h# 07 c, h# 09 c, h# 0b c, h# 0a c, h# 1d c, h# 1b c,
  h# 06 c, h# 19 c, h# 64 c, h# 05 c, h# 14 c, h# 1a c, h# 08 c, h# 15 c,
  \ 0x10
  h# 1c c, h# 17 c, h# 1e c, h# 1f c, h# 20 c, h# 21 c, h# 23 c, h# 22 c,
  h# 2e c, h# 26 c, h# 24 c, h# 2d c, h# 25 c, h# 27 c, h# 30 c, h# 12 c,
  \ 0x20
  h# 18 c, h# 2f c, h# 0c c, h# 13 c, h# 28 c, h# 0f c, h# 0d c, h# 34 c,
  h# 0e c, h# 33 c, h# 31 c, h# 36 c, h# 38 c, h# 11 c, h# 10 c, h# 37 c,
  \ 0x30
  h# 2b c, h# 2c c, h# 35 c, h# 2a c, h# 58 c, h# 29 c, h# e0 c, h# e3 c,
  h# e1 c, h# 39 c, h# e2 c, h# 50 c, h# 4f c, h# 51 c, h# 52 c, h# 00 c,
  \ 0x40
  h# 00 c, h# 63 c, h# 00 c, h# 55 c, h# 00 c, h# 57 c, h# 00 c, h# 53 c,
  h# 00 c, h# 00 c, h# 00 c, h# 54 c, h# 58 c, h# 00 c, h# 56 c, h# 00 c,
  \ 0x50
  h# 00 c, h# 67 c, h# 62 c, h# 59 c, h# 5a c, h# 5b c, h# 5c c, h# 5d c,
  h# 5e c, h# 5f c, h# 00 c, h# 60 c, h# 61 c, h# 00 c, h# 00 c, h# 00 c,
  \ 0x60
  h# 3e c, h# 3f c, h# 40 c, h# 3c c, h# 41 c, h# 42 c, h# 00 c, h# 44 c,
  h# 00 c, h# 68 c, h# 00 c, h# 69 c, h# 00 c, h# 43 c, h# 00 c, h# 45 c,
  \ 0x70
  h# 00 c, h# 6a c, h# 49 c, h# 4a c, h# 4b c, h# 4c c, h# 3d c, h# 4d c,
  h# 3b c, h# 4e c, h# 3a c, h# e5 c, h# e6 c, h# e4 c, h# 00 c, h# 66 c,

\ One bit for each key that is held down, the first one of a byte on top
: adb-mark-key ( event -- )
  dup h# 7f and adb-usb-keys + c@ ?dup 0= if drop exit then
  h# 80 over 7 and rshift swap 3 rshift adb-keytable +  ( event mask addr )
  rot h# 80 and if
    swap invert over c@ and
  else
    swap over c@ or
  then
  swap c!
;

: adb-next-event ( -- event )
  adb-events c@
  adb-#events 1- dup to adb-#events
  adb-events 1+ adb-events rot move
;

: adb-queue-event ( event -- )
  dup adb-mark-key
  adb-#events d# 64 = if
    \ Forget the oldest key, but not that Shift was pressed or released
    adb-next-event dup h# 7f and swap h# 80 and 0<> adb-xlate-key drop
  then
  adb-events adb-#events + c!
  adb-#events 1+ to adb-#events
;

\ The keyboard reports up to two keys at a time. The second one is ff if
\ there is none, the first one is ff when the power key is released.
: adb-kbd-poll ( -- news? )
  adb-kbd-addr 0= if false exit then
  adb-kbd-addr 0 adb-rx-buf adb-reg-get 2 <> if false exit then
  adb-rx-buf c@ adb-queue-event
  adb-rx-buf 1+ c@ dup h# ff = if drop else adb-queue-event then
  true
;

0 value kr-key

: adb-kbd-read-char ( -- ch | -1 )
  adb-seq-len 0> if
    adb-seq-len 1- to adb-seq-len
    adb-seq-buf adb-seq-len + c@ exit
  then

  begin
    adb-#events 0= if adb-kbd-poll drop then
    adb-#events 0= if -1 exit then
    adb-next-event to kr-key

    kr-key h# 7f and
    kr-key h# 80 and 0<>
    adb-xlate-key                      ( res )
    dup 0>= if exit then
    -1 = if
      adb-#events 0= if -1 exit then
    then
  again
;

\ -------------------------------------------------------------------------
\ Shared runtime helpers (registered once via is-user-word)
\ -------------------------------------------------------------------------

: (adb-kbd-open) ( -- flag )
  " reg" inst-phandle ?dup if
    get-package-property 0= if
      dup 4 >= if
        decode-int nip nip to adb-kbd-addr
      else
        2drop
      then
    then
  then
  0 to adb-#events
  0 to adb-lmod
  0 to adb-rmod
  0 to adb-locks
  0 to adb-seq-len
  true
;

: (adb-kbd-close) ( -- )
;

: (adb-kbd-read) ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  0 -rot bounds ?do
    adb-kbd-read-char
    dup 0< if drop leave then
    i c!
    1+
  loop
  dup 0= if drop -2 then
;

\ The keyboard tells only once that a key goes down, so opening it does not
\ clear the table.
: (adb-kbd-keymap) ( -- addr )
  d# 32 0 do adb-kbd-poll 0= if leave then loop
  adb-keytable
;

: (adb-mouse-open) ( -- flag )
  true
;

: (adb-mouse-close) ( -- )
;

\ Register 0 of a mouse has two bytes, dy and dx. Their top bits are the
\ buttons, 0 when pressed. Without news the mouse does not answer.
: adb-7bit ( byte -- n )  h# 7f and dup h# 40 and if h# 80 - then ;

: adb-mouse-poll ( -- dx dy buttons true | false )
  adb-mouse-addr 0= if false exit then
  adb-mouse-addr 0 adb-rx-buf adb-reg-get 2 < if false exit then
  adb-rx-buf 1+ c@ adb-7bit
  adb-rx-buf c@ adb-7bit
  adb-rx-buf c@ h# 80 and if 0 else 1 then
  adb-rx-buf 1+ c@ h# 80 and if 0 else 2 then or
  true
;

\ Device Support Extensions recommended practice, 4.2
: (adb-mouse-get-event) ( ms -- dx dy buttons true | false )
  ?dup 0= if
    begin adb-mouse-poll until true exit
  then
  get-msecs +                          ( end )
  begin
    adb-mouse-poll if 3 roll drop true exit then
    dup get-msecs - 0>
  while
    1 ms
  repeat
  drop false
;

\ -------------------------------------------------------------------------
\ Shared ADB bus unit helpers
\ -------------------------------------------------------------------------

: (adb-decode-unit) ( str len -- addr )
  base @ >r hex
  0 -rot bounds ?do
    i c@
    dup h# 30 >= over h# 39 <= and if
      h# 30 -
    else
      dup h# 41 >= over h# 46 <= and if
        h# 37 -
      else
        dup h# 61 >= over h# 66 <= and if
          h# 57 -
        else
          drop leave
        then
      then
    then
    swap d# 16 * +
  loop
  r> base !
;

: (adb-encode-unit) ( addr -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

\ -------------------------------------------------------------------------
\ Bus enumeration, child creation, and single-evaluation guard
\ -------------------------------------------------------------------------

: install-user-word ( xt name-str name-len -- )
  is-user-word-xt ?dup if
    >r rot r> execute
  else
    2drop drop
  then
;

: adb-register-shared-words ( -- )
  " (adb-kbd-read)" $find if
    2drop exit
  then
  ['] (adb-decode-unit) " (adb-decode-unit)" install-user-word
  ['] (adb-encode-unit) " (adb-encode-unit)" install-user-word
  ['] (adb-kbd-open)    " (adb-kbd-open)"    install-user-word
  ['] (adb-kbd-close)   " (adb-kbd-close)"   install-user-word
  ['] (adb-kbd-read)    " (adb-kbd-read)"    install-user-word
  ['] (adb-kbd-keymap)  " (adb-kbd-keymap)"  install-user-word
  ['] (adb-mouse-open)  " (adb-mouse-open)"  install-user-word
  ['] (adb-mouse-close) " (adb-mouse-close)" install-user-word
  ['] (adb-mouse-get-event) " (adb-mouse-get-event)" install-user-word
;

: adb-install-bus-methods ( -- )
  " external" evaluate
  " : open true ;" evaluate
  " : close ;" evaluate
  " : decode-unit (adb-decode-unit) ;" evaluate
  " : encode-unit (adb-encode-unit) ;" evaluate
;

0 value ap-cstr
0 value ap-clen
0 value ap-astr
0 value ap-alen
0 value ap-plen

: append-child-alias ( child-str child-len alias-str alias-len -- )
  to ap-alen to ap-astr to ap-clen to ap-cstr
  adb-bus-ph 0= get-pkg-path-xt 0= or if exit then
  adb-bus-ph get-pkg-path-xt execute   ( path$ )
  dup d# 70 > if 2drop exit then
  dup to ap-plen
  adb-path-buf swap move
  h# 2f adb-path-buf ap-plen + c!
  ap-plen 1+ to ap-plen
  ap-cstr adb-path-buf ap-plen + ap-clen move
  ap-plen ap-clen + to ap-plen
  adb-path-buf ap-plen ap-astr ap-alen set-alias
;

: adb-new-kbd ( addr -- )
  to adb-kbd-addr
  adb-keytable d# 32 erase
  new-device
  " keyboard" device-name
  " keyboard" device-type
  adb-kbd-addr encode-int " reg" property
  " external" evaluate
  " : open (adb-kbd-open) ;" evaluate
  " : close (adb-kbd-close) ;" evaluate
  " : read (adb-kbd-read) ;" evaluate
  " : get-key-map (adb-kbd-keymap) ;" evaluate
  " : install-abort ;" evaluate
  " : remove-abort ;" evaluate
  finish-device

  " keyboard" " adb-keyboard" append-child-alias
  " /aliases" do-find-dev if
    " keyboard" rot get-package-property if
      " keyboard" " keyboard" append-child-alias
    else
      2drop
    then
  then
;

: adb-new-mouse ( addr -- )
  to adb-mouse-addr
  new-device
  " mouse" device-name
  " mouse" device-type
  adb-mouse-addr encode-int " reg" property
  3 encode-int " #buttons" property
  " external" evaluate
  " : open (adb-mouse-open) ;" evaluate
  " : close (adb-mouse-close) ;" evaluate
  " : get-event (adb-mouse-get-event) ;" evaluate
  finish-device

  " mouse" " adb-mouse" append-child-alias
  \ A USB mouse sets this alias, too, and takes precedence
  " /aliases" do-find-dev if
    " mouse" rot get-package-property if
      " mouse" " mouse" append-child-alias
    else
      2drop
    then
  then
;

: adb-has-children? ( -- flag )
  adb-bus-ph 0= if false exit then
  adb-bus-ph child 0<>
;

0 value ae-addr
0 value ae-reloc
0 value ae-next
0 value ae-keep
0 value ae-new-addr

: adb-init-addr-table ( -- )
  adb-addrs d# 16 0 fill
  6 0 do
    i 8 + adb-addrs i + c!
  loop
  d# 14 adb-addrs 6 + c!
  7 to ae-next
  0 to ae-reloc
;

: adb-is-pmu? ( -- flag )
  adb-ctrl-ph ?dup if
    " via-pmu" " name" 2 pick prop-str= if drop true exit then
    " pmu" " compatible" 2 pick prop-str= if drop true exit then
    drop
  then
  " via-pmu" " /aliases" do-find-dev if
    get-package-property 0= if 2drop true exit then
  else
    2drop
  then
  false
;

: adb-enumerate ( -- )
  adb-has-children? if exit then

  adb-init-addr-table
  adb-bus-reset drop

  1 to ae-addr
  begin
    ae-addr 8 <
    adb-addrs ae-reloc + c@ 0<> and
  while
    ae-addr adb-dev-res = if
      ae-addr 1+ to ae-addr
    else
      ae-addr 3 adb-rx-buf adb-reg-get
      case
        0 of
          ae-next d# 15 < if
            ae-addr adb-addrs ae-next + c!
            ae-next 1+ to ae-next
          then
          ae-addr 1+ to ae-addr
        endof

        2 of
          adb-rx-buf c@ adb-chaddr = if 0 else 1 then to ae-keep
          adb-addrs ae-reloc + c@ to ae-new-addr
          adb-rx-buf c@ h# 40 and ae-new-addr or
          ae-keep 1 = if h# 20 or then
          adb-enum-buf c!
          adb-chaddr-nocoll adb-enum-buf 1+ c!

          ae-addr 3 adb-enum-buf 2 adb-reg-set 0< if exit then

          ae-keep 1 = if
            ae-reloc 1+ to ae-reloc
            ae-new-addr adb-dev-flush drop
            ae-addr case
              adb-dev-kbd   of ae-new-addr adb-new-kbd endof
              adb-dev-mouse of ae-new-addr adb-new-mouse endof
            endcase
          then
        endof

        drop exit
      endcase
    then
  repeat
;

0 value adb-created?

: adb-bus-init ( -- )
  0 to adb-created?
  adb-register-shared-words

  pkg-phandle ?dup if
    dup " via-cuda" " name" 2 pick prop-str=
    over " via-pmu" " name" 2 pick prop-str= or if
      to adb-ctrl-ph
      new-device
      1 to adb-created?
    else
      " adb" " name" 2 pick prop-str= if
        to adb-bus-ph
      else
        drop
      then
    then
  then

  pkg-phandle to adb-bus-ph
  find-ctrl-ph to adb-ctrl-ph

  " name" has-prop? 0= if
    " adb" device-name
  then
  " device_type" has-prop? 0= if
    " adb" device-type
  then
  " compatible" has-prop? 0= if
    adb-is-pmu? if
      " pmu-99"
    else
      " adb"
    then
    encode-string " compatible" property
  then
  " #address-cells" has-prop? 0= if
    1 encode-int " #address-cells" property
  then
  " #size-cells" has-prop? 0= if
    0 encode-int " #size-cells" property
  then

  adb-install-bus-methods
  adb-enumerate

  adb-created? if
    finish-device
  then
;

adb-bus-init

end0
