include config.fs

\ -------------------------------------------------------------------------
\ UPA encode/decode unit
\ -------------------------------------------------------------------------

\ The unit address of a UPA device is its port and the offset there. Port n
\ starts at 1c0.00000000 + n * 2.00000000. Take the upper half of the address
\ itself, too: older versions used it in device paths.
: decode-unit-upa ( str len -- lo hi )
  2 parse-nhex
  dup 1 h# 1f between if 2* h# 1c0 or then
;

: encode-unit-upa ( lo hi -- str len )
  dup h# 1c0 h# 1ff between if
    dup 1 and 0= if h# 1c0 - 2/ then
  then
  swap
  pocket tohexstr
  " ," pocket tmpstrcat >r
  rot pocket tohexstr r> tmpstrcat drop
;

\ ---------
\ DMA words
\ ---------

: sparc64-dma-free  ( virt size -- )
  2drop
;

: sparc64-dma-map-out  ( virt devaddr size -- )
  (dma-sync)
;

['] sparc64-dma-free to (dma-free)
['] sparc64-dma-map-out to (dma-map-out)

\ -------------------------------------------------------------
\ device-tree
\ -------------------------------------------------------------

" /" find-device
  2 encode-int " #address-cells" property
  2 encode-int " #size-cells" property
  " sun4u" encode-string " compatible" property
  " banner-name" active-package get-package-property if
    " Sun Ultra 5/10 UPA/PCI" encode-string " banner-name" property
  else
    2drop
  then
  " model" active-package get-package-property if
    " SUNW,Ultra-5_10" encode-string " model" property
  else
    2drop
  then

  : encode-unit encode-unit-upa ;
  : decode-unit decode-unit-upa ;

  : dma-sync  ( virt devaddr size -- )
    (dma-sync)
  ;

  : dma-alloc  ( size -- virt )
    (dma-alloc)
  ;

  : dma-free  ( virt size -- )
    (dma-free)
  ;

  : dma-map-in  ( virt size cacheable? -- devaddr )
    (dma-map-in)
  ;

  : dma-map-out  ( virt devaddr size -- )
    (dma-map-out)
  ;

new-device
  " memory" device-name
  " memory" device-type
  external
  : open true ;
  : close ;
  \ see arch/sparc64/lib.c for methods
finish-device

new-device
  " virtual-memory" device-name
  external
  \ see arch/sparc64/lib.c for methods
finish-device

" /options" find-device
  " disk" encode-string " boot-from" property

" /openprom" find-device
  " OBP 3.10.24 1999/01/01 01:01" encode-string " version" property
