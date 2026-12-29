include config.fs

\ -------------------------------------------------------------------------
\ UPA encode/decode unit
\ -------------------------------------------------------------------------

\ The unit address of a UPA device is its port and the offset there. Port n
\ starts at 1c0.00000000 + n * 2.00000000. Take the upper half of the address
\ itself, too: older versions used it in device paths. On the Safari bus and
\ JBus of later machines, port n starts at 400.00000000 + n * 800000, and
\ addresses in memory begin with an m.
false value safari?

: decode-unit-upa ( str len -- lo hi )
  dup if
    over c@ [char] m = if 1 /string 2 parse-nhex exit then
  then
  2 parse-nhex
  safari? if
    dup h# 20 u< if d# 23 lshift + h# 400 then exit
  then
  dup 1 h# 1f between if 2* h# 1c0 or then
;

: encode-hi,lo ( lo hi -- str len )
  swap
  pocket tohexstr
  " ," pocket tmpstrcat >r
  rot pocket tohexstr r> tmpstrcat drop
;

: encode-unit-upa ( lo hi -- str len )
  safari? if
    dup h# 400 = if
      drop dup h# 7fffff and swap d# 23 rshift
    else
      encode-hi,lo " m" pocket tmpstrcat drop exit
    then
  then
  dup h# 1c0 h# 1ff between if
    dup 1 and 0= if h# 1c0 - 2/ then
  then
  encode-hi,lo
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
