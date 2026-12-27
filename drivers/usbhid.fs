\ tag: USB HID boot-protocol keyboard driver
\
\ FCode driver for USB HID boot-protocol keyboards (class 3, subclass 1,
\ protocol 1). Configures SET_PROTOCOL(boot) and SET_IDLE via parent USB
\ host controller control-transfer, polls 8-byte boot keyboard reports via
\ parent create-intr-queue / poll-intr-queue / destroy-intr-queue, translates
\ HID Usage IDs (US QWERTY + Shift / Ctrl / CapsLock + ANSI escape sequences
\ for arrow/navigation keys + key repeat) into a FIFO buffer, and exposes
\ IEEE 1275 keyboard methods (open, close, read, install-abort, remove-abort)
\ and get-key-map, which tells what keys are held down.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/usbhid.c):
\   Copyright (C) 2014 BALATON Zoltan
\   Copyright (C) 2008-2010 coresystems GmbH
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ USB HID constants
\ -------------------------------------------------------------------------

h# 0a constant hid-req-set-idle
h# 0b constant hid-req-set-protocol
0     constant hid-proto-boot

d# 30 constant kbd-repeat-ms
d# 10 constant kbd-init-repeat-delay
2     constant kbd-repeat-delay
d# 32 constant kbd-buf-size
d# 40 constant kbd-settle-ms             \ longer than kbd-repeat-ms

\ Modifier bitmasks (report byte 0)
h# 11 constant mod-ctrl-mask            \ Left-Ctrl (0x01) | Right-Ctrl (0x10)
h# 22 constant mod-shift-mask           \ Left-Shift (0x02) | Right-Shift (0x20)
h# 44 constant mod-alt-mask             \ Left-Alt (0x04) | Right-Alt (0x40)

h# 39 constant hid-key-capslock
h# 48 constant hid-key-pause

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt

: buf-le-w! ( u16 addr -- )
  swap wbsplit
  2 pick 1+ c!
  swap c!
;

0 value node-phandle

: cur-phandle ( -- ph | 0 )
  node-phandle ?dup if exit then
  active-pkg-xt ?dup if execute ?dup if exit then then
  my-self ?dup if ihandle>phandle else 0 then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false exit then
  dup 4 >= if
    decode-int nip nip true
  else
    2drop false
  then
;

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

\ -------------------------------------------------------------------------
\ USB HID Usage ID -> ASCII tables (128 entries each: 0x00..0x7f)
\ -------------------------------------------------------------------------

create hid-map-normal
  \ 0x00..0x0f
  0 c, 0 c, 0 c, 0 c,
  h# 61 c, h# 62 c, h# 63 c, h# 64 c, h# 65 c, h# 66 c, h# 67 c, h# 68 c,
  h# 69 c, h# 6a c, h# 6b c, h# 6c c,
  \ 0x10..0x1f
  h# 6d c, h# 6e c, h# 6f c, h# 70 c, h# 71 c, h# 72 c, h# 73 c, h# 74 c,
  h# 75 c, h# 76 c, h# 77 c, h# 78 c, h# 79 c, h# 7a c, h# 31 c, h# 32 c,
  \ 0x20..0x2f
  h# 33 c, h# 34 c, h# 35 c, h# 36 c, h# 37 c, h# 38 c, h# 39 c, h# 30 c,
  h# 0a c, h# 1b c, h# 08 c, h# 09 c, h# 20 c, h# 2d c, h# 3d c, h# 5b c,
  \ 0x30..0x3f
  h# 5d c, h# 5c c, 0 c, h# 3b c, h# 27 c, h# 60 c, h# 2c c, h# 2e c,
  h# 2f c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  \ 0x40..0x4f
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  \ 0x50..0x5f
  0 c, 0 c, 0 c, 0 c, h# 2f c, h# 2a c, h# 2d c, h# 2b c,
  h# 0a c, h# 31 c, h# 32 c, h# 33 c, h# 34 c, h# 35 c, h# 36 c, h# 37 c,
  \ 0x60..0x6f
  h# 38 c, h# 39 c, h# 30 c, h# 2e c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  \ 0x70..0x7f
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,

create hid-map-shifted
  \ 0x00..0x0f
  0 c, 0 c, 0 c, 0 c,
  h# 41 c, h# 42 c, h# 43 c, h# 44 c, h# 45 c, h# 46 c, h# 47 c, h# 48 c,
  h# 49 c, h# 4a c, h# 4b c, h# 4c c,
  \ 0x10..0x1f
  h# 4d c, h# 4e c, h# 4f c, h# 50 c, h# 51 c, h# 52 c, h# 53 c, h# 54 c,
  h# 55 c, h# 56 c, h# 57 c, h# 58 c, h# 59 c, h# 5a c, h# 21 c, h# 40 c,
  \ 0x20..0x2f
  h# 23 c, h# 24 c, h# 25 c, h# 5e c, h# 26 c, h# 2a c, h# 28 c, h# 29 c,
  h# 0a c, h# 1b c, h# 08 c, h# 09 c, h# 20 c, h# 5f c, h# 2b c, h# 7b c,
  \ 0x30..0x3f
  h# 7d c, h# 7c c, 0 c, h# 3a c, h# 22 c, h# 7e c, h# 3c c, h# 3e c,
  h# 3f c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  \ 0x40..0x4f
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  \ 0x50..0x5f
  0 c, 0 c, 0 c, 0 c, h# 2f c, h# 2a c, h# 2d c, h# 2b c,
  h# 0a c, h# 31 c, h# 32 c, h# 33 c, h# 34 c, h# 35 c, h# 36 c, h# 37 c,
  \ 0x60..0x6f
  h# 38 c, h# 39 c, h# 30 c, h# 2e c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  \ 0x70..0x7f
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,

\ -------------------------------------------------------------------------
\ Per-instance keyboard state
\ -------------------------------------------------------------------------

0     instance value hid-addr
1     instance value hid-ep
8     instance value hid-mps
0     instance value hid-speed
0     instance value hid-intf
d# 10 instance value hid-interval

0     instance value hid-queue
0     instance value hid-prev-buf
0     instance value hid-keybuf
0     instance value hid-keycount
0     instance value hid-last-usage
0     instance value hid-last-mods
0     instance value hid-rep-delay
false instance value hid-caps?
false instance value hid-abort?
0     instance value hid-asked          \ when the last reports were read
true  instance value hid-stale?         \ the reports are older than that
false instance value hid-news?

\ Global snapshot for alarm-driven Ctrl-C / abort polling
0 value abort-hid-ih

\ -------------------------------------------------------------------------
\ HID protocol requests & report translation
\ -------------------------------------------------------------------------

0 value ctrl-req-xt

: hid-ctrl-req ( bmreq breq wval widx -- )
  " control-transfer" parent-method? 0= if
    2drop 2drop exit
  then
  to ctrl-req-xt                       ( bmreq breq wval widx )
  8 alloc-mem >r                       ( bmreq breq wval widx  R: req )
  r@ 8 0 fill
  2swap swap r@ c! r@ 1+ c!            ( wval widx  R: req )
  swap r@ 2+ buf-le-w!
  r@ 4 + buf-le-w!
  hid-addr hid-speed hid-mps 0
  r@ 8 0 0
  ctrl-req-xt my-parent call-package drop
  r> 8 free-mem
;

: hid-configure ( -- )
  " usb-addr"     prop-int? if to hid-addr     else 0 to hid-addr     then
  " usb-ep"       prop-int? if to hid-ep       else 1 to hid-ep       then
  " usb-mps"      prop-int? if to hid-mps      else 8 to hid-mps      then
  " usb-speed"    prop-int? if to hid-speed    else 0 to hid-speed    then
  " usb-intf"     prop-int? if to hid-intf     else 0 to hid-intf     then
  " usb-interval" prop-int? if to hid-interval else d# 10 to hid-interval then
;

: hid-queue-key ( ch -- )
  hid-keybuf 0= if drop exit then
  hid-keycount kbd-buf-size < if
    hid-keybuf hid-keycount + c!
    hid-keycount 1+ to hid-keycount
  else
    drop
  then
;

: hid-have-char? ( -- flag )
  hid-keycount 0>
;

: hid-pop-char ( -- ch )
  hid-keycount 0<= if 0 exit then
  hid-keybuf c@ >r
  hid-keycount 1- dup to hid-keycount
  ?dup if
    hid-keybuf 1+ hid-keybuf rot move
  then
  r>
;

: hid-key-in-prev? ( code -- flag )
  hid-prev-buf 0= if drop false exit then
  6 0 do
    hid-prev-buf 2+ i + c@ over = if
      drop true unloop exit
    then
  loop
  drop false
;

: hid-xlate-usage ( usage mods -- ch )
  over d# 128 u>= if 2drop 0 exit then
  dup mod-shift-mask and 0<>           ( usage mods shift? )
  hid-caps? if
    \ CapsLock inverts shift state for alphabetic keys (0x04..0x1d)
    2 pick 4 >= 3 pick h# 1d <= and if
      0=
    then
  then
  if hid-map-shifted else hid-map-normal then
  2 pick + c@                          ( usage mods ch )
  dup 0= if
    nip nip exit
  then
  swap mod-ctrl-mask and if
    dup h# 61 >= over h# 7a <= and if
      h# 1f and
    else
      dup h# 41 >= over h# 5a <= and if
        h# 1f and
      then
    then
  then
  nip
;

: hid-queue-ansi ( suffix-ch -- queued? )
  hid-keybuf 0= if drop false exit then
  kbd-buf-size hid-keycount - 3 < if drop false exit then
  h# 1b hid-queue-key
  h# 5b hid-queue-key
  hid-queue-key
  true
;

: hid-queue-ansi-del ( -- queued? )
  hid-keybuf 0= if false exit then
  kbd-buf-size hid-keycount - 4 < if false exit then
  h# 1b hid-queue-key
  h# 5b hid-queue-key
  h# 33 hid-queue-key
  h# 7e hid-queue-key
  true
;

: hid-queue-ansi-f4 ( -- queued? )
  hid-keybuf 0= if false exit then
  kbd-buf-size hid-keycount - 5 < if false exit then
  h# 1b hid-queue-key
  h# 5b hid-queue-key
  h# 31 hid-queue-key
  h# 34 hid-queue-key
  h# 7e hid-queue-key
  true
;

: hid-emit-usage ( usage mods -- queued? )
  over case
    h# 52 of 2drop h# 41 hid-queue-ansi exit endof     \ Up    -> ESC [ A
    h# 51 of 2drop h# 42 hid-queue-ansi exit endof     \ Down  -> ESC [ B
    h# 4f of 2drop h# 43 hid-queue-ansi exit endof     \ Right -> ESC [ C
    h# 50 of 2drop h# 44 hid-queue-ansi exit endof     \ Left  -> ESC [ D
    h# 4a of 2drop h# 48 hid-queue-ansi exit endof     \ Home  -> ESC [ H
    h# 4d of 2drop h# 46 hid-queue-ansi exit endof     \ End   -> ESC [ F
    h# 4c of 2drop hid-queue-ansi-del   exit endof     \ Del   -> ESC [ 3 ~
    h# 3d of 2drop hid-queue-ansi-f4    exit endof     \ F4    -> ESC [ 1 4 ~
  endcase
  hid-xlate-usage ?dup if
    hid-queue-key true
  else
    false
  then
;

0 instance value pr-rep
0 instance value pr-mods
0 instance value pr-code

: hid-process-report ( rep-buf -- )
  to pr-rep
  hid-prev-buf 0= if exit then
  pr-rep c@ to pr-mods

  \ Check if identical to previous report -> handle key repeat
  hid-last-usage 0<>
  pr-rep hid-prev-buf 8 comp 0= and if
    hid-rep-delay 0> if
      hid-rep-delay 1- to hid-rep-delay
    else
      hid-last-usage hid-last-mods hid-emit-usage drop
      kbd-repeat-delay to hid-rep-delay
    then
    exit
  then

  0 to hid-last-usage
  0 to hid-last-mods

  6 0 do
    pr-rep 2+ i + c@ to pr-code
    pr-code 0= if leave then
    pr-code hid-key-in-prev? 0= if
      pr-code hid-key-capslock = if
        hid-caps? 0= to hid-caps?
      else
        pr-code pr-mods hid-emit-usage if
          pr-code to hid-last-usage
          pr-mods to hid-last-mods
          kbd-init-repeat-delay to hid-rep-delay
        then
      then
    then
  loop

  pr-rep hid-prev-buf 8 move
;

: hid-poll-hw ( -- )
  hid-queue 0= if exit then
  " poll-intr-queue" parent-method? 0= if exit then
  >r
  get-msecs dup hid-asked - d# 100 > if true to hid-stale? then
  to hid-asked
  begin
    hid-queue r@ my-parent call-package  ( buf len | 0 )
    ?dup
  while
    drop hid-process-report
    true to hid-news?
  repeat
  r> drop
;

\ Background alarm callback used by install-abort (runs in instance context)
: hid-check-abort-in-inst ( -- )
  hid-poll-hw
  hid-keycount 0 ?do
    hid-keybuf i + c@ 3 = if
      0 to hid-keycount
      user-abort unloop exit
    then
  loop
;

: hid-abort-poll ( -- )
  abort-hid-ih ?dup 0= if exit then
  ['] hid-check-abort-in-inst swap call-package
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 keyboard methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  hid-configure
  hid-prev-buf 0= if
    8 alloc-mem to hid-prev-buf
  then
  hid-prev-buf ?dup if 8 0 fill then
  hid-keybuf 0= if
    kbd-buf-size alloc-mem to hid-keybuf
  then
  hid-keybuf ?dup if kbd-buf-size 0 fill then
  0 to hid-keycount
  0 to hid-last-usage
  0 to hid-last-mods
  0 to hid-rep-delay
  false to hid-caps?
  false to hid-abort?
  true to hid-stale?

  hid-addr 0<> if
    \ SET_PROTOCOL(boot) and SET_IDLE(30ms)
    h# 21 hid-req-set-protocol hid-proto-boot hid-intf hid-ctrl-req
    h# 21 hid-req-set-idle kbd-repeat-ms 2 rshift 8 lshift hid-intf hid-ctrl-req

    hid-queue 0= if
      " create-intr-queue" parent-method? if
        >r
        hid-addr hid-ep hid-speed hid-mps 8 d# 20 hid-interval
        r> my-parent call-package to hid-queue
      then
    then
  then
  true
;

: remove-abort ( -- )
  hid-abort? 0= if exit then
  ['] hid-abort-poll 0 alarm
  false to hid-abort?
  0 to abort-hid-ih
;

: close ( -- )
  remove-abort
  hid-queue ?dup if
    " destroy-intr-queue" parent-method? if
      my-parent call-package
    else
      drop
    then
    0 to hid-queue
  then
  hid-prev-buf ?dup if
    8 free-mem
    0 to hid-prev-buf
  then
  hid-keybuf ?dup if
    kbd-buf-size free-mem
    0 to hid-keybuf
  then
;

: read ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  hid-poll-hw
  hid-have-char? 0= if 2drop -2 exit then
  0 -rot bounds ?do
    hid-have-char? 0= if leave then
    hid-pop-char i c!
    1+
  loop
;

\ The keys that are held down, one bit for each USB key code. The first code
\ of a byte is its top bit. Mac OS looks here when it boots.
d# 32 buffer: hid-keymap

: hid-mark-key ( usage -- )
  h# 80 over 7 and rshift swap 3 rshift hid-keymap + ( mask addr )
  dup c@ rot or swap c!
;

: hid-settle ( ms -- )
  ?dup 0= if exit then
  get-msecs +                          ( end )
  begin 1 ms hid-poll-hw dup get-msecs - 0<= until drop
;

: get-key-map ( -- addr )
  false to hid-news?
  hid-poll-hw
  \ When nobody has asked for a while, the queue is full of old reports. Wait
  \ until the keyboard repeats the current one. OHCI has the next reports only
  \ a moment after the first.
  hid-stale? if kbd-settle-ms else hid-news? 5 and then hid-settle
  false to hid-stale?
  hid-keymap d# 32 erase
  hid-prev-buf ?dup if
    8 0 do
      hid-prev-buf c@ 1 i lshift and if h# e0 i + hid-mark-key then
    loop
    8 2 do
      dup i + c@ dup 3 > if hid-mark-key else drop then  \ 1 to 3 are errors
    loop
    drop
  then
  hid-keymap
;

: install-abort ( -- )
  hid-abort? if exit then
  hid-queue 0= my-self 0= or if exit then
  my-self to abort-hid-ih
  true to hid-abort?
  ['] hid-abort-poll d# 50 alarm
;

headerless

\ -------------------------------------------------------------------------
\ Node initialization
\ -------------------------------------------------------------------------

: usbhid-set-alias ( -- )
  cur-phandle ?dup 0= if exit then
  get-pkg-path-xt 0= if drop exit then
  find-dev-xt 0= if drop exit then
  (property)-xt 0= if drop exit then
  get-pkg-path-xt execute              ( path len )
  " /aliases" find-dev-xt execute if
    >r encode-string " keyboard" r> (property)-xt execute
  else
    2drop
  then
;

: usbhid-init ( -- )
  active-pkg-xt ?dup if execute else 0 then
  dup 0= if drop my-self ?dup if ihandle>phandle else 0 then then
  to node-phandle
  " name" has-prop? 0= if
    " keyboard" device-name
  then
  " device_type" has-prop? 0= if
    " keyboard" device-type
  else
    \ Ensure device_type is "keyboard" per IEEE 1275 USB HID binding
    " keyboard" device-type
  then
  hid-configure
  usbhid-set-alias
;

usbhid-init

end0
