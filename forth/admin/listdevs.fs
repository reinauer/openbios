\ tag: lists of the PCI and USB devices
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ Numbers with a fixed width
: (.nibble) ( n -- ) f and dup 9 > if 57 else 30 then + emit ;
: (.h2) ( n -- ) dup 4 rshift (.nibble) (.nibble) ;
: (.h4) ( n -- ) wbsplit (.h2) (.h2) ;
: (.id) ( vendor device -- ) swap (.h4) [char] : emit (.h4) ;

: (int-property) ( name-str name-len phandle -- n true | false )
  get-package-property if false exit then
  dup 4 < if 2drop false exit then
  decode-int nip nip true
;

: (int-property-or-0) ( name-str name-len phandle -- n )
  (int-property) 0= if 0 then
;

: (.device-id) ( phandle -- )
  dup s" vendor-id" rot (int-property-or-0)
  swap s" device-id" rot (int-property-or-0) (.id)
;

\ ---------------------------------------------------------------------------
\ PCI
\ ---------------------------------------------------------------------------

: (pci-class-name) ( base+sub-class -- str len )
  case
    0100 of s" SCSI controller" endof
    0101 of s" IDE controller" endof
    0104 of s" RAID controller" endof
    0106 of s" SATA controller" endof
    0107 of s" SAS controller" endof
    0108 of s" NVMe controller" endof
    0200 of s" Ethernet" endof
    0280 of s" Network" endof
    0300 of s" VGA display" endof
    0380 of s" Display" endof
    0401 of s" Audio" endof
    0403 of s" HD Audio" endof
    0500 of s" RAM" endof
    0580 of s" Memory controller" endof
    0600 of s" Host bridge" endof
    0601 of s" ISA bridge" endof
    0604 of s" PCI bridge" endof
    0607 of s" CardBus bridge" endof
    0700 of s" Serial port" endof
    0780 of s" Communication" endof
    0805 of s" SD controller" endof
    0c00 of s" FireWire" endof
    0c03 of s" USB controller" endof
    0c05 of s" SMBus" endof
    0c80 of s" Serial bus" endof
    1180 of s" Signal processing" endof
    >r r@ 8 rshift case
      01 of s" Storage" endof
      02 of s" Network" endof
      03 of s" Display" endof
      04 of s" Multimedia" endof
      06 of s" Bridge" endof
      >r s" Other" r>
    endcase r>
  endcase
;

: (pci-device?) ( phandle -- flag )
  dup s" vendor-id" rot (int-property) if drop else drop false exit then
  dup s" class-code" rot (int-property) if drop else drop false exit then
  parent dup 0= if exit then
  s" #address-cells" rot (int-property-or-0) 3 =
;

: (.pci-device) ( phandle -- )
  >r
  s" reg" r@ (int-property-or-0)       ( phys.hi )
  dup 10 rshift (.h2) [char] : emit
  dup b rshift 1f and (.h2) [char] . emit
  8 rshift 7 and [char] 0 + emit
  2 spaces r@ (.device-id)
  2 spaces s" revision-id" r@ (int-property-or-0) (.h2)
  2 spaces s" class-code" r@ (int-property-or-0) 8 rshift (pci-class-name)
  tuck type 13 swap - 0 max spaces
  r> get-package-path type cr
;

\ Bus, device and function, vendor and device, revision, class and path
: lspci ( -- )
  cr 0 begin iterate-tree ?dup while
    dup (pci-device?) if dup (.pci-device) then
  repeat
;

\ ---------------------------------------------------------------------------
\ USB: the drivers of controllers and hubs use this for new nodes
\ ---------------------------------------------------------------------------

0 value uq-buf                         \ a request, and what the device says
0 value uq-id
0 value uq-speed
0 value uq-mps
0 value uq-name
0 value uq-name-len

: (uq-data) ( offset -- addr ) uq-buf 10 + + ;
: (uq-w@) ( offset -- u16 ) (uq-data) dup c@ swap 1+ c@ bwjoin ;

: (usb-descriptor) ( index type language len -- ok? )
  80 uq-buf c!  6 uq-buf 1+ c!
  dup >r wbsplit uq-buf 7 + c! uq-buf 6 + c!
  wbsplit uq-buf 5 + c! uq-buf 4 + c!
  uq-buf 3 + c! uq-buf 2 + c!
  uq-id uq-speed uq-mps 1 uq-buf 8 0 (uq-data) r>
  s" control-transfer" $call-parent 0=
;

\ Call this before and after asking a device
: (usb-begin) ( id speed mps -- )
  to uq-mps to uq-speed to uq-id
  210 alloc-mem to uq-buf
  uq-buf 210 0 fill
;

: (usb-end) ( -- ) uq-buf 210 free-mem ;

\ Ask for the length first, some devices do not like to be asked for more
: (usb-string-descriptor) ( index language -- ok? )
  over 0= if 2drop false exit then
  2dup 3 swap 2 (usb-descriptor) 0= if 2drop false exit then
  0 (uq-data) c@ dup 4 < if 3drop false exit then
  3 -rot (usb-descriptor)
;

: (usb-language) ( -- language )
  0 3 0 4 (usb-descriptor) if 2 (uq-w@) else 409 then
;

\ Strings are in UTF-16. Everything but ASCII is shown as a question mark.
: (usb-string) ( index language name-str name-len -- )
  to uq-name-len to uq-name
  (usb-string-descriptor) 0= if exit then
  0 (uq-data) c@ 2- 2/                 ( chars )
  dup 0 ?do
    i 1+ 2* (uq-w@)
    dup 20 7f within 0= if drop [char] ? then
    i (uq-data) c!
  loop
  begin dup if dup 1- (uq-data) c@ bl = else false then while 1- repeat
  ?dup if
    0 (uq-data) swap encode-string uq-name uq-name-len property
  then
;

\ Add what the device says about itself to its new node
: usb-properties ( id speed mps -- )
  (usb-begin)
  0 1 0 12 (usb-descriptor) if
    8 (uq-w@) encode-int s" vendor-id" property
    a (uq-w@) encode-int s" device-id" property
    c (uq-w@) encode-int s" revision-id" property
    f (uq-data) c@ e (uq-data) c@      ( product manufacturer )
    2dup or if
      (usb-language) >r
      r@ s" manufacturer" (usb-string)
      r> s" product" (usb-string)
    else
      2drop
    then
  then
  (usb-end)
;

\ Does the configuration have an interface with this class and subclass?
: (usb-config-has?) ( class+subclass index -- flag )
  dup 2 0 9 (usb-descriptor) 0= if 2drop false exit then
  2 (uq-w@) 200 min dup >r
  2 0 rot (usb-descriptor) 0= if r> 2drop false exit then
  0                                    ( class offset  R: len )
  begin dup r@ < over (uq-data) c@ 2 >= and while
    dup 1+ (uq-data) c@ 4 = if
      dup 6 + (uq-data) c@ over 5 + (uq-data) c@ bwjoin
      2 pick = if r> 3drop true exit then
    then
    dup (uq-data) c@ +
  repeat
  r> 3drop false
;

: (usb-has?) ( class+subclass -- flag )
  0 1 0 12 (usb-descriptor) 0= if drop false exit then
  11 (uq-data) c@ 0 ?do
    dup i (usb-config-has?) if drop true unloop exit then
  loop
  drop false
;

\ Can the controller receive packets at any time? The hubs in between only
\ pass that on.
: (usb-queues?) ( phandle -- flag )
  begin
    s" control-transfer" 2 pick find-method
  while
    drop
    s" create-bulk-queue" 2 pick find-method 0= if drop false exit then
    drop parent
    dup 0= if drop true exit then
  repeat
  drop true
;

\ Drivers that look for their interface in all configurations. The new node
\ has the properties of the device already.
: usb-other-driver ( -- )
  my-parent ihandle>phandle (usb-queues?) 0= if exit then
  s" assigned-address" get-my-property if exit then decode-int nip nip
  s" usb-speed" get-my-property if drop exit then decode-int nip nip
  s" max-packet-size" get-my-property if 2drop exit then decode-int nip nip
  (usb-begin)
  0206 (usb-has?)                      ( ethernet? )
  (usb-end)
  if s" usbecm" $eval-fcode-module drop then
;

\ The name of a node without a driver
: usb-node-name ( class -- str len )
  case
    01 of s" audio" endof
    02 of s" communications" endof
    03 of s" input" endof
    06 of s" image" endof
    07 of s" printer" endof
    08 of s" storage" endof
    0a of s" communications" endof
    0b of s" smart-card" endof
    0e of s" camera" endof
    e0 of s" radio" endof
    >r s" device" r>
  endcase
;

: (.usb-string) ( name-str name-len phandle -- printed? )
  get-package-property if false exit then
  decode-string type 2drop true
;

: (.usb-device) ( phandle depth -- )
  2* 2+ spaces >r
  s" reg" r@ (int-property-or-0)
  base @ >r decimal 2 u.r r> base !
  2 spaces s" usb-speed" r@ (int-property-or-0) case
    0 of ." 12M " endof
    1 of ." 1.5M" endof
    2 of ." 480M" endof
    3 of ." 5G+ " endof
  endcase
  2 spaces r@ (.device-id)
  2 spaces r@ get-nodename type
  s" open" r@ find-method if drop else ."  (no driver)" then
  s" product" r@ get-package-property 0= if
    2drop ." : "
    s" manufacturer" r@ (.usb-string) if space then
    s" product" r@ (.usb-string) drop
  then
  r> drop cr
;

: (.usb-children) ( phandle depth -- )
  swap child
  begin ?dup while                     ( depth phandle )
    s" usb-speed" 2 pick (int-property) if
      drop 2dup swap (.usb-device)
      2dup swap 1+ recurse
    then
    peer
  repeat
  drop
;

\ Port, speed, vendor and device, node and name, below their controller
: lsusb ( -- )
  probe-usb drop
  cr 0 begin s" usb" iterate-device-type ?dup while
    dup get-package-path type cr
    dup 0 (.usb-children)
  repeat
;
