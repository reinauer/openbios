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
