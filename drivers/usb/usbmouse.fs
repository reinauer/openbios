\ tag: USB HID boot-protocol mouse driver
\
\ FCode driver for USB HID boot-protocol mice (class 3, subclass 1,
\ protocol 2). Selects the boot protocol via the control-transfer method of
\ the parent, and polls the reports via its interrupt queue methods
\ create-intr-queue / poll-intr-queue / destroy-intr-queue.
\
\ The node follows the "mouse" device of the Device Support Extensions
\ recommended practice. Its method is
\
\   get-event ( ms -- dx dy buttons true | false )
\
\ It waits up to ms milliseconds for a report, or without a limit if ms is 0.
\ dx counts to the right and dy down. Bit 0 of buttons is the left, bit 1 the
\ right and bit 2 the middle button. Most mice add their wheel to the report,
\ and
\
\   get-scroll ( -- n )
\
\ tells how far it was turned since the last call, in 1/16 of a line, positive
\ towards the user.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

h# 0a constant hid-req-set-idle
h# 0b constant hid-req-set-protocol
0     constant hid-proto-boot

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
\ Per-instance mouse state
\ -------------------------------------------------------------------------

0     instance value hid-addr
1     instance value hid-ep
8     instance value hid-mps
0     instance value hid-speed
0     instance value hid-intf
d# 10 instance value hid-interval
0     instance value hid-queue
0     instance value wheel             \ steps, not asked for yet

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
  " usb-addr"     prop-int? if to hid-addr     then
  " usb-ep"       prop-int? if to hid-ep       then
  " usb-mps"      prop-int? if to hid-mps      then
  " usb-speed"    prop-int? if to hid-speed    then
  " usb-intf"     prop-int? if to hid-intf     then
  " usb-interval" prop-int? if to hid-interval then
;

\ The boot protocol needs only the first three bytes of a report
: report-size ( -- n )  hid-mps 3 max 8 min ;

: c>signed ( c -- n )  dup h# 80 and if h# 100 - then ;

: poll-report ( -- buf true | false )
  hid-queue 0= if false exit then
  " poll-intr-queue" parent-method? 0= if false exit then
  hid-queue swap my-parent call-package ( buf len | 0 )
  dup if
    3 > if dup 3 + c@ c>signed wheel swap - to wheel then
    true
  then
;

: parse-report ( buf -- dx dy buttons )
  dup 1+ c@ c>signed swap
  dup 2+ c@ c>signed swap
  c@ 7 and
;

external

: open ( -- flag )
  hid-configure
  hid-addr 0= if false exit then
  \ SET_PROTOCOL(boot), and SET_IDLE(0): send reports only for changes
  h# 21 hid-req-set-protocol hid-proto-boot hid-intf hid-ctrl-req
  h# 21 hid-req-set-idle 0 hid-intf hid-ctrl-req
  " create-intr-queue" parent-method? 0= if false exit then
  >r
  hid-addr hid-ep hid-speed hid-mps report-size d# 20 hid-interval
  r> my-parent call-package dup to hid-queue
  0<>
;

: close ( -- )
  hid-queue ?dup if
    " destroy-intr-queue" parent-method? if
      my-parent call-package
    else
      drop
    then
    0 to hid-queue
  then
;

: get-event ( ms -- dx dy buttons true | false )
  ?dup 0= if
    begin poll-report until parse-report true exit
  then
  get-msecs +                          ( end )
  begin
    poll-report if nip parse-report true exit then
    dup get-msecs - 0>
  while
    1 ms
  repeat
  drop false
;

\ Three lines for a step
: get-scroll ( -- n ) wheel d# 48 * 0 to wheel ;

headerless

: set-mouse-alias ( -- )
  cur-phandle ?dup 0= if exit then
  get-pkg-path-xt 0= if drop exit then
  find-dev-xt 0= if drop exit then
  (property)-xt 0= if drop exit then
  get-pkg-path-xt execute              ( path len )
  " /aliases" find-dev-xt execute if
    >r encode-string " mouse" r> (property)-xt execute
  else
    2drop
  then
;

active-pkg-xt ?dup if execute to node-phandle then
" #buttons" has-prop? 0= if 3 encode-int " #buttons" property then
set-mouse-alias

end0
