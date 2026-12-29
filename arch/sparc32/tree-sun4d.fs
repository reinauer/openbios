\ Device tree of the sun4d machines, with one system board
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\
\ The firmware removes these nodes on a sun4m, and the ones of the sun4m on a
\ sun4d. platform-sun4d.fs adds what depends on the machine.

include config.fs

device-end

\ The address on the bus of the parent, by the ranges of this instance
: ranges> ( phys.lo phys.hi -- phys.lo' phys.hi' )
  " ranges" my-self ihandle>phandle get-package-property if exit then
  begin dup while                      ( lo hi adr len )
    decode-int 3 pick = if
      decode-int 4 pick swap - >r      ( lo hi adr len  R: offset )
      decode-int >r decode-int >r
      2drop 2drop r> r> r> rot + swap exit
    then
    d# 16 /string
  repeat
  2drop
;

\ The words of the C part come after the dictionary
: ranges-map-in ( phys.lo phys.hi size -- virt )
  >r ranges> r>
  my-parent ihandle>phandle device-tree @ = if
    " (ofmem-map-io)" evaluate
  else
    " map-in" $call-parent
  then
;

: ranges-map-out ( virt size -- )
  " ofmem-release-io" evaluate
;

: +reg ( adr len phys.lo phys.hi size -- adr' len' )
  >r encode-phys encode+ r> encode-int encode+
;

: +range ( adr len child.hi parent.lo parent.hi size -- adr' len' )
  >r 2>r encode-int encode+ 0 encode-int encode+
  2r> encode-phys encode+ r> encode-int encode+
;

\ Each CPU has its own registers, and sees the boot bus of its board
: cpu-unit-props ( cpu -- )
  dup d# 23 lshift h# e0000000 + swap d# 27 lshift  ( csr ecsr )
  0 0
  3 pick h# f h# 100000 +reg
  2 pick h# f h# 800000 +reg
  2 pick h# 01f00000 + h# f h# 100000 +reg
  " reg" property
  0 0
  0 4 pick h# f h# 100000 +range
  1 3 pick h# f h# 02000000 +range
  3 h# f0000000 h# f h# 10000000 +range
  " ranges" property
  d# 24 rshift encode-int " device-id" property
  drop
  0 encode-int " board#" property
  " hierarchical" device-type
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
;

" /" find-device

new-device
  " boards" device-name
  new-device
    " bif" device-name
    0 encode-int " board#" property
    0 0 1 reg
  finish-device
finish-device

new-device
  " cpu-unit" device-name
  0 cpu-unit-props

  external
  : open true ;
  : close ;
  : encode-unit encode-unit-sbus ;
  : decode-unit decode-unit-sbus ;
  : map-in ranges-map-in ;
  : map-out ranges-map-out ;

  new-device
    " bootbus" device-name
    " hierarchical" device-type
    2 encode-int " #address-cells" property
    1 encode-int " #size-cells" property
    0 0
    1 0 1 h# 00800000 +range
    3 0 3 h# 00800000 +range
    " ranges" property

    external
    : open true ;
    : close ;
    : encode-unit encode-unit-sbus ;
    : decode-unit decode-unit-sbus ;
    : map-in ranges-map-in ;
    : map-out ranges-map-out ;
  finish-device
finish-device

new-device
  " mem-unit" device-name
  h# e0100000 h# f h# 100000 reg
  1 encode-int " device-id" property
  0 encode-int " board#" property
finish-device

new-device
  " io-unit" device-name
  " hierarchical" device-type
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  2 encode-int " device-id" property
  0 encode-int " board#" property
  0 0
  h# e0200000 h# f h# 100000 +reg
  h# 02000000 h# f h# 010000 +reg
  h# 02800000 h# f h# 100000 +reg
  " reg" property
  0 0
  0 h# e0200000 h# f h# 00100000 +range
  1 h# 02000000 h# f h# 02000000 +range
  2 0 8 h# 40000000 +range
  " ranges" property

  external
  : open true ;
  : close ;
  : encode-unit encode-unit-sbus ;
  : decode-unit decode-unit-sbus ;
  : map-in ranges-map-in ;
  : map-out ranges-map-out ;
  : dma-alloc " dma-alloc" $call-parent ;
  : dma-free " dma-free" $call-parent ;
  : dma-map-in " dma-map-in" $call-parent ;
  : dma-map-out " dma-map-out" $call-parent ;
  : dma-sync " dma-sync" $call-parent ;

  new-device
    " sbi" device-name
    " hierarchical" device-type
    2 encode-int " #address-cells" property
    1 encode-int " #size-cells" property
    0 0
    0 0 h# 2000 +reg
    h# 00800000 1 h# 1000 +reg
    0 1 h# 10000 +reg
    " reg" property
    0 0
    0 h# 00000000 2 h# 10000000 +range
    1 h# 10000000 2 h# 10000000 +range
    2 h# 20000000 2 h# 10000000 +range
    3 h# 30000000 2 h# 10000000 +range
    " ranges" property
    d# 20000000 encode-int " clock-frequency" property
    h# 1c encode-int " slot-address-bits" property
    h# 7f encode-int " burst-sizes" property
    7 encode-int " scsi-initiator-id" property
  finish-device
finish-device

device-end
