\ tag: Virtio 1.0 PCI block device driver (virtio-blk)
\
\ Shared FCode driver for Virtio 1.0 virtio-blk devices. Handles device
\ status/feature negotiation (VIRTIO_F_VERSION_1), split virtqueue setup
\ via parent dma-alloc/dma-map-in, read-blocks / block-size / max-transfer,
\ and deblocker + disk-label interposition.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (c) 2013 Alexander Graf <agraf@suse.de>
\   Copyright (c) 2018 Mark Cave-Ayland <mark.cave-ayland@ilande.co.uk>
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ Virtio 1.0 PCI common configuration & virtqueue constants
\ -------------------------------------------------------------------------

h# 00 constant vpci-dfselect
h# 04 constant vpci-df
h# 08 constant vpci-gfselect
h# 0c constant vpci-gf
h# 10 constant vpci-msix
h# 12 constant vpci-numq
h# 14 constant vpci-status
h# 15 constant vpci-cfggen
h# 16 constant vpci-q-select
h# 18 constant vpci-q-size
h# 1a constant vpci-q-msix
h# 1c constant vpci-q-enable
h# 1e constant vpci-q-noff
h# 20 constant vpci-q-desclo
h# 24 constant vpci-q-deschi
h# 28 constant vpci-q-availlo
h# 2c constant vpci-q-availhi
h# 30 constant vpci-q-usedlo
h# 34 constant vpci-q-usedhi

h# 01 constant vstat-ack
h# 02 constant vstat-driver
h# 04 constant vstat-driver-ok
h# 08 constant vstat-features-ok
h# 80 constant vstat-failed

h# 01 constant vring-desc-f-next
h# 02 constant vring-desc-f-write
h# 01 constant vring-used-f-no-notify
h# 100 constant vring-hidden-chain

d# 128 constant vring-max-entries
d# 4096 constant vring-align
d# 512 constant vblk-sector-size
h# 10000 constant vblk-max-xfer
d# 10000 constant vring-timeout-ms

0 constant vblk-t-in
1 constant vblk-t-out

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

0 value find-dev-xt
" find-dev" (find-xt) to find-dev-xt
" active-package"   (find-xt) value active-pkg-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" QUIESCE-add"      (find-xt) value quiesce-add-xt
" is-user-word"     (find-xt) value is-user-word-xt
" (load-dev)"       (find-xt) value (load-dev)-xt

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

: cell-split ( x -- lo32 hi32 )
  dup u32-mask and
  swap d# 16 rshift d# 16 rshift
;

\ MMIO little-endian register accessors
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

\ Memory buffer little-endian accessors (unaligned-safe)
: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-w! ( u16 addr -- )
  swap wbsplit                         ( addr lo hi )
  2 pick 1+ c!
  swap c!
;

: buf-le-l! ( u32 addr -- )
  swap lbsplit                         ( addr b0 b1 b2 b3 )
  4 pick 3 + c!
  3 pick 2 + c!
  2 pick 1+ c!
  swap c!
;

: buf-le-x! ( lo32 hi32 addr -- )
  dup >r 4 + buf-le-l!
  r> buf-le-l!
;

\ -------------------------------------------------------------------------
\ Property & DMA helpers
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false exit then
  dup 4 >= if
    decode-int nip nip true
  else
    2drop false
  then
;

\ An address above 4 GiB has two cells, the upper half first
: prop-addr? ( str len -- addr true | false )
  2dup prop-int? 0= if 2drop false exit then
  >r cur-phandle get-package-property if r> true exit then
  8 = if
    4 + 4 decode-int nip nip
    h# ffffffff 1 cells 8 = if d# 32 lshift d# 32 rshift then and
    r> d# 16 lshift d# 16 lshift or
  else
    drop r>
  then
  true
;

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

: do-dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if
    my-parent call-package
  else
    alloc-mem
  then
;

: do-dma-free ( virt size -- )
  " dma-free" parent-method? if
    my-parent call-package
  else
    free-mem
  then
;

: do-dma-map-in ( virt size -- devaddr )
  " dma-map-in" parent-method? if
    >r 0 r> my-parent call-package
  else
    drop
  then
;

: do-dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if
    my-parent call-package
  else
    3drop
  then
;

: do-dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if
    my-parent call-package
  else
    3drop
  then
;

0 value mmu-ih
0 value tr-d0
0 value tr-xt
0 value tr-virt

: find-mmu-ih ( -- ih | 0 )
  mmu-ih ?dup if exit then
  find-dev-xt 0= if 0 exit then
  " /chosen" find-dev-xt execute if
    " mmu" rot get-package-property 0= if
      dup 4 >= if
        decode-int nip nip dup to mmu-ih exit
      else
        2drop
      then
    then
  then
  0
;

: virt>phys ( virt -- phys true | virt false )
  to tr-virt
  find-mmu-ih ?dup 0= if tr-virt false exit then
  " translate" rot ihandle>phandle find-method 0= if
    tr-virt false exit
  then
  to tr-xt
  depth to tr-d0
  tr-virt tr-xt mmu-ih call-package      ( ... ok? )
  0= if
    begin depth tr-d0 > while drop repeat
    tr-virt false exit
  then
  depth tr-d0 - case
    2 of drop true endof
    3 of drop d# 16 lshift d# 16 lshift or true endof
    >r begin depth tr-d0 > while drop repeat tr-virt false r>
  endcase
;

\ -------------------------------------------------------------------------
\ Virtio-blk controller & per-instance state
\ -------------------------------------------------------------------------

fload virtio-pci.fs
false value v-configured?
false value v-iommu?

0 value vq-num
0 value vq-desc
0 value vq-avail
0 value vq-used
0 value vq-ring-mem
0 value vq-alloc-mem
0 value vq-ring-sz
0 value vq-ring-iova
0 value vq-next-idx
0 value vq-used-idx

0 value v-cap-lo
0 value v-cap-hi
vblk-sector-size value v-blk-size

0 value v-req-buf              \ 32B DMA scratch: 16B out_hdr + 1B status
0 value v-req-iova
0 instance value deblk-ih

0 instance value sb-desc
0 instance value sb-flags

: vblk-dma-map-in ( virt size -- devaddr )
  v-iommu? if
    do-dma-map-in
  else
    over virt>phys if
      nip nip
    else
      drop do-dma-map-in
    then
  then
;

: vblk-dma-map-out ( virt devaddr size -- )
  v-iommu? if
    do-dma-map-out
  else
    do-dma-sync
  then
;

\ -------------------------------------------------------------------------
\ Virtqueue operations
\ -------------------------------------------------------------------------

: vq-virt>iova ( virt -- iova )
  vq-ring-mem - vq-ring-iova +
;

: vq-notify ( -- )
  v-common-cfg vpci-q-noff + le-rw@
  v-notify-mult *
  v-notify-base +
  0 swap le-rw!
;

: vq-sync ( -- )
  vq-ring-mem vq-ring-iova vq-ring-sz vring-align - do-dma-sync
;

: vq-send-buf ( iova.lo iova.hi len flags -- )
  to sb-flags
  sb-flags vring-hidden-chain and 0= if
    vq-avail 2 + le-rw@                ( ... avail-idx )
    vq-num mod 2* vq-avail 4 + +
    vq-next-idx swap buf-le-w!
  then

  vq-next-idx d# 16 * vq-desc + to sb-desc
  sb-flags vring-hidden-chain invert and h# ffff and
  sb-desc d# 12 + buf-le-w!            ( iova.lo iova.hi len )
  sb-desc 8 + buf-le-l!                ( iova.lo iova.hi )
  sb-desc buf-le-x!                    ( )

  vq-next-idx 1+ dup to vq-next-idx
  sb-desc d# 14 + buf-le-w!

  sb-flags vring-desc-f-next and 0= if
    \ The device may look at any time, so the index has to come last,
    \ and with a single store
    vq-sync
    vq-avail 2 + le-rw@ 1+ h# ffff and
    vq-avail 2 + le-rw!
    vq-sync
  then
;

: vq-poll? ( -- done? )
  vq-sync
  vq-used 2 + le-rw@ dup vq-used-idx = if drop false exit then
  to vq-used-idx
  0 to vq-next-idx
  0 vq-desc 8 + buf-le-l!
  0 vq-desc d# 12 + buf-le-w!
  true
;

: vq-wait-reply ( -- ok? )
  get-msecs vring-timeout-ms +         ( target-ms )
  begin
    vq-poll? if drop true exit then
    get-msecs over - 0>=
  until
  drop false
;

\ -------------------------------------------------------------------------
\ Device initialization & feature negotiation
\ -------------------------------------------------------------------------

: vblk-read-props ( -- )
  virtio-pci-probe drop
;

: vblk-setup-vq ( -- ok? )
  0 v-common-cfg vpci-q-select + le-rw!
  v-common-cfg vpci-q-size + le-rw@
  dup 0= if drop false exit then
  dup vring-max-entries > if
    drop vring-max-entries
    dup v-common-cfg vpci-q-size + le-rw!
  then
  to vq-num

  \ Split ring size: desc(16*N) + avail(6+2*N) + align + used(6+8*N)
  vq-num d# 16 * 6 + vq-num 2* +       ( avail-end )
  vring-align 1- + vring-align 1- invert and   ( used-off )
  dup 6 + vq-num 8 * +                 ( used-off total-sz )
  vring-align + to vq-ring-sz

  vq-ring-sz do-dma-alloc dup 0= if
    2drop false exit
  then
  \ Align ring base to 4096 bytes
  dup vring-align 1- + vring-align 1- invert and
  dup to vq-ring-mem
  vq-ring-sz vring-align - vblk-dma-map-in to vq-ring-iova
  to vq-alloc-mem                      ( used-off )

  vq-ring-mem to vq-desc
  vq-ring-mem vq-num d# 16 * + to vq-avail
  vq-ring-mem + to vq-used

  vq-ring-mem vq-ring-sz vring-align - 0 fill
  vring-used-f-no-notify vq-used buf-le-w!
  0 to vq-used-idx
  0 to vq-next-idx

  \ Program queue addresses into common_cfg
  vq-desc vq-virt>iova cell-split
  v-common-cfg vpci-q-deschi + le-rl!
  v-common-cfg vpci-q-desclo + le-rl!

  vq-avail vq-virt>iova cell-split
  v-common-cfg vpci-q-availhi + le-rl!
  v-common-cfg vpci-q-availlo + le-rl!

  vq-used vq-virt>iova cell-split
  v-common-cfg vpci-q-usedhi + le-rl!
  v-common-cfg vpci-q-usedlo + le-rl!

  1 v-common-cfg vpci-q-enable + le-rw!
  true
;

: vblk-configure ( -- ok? )
  v-configured? if true exit then
  vblk-read-props
  v-common-cfg 0= v-device-cfg 0= or v-notify-base 0= or if
    false exit
  then

  \ Reset device, then set ACKNOWLEDGE | DRIVER
  0 v-common-cfg vpci-status + rb!
  vstat-ack vstat-driver or v-common-cfg vpci-status + rb!

  \ Negotiate VIRTIO_F_VERSION_1 (bit 32) and optional VIRTIO_F_IOMMU_PLATFORM (bit 33)
  1 v-common-cfg vpci-dfselect + le-rl!
  1 v-common-cfg vpci-gfselect + le-rl!
  v-common-cfg vpci-df + le-rl@
  3 and
  dup 2 and 0<> to v-iommu?
  v-common-cfg vpci-gf + le-rl!

  vstat-ack vstat-driver or vstat-features-ok or
  v-common-cfg vpci-status + rb!

  vblk-setup-vq 0= if
    vstat-failed v-common-cfg vpci-status + rb!
    false exit
  then

  \ Allocate 32-byte DMA scratch for out_hdr + status byte
  d# 32 do-dma-alloc dup 0= if drop false exit then
  dup to v-req-buf
  d# 32 vblk-dma-map-in to v-req-iova

  \ Read 64-bit sector capacity from device_cfg
  v-device-cfg le-rl@ to v-cap-lo
  v-device-cfg 4 + le-rl@ to v-cap-hi
  vblk-sector-size to v-blk-size

  vstat-ack vstat-driver or vstat-features-ok or vstat-driver-ok or
  v-common-cfg vpci-status + rb!
  true to v-configured?
  true
;

0 instance value rd-virt
0 instance value rd-blk
0 instance value rd-iova
0 instance value rd-bytes
false instance value rd-write?

: vblk-transfer ( addr blk# #blks -- ok? )
  v-blk-size * to rd-bytes
  to rd-blk
  to rd-virt
  rd-virt rd-bytes vblk-dma-map-in to rd-iova
  rd-virt rd-iova rd-bytes do-dma-sync

  \ Descriptor 0: VirtioBlkOuthdr
  rd-write? if vblk-t-out else vblk-t-in then v-req-buf buf-le-l!
  d# 99 v-req-buf 4 + buf-le-l!
  rd-blk cell-split v-req-buf 8 + buf-le-x!
  h# ff v-req-buf d# 16 + c!
  v-req-buf v-req-iova d# 32 do-dma-sync

  v-req-iova cell-split
  d# 16 vring-desc-f-next vq-send-buf

  \ Descriptor 1: data buffer
  rd-iova cell-split
  rd-bytes rd-write? if 0 else vring-desc-f-write then
  vring-hidden-chain or vring-desc-f-next or
  vq-send-buf

  \ Descriptor 2: status byte
  v-req-iova d# 16 + cell-split
  1 vring-desc-f-write vring-hidden-chain or
  vq-send-buf

  vq-notify
  vq-wait-reply                        ( ok? )
  rd-virt rd-iova rd-bytes do-dma-sync
  rd-virt rd-iova rd-bytes vblk-dma-map-out
  v-req-buf v-req-iova d# 32 do-dma-sync
  v-req-buf d# 16 + c@ 0= and
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 block device methods
\ -------------------------------------------------------------------------

external

: block-size ( -- n )
  v-blk-size
;

: #blocks ( -- u )
  vblk-configure 0= if -1 exit then
  v-cap-hi 0<> if
    0 1- u32-mask u> if
      v-cap-lo v-cap-hi d# 16 lshift d# 16 lshift or
    else
      -1
    then
  else
    v-cap-lo
  then
;

: max-transfer ( -- n )
  vblk-max-xfer
;

0 instance value rb-done

headerless

: rw-blocks ( addr blk# #blks -- #actual )
  dup 0<= if 3drop 0 exit then
  v-configured? 0= if 3drop 0 exit then
  0 to rb-done                         ( addr blk# rem )
  begin dup 0> while
    dup max-transfer block-size / min  ( addr blk# rem chunk )
    3 pick 3 pick 2 pick                 ( addr blk# rem chunk addr blk# chunk )
    vblk-transfer 0= if
      drop 3drop rb-done exit
    then
    dup rb-done + to rb-done
    dup >r
    -                                  ( addr blk# rem'  R: chunk )
    swap r@ + swap                     ( addr blk#' rem'  R: chunk )
    rot r> block-size * + -rot         ( addr' blk#' rem' )
  repeat
  3drop rb-done
;

external

: read-blocks ( addr blk# #blks -- #actual )
  false to rd-write? rw-blocks
;

: write-blocks ( addr blk# #blks -- #actual )
  true to rd-write? rw-blocks
;

: open ( -- flag )
  vblk-configure 0= if false exit then
  0 0 " deblocker" $open-package dup 0= if
    drop false exit
  then
  to deblk-ih

  " disk-label" find-package if
    my-args rot interpose
  then
  true
;

: close ( -- )
  deblk-ih ?dup if
    close-package
    0 to deblk-ih
  then
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
  v-req-buf ?dup if
    v-req-iova d# 32 vblk-dma-map-out
    v-req-buf d# 32 do-dma-free
    0 to v-req-buf
    0 to v-req-iova
  then
  vq-alloc-mem ?dup if
    vq-ring-mem vq-ring-iova vq-ring-sz vring-align - vblk-dma-map-out
    vq-ring-sz do-dma-free
    0 to vq-alloc-mem
    0 to vq-ring-mem
    0 to vq-ring-iova
  then
;

: read ( addr len -- actual )
  deblk-ih ?dup if
    " read" rot $call-method
  else
    2drop -1
  then
;

: write ( addr len -- actual )
  deblk-ih ?dup if
    " write" rot $call-method
  else
    2drop -1
  then
;

: seek ( pos.lo pos.hi -- status )
  deblk-ih ?dup if
    " seek" rot $call-method
  else
    2drop -1
  then
;

: tell ( -- pos.lo pos.hi )
  deblk-ih ?dup if
    " tell" rot $call-method
  else
    0 0
  then
;

: load ( addr -- size )
  (load-dev)-xt ?dup if
    my-self swap execute
  else
    drop 0
  then
;

: selftest ( -- fail-code )
  vblk-configure 0= if 1 exit then
  v-cap-lo 0= v-cap-hi 0= and if 2 exit then
  v-blk-size alloc-mem dup 0= if drop 3 exit then
  false to rd-write?
  dup 0 1 vblk-transfer
  swap v-blk-size free-mem
  if 0 else 4 then
;

: quiesce ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
;

headerless

\ -------------------------------------------------------------------------
\ Device node initialization & alias registration
\ -------------------------------------------------------------------------

0 value vblk-gstate

: (get-vblk-gstate) ( -- addr )
  vblk-gstate
;

: vblk-ensure-gstate ( -- addr )
  " (vblk-gstate)" $find if
    execute
  else
    2drop
    1 cells alloc-mem dup 0 swap ! to vblk-gstate
    is-user-word-xt ?dup if
      " (vblk-gstate)" ['] (get-vblk-gstate) 3 pick execute
      drop
    then
    vblk-gstate
  then
;

0 value va-buf
0 value va-dlen
0 value va-num
0 value va-aph

: vblk-register-alias ( -- )
  cur-phandle ?dup 0= if exit then
  get-pkg-path-xt 0= find-dev-xt 0= or (property)-xt 0= or if drop exit then
  get-pkg-path-xt execute              ( path len )
  " /aliases" find-dev-xt execute 0= if 2drop exit then
  to va-aph
  vblk-ensure-gstate dup @ to va-num
  va-num 1+ swap !
  d# 20 alloc-mem to va-buf
  " virtio" va-buf swap move
  base @ >r decimal
  va-num <# u#s u#>
  r> base !
  d# 12 min to va-dlen
  va-buf 6 + va-dlen move
  2dup encode-string va-buf va-dlen 6 + va-aph (property)-xt execute
  " hd" va-aph get-package-property if
    2dup encode-string " hd" va-aph (property)-xt execute
  else
    2drop
  then
  " disk" va-aph get-package-property if
    2dup encode-string " disk" va-aph (property)-xt execute
  else
    2drop
  then
  2drop
  va-buf d# 20 free-mem
;

: virtio-blk-init ( -- )
  virtio-pci-probe 0= if exit then
  " name" has-prop? 0= if
    " disk" device-name
  then
  " block" device-type
  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then
  vblk-register-alias
;

virtio-blk-init

end0
