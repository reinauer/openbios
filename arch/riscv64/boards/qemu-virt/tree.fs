\ tag: QEMU RISC-V virt base Open Firmware device tree
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

" /" find-device
  2 encode-int " #address-cells" property
  2 encode-int " #size-cells" property
  " riscv-virtio" encode-string " compatible" property
  " QEMU RISC-V Virt" encode-string " model" property
  " QEMU RISC-V Virt" encode-string " banner-name" property

  external
  : open true ;
  : close ;

  \ Devices see the same addresses as the CPU, and its caches
  : dma-alloc   ( size -- virt ) alloc-mem ;
  : dma-free    ( virt size -- ) free-mem ;
  : dma-map-in  ( virt size cacheable? -- devaddr ) 2drop ;
  : dma-map-out ( virt devaddr size -- ) (dma-sync) ;
  : dma-sync    ( virt devaddr size -- ) (dma-sync) ;

new-device
  " memory" device-name
  " memory" device-type
  external
  : open true ;
  : close ;
finish-device

new-device
  " cpus" device-name
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  external
  : open true ;
  : close ;
  : decode-unit parse-hex ;

  new-device
    " cpu" device-name
    " cpu" device-type
    0 encode-int " reg" property
    " riscv" encode-string " compatible" property
    " rv64imac" encode-string " riscv,isa" property
    d# 10000000 encode-int " timebase-frequency" property
    external
    : open true ;
    : close ;
  finish-device
finish-device

device-end
