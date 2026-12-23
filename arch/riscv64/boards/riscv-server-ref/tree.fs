\ tag: QEMU RISC-V Server Platform Reference Board base device tree
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

" /" find-device
  2 encode-int " #address-cells" property
  2 encode-int " #size-cells" property
  " qemu,riscv-server-ref" encode-string " compatible" property
  " RISC-V Server Platform Reference Board v1.0" encode-string " model" property
  " RISC-V Server Platform Reference Board v1.0" encode-string " banner-name" property

  external
  : open true ;
  : close ;
  : encode-unit ( phys.lo phys.hi -- str len )
    ?dup if
      pocket tohexstr
      " ," pocket tmpstrcat >r
      rot pocket tohexstr r> tmpstrcat drop
    else
      pocket tohexstr
    then
  ;
  : decode-unit ( str len -- phys.lo phys.hi )
    ascii , left-split 2 pick if
      parse-hex -rot parse-hex swap
    else
      2swap 2drop parse-hex 0
    then
  ;
  : dma-alloc   ( size -- virt ) alloc-mem ;
  : dma-free    ( virt size -- ) free-mem ;
  : dma-map-in  ( virt size cacheable? -- devaddr ) 2drop ;
  : dma-map-out ( virt devaddr size -- ) 3drop ;
  : dma-sync    ( virt devaddr size -- ) 3drop ;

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
    " rv64imafdcbvh" encode-string " riscv,isa" property
    " riscv,sv48" encode-string " mmu-type" property
    d# 1000000000 encode-int " timebase-frequency" property
    external
    : open true ;
    : close ;
  finish-device
finish-device

new-device
  " rtc" device-name
  " google,goldfish-rtc" encode-string " compatible" property
  0 encode-int h# 00101000 encode-int encode+
  0 encode-int encode+ h# 1000 encode-int encode+ " reg" property
  external
  : open true ;
  : close ;
finish-device

new-device
  " flash" device-name
  " cfi-flash" encode-string " compatible" property
  4 encode-int " bank-width" property
  0 encode-int h# 20000000 encode-int encode+
  0 encode-int encode+ h# 02000000 encode-int encode+
  0 encode-int encode+ h# 22000000 encode-int encode+
  0 encode-int encode+ h# 02000000 encode-int encode+ " reg" property
  external
  : open true ;
  : close ;
finish-device

device-end
