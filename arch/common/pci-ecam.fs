\ tag: Probe a preconfigured ECAM host described by the incoming DTB
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

[IFDEF] CONFIG_DRIVER_PCI
\ Get a property of the bridge from the incoming device tree. lib/startup.c
\ adds fdt-prop when the firmware starts.
: ecam-fdt-prop ( name-str name-len -- addr len true | false )
  " pci-host-ecam-generic" 2swap " fdt-prop" evaluate
;

: ecam-prop ( name-str name-len -- )
  2dup 2>r ecam-fdt-prop if
    2r> property
  else
    2r> 2drop
  then
;

\ The interrupts: the lines of the bridge are connected as in the incoming
\ device tree. Its phandles are not ours, so make a node for the interrupt
\ controller, and put the phandle of that node into the copy of the map.
0 value fdt-pic                        \ phandle there
0 value fdt-pic-node                   \ phandle here, 0 for none
0 value fdt-map
0 value fdt-map-len

: pic-fdt-prop ( name-str name-len -- addr len true | false )
  fdt-pic -rot " fdt-phandle-prop" evaluate
;

: pic-fdt-int ( name-str name-len -- n )
  pic-fdt-prop if decode-int nip nip else 0 then
;

: pic-prop ( name-str name-len -- )
  2dup 2>r pic-fdt-prop if 2r> property else 2r> 2drop then
;

\ An entry: address (3 cells) and pin of the device, phandle of the
\ controller, and its address and interrupt
: fdt-map-entry ( -- size )
  " #address-cells" pic-fdt-int " #interrupt-cells" pic-fdt-int + 5 + 4 *
;

\ The serial port has its number from there, too. Without a parent of its own
\ it uses the controller that is the default for the board.
: fdt-serial-interrupt ( -- )
  fdt-pic-node 0= if exit then
  " /serial" find-dev 0= if exit then  ( ph )
  " compatible" 2 pick get-package-property if drop exit then
  decode-string 2swap 2drop            ( ph compat-str compat-len )
  2dup " interrupt-parent" " fdt-prop" evaluate if
    decode-int nip nip fdt-pic <> if 3drop exit then
  then
  " interrupts" " fdt-prop" evaluate 0= if drop exit then
  " interrupts" 4 pick (property)      ( ph )
  fdt-pic-node encode-int " interrupt-parent" 4 roll (property)
;

: make-fdt-pic ( -- )
  0 to fdt-pic-node
  " interrupt-map" ecam-fdt-prop 0= if exit then
  dup d# 20 <= if 2drop exit then
  to fdt-map-len to fdt-map
  fdt-map d# 16 + 4 decode-int to fdt-pic 2drop
  " #interrupt-cells" pic-fdt-int 0= if exit then
  fdt-map-len fdt-map-entry mod if exit then
  " /" find-device
  new-device
    " interrupt-controller" device-name
    " interrupt-controller" device-type
    0 0 " interrupt-controller" property
    " compatible" pic-prop
    " reg" pic-prop
    " #address-cells" pic-fdt-int encode-int " #address-cells" property
    " #interrupt-cells" pic-prop
    active-package to fdt-pic-node
  finish-device
  fdt-serial-interrupt
;

\ In the node of the bridge
: fdt-interrupt-map ( -- )
  fdt-pic-node 0= if exit then
  \ More than one controller: leave it
  fdt-map fdt-map-len bounds ?do
    i d# 16 + 4 decode-int fdt-pic <> if 2drop unloop exit then 2drop
  fdt-map-entry +loop
  fdt-map fdt-map-len encode-bytes     ( prop len )
  over fdt-map-len bounds ?do
    fdt-pic-node encode-int drop i d# 16 + 4 move
  fdt-map-entry +loop
  " interrupt-map" property
  " interrupt-map-mask" ecam-prop
;

: probe-pci-ecam ( -- )
  " reg" ecam-fdt-prop 0= if exit then 2drop
  make-fdt-pic
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " compatible" ecam-prop
    " reg" ecam-prop
    " ranges" ecam-prop
    fdt-interrupt-map
    " pci" eval-fcode-module
  finish-device
  0 to my-self
  " /aliases" find-device
  " /pci" encode-string " pci" property
;
[THEN]
