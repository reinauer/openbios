\ tag: VirtIO 1.0 PCI network device driver (virtio-net)
\
\ Shared FCode driver for QEMU virtio-net-pci devices (1af4:1000 transitional
\ and 1af4:1041 modern). Reads the hardware MAC address into local-mac-address,
\ sets up RX (VQ 0) and TX (VQ 1) split virtqueues with 12-byte virtio_net_hdr_v1,
\ and exposes IEEE 1275 network device methods (open, close, read, write,
\ mac-address, load, selftest, quiesce).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ VirtIO 1.0 common_cfg register offsets
h# 00 constant vpci-dfselect
h# 04 constant vpci-df
h# 08 constant vpci-gfselect
h# 0c constant vpci-gf
h# 14 constant vpci-status
h# 16 constant vpci-q-select
h# 18 constant vpci-q-size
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

h# 20 constant vnet-f-mac
h# 02 constant vring-desc-f-write
h# 01 constant vring-used-f-no-notify

d# 12   constant vnet-hdr-len          \ struct virtio_net_hdr_v1
d# 1536 constant vnet-buf-sz           \ 12B hdr + 1524B max frame
d# 16   constant vnet-rx-cnt           \ pre-posted RX buffers
d# 16   constant vnet-max-qsize
d# 4096 constant vring-align
d# 3000 constant vnet-tx-timeout-ms

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" find-dev"         (find-xt) value find-dev-xt
" active-package"   (find-xt) value active-pkg-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" QUIESCE-add"      (find-xt) value quiesce-add-xt

: host-bigendian? ( -- flag )
  2 alloc-mem 1 over rw! dup rb@ 0= swap 2 free-mem
;
host-bigendian? constant cpu-be?

: u32-mask ( -- mask )
  h# ffff h# ffff wljoin
;

: cell-split ( x -- lo32 hi32 )
  dup u32-mask and swap d# 16 rshift d# 16 rshift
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

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-w! ( u16 addr -- )
  swap wbsplit 2 pick 1+ c! swap c!
;

: buf-le-l@ ( addr -- u32 )
  dup buf-le-w@ swap 2+ buf-le-w@ wljoin
;

: buf-le-l! ( u32 addr -- )
  swap lbsplit 4 pick 3 + c! 3 pick 2 + c! 2 pick 1+ c! swap c!
;

: buf-le-x! ( lo32 hi32 addr -- )
  dup >r 4 + buf-le-l! r> buf-le-l!
;

: cur-phandle ( -- ph | 0 )
  my-self ?dup if ihandle>phandle exit then
  active-pkg-xt ?dup if execute else 0 then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false exit then
  dup 4 >= if decode-int nip nip true else 2drop false then
;

0 value pa-hi

: prop-addr? ( str len -- addr true | false )
  2dup prop-int? 0= if 2drop false exit then
  to pa-hi
  cur-phandle get-package-property if pa-hi true exit then
  8 = if
    4 + 4 decode-int nip nip
    h# ffffffff 1 cells 8 = if d# 32 lshift d# 32 rshift then and
    pa-hi d# 16 lshift d# 16 lshift or
  else
    drop pa-hi
  then
  true
;

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

: do-dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if my-parent call-package else alloc-mem then
;

: do-dma-free ( virt size -- )
  " dma-free" parent-method? if my-parent call-package else free-mem then
;

: do-dma-map-in ( virt size -- devaddr )
  " dma-map-in" parent-method? if >r 0 r> my-parent call-package else drop then
;

: do-dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if my-parent call-package else 3drop then
;

: do-dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if my-parent call-package else 3drop then
;

\ -------------------------------------------------------------------------
\ Device & dual-virtqueue state (VQ 0 = RX, VQ 1 = TX)
\ -------------------------------------------------------------------------

fload virtio-pci.fs
false value v-configured?
6 buffer: v-mac

\ RX queue (VQ 0)
0 value rx-num
0 value rx-desc
0 value rx-avail
0 value rx-used
0 value rx-ring-mem
0 value rx-alloc-mem
0 value rx-ring-sz
0 value rx-ring-iova
0 value rx-used-idx
0 value rx-noff
0 value rx-pool
0 value rx-pool-iova
0 value rx-posted

\ TX queue (VQ 1)
0 value tx-num
0 value tx-desc
0 value tx-avail
0 value tx-used
0 value tx-ring-mem
0 value tx-alloc-mem
0 value tx-ring-sz
0 value tx-ring-iova
0 value tx-used-idx
0 value tx-noff
0 value tx-buf
0 value tx-buf-iova

: vnet-read-props ( -- )
  virtio-pci-probe drop
;

: vnet-read-mac ( -- )
  v-device-cfg 0= if exit then
  6 0 do
    v-device-cfg i + rb@ v-mac i + c!
  loop
;

: vnet-notify-q ( q-idx noff -- )
  v-notify-mult * v-notify-base + le-rw!
;

\ Generic single-queue allocator helper
0 value sq-num
0 value sq-ring-sz
0 value sq-alloc
0 value sq-mem
0 value sq-iova
0 value sq-uoff
0 value sq-noff

: setup-one-vq ( q-idx -- ok? )
  dup v-common-cfg vpci-q-select + le-rw!
  v-common-cfg vpci-q-size + le-rw@ dup 0= if 2drop false exit then
  dup vnet-max-qsize > if
    drop vnet-max-qsize dup v-common-cfg vpci-q-size + le-rw!
  then
  to sq-num
  v-common-cfg vpci-q-noff + le-rw@ to sq-noff

  sq-num d# 16 * 6 + sq-num 2* +
  vring-align 1- + vring-align 1- invert and to sq-uoff
  sq-uoff 6 + sq-num 8 * + vring-align + to sq-ring-sz

  sq-ring-sz do-dma-alloc dup 0= if 2drop false exit then
  dup vring-align 1- + vring-align 1- invert and
  dup to sq-mem
  sq-ring-sz vring-align - do-dma-map-in to sq-iova
  to sq-alloc

  sq-mem sq-ring-sz vring-align - 0 fill
  vring-used-f-no-notify sq-mem sq-uoff + buf-le-w!

  sq-iova cell-split
  v-common-cfg vpci-q-deschi + le-rl! v-common-cfg vpci-q-desclo + le-rl!

  sq-iova sq-num d# 16 * + cell-split
  v-common-cfg vpci-q-availhi + le-rl! v-common-cfg vpci-q-availlo + le-rl!

  sq-iova sq-uoff + cell-split
  v-common-cfg vpci-q-usedhi + le-rl! v-common-cfg vpci-q-usedlo + le-rl!

  1 v-common-cfg vpci-q-enable + le-rw!
  drop true
;

: rx-post-slot ( slot -- )
  dup vnet-buf-sz * rx-pool-iova +     ( slot iova )
  over d# 16 * rx-desc + >r            ( slot iova  R: desc )
  cell-split r@ buf-le-x!
  vnet-buf-sz r@ 8 + buf-le-l!
  vring-desc-f-write r@ d# 12 + buf-le-w!
  0 r> d# 14 + buf-le-w!

  rx-avail 2 + le-rw@                  ( slot avail-idx )
  dup rx-num mod 2* rx-avail 4 + +     ( slot avail-idx aent )
  rot swap buf-le-w!
  \ The device may look at any time, so the index has to come last,
  \ and with a single store
  rx-ring-mem rx-ring-iova rx-ring-sz vring-align - do-dma-sync
  1+ h# ffff and rx-avail 2 + le-rw!
;

: vnet-free-all ( -- )
  rx-pool ?dup if
    rx-pool-iova vnet-rx-cnt vnet-buf-sz * do-dma-map-out
    rx-pool vnet-rx-cnt vnet-buf-sz * do-dma-free
    0 to rx-pool 0 to rx-pool-iova
  then
  tx-buf ?dup if
    tx-buf-iova vnet-buf-sz do-dma-map-out
    tx-buf vnet-buf-sz do-dma-free
    0 to tx-buf 0 to tx-buf-iova
  then
  rx-alloc-mem ?dup if
    rx-ring-mem rx-ring-iova rx-ring-sz vring-align - do-dma-map-out
    rx-ring-sz do-dma-free
    0 to rx-alloc-mem 0 to rx-ring-mem 0 to rx-ring-iova
  then
  tx-alloc-mem ?dup if
    tx-ring-mem tx-ring-iova tx-ring-sz vring-align - do-dma-map-out
    tx-ring-sz do-dma-free
    0 to tx-alloc-mem 0 to tx-ring-mem 0 to tx-ring-iova
  then
;

: vnet-configure ( -- ok? )
  v-configured? if true exit then
  vnet-read-props
  v-common-cfg 0= v-notify-base 0= or if false exit then

  0 v-common-cfg vpci-status + rb!
  vstat-ack vstat-driver or v-common-cfg vpci-status + rb!

  \ Feature word 0: request VIRTIO_NET_F_MAC only (keeps 12B virtio_net_hdr_v1)
  0 v-common-cfg vpci-dfselect + le-rl!
  0 v-common-cfg vpci-gfselect + le-rl!
  v-common-cfg vpci-df + le-rl@ vnet-f-mac and
  v-common-cfg vpci-gf + le-rl!

  \ Feature word 1: VIRTIO_F_VERSION_1 (bit 32) + optional IOMMU_PLATFORM (bit 33)
  1 v-common-cfg vpci-dfselect + le-rl!
  1 v-common-cfg vpci-gfselect + le-rl!
  v-common-cfg vpci-df + le-rl@ 3 and
  v-common-cfg vpci-gf + le-rl!

  vstat-ack vstat-driver or vstat-features-ok or v-common-cfg vpci-status + rb!

  \ VQ 0: RX
  0 setup-one-vq 0= if vstat-failed v-common-cfg vpci-status + rb! false exit then
  sq-num to rx-num sq-alloc to rx-alloc-mem sq-mem to rx-ring-mem
  sq-ring-sz to rx-ring-sz sq-iova to rx-ring-iova sq-noff to rx-noff
  sq-mem to rx-desc sq-mem sq-num d# 16 * + to rx-avail sq-mem sq-uoff + to rx-used
  0 to rx-used-idx

  \ VQ 1: TX
  1 setup-one-vq 0= if vnet-free-all vstat-failed v-common-cfg vpci-status + rb! false exit then
  sq-num to tx-num sq-alloc to tx-alloc-mem sq-mem to tx-ring-mem
  sq-ring-sz to tx-ring-sz sq-iova to tx-ring-iova sq-noff to tx-noff
  sq-mem to tx-desc sq-mem sq-num d# 16 * + to tx-avail sq-mem sq-uoff + to tx-used
  0 to tx-used-idx

  \ Allocate RX buffer pool and single TX buffer
  vnet-rx-cnt vnet-buf-sz * do-dma-alloc dup 0= if
    drop vnet-free-all false exit
  then
  dup to rx-pool
  vnet-rx-cnt vnet-buf-sz * do-dma-map-in to rx-pool-iova

  vnet-buf-sz do-dma-alloc dup 0= if
    drop vnet-free-all false exit
  then
  dup to tx-buf
  vnet-buf-sz do-dma-map-in to tx-buf-iova

  \ Set DRIVER_OK and pre-post RX buffers
  vstat-ack vstat-driver or vstat-features-ok or vstat-driver-ok or
  v-common-cfg vpci-status + rb!

  rx-num vnet-rx-cnt min to rx-posted
  rx-posted 0 ?do i rx-post-slot loop
  rx-ring-mem rx-ring-iova rx-ring-sz vring-align - do-dma-sync
  0 rx-noff vnet-notify-q

  vnet-read-mac
  true to v-configured?
  true
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 network device methods
\ -------------------------------------------------------------------------

external

overload
: mac-address ( -- addr len )
  v-mac 6
;

: open ( -- flag )
  vnet-configure 0= if false exit then
  my-args nip 0> if
    " obp-tftp" find-package if
      my-args rot interpose
    then
  then
  true
;

: close ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
  vnet-free-all
;

0 value rx-slot
0 value rx-got

\ Non-blocking IEEE 1275 network read: returns -2 if no packet is available
: read ( addr len -- actual )
  v-configured? 0= if 2drop -1 exit then
  rx-ring-mem rx-ring-iova rx-ring-sz vring-align - do-dma-sync
  rx-used 2 + le-rw@ rx-used-idx = if
    2drop -2 exit
  then

  rx-used-idx rx-num mod 8 * rx-used 4 + +
  dup buf-le-l@ to rx-slot
  4 + buf-le-l@ to rx-got
  rx-used-idx 1+ h# ffff and to rx-used-idx

  rx-pool rx-slot vnet-buf-sz * +
  rx-pool-iova rx-slot vnet-buf-sz * +
  vnet-buf-sz do-dma-sync

  rx-got vnet-hdr-len > if
    rx-got vnet-hdr-len - min          ( addr copy-len )
    rx-pool rx-slot vnet-buf-sz * + vnet-hdr-len +
    2 pick 2 pick move                 ( addr copy-len )
    nip
  else
    2drop 0
  then

  \ Recycle RX slot back to the device
  rx-slot rx-post-slot
  rx-ring-mem rx-ring-iova rx-ring-sz vring-align - do-dma-sync
  0 rx-noff vnet-notify-q
;

\ Blocking Ethernet frame transmit
: write ( addr len -- actual )
  v-configured? 0= if 2drop -1 exit then
  dup 0<= if 2drop 0 exit then
  vnet-buf-sz vnet-hdr-len - min       ( addr len )
  tx-buf vnet-hdr-len 0 fill
  over tx-buf vnet-hdr-len + 2 pick move
  nip                                  ( len )

  tx-buf tx-buf-iova 2 pick vnet-hdr-len + do-dma-sync

  \ Descriptor 0: [12B zeroed virtio_net_hdr_v1 | Ethernet frame]
  tx-buf-iova cell-split tx-desc buf-le-x!
  dup vnet-hdr-len + tx-desc 8 + buf-le-l!
  0 tx-desc d# 12 + buf-le-w!
  0 tx-desc d# 14 + buf-le-w!

  tx-avail 2 + le-rw@
  dup tx-num mod 2* tx-avail 4 + + 0 swap buf-le-w!
  \ The device may look at any time, so the index has to come last,
  \ and with a single store
  tx-ring-mem tx-ring-iova tx-ring-sz vring-align - do-dma-sync
  1+ h# ffff and tx-avail 2 + le-rw!
  tx-ring-mem tx-ring-iova tx-ring-sz vring-align - do-dma-sync
  1 tx-noff vnet-notify-q

  get-msecs vnet-tx-timeout-ms +       ( len deadline )
  begin
    tx-ring-mem tx-ring-iova tx-ring-sz vring-align - do-dma-sync
    tx-used 2 + le-rw@ tx-used-idx <> if
      drop
      tx-used-idx 1+ h# ffff and to tx-used-idx
      exit
    then
    get-msecs over - 0>=
  until
  2drop -1
;

: load ( addr -- size )
  my-args " obp-tftp" find-package if
    open-package ?dup if
      >r " load" r@ ['] $call-method catch
      r> close-package throw
      exit
    then
  else
    2drop
  then
  drop 0
;

: selftest ( -- fail-code )
  vnet-configure 0= if 1 exit then
  0
;

: quiesce ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
;

headerless

0 value va-aph

: vnet-register-alias ( -- )
  cur-phandle ?dup 0= if exit then
  get-pkg-path-xt 0= find-dev-xt 0= or (property)-xt 0= or if drop exit then
  get-pkg-path-xt execute
  " /aliases" find-dev-xt execute 0= if 2drop exit then
  to va-aph
  " net" va-aph get-package-property if
    encode-string " net" va-aph (property)-xt execute
  else
    2drop 2drop
  then
;

: virtio-net-init ( -- )
  virtio-pci-probe 0= if exit then
  " virtio-net" device-name
  " network" device-type
  v-device-cfg 0<> if
    vnet-read-mac
    v-mac 6 encode-bytes " local-mac-address" property
  then
  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then
  vnet-register-alias
;

virtio-net-init

end0
