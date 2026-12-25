\ tag: embedded controller of Chromebooks
\
\ The controller (ChromeEC) shows the state of the machine in a window in I/O
\ space, and takes commands through a second one. The node has the versions
\ of its firmware, and a child node for the battery with the method
\
\   get-charge ( -- percent flags true | false )
\
\ where bit 0 of flags is set if there is external power, bit 2 if the
\ battery is discharging, bit 3 if it is charging, and bit 4 if it is almost
\ empty. The node of the controller itself has the methods
\
\   switches ( -- n )             bit 0: lid is open, bit 1: tablet mode
\   gravity ( -- x y z true | false )   what the sensor behind the screen
\                                 measures; y is negative upside down
\   get-brightness ( -- percent true | false )   of the keyboard
\   set-brightness ( percent -- )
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

" ioc@" (find-xt) value ioc@-xt
" ioc!" (find-xt) value ioc!-xt
" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt

: ec@ ( port -- byte ) ioc@-xt execute h# ff and ;
: ec! ( byte port -- ) ioc!-xt execute ;

h# 200 constant ec-result
h# 204 constant ec-command
h# 800 constant ec-packet
h# 900 constant ec-window

h# da constant packet-command          \ version 3 of the protocol
h# 06 constant ec-busy

\ -------------------------------------------------------------------------
\ Commands
\ -------------------------------------------------------------------------

: ec-ready? ( -- flag )
  get-msecs d# 1000 +
  begin
    ec-command ec@ ec-busy and 0= if drop true exit then
    dup get-msecs - 0<
  until
  drop false
;

: packet! ( byte offset -- ) ec-packet + ec! ;

\ The parameters of a command, and the answer, start at offset 8 of the packet
4 buffer: ec-params

\ Bits 23-16 of the command are its version.
: ec-request ( #params command -- length true | false )
  ec-ready? 0= if 2drop false exit then
  8 0 do 0 i packet! loop
  3 0 packet!
  dup lbsplit drop 4 packet! 3 packet! 2 packet!
  over 6 packet!
  lbsplit drop + + 3 + over +          ( #params sum )
  swap 0 ?do
    ec-params i + c@ dup i 8 + packet! +
  loop
  negate h# ff and 1 packet!           \ the sum of all bytes is 0
  packet-command ec-command ec!
  ec-ready? 0= if false exit then
  ec-result ec@ if false exit then
  ec-packet 4 + ec@ ec-packet 5 + ec@ bwjoin true
;

d# 32 buffer: ec-str

\ Text ends with a 0 or at the end of its field
: ec-text ( port maxlen -- str len )
  d# 32 min 0 swap 0 ?do               ( port len )
    over i + ec@ dup h# 20 h# 7f within 0= if drop leave then
    ec-str i + c! 1+
  loop
  nip ec-str swap
;

: text-property ( port maxlen name-str name-len -- )
  2swap ec-text encode-string 2swap property
;

: version-properties ( -- )
  0 2 ec-request 0= if exit then
  h# 64 < if exit then
  ec-packet 8 + d# 32 " ro-version" text-property
  ec-packet d# 40 + d# 32 " rw-version" text-property
  ec-packet d# 104 + ec@ case
    1 of " ro" endof
    2 of " rw" endof
    >r " unknown" r>
  endcase
  encode-string " running-image" property
;

\ -------------------------------------------------------------------------
\ Battery
\ -------------------------------------------------------------------------

h# 40 constant batt-voltage
h# 48 constant batt-capacity
h# 4c constant batt-flags
h# 50 constant batt-design-capacity
h# 54 constant batt-design-voltage
h# 58 constant batt-full-capacity
h# 5c constant batt-cycles

: window-l@ ( offset -- u32 )
  ec-window + >r
  r@ ec@ r@ 1+ ec@ r@ 2+ ec@ r> 3 + ec@ bljoin
;

: int-prop ( offset name-str name-len -- )
  rot window-l@ encode-int 2swap property
;

: battery? ( -- flag ) batt-flags ec-window + ec@ 2 and 0<> ;

\ The memory of the EC that ACPI uses
h# 66 constant acpi-command
h# 62 constant acpi-data

: acpi-wait ( mask value -- ok? )
  get-msecs d# 100 +                   ( mask value end )
  begin
    2 pick acpi-command ec@ and 2 pick = if 3drop true exit then
    dup get-msecs - 0<
  until
  3drop false
;

: acpi-mem@ ( offset -- byte )
  2 0 acpi-wait 0= if drop 0 exit then
  h# 80 acpi-command ec!
  2 0 acpi-wait 0= if drop 0 exit then
  acpi-data ec!
  1 1 acpi-wait if acpi-data ec@ else 0 then
;

\ -------------------------------------------------------------------------
\ Motion sensors
\ -------------------------------------------------------------------------

-1 value lid-sensor                    \ -1: not looked for, -2: there is none

: motion ( sensor subcommand -- length true | false )
  ec-params c! ec-params 1+ c!  2 h# 1002b ec-request
;

: find-lid-sensor ( -- )
  -2 to lid-sensor
  0 0 motion 0= if exit then drop
  ec-packet 9 + ec@ 8 min 0 ?do
    i 1 motion if
      drop ec-packet 8 + ec@ 0=        \ it measures acceleration,
      ec-packet 9 + ec@ 1 = and        \ and is behind the screen
      if i to lid-sensor leave then
    then
  loop
;

: ec-short@ ( offset -- n )
  ec-packet + dup ec@ swap 1+ ec@ bwjoin
  dup h# 8000 and if h# 10000 - then
;

external

: gravity ( -- x y z true | false )
  lid-sensor -1 = if find-lid-sensor then
  lid-sensor 0< if false exit then
  lid-sensor 6 motion 0= if false exit then drop
  d# 10 ec-short@ d# 12 ec-short@ d# 14 ec-short@ true
;

: open  ( -- flag ) true ;
: close ( -- ) ;

: switches ( -- n )
  h# 30 ec-window + ec@ 1 and
  9 acpi-mem@ 1 and 2* or
;

: get-brightness ( -- percent true | false )
  0 h# 22 ec-request if drop ec-packet 8 + ec@ true else false then
;

: set-brightness ( percent -- )
  0 max d# 100 min ec-params c!
  1 h# 23 ec-request if drop then
;

headerless

: charge ( -- percent flags true | false )
  battery? 0= if false exit then
  batt-full-capacity window-l@ dup 0= over h# ffffffff = or if
    drop false exit
  then
  batt-capacity window-l@ dup h# ffffffff = if 2drop false exit then
  d# 100 * over 2/ + swap / d# 100 min
  batt-flags ec-window + ec@ true
;

: set-alias ( name-str name-len -- )
  active-pkg-xt execute get-pkg-path-xt execute encode-string 2swap
  " /aliases" find-dev-xt execute if
    (property)-xt execute
  else
    2drop 2drop
  then
;

: battery-node ( -- )
  battery? 0= if exit then
  " new-device" evaluate
  " battery" device-name
  " battery" device-type
  h# 960 8 " manufacturer" text-property
  h# 968 8 " model" text-property
  h# 970 8 " serial-number" text-property
  h# 978 8 " chemistry" text-property
  batt-design-capacity " design-capacity" int-prop
  batt-design-voltage " design-voltage" int-prop
  batt-cycles " cycle-count" int-prop
  " is-open" evaluate
  ['] charge " get-charge" " is-xt-func" evaluate
  " battery" set-alias
  " finish-device" evaluate
;

: ec-probe ( -- )
  " ec" device-name
  " google,cros-ec-lpc" encode-string " compatible" property
  ec-window h# 27 + ec@ 2 and if version-properties then
  " keyboard-light" set-alias
  battery-node
;

ec-probe

end0
