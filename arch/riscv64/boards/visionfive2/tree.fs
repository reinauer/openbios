\ tag: StarFive VisionFive 2 base Open Firmware device tree
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

" /" find-device
  2 encode-int " #address-cells" property
  2 encode-int " #size-cells" property
  " starfive,jh7110" encode-string " compatible" property
  " StarFive VisionFive 2" encode-string " model" property
  " StarFive VisionFive 2" encode-string " banner-name" property

  external
  : open true ;
  : close ;

  : encode-unit ( phys.lo phys.hi -- str len )
    base @ >r hex <#
    ?dup if swap u#s drop ascii , hold then
    u#s u#> r> base !
  ;
  : decode-unit ( str len -- phys.lo phys.hi )
    ascii , left-split 2 pick if
      parse-hex -rot parse-hex swap
    else
      2swap 2drop parse-hex 0
    then
  ;

  \ Identity DMA for the preconfigured ECAM host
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

  d# 4000000 encode-int " timebase-frequency" property
finish-device

device-end

: make-u74 ( isa len hartid -- )
  " /cpus" find-device
  new-device
    " cpu" device-name
    " cpu" device-type
    encode-int " reg" property
    dup if " riscv,isa" property else 2drop then
    " SiFive U74" encode-string " model" property
    " sifive,u74-mc" encode-string " riscv" encode-string encode+ " compatible" property
    " riscv,sv39" encode-string " mmu-type" property
  finish-device
  device-end
;
