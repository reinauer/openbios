\ tag: Common words for disk controllers on PCI
\
\ Included by nvme.fs and sdmmc.fs. A controller creates a node with the
\ driver block-disk.fs for each disk.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"      (find-xt) value active-pkg-xt
" QUIESCE-add"         (find-xt) value quiesce-add-xt
" is-call-parent"      (find-xt) value is-call-parent-xt
" $eval-fcode-module"  (find-xt) value eval-mod-xt

: host-bigendian? ( -- flag )
  2 alloc-mem
  1 over rw!
  dup rb@ 0=
  swap 2 free-mem
;

host-bigendian? constant cpu-be?

: u32-mask ( -- mask )
  h# ffff h# ffff wljoin
;

\ The upper half of an address; 0 if cells have 32 bits
: hi32 ( u -- u32 )
  d# 16 rshift d# 16 rshift u32-mask and
;

: le-rw@ ( addr -- u16 )
  rw@ cpu-be? if wbflip then h# ffff and
;

: le-rw! ( u16 addr -- )
  swap h# ffff and cpu-be? if wbflip then swap rw!
;

: le-rl@ ( addr -- u32 )
  rl@ cpu-be? if lbflip then u32-mask and
;

: le-rl! ( u32 addr -- )
  swap u32-mask and cpu-be? if lbflip then swap rl!
;

\ Aligned cells of structures in memory, each with a single access
: mem-l@ ( addr -- u32 )
  l@ cpu-be? if lbflip then u32-mask and
;

: mem-l! ( u32 addr -- )
  swap u32-mask and cpu-be? if lbflip then swap l!
;

\ A 64-bit address
: mem-a! ( u addr -- )
  2dup mem-l!
  swap hi32 swap 4 + mem-l!
;

: le-ra! ( u addr -- )
  2dup le-rl!
  swap hi32 swap 4 + le-rl!
;

\ A 64-bit number, or all ones if it does not fit in a cell
: mem-n@ ( addr -- n )
  dup mem-l@ swap 4 + mem-l@           ( lo hi )
  dup 0= if drop exit then
  dup d# 16 lshift d# 16 lshift        ( lo hi hi' )
  dup hi32 rot = if or else 2drop -1 then
;

: expired? ( deadline -- flag )
  get-msecs swap - 0>
;

\ -------------------------------------------------------------------------
\ Properties and DMA
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: parent-method? ( str len -- xt true | false )
  my-parent ?dup 0= if 2drop false exit then
  ihandle>phandle find-method
;

: do-dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if my-parent call-package else alloc-mem then
;

: do-dma-free ( virt size -- )
  " dma-free" parent-method? if my-parent call-package else free-mem then
;

: do-dma-map-in ( virt size -- devaddr )
  " dma-map-in" parent-method? if
    >r false r> my-parent call-package
  else
    drop
  then
;

: do-dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if my-parent call-package else 3drop then
;

: do-dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if my-parent call-package else 3drop then
;

\ -------------------------------------------------------------------------
\ Data of a transfer
\ -------------------------------------------------------------------------

0 value xc-addr
0 value xc-len
0 value xc-buf                         \ xc-addr, or a copy
0 value xc-iova
false value xc-write?

\ Prepare the data for DMA. Every controller wants aligned data; some cannot
\ reach all addresses.
: data-in ( bounce? -- ok? )
  xc-addr to xc-buf
  if
    xc-len do-dma-alloc dup 0= if exit then
    to xc-buf
    xc-write? if xc-addr xc-buf xc-len move then
  then
  xc-buf xc-len do-dma-map-in to xc-iova
  xc-buf xc-iova xc-len do-dma-sync
  true
;

: data-out ( -- )
  xc-buf xc-iova xc-len do-dma-sync
  xc-buf xc-iova xc-len do-dma-map-out
  xc-buf xc-addr <> if
    xc-write? 0= if xc-buf xc-addr xc-len move then
    xc-buf xc-len do-dma-free
  then
;

\ -------------------------------------------------------------------------
\ Device nodes
\ -------------------------------------------------------------------------

0 value bar-lo
0 value bar-mid
0 value bar-hi

\ Enable the device, and map the registers of the first base register
: map-registers ( -- virt | 0 )
  my-space 4 + " config-w@" $call-parent
  6 or
  my-space 4 + " config-w!" $call-parent
  " assigned-addresses" get-my-property if 0 exit then
  begin dup d# 20 >= while
    decode-phys to bar-hi to bar-mid to bar-lo
    decode-int drop decode-int         ( prop' len' size )
    bar-hi h# ff and h# 10 = if
      nip nip
      bar-lo bar-mid bar-hi 3 roll " pci-map-in" $call-parent
      dup hi32 ?dup if
        encode-int 2 pick encode-int encode+
      else
        dup encode-int
      then
      " address" property
      exit
    then
    drop
  repeat
  2drop 0
;

: install-dma-relays ( -- )
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  then
;

: controller-properties ( -- )
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  install-dma-relays
;

: add-disk ( unit -- )
  new-device
  encode-int " reg" property
  install-dma-relays
  " block-disk" eval-mod-xt ?dup if execute drop else 2drop then
  finish-device
;

external

: decode-unit ( str len -- unit )
  base @ >r hex
  $number if 0 then
  r> base !
;

: encode-unit ( unit -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

headerless
