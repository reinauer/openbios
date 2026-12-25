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
\ empty.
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

\ A command without parameters. The answer starts at offset 8 of the packet
: ec-request ( command -- length true | false )
  ec-ready? 0= if drop false exit then
  8 0 do 0 i packet! loop
  3 0 packet!
  dup wbsplit 3 packet! 2 packet!
  wbsplit + 3 + negate h# ff and 1 packet!    \ the sum of all bytes is 0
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
  2 ec-request 0= if exit then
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

external

: open  ( -- flag ) true ;
: close ( -- ) ;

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
  active-pkg-xt execute get-pkg-path-xt execute encode-string
  " battery" " /aliases" find-dev-xt execute if
    (property)-xt execute
  else
    2drop 2drop
  then
  " finish-device" evaluate
;

: ec-probe ( -- )
  " ec" device-name
  " google,cros-ec-lpc" encode-string " compatible" property
  ec-window h# 27 + ec@ 2 and if version-properties then
  battery-node
;

ec-probe

end0
