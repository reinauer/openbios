\ tag: Sun EBus PCI bridge driver (SPARC64)
\
\ FCode bus driver for the Sun PCIO EBus bridge (pci108e,1000) on UltraSPARC
\ sun4u machines. Exposes EBus 2-cell decode-unit/encode-unit, builds ranges
\ and interrupt-map, and probes eeprom (mk48t59), power button, floppy
\ floppy, su NS16550 serial, and 8042 PS/2 keyboard children.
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

" active-package"     (find-xt) value active-pkg-xt
" parent"             (find-xt) value parent-xt
" find-dev"           (find-xt) value find-dev-xt
" get-package-path"   (find-xt) value get-pkg-path-xt
" (property)"         (find-xt) value (property)-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" find-fcode-module"  (find-xt) value find-mod-xt
" is-open"            (find-xt) value is-open-xt
" is-deblocker"       (find-xt) value is-deblocker-xt
" open-dev"           (find-xt) value open-dev-xt
" evaluate"           (find-xt) value evaluate-xt

: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if execute ?dup if exit then then
  my-self ?dup if ihandle>phandle else 0 then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if execute else 2drop false then
;

: set-node-prop ( prop-a prop-l name-a name-l ph -- )
  (property)-xt ?dup if execute else drop 2drop 2drop then
;

: has-fcode-module? ( str len -- flag )
  find-mod-xt ?dup if
    execute if 2drop true else false then
  else
    2drop false
  then
;

: run-fcode-module ( str len -- found? )
  eval-mod-xt ?dup if execute else 2drop false then
;

: do-is-open ( -- )
  is-open-xt ?dup if
    execute
  else
    evaluate-xt ?dup if
      " external : open true ; : close ;" rot execute
    then
  then
;

\ -------------------------------------------------------------------------
\ EBus 2-cell (bar,offset) unit-address codec
\ -------------------------------------------------------------------------

create ebus-unit-buf d# 32 allot
0 value du-ptr
0 value du-end
0 value du-mid
0 value du-lo
0 value eu-pos

: hex-digit? ( ch -- n true | false )
  dup h# 30 >= over h# 39 <= and if h# 30 - true exit then
  dup h# 41 >= over h# 46 <= and if h# 37 - true exit then
  dup h# 61 >= over h# 66 <= and if h# 57 - true exit then
  drop false
;

: du-parse-hex ( -- u )
  0
  begin
    du-ptr du-end u< if du-ptr c@ hex-digit? else false then
  while
    swap 4 lshift or
    du-ptr 1+ to du-ptr
  repeat
;

: eu-emit-hex ( u -- )
  base @ >r hex
  <# u#s u#>
  dup >r ebus-unit-buf eu-pos + swap move
  eu-pos r> + to eu-pos
  r> base !
;

external

: open ( -- flag )
  true
;

: close ( -- )
;

: decode-unit ( str len -- lo hi )
  over + to du-end to du-ptr
  0 to du-mid 0 to du-lo
  du-parse-hex to du-mid
  du-ptr du-end u< if
    du-ptr c@ h# 2c = if
      du-ptr 1+ to du-ptr
      du-parse-hex to du-lo
    else
      du-mid to du-lo 0 to du-mid
    then
  else
    du-mid to du-lo 0 to du-mid
  then
  du-lo du-mid
;

: encode-unit ( lo hi -- str len )
  0 to eu-pos
  eu-emit-hex
  h# 2c ebus-unit-buf eu-pos + c!
  eu-pos 1+ to eu-pos
  eu-emit-hex
  ebus-unit-buf eu-pos
;

headerless

\ -------------------------------------------------------------------------
\ Path & alias helpers
\ -------------------------------------------------------------------------

create ebus-path-buf d# 160 allot
0 value ebus-path-len
0 value sa-a
0 value sa-l

: set-alias ( path-a path-l alias-a alias-l -- )
  to sa-l to sa-a
  " /aliases" do-find-dev if
    >r encode-string sa-a sa-l r> set-node-prop
  else
    2drop
  then
;

0 value mcp-sa
0 value mcp-sl

: make-cur-child-path ( sfx-a sfx-l -- path-a path-l )
  to mcp-sl to mcp-sa
  get-pkg-path-xt ?dup if
    cur-phandle swap execute
    d# 159 mcp-sl - min
    dup to ebus-path-len
    ebus-path-buf swap move
    mcp-sa ebus-path-buf ebus-path-len + mcp-sl move
    ebus-path-len mcp-sl + to ebus-path-len
    ebus-path-buf ebus-path-len
  else
    mcp-sa mcp-sl
  then
;

\ -------------------------------------------------------------------------
\ EBus BAR / ranges / child probing
\ -------------------------------------------------------------------------

0 value er-acc-a
0 value er-acc-l
0 value er-hi
0 value er-mid
0 value er-lo
0 value er-sz

0 value eio-lo
0 value eio-mid
0 value eio-hi
false value eio-ok?

: ebus-build-ranges ( -- )
  " assigned-addresses" get-my-property if exit then
  0 to er-acc-l
  false to eio-ok?
  begin dup d# 20 >= while
    decode-int to er-hi
    decode-int to er-mid
    decode-int to er-lo
    decode-int drop
    decode-int to er-sz

    \ Record first I/O BAR (space == 1) for eeprom/power mapping
    eio-ok? 0= er-hi d# 24 rshift 3 and 1 = and if
      er-lo to eio-lo
      er-mid to eio-mid
      er-hi to eio-hi
      true to eio-ok?
    then

    er-hi h# ff and encode-int
    0 encode-int encode+
    er-hi encode-int encode+
    er-mid encode-int encode+
    er-lo encode-int encode+
    er-sz encode-int encode+
    er-acc-l if
      er-acc-a er-acc-l 2swap encode+
    then
    to er-acc-l to er-acc-a
  repeat
  2drop
  er-acc-l if
    er-acc-a er-acc-l " ranges" property
  then
;

: ebus-map-io ( off size -- virt )
  eio-ok? 0= if 2drop 0 exit then
  >r eio-lo + eio-mid eio-hi r> " pci-map-in" $call-parent
;

0 value pci-host-ph
0 value eeprom-virt
0 value power-virt

: ebus-init ( -- )
  " ebus" device-name
  " ebus" device-type
  " ebus" model
  " pci108e,1000" encode-string " pciclass,068000" encode-string encode+
  " compatible" property
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  1 encode-int " #interrupt-cells" property

  \ The host bridge is the ancestor below the root
  cur-phandle begin dup parent-xt execute dup parent-xt execute while
    nip
  repeat
  drop to pci-host-ph

  h# 14 encode-int h# 3f8 encode-int encode+ 1 encode-int encode+
  pci-host-ph encode-int encode+ h# 2b encode-int encode+
  h# 14 encode-int encode+ h# 60 encode-int encode+ 1 encode-int encode+
  pci-host-ph encode-int encode+ h# 29 encode-int encode+
  " interrupt-map" property

  h# 1ff encode-int h# ffffffff encode-int encode+ 3 encode-int encode+
  " interrupt-map-mask" property

  ebus-build-ranges

  \ $call-parent asks our own parent only as long as we have no new-device
  h# 2000 h# 2000 ebus-map-io to eeprom-virt
  h# 7240 4 ebus-map-io to power-virt

  \ eeprom (mk48t59)
  new-device
  " eeprom" device-name
  " mk48t59" model
  h# 14 encode-int h# 2000 encode-int encode+ h# 2000 encode-int encode+ " reg" property
  eeprom-virt encode-int " address" property
  0 encode-int " mmio?" property
  h# 2000 encode-int " io-base" property
  " m48t59" run-fcode-module drop
  finish-device
  " /eeprom" make-cur-child-path
  2dup " eeprom" set-alias
  2dup " rtc"    set-alias
       " nvram"  set-alias

  \ power
  new-device
  " power" device-name
  h# 14 encode-int h# 7240 encode-int encode+ 4 encode-int encode+ " reg" property
  0 0 " button" property
  1 encode-int " interrupts" property
  power-virt encode-int " address" property
  finish-device

  \ Not called fdthree like the one of Sun. That has registers for DMA, which
  \ QEMU does not have, and the driver of Solaris crashes without them.
  " floppy" has-fcode-module? if
    new-device
    " floppy" device-name " block" device-type
    h# 14 encode-int h# 3f0 encode-int encode+ 8 encode-int encode+ " reg" property
    h# 3f0 encode-int " io-base" property
    0 encode-int " mmio?" property
    is-deblocker-xt ?dup if execute then
    " floppy" run-fcode-module drop
    finish-device
    " /floppy" make-cur-child-path " floppy" set-alias
  then

  \ su (serial)
  new-device
  " su" device-name " serial" device-type
  h# 14 encode-int h# 3f8 encode-int encode+ 8 encode-int encode+ " reg" property
  1 encode-int " interrupts" property
  " pc-serial" run-fcode-module drop
  finish-device
  " /su" make-cur-child-path " ttya" set-alias

  \ 8042 / kb_ps2 (PS/2 keyboard)
  new-device
  " 8042" device-type " 8042" device-name
  do-is-open
  h# 14 encode-int h# 60 encode-int encode+ 8 encode-int encode+ " reg" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  1 encode-int " interrupts" property
  new-device
  " kb_ps2" device-name " keyboard" device-type
  0 encode-int " reg" property
  -1 encode-int " keyboard" property
  h# 60 encode-int " address" property
  " pc-kbd" run-fcode-module drop
  finish-device
  finish-device
  " /8042/kb_ps2" make-cur-child-path
  2dup " keyboard" set-alias
  open-dev-xt ?dup if
    execute " /chosen" do-find-dev if
      >r encode-int " keyboard" r> set-node-prop
    else
      drop
    then
  else
    2drop
  then
;

ebus-init

end0
