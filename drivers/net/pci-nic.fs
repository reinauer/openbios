\ tag: common part of the PCI Ethernet drivers
\
\ A driver loads this file first, then defines
\   nic-start ( -- ok? )    allocates memory and enables the controller
\   nic-reset ( -- )        stops all DMA
\ and its read and write methods, and loads pci-nic-methods.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" device-alias"     (find-xt) value device-alias-xt
" find-package"     (find-xt) value find-package-xt
" interpose"        (find-xt) value interpose-xt
" QUIESCE-add"      (find-xt) value quiesce-add-xt

0 value nic-regs                       \ virtual address of the registers
false value nic-open?
0 value nic-self                       \ the instance that has opened it
create nic-mac 6 allot

: host-bigendian? ( -- flag )
  2 alloc-mem
  1 over rw!
  dup rb@ 0=
  swap 2 free-mem
;

host-bigendian? constant cpu-be?

\ The registers are little endian
: nic-l@ ( reg -- u32 ) nic-regs + rl@ cpu-be? if lbflip then ;
: nic-l! ( u32 reg -- ) nic-regs + swap cpu-be? if lbflip then swap rl! ;
: nic-w@ ( reg -- u16 ) nic-regs + rw@ cpu-be? if wbflip then h# ffff and ;
: nic-w! ( u16 reg -- ) nic-regs + swap cpu-be? if wbflip then swap rw! ;
: nic-b@ ( reg -- u8 )  nic-regs + rb@ h# ff and ;
: nic-b! ( u8 reg -- )  nic-regs + rb! ;

\ ... and so are the descriptors
: desc-w@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: desc-l@ ( addr -- u32 ) dup desc-w@ swap 2+ desc-w@ wljoin ;
: desc-l! ( u32 addr -- )
  >r lbsplit r@ 3 + c! r@ 2+ c! r@ 1+ c! r> c!
;

: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if execute ?dup if exit then then
  my-self ?dup if ihandle>phandle else 0 then
;

0 value alias-ph

\ The first device gets the alias
: nic-alias ( name name-len -- )
  find-dev-xt 0= get-pkg-path-xt 0= or (property)-xt 0= or if 2drop exit then
  " /aliases" find-dev-xt execute 0= if 2drop exit then
  to alias-ph                          ( name name-len )
  2dup alias-ph get-package-property 0= if 2drop 2drop exit then
  cur-phandle get-pkg-path-xt execute
  encode-string 2swap alias-ph (property)-xt execute
;

0 value bar-reg
0 value bar-lo
0 value bar-mid
0 value bar-hi

: nic-map-bar ( bar-reg size -- virt | 0 )
  swap to bar-reg                      ( size )
  " assigned-addresses" get-my-property if drop 0 exit then
  begin dup d# 20 >= while
    decode-phys to bar-hi to bar-mid to bar-lo
    decode-int drop decode-int drop
    bar-hi h# ff and bar-reg = if
      2drop
      bar-lo bar-mid bar-hi 3 roll " pci-map-in" $call-parent
      exit
    then
  repeat
  3drop 0
;

: nic-bus-master ( -- )
  my-space 4 + dup " config-w@" $call-parent
  6 or swap " config-w!" $call-parent
;

\ One block of memory for descriptors and buffers. Offsets into it are used
\ below; it is aligned to 2 KiB.
0 value dma-mem
0 value dma-size
0 value dma-base
0 value dma-dev

: nic-free ( -- )
  dma-mem if
    dma-base dma-dev dma-size " dma-map-out" $call-parent
    dma-mem dma-size h# 800 + " dma-free" $call-parent
    0 to dma-mem
  then
;

\ A card that is started again gets new memory
: nic-alloc ( size -- ok? )
  nic-free
  to dma-size
  dma-size h# 800 + " dma-alloc" $call-parent dup to dma-mem
  0= if false exit then
  dma-mem h# 7ff + h# 7ff invert and to dma-base
  dma-base dma-size 0 " dma-map-in" $call-parent to dma-dev
  dma-base dma-size 0 fill
  true
;

: nic-sync ( offset len -- )
  >r dup dma-base + swap dma-dev + r> " dma-sync" $call-parent
;

\ Copy a received packet out of the buffer at offset
: nic-copy ( addr len offset size -- actual )
  rot min >r                           ( addr offset  R: size )
  dup r@ nic-sync
  dma-base + swap r@ move
  r>
;

\ For cards that do not tell their address before they run
: publish-address ( -- )
  nic-mac 6 encode-bytes " local-mac-address"
  my-self ihandle>phandle (property)-xt execute
;

\ Call this when nic-mac is known
: nic-setup ( -- )
  " ethernet" device-name
  " network" device-type
  nic-mac 6 encode-bytes " local-mac-address" property
  device-alias-xt if cur-phandle " net" device-alias-xt execute then
  quiesce-add-xt ?dup if cur-phandle swap execute then
;
