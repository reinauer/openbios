\ Device tree of the sun4 and sun4c machines, without what the platform file
\ finds. Programs for sun4 do not see it.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

" /" find-device
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  " cpu" device-type

  external
  : open true ;
  : close ;
  : encode-unit encode-unit-sbus ;
  : decode-unit decode-unit-sbus ;
  : map-in ( phys.lo phys.hi size -- virt ) " (ofmem-map-io)" evaluate ;
  : map-out ( virt size -- ) " ofmem-release-io" evaluate ;
  : dma-alloc (dma-alloc) ;
  : dma-free (dma-free) ;
  : dma-map-in (dma-map-in) ;
  : dma-map-out (dma-map-out) ;
  : dma-sync (dma-sync) ;

new-device
  " memory" device-name
  external
  : open true ;
  : close ;
finish-device

new-device
  " virtual-memory" device-name
  external
  : open true ;
  : close ;
finish-device

[IFDEF] CONFIG_SUN4

\ The devices on the board that have a driver with a parent
new-device
  " obio" device-name
  " hierarchical" device-type
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property

  external
  : open true ;
  : close ;
  : encode-unit encode-unit-sbus ;
  : decode-unit decode-unit-sbus ;
  : map-in ( phys.lo phys.hi size -- virt ) " (ofmem-map-io)" evaluate ;
  : map-out ( virt size -- ) " ofmem-release-io" evaluate ;
  : dma-alloc (dma-alloc) ;
  : dma-free (dma-free) ;
  : dma-map-in (dma-map-in) ;
  : dma-map-out (dma-map-out) ;
  : dma-sync (dma-sync) ;
finish-device

[ELSE]

new-device
  " sbus" device-name
  " hierarchical" device-type
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  h# f8000000 1 encode-phys h# 8000000 encode-int encode+ " reg" property
  d# 20000000 encode-int " clock-frequency" property
  h# 19 encode-int " slot-address-bits" property
  h# 17 encode-int " burst-sizes" property
  7 encode-int " scsi-initiator-id" property
finish-device

[THEN]

" /options" find-device
  " disk" encode-string " boot-from" property

" /openprom" find-device
  0 0 " aligned-allocator" property
