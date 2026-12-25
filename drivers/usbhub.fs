\ tag: USB Hub Class (0x09) driver
\
\ Shared FCode driver for external and compound USB hubs (class 0x09).
\ Reads parent-supplied USB properties, forwards control / bulk / interrupt
\ transfers and address allocation to the upstream USB host or hub,
\ powers and resets downstream ports, enumerates attached devices, and
\ spawns child nodes for nested hubs (usbhub), mass storage (usbmsc),
\ and boot-protocol HID keyboards (usbhid).
\
\ A USB 3 hub is two hubs in one, on different ports of the controller: a
\ USB 2.0 hub, and one that only has SuperSpeed devices. The latter has
\ another descriptor and port status (USB 3.2 specification, chapter 10).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ USB 2.0 Standard & Hub Class (0x09) constants
\ -------------------------------------------------------------------------

\ Standard device requests
h# 01 constant usb-req-clear-feature
h# 03 constant usb-req-set-feature
h# 05 constant usb-req-set-address
h# 06 constant usb-req-get-descriptor
h# 09 constant usb-req-set-configuration

\ Descriptor types
h# 01 constant usb-desc-device
h# 02 constant usb-desc-config
h# 29 constant usb-desc-hub
h# 2a constant usb-desc-ss-hub

\ USB speeds
0 constant usb-speed-full
1 constant usb-speed-low
2 constant usb-speed-high
3 constant usb-speed-super

\ USB device / interface classes
h# 03 constant usb-class-hid
1     constant usb-hid-sub-boot
1     constant usb-hid-proto-kbd
2     constant usb-hid-proto-mouse
h# 08 constant usb-class-msc
h# 06 constant usb-msc-sub-scsi
h# 50 constant usb-msc-proto-bot
h# 09 constant usb-class-hub

\ Hub port status bits (USB 2.0 Table 11-21)
h# 0001 constant hub-port-conn
h# 0002 constant hub-port-enable
h# 0010 constant hub-port-reset
h# 0100 constant hub-port-power
h# 0200 constant hub-port-low-spd
h# 0400 constant hub-port-high-spd

\ Hub port feature selectors (USB 2.0 Table 11-17)
d# 4  constant hub-feat-port-reset
d# 8  constant hub-feat-port-power
d# 16 constant hub-feat-c-port-conn
d# 20 constant hub-feat-c-port-reset

\ These are for SuperSpeed hubs
d# 25 constant hub-feat-c-link-state
d# 26 constant hub-feat-c-config-error
d# 28 constant hub-feat-warm-reset
d# 29 constant hub-feat-c-warm-reset

\ Link states that only a warm reset ends
d# 6  constant link-inactive
d# 10 constant link-compliance

d# 15 constant hub-max-ports

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"     (find-xt) value active-pkg-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" active-package!"    (find-xt) value active-pkg!-xt
" remove-unit"        (find-xt) value remove-unit-xt
" usb-properties"     (find-xt) value usb-properties-xt
" usb-node-name"      (find-xt) value usb-node-name-xt
" usb-other-driver"   (find-xt) value usb-other-driver-xt
" parent"             (find-xt) value parent-xt

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-w! ( u16 addr -- )
  swap wbsplit
  2 pick 1+ c!
  swap c!
;

: run-fcode-module ( str len -- found? )
  eval-mod-xt ?dup if execute else 2drop false then
;

\ -------------------------------------------------------------------------
\ Property & parent-call helpers
\ -------------------------------------------------------------------------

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

0 value hub-parent-ph

: has-parent-ih? ( -- flag )
  my-self 0<> if my-parent 0<> exit then
  false
;

: up-method? ( str len -- xt true | false )
  has-parent-ih? if
    my-parent ihandle>phandle find-method exit
  then
  hub-parent-ph ?dup if
    find-method exit
  then
  2drop false
;

: call-up ( ... xt -- ... )
  has-parent-ih? if
    my-parent call-package
  else
    execute
  then
;

\ -------------------------------------------------------------------------
\ Per-instance hub state
\ -------------------------------------------------------------------------

0 instance value hub-addr
0 instance value hub-speed
8 instance value hub-mps
0 instance value hub-up-addr             \ upstream HS hub address (if any)
0 instance value hub-up-port             \ upstream HS hub port
0 instance value hub-nports
d# 50 instance value hub-pwron-ms
d# 64 value hub-fallback-addr            \ used only if parent lacks alloc-usb-addr

\ Scratch state for requests and enumeration
0 instance value hd-buf
0 instance value hc-req
0 instance value hc-dbuf
0 instance value hc-dlen
0 instance value hc-dir
0 instance value hc-adr
0 instance value hc-spd
0 instance value hc-mps

0 instance value gd-adr
0 instance value gd-spd
0 instance value gd-mps
0 instance value gd-wval
0 instance value gd-len
0 instance value gd-buf

\ The device that is found. These are not instance values: words that run
\ between new-device and finish-device would see those of the new node.
0 value en-adr
0 value en-spd
0 value en-mps
0 value en-cfgv
0 value en-dev-class
0 value en-dev-sub
0 value en-dev-proto
0 value en-class
0 value en-sub
0 value en-proto
0 value en-intf
0 value en-intr-ep
8 value en-intr-mps
d# 10 value en-intr-iv
0 value en-bulkin-ep
d# 64 value en-bulkin-mps
0 value en-bulkout-ep
d# 64 value en-bulkout-mps

0 instance value pc-ptr
0 instance value pc-end
0 value en-buf
0 value en-clen
0 value en-port
0 value en-eff-hub
0 value en-eff-port

\ -------------------------------------------------------------------------
\ Parent USB transport & control request helpers
\ -------------------------------------------------------------------------

: up-control-xfer ( addr speed mps dir reqbuf reqlen databuf datalen -- fail? )
  " control-transfer" up-method? if
    call-up
  else
    3drop 3drop 2drop 1
  then
;

: hub-ctrl-req ( addr speed mps dir bmreq breq wval widx databuf datalen -- ok? )
  to hc-dlen to hc-dbuf
  8 alloc-mem to hc-req
  hc-req 8 0 fill
  hc-dlen hc-req 6 + buf-le-w!         \ wLength
  hc-req 4 + buf-le-w!                 \ wIndex
  hc-req 2+ buf-le-w!                  \ wValue
  hc-req 1+ c!                         \ bRequest
  hc-req c!                            \ bmRequestType
  to hc-dir to hc-mps to hc-spd to hc-adr
  hc-adr hc-spd hc-mps hc-dir hc-req 8 hc-dbuf hc-dlen
  up-control-xfer 0=
  hc-req 8 free-mem
;

0 instance value ps-port
0 instance value ps-buf

: hub-get-port-status ( port -- wPortStatus wPortChange ok? )
  to ps-port
  4 alloc-mem to ps-buf
  ps-buf 4 0 fill
  hub-addr hub-speed hub-mps 1
  h# a3 0 0 ps-port ps-buf 4 hub-ctrl-req
  ps-buf buf-le-w@
  ps-buf 2+ buf-le-w@
  rot
  ps-buf 4 free-mem
;

: hub-set-port-feature ( feat port -- ok? )
  >r >r
  hub-addr hub-speed hub-mps 0
  h# 23 usb-req-set-feature r> r> 0 0 hub-ctrl-req
;

: hub-clear-port-feature ( feat port -- ok? )
  >r >r
  hub-addr hub-speed hub-mps 0
  h# 23 usb-req-clear-feature r> r> 0 0 hub-ctrl-req
;

\ Only an xHCI controller wants to know this
: up-set-hub-info ( adr #ports think-time -- )
  " set-hub-info" up-method? if call-up else 3drop then
;

\ -------------------------------------------------------------------------
\ Device enumeration & descriptor parsing
\ -------------------------------------------------------------------------

: hub-alloc-addr ( -- adr | -1 )
  " alloc-usb-addr" up-method? if
    call-up
  else
    hub-fallback-addr dup d# 127 > if
      drop -1
    else
      dup 1+ to hub-fallback-addr
    then
  then
;

: usb-set-address ( adr speed -- ok? )
  to gd-spd to gd-adr
  d# 50 ms
  0 gd-spd
  gd-spd usb-speed-high = if d# 64 else 8 then
  0 h# 00 usb-req-set-address gd-adr 0 0 0
  hub-ctrl-req
  d# 50 ms
;

\ An xHCI controller sets the address, and has to know where the device is.
\ There may be more hubs between it and this one.
: up-sets-address? ( -- flag )
  " sets-address?" up-method? if call-up else false then
;

: up-address-device ( adr hub-addr hub-port speed -- ok? )
  " address-device" up-method? if call-up else 2drop 2drop false then
;

: hub-set-address ( adr port speed -- ok? )
  up-sets-address? if
    >r hub-addr swap r> up-address-device
  else
    nip usb-set-address
  then
;

: usb-get-descriptor ( adr speed mps dtype dlen buf -- ok? )
  to gd-buf to gd-len 8 lshift to gd-wval
  to gd-mps to gd-spd to gd-adr
  gd-adr gd-spd gd-mps 1
  h# 80 usb-req-get-descriptor gd-wval 0 gd-buf gd-len
  hub-ctrl-req
;

: usb-set-configuration ( adr speed mps cfgval -- ok? )
  to gd-wval to gd-mps to gd-spd to gd-adr
  gd-adr gd-spd gd-mps 0
  h# 00 usb-req-set-configuration gd-wval 0 0 0
  hub-ctrl-req
;

: parse-usb-config ( cfg-buf cfg-len -- )
  over + to pc-end
  dup c@ + to pc-ptr
  0 to en-class
  0 to en-sub
  0 to en-proto
  0 to en-intf
  0 to en-intr-ep
  8 to en-intr-mps
  d# 10 to en-intr-iv
  0 to en-bulkin-ep
  d# 64 to en-bulkin-mps
  0 to en-bulkout-ep
  d# 64 to en-bulkout-mps

  begin pc-ptr pc-end u< while
    pc-ptr c@ dup 2 < if drop exit then
    pc-ptr 1+ c@ case
      4 of                             \ Interface descriptor
        \ Record first usable interface (or MSC/HID/Hub match)
        en-class 0= if
          pc-ptr 2+ c@ to en-intf
          pc-ptr 5 + c@ to en-class
          pc-ptr 6 + c@ to en-sub
          pc-ptr 7 + c@ to en-proto
        then
      endof
      5 of                             \ Endpoint descriptor
        pc-ptr 3 + c@ h# 03 and
        case
          2 of                         \ Bulk endpoint
            pc-ptr 2+ c@ dup h# 80 and if
              h# 0f and to en-bulkin-ep
              pc-ptr 4 + buf-le-w@ h# 07ff and to en-bulkin-mps
            else
              h# 0f and to en-bulkout-ep
              pc-ptr 4 + buf-le-w@ h# 07ff and to en-bulkout-mps
            then
          endof
          3 of                         \ Interrupt endpoint
            pc-ptr 2+ c@ dup h# 80 and en-intr-ep 0= and if
              h# 0f and to en-intr-ep
              pc-ptr 4 + buf-le-w@ h# 07ff and to en-intr-mps
              pc-ptr 6 + c@ dup 0= if drop d# 10 then to en-intr-iv
            else
              drop
            then
          endof
        endcase
      endof
    endcase
    pc-ptr + to pc-ptr
  repeat
;

: set-common-child-props ( -- )
  usb-properties-xt if en-adr en-spd en-mps usb-properties-xt execute then
  en-port     encode-int " reg"              property
  en-adr      encode-int " assigned-address" property
  en-adr      encode-int " usb-addr"         property
  en-spd      encode-int " usb-speed"        property
  en-mps      encode-int " max-packet-size"  property
  en-eff-hub  encode-int " hub-address"      property
  en-eff-port encode-int " hub-port"         property
  en-cfgv     encode-int " configuration#"   property
;

: up-register-hub-port ( adr hub-addr hub-port -- )
  " register-hub-port" up-method? if
    call-up
  else
    3drop
  then
;

: hub-spawn-child ( -- )
  en-dev-class usb-class-hub = en-class usb-class-hub = or if
    new-device
    " hub" device-name
    " hub" device-type
    1 encode-int " #address-cells" property
    0 encode-int " #size-cells"    property
    set-common-child-props
    " usbhub" run-fcode-module drop
    finish-device
    exit
  then

  en-class usb-class-msc =
  en-sub   usb-msc-sub-scsi = and
  en-proto usb-msc-proto-bot = and
  en-bulkin-ep 0<> and
  en-bulkout-ep 0<> and if
    new-device
    " disk" device-name
    " block" device-type
    set-common-child-props
    en-bulkin-ep  encode-int " bulk-in-ep"   property
    en-bulkin-mps encode-int " bulk-in-mps"  property
    en-bulkout-ep encode-int " bulk-out-ep"  property
    en-bulkout-mps encode-int " bulk-out-mps" property
    en-intf       encode-int " usb-intf"     property
    " usbmsc" run-fcode-module drop
    finish-device
    exit
  then

  en-class usb-class-hid =
  en-sub   usb-hid-sub-boot = and
  en-proto usb-hid-proto-kbd =
  en-proto usb-hid-proto-mouse = or and
  en-intr-ep 0<> and if
    new-device
    en-proto usb-hid-proto-mouse = if " mouse" else " keyboard" then
    2dup device-name device-type
    set-common-child-props
    en-intr-ep  encode-int " intr-in-ep"   property
    en-intr-mps encode-int " intr-in-mps"  property
    en-intr-ep  encode-int " usb-ep"       property
    en-intr-mps encode-int " usb-mps"      property
    en-intf     encode-int " usb-intf"     property
    en-intr-iv  encode-int " usb-interval" property
    en-proto usb-hid-proto-mouse = if " usbmouse" else " usbhid" then
    run-fcode-module drop
    finish-device
    exit
  then

  \ A node without a driver, so that somebody can see the device
  new-device
  en-class usb-node-name-xt ?dup if execute else drop " device" then
  device-name
  set-common-child-props
  usb-other-driver-xt ?dup if execute then
  finish-device
;

\ Poll until PORT_RESET clears (up to 200 ms)
: hub-wait-reset ( -- )
  d# 20 0 do
    en-port hub-get-port-status if
      drop dup hub-port-reset and 0= if
        drop leave
      then
      drop
    else
      2drop
    then
    d# 10 ms
  loop
;

: hub-port-status ( -- status | 0 )
  en-port hub-get-port-status if drop else 2drop 0 then
;

: hub-ss-reset ( feature -- )
  en-port hub-set-port-feature if d# 20 ms hub-wait-reset then
;

\ A SuperSpeed port enables itself, unless something went wrong
: hub-enable-ss-port ( port -- speed true | false )
  to en-port
  hub-port-status
  dup 5 rshift h# 0f and
  dup link-inactive = swap link-compliance = or if
    drop hub-feat-warm-reset hub-ss-reset
  else
    dup hub-port-conn and 0= if drop false exit then
    hub-port-enable and 0= if
      hub-feat-port-reset hub-ss-reset
      hub-port-status hub-port-enable and 0= if
        hub-feat-warm-reset hub-ss-reset
      then
    then
  then

  hub-feat-c-port-conn    en-port hub-clear-port-feature drop
  hub-feat-c-port-reset   en-port hub-clear-port-feature drop
  hub-feat-c-warm-reset   en-port hub-clear-port-feature drop
  hub-feat-c-link-state   en-port hub-clear-port-feature drop
  hub-feat-c-config-error en-port hub-clear-port-feature drop
  d# 10 ms

  hub-port-status hub-port-enable and if usb-speed-super true else false then
;

: hub-reset-port ( port -- speed true | false )
  hub-speed usb-speed-super = if hub-enable-ss-port exit then
  to en-port
  en-port hub-get-port-status 0= if 2drop false exit then
  drop hub-port-conn and 0= if false exit then

  hub-feat-c-port-conn en-port hub-clear-port-feature drop
  d# 100 ms

  hub-feat-port-reset en-port hub-set-port-feature 0= if false exit then
  d# 20 ms

  hub-wait-reset

  hub-feat-c-port-reset en-port hub-clear-port-feature drop
  d# 10 ms

  en-port hub-get-port-status 0= if 2drop false exit then
  drop                                 ( status )
  dup hub-port-enable and 0= if drop false exit then
  dup hub-port-low-spd and if
    drop usb-speed-low true exit
  then
  hub-port-high-spd and if
    usb-speed-high true exit
  then
  usb-speed-full true
;

\ Addresses of the devices at the ports, or 0
create hub-devs hub-max-ports 1+ cells allot

: hub-enumerate-port ( port -- )
  dup hub-reset-port 0= if drop exit then
  to en-spd to en-port

  \ Compute effective split-transaction TT hub/port before SET_ADDRESS
  hub-speed usb-speed-high = en-spd usb-speed-high <> and if
    hub-addr to en-eff-hub
    en-port  to en-eff-port
  else
    hub-up-addr 0<> hub-speed usb-speed-high <> and if
      hub-up-addr to en-eff-hub
      hub-up-port to en-eff-port
    else
      hub-addr to en-eff-hub
      en-port  to en-eff-port
    then
  then

  hub-alloc-addr dup 0< if drop exit then
  to en-adr
  en-adr en-port cells hub-devs + !

  0 en-eff-hub en-eff-port up-register-hub-port
  en-adr en-port en-spd hub-set-address 0= if exit then
  en-adr en-eff-hub en-eff-port up-register-hub-port

  d# 64 alloc-mem to en-buf
  en-buf d# 64 0 fill
  en-adr en-spd
  en-spd usb-speed-high = if d# 64 else 8 then
  usb-desc-device 8 en-buf usb-get-descriptor 0= if
    en-buf d# 64 free-mem exit
  then
  en-spd usb-speed-super = if
    d# 512
  else
    en-buf 7 + c@ ?dup 0= if 8 then
  then to en-mps

  en-adr en-spd en-mps usb-desc-device d# 18 en-buf usb-get-descriptor 0= if
    en-buf d# 64 free-mem exit
  then
  en-buf 4 + c@ to en-dev-class
  en-buf 5 + c@ to en-dev-sub
  en-buf 6 + c@ to en-dev-proto
  en-buf d# 17 + c@ 0= if
    en-buf d# 64 free-mem exit
  then

  en-buf d# 64 0 fill
  en-adr en-spd en-mps usb-desc-config 9 en-buf usb-get-descriptor 0= if
    en-buf d# 64 free-mem exit
  then
  en-buf 2+ buf-le-w@ d# 512 min to en-clen
  en-buf d# 64 free-mem

  en-clen alloc-mem to en-buf
  en-buf en-clen 0 fill
  en-adr en-spd en-mps usb-desc-config en-clen en-buf usb-get-descriptor 0= if
    en-buf en-clen free-mem exit
  then

  en-buf 5 + c@ to en-cfgv
  en-buf en-clen parse-usb-config
  en-buf en-clen free-mem

  en-adr en-spd en-mps en-cfgv usb-set-configuration drop
  hub-spawn-child
;

: hub-configure ( -- )
  " assigned-address" prop-int? if
    to hub-addr
  else
    " usb-addr" prop-int? if to hub-addr else 0 to hub-addr then
  then
  " usb-speed" prop-int? if to hub-speed else 0 to hub-speed then
  " max-packet-size" prop-int? if
    to hub-mps
  else
    " usb-mps" prop-int? if
      to hub-mps
    else
      hub-speed usb-speed-high = if d# 64 else 8 then to hub-mps
    then
  then
  " hub-address" prop-int? if to hub-up-addr else 0 to hub-up-addr then
  " hub-port"    prop-int? if to hub-up-port else 0 to hub-up-port then
;

: up-release-device ( adr -- )
  " release-device" up-method? if call-up else drop then
;

: hub-remove-port ( port -- )
  dup cells hub-devs +                 ( port addr )
  dup @ ?dup if up-release-device then
  0 swap !
  cur-phandle remove-unit-xt ?dup if execute else 2drop then
;

false value changed?

: hub-rescan-port ( port -- )
  dup hub-get-port-status 0= if 3drop exit then
  1 and 0= if 2drop exit then          ( port status )
  true to changed?
  over hub-remove-port
  hub-port-conn and if
    hub-enumerate-port
  else
    hub-feat-c-port-conn swap hub-clear-port-feature drop
  then
;

: hub-rescan ( -- )
  hub-nports 1+ 1 ?do i hub-rescan-port loop
;

: hub-probe-ports ( -- )
  hub-devs hub-max-ports 1+ cells 0 fill
  hub-addr 0= if exit then
  has-parent-ih? 0= hub-parent-ph 0= and if exit then

  d# 16 alloc-mem to hd-buf
  hd-buf d# 16 0 fill
  hub-addr hub-speed hub-mps 1
  h# a0 usb-req-get-descriptor
  hub-speed usb-speed-super = if
    usb-desc-ss-hub 8 lshift 0 hd-buf d# 12
  else
    usb-desc-hub 8 lshift 0 hd-buf 9
  then
  hub-ctrl-req 0= if
    hd-buf d# 16 free-mem exit
  then

  hd-buf 2+ c@ hub-max-ports min to hub-nports
  hd-buf 5 + c@ 2* d# 50 max to hub-pwron-ms
  hub-addr hub-nports hd-buf 3 + c@ 5 rshift 3 and up-set-hub-info
  hd-buf d# 16 free-mem

  hub-nports 0 ?do
    hub-feat-port-power i 1+ hub-set-port-feature drop
  loop
  \ The links of SuperSpeed devices need more time
  hub-speed usb-speed-super = if d# 200 else 0 then hub-pwron-ms max ms

  hub-nports 0 ?do
    i 1+ hub-enumerate-port
  loop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 & forwarded USB host methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  hub-configure
  true
;

: close ( -- )
;

: control-transfer ( addr speed mps dir reqbuf reqlen databuf datalen -- fail? )
  " control-transfer" up-method? if
    call-up
  else
    3drop 3drop 2drop 1
  then
;

: bulk-transfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  " bulk-transfer" up-method? if
    call-up
  else
    3drop 3drop 3drop 1
  then
;

: create-intr-queue ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  " create-intr-queue" up-method? if
    call-up
  else
    3drop 3drop drop 0
  then
;

: create-bulk-queue ( id ep speed mps size count -- queue | 0 )
  " create-bulk-queue" up-method? if
    call-up
  else
    3drop 3drop 0
  then
;

: poll-bulk-queue ( addr len queue -- actual | -2 )
  " poll-bulk-queue" up-method? if
    call-up
  else
    3drop -2
  then
;

: poll-intr-queue ( queue -- buf len | 0 )
  " poll-intr-queue" up-method? if
    call-up
  else
    drop 0
  then
;

: destroy-intr-queue ( queue -- )
  " destroy-intr-queue" up-method? if
    call-up
  else
    drop
  then
;

: alloc-usb-addr ( -- adr | -1 )
  hub-alloc-addr
;

: register-hub-port ( adr hub-addr hub-port -- )
  up-register-hub-port
;

: address-device ( adr hub-addr hub-port speed -- ok? )
  up-address-device
;

: sets-address? ( -- flag )
  up-sets-address?
;

: release-device ( adr -- )
  up-release-device
;

\ Look for devices that were plugged in or removed
: rescan ( -- changed? )
  hub-addr 0= active-pkg!-xt 0= or if false exit then
  active-pkg-xt execute >r
  cur-phandle active-pkg!-xt execute
  false to changed?
  ['] hub-rescan catch drop
  r> active-pkg!-xt execute
  changed?
;

: set-hub-info ( adr #ports think-time -- )
  up-set-hub-info
;

: usb-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
  " usb-enumerate-port" up-method? if
    call-up
  else
    3drop -1
  then
;

overload
: dma-alloc ( size -- virt )
  " dma-alloc" up-method? if
    call-up
  else
    alloc-mem
  then
;

: dma-free ( virt size -- )
  " dma-free" up-method? if
    call-up
  else
    free-mem
  then
;

: dma-map-in ( virt size cacheable? -- devaddr )
  " dma-map-in" up-method? if
    call-up
  else
    2drop
  then
;

: dma-map-out ( virt devaddr size -- )
  " dma-map-out" up-method? if
    call-up
  else
    3drop
  then
;

: dma-sync ( virt devaddr size -- )
  " dma-sync" up-method? if
    call-up
  else
    3drop
  then
;

: decode-unit ( str len -- port )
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
;

: encode-unit ( port -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

headerless

\ -------------------------------------------------------------------------
\ Device node initialization
\ -------------------------------------------------------------------------

: usbhub-init ( -- )
  active-pkg-xt ?dup if execute else 0 then
  dup 0= if drop my-self ?dup if ihandle>phandle else 0 then then
  to node-phandle
  cur-phandle ?dup if
    parent-xt ?dup if execute to hub-parent-ph else drop then
  then
  " name" has-prop? 0= if " hub" device-name then
  " device_type" has-prop? 0= if " hub" device-type then
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells"    property
  hub-configure
  hub-probe-ports
;

usbhub-init

end0
