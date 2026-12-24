\ tag: VirtIO 1.0 PCI hardware RNG driver (virtio-rng)
\
\ Shared FCode driver for QEMU virtio-rng-pci devices (1af4:1005 transitional
\ and 1af4:1044 modern). Negotiates VIRTIO_F_VERSION_1, sets up requestq (VQ 0),
\ and provides IEEE 1275 read ( buf len -- actual ), random ( -- u32 ),
\ selftest, and quiesce methods.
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

h# 02 constant vring-desc-f-write
h# 01 constant vring-used-f-no-notify

d# 16   constant vrng-max-qsize
d# 4096 constant vring-align
d# 256  constant vrng-max-chunk
d# 5000 constant vrng-timeout-ms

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

0 value v-common-cfg
0 value v-notify-base
4 value v-notify-mult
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
0 value vq-used-idx
0 value vq-noff

0 value v-buf
0 value v-buf-iova

: vq-virt>iova ( virt -- iova )
  vq-ring-mem - vq-ring-iova +
;

: vq-notify ( -- )
  vq-noff v-notify-mult * v-notify-base +
  0 swap le-rw!
;

: vrng-read-props ( -- )
  " common-cfg" prop-addr? if to v-common-cfg then
  " notify-base" prop-addr? if to v-notify-base then
  " notify-mult" prop-int? if to v-notify-mult then
;

: vrng-setup-vq ( -- ok? )
  0 v-common-cfg vpci-q-select + le-rw!
  v-common-cfg vpci-q-size + le-rw@ dup 0= if drop false exit then
  dup vrng-max-qsize > if
    drop vrng-max-qsize dup v-common-cfg vpci-q-size + le-rw!
  then
  to vq-num
  v-common-cfg vpci-q-noff + le-rw@ to vq-noff

  vq-num d# 16 * 6 + vq-num 2* +
  vring-align 1- + vring-align 1- invert and
  dup 6 + vq-num 8 * +
  vring-align + to vq-ring-sz

  vq-ring-sz do-dma-alloc dup 0= if 2drop false exit then
  dup vring-align 1- + vring-align 1- invert and
  dup to vq-ring-mem
  vq-ring-sz vring-align - do-dma-map-in to vq-ring-iova
  to vq-alloc-mem

  vq-ring-mem to vq-desc
  vq-ring-mem vq-num d# 16 * + to vq-avail
  vq-ring-mem + to vq-used

  vq-ring-mem vq-ring-sz vring-align - 0 fill
  vring-used-f-no-notify vq-used buf-le-w!
  0 to vq-used-idx

  vq-desc  vq-virt>iova cell-split v-common-cfg vpci-q-deschi + le-rl!  v-common-cfg vpci-q-desclo + le-rl!
  vq-avail vq-virt>iova cell-split v-common-cfg vpci-q-availhi + le-rl! v-common-cfg vpci-q-availlo + le-rl!
  vq-used  vq-virt>iova cell-split v-common-cfg vpci-q-usedhi + le-rl!  v-common-cfg vpci-q-usedlo + le-rl!
  1 v-common-cfg vpci-q-enable + le-rw!
  true
;

: vrng-configure ( -- ok? )
  v-configured? if true exit then
  vrng-read-props
  v-common-cfg 0= v-notify-base 0= or if false exit then

  0 v-common-cfg vpci-status + rb!
  vstat-ack vstat-driver or v-common-cfg vpci-status + rb!

  \ Negotiate VIRTIO_F_VERSION_1 (bit 32) and optional IOMMU_PLATFORM (bit 33)
  0 v-common-cfg vpci-dfselect + le-rl!
  0 v-common-cfg vpci-gfselect + le-rl!
  0 v-common-cfg vpci-gf + le-rl!

  1 v-common-cfg vpci-dfselect + le-rl!
  1 v-common-cfg vpci-gfselect + le-rl!
  v-common-cfg vpci-df + le-rl@ 3 and
  dup 2 and 0<> to v-iommu?
  v-common-cfg vpci-gf + le-rl!

  vstat-ack vstat-driver or vstat-features-ok or v-common-cfg vpci-status + rb!

  vrng-setup-vq 0= if
    vstat-failed v-common-cfg vpci-status + rb!
    false exit
  then

  vrng-max-chunk do-dma-alloc dup 0= if drop false exit then
  dup to v-buf
  vrng-max-chunk do-dma-map-in to v-buf-iova

  vstat-ack vstat-driver or vstat-features-ok or vstat-driver-ok or
  v-common-cfg vpci-status + rb!
  true to v-configured?
  true
;

: vrng-fetch-chunk ( req-len -- got )
  vrng-max-chunk min dup 0<= if drop 0 exit then
  \ Descriptor 0: device-writable entropy buffer
  v-buf-iova cell-split vq-desc buf-le-x!
  dup vq-desc 8 + buf-le-l!
  vring-desc-f-write vq-desc d# 12 + buf-le-w!
  0 vq-desc d# 14 + buf-le-w!

  \ Publish descriptor 0 into avail ring
  vq-avail 2 + buf-le-w@               ( req-len avail-idx )
  dup vq-num mod 2* vq-avail 4 + + 0 swap buf-le-w!
  1+ h# ffff and vq-avail 2 + buf-le-w!
  vq-ring-mem vq-ring-iova vq-ring-sz vring-align - do-dma-sync
  vq-notify

  \ Poll used ring until device completes
  get-msecs vrng-timeout-ms +          ( req-len deadline )
  begin
    vq-ring-mem vq-ring-iova vq-ring-sz vring-align - do-dma-sync
    vq-used 2 + buf-le-w@ vq-used-idx <> if
      drop
      vq-used-idx vq-num mod 8 * vq-used 4 + + 4 + buf-le-l@
      min                              ( got )
      vq-used-idx 1+ h# ffff and to vq-used-idx
      v-buf v-buf-iova over do-dma-sync
      exit
    then
    get-msecs over - 0>=
  until
  2drop 0
;

external

: open ( -- flag )
  vrng-configure
;

: close ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
  v-buf ?dup if
    v-buf-iova vrng-max-chunk do-dma-map-out
    v-buf vrng-max-chunk do-dma-free
    0 to v-buf 0 to v-buf-iova
  then
  vq-alloc-mem ?dup if
    vq-ring-mem vq-ring-iova vq-ring-sz vring-align - do-dma-map-out
    vq-ring-sz do-dma-free
    0 to vq-alloc-mem 0 to vq-ring-mem 0 to vq-ring-iova
  then
;

0 value rd-dst
0 value rd-rem
0 value rd-got

: read ( addr len -- actual )
  v-configured? 0= if 2drop -1 exit then
  to rd-rem to rd-dst
  0 to rd-got
  begin rd-rem 0> while
    rd-rem vrng-fetch-chunk dup 0<= if drop rd-got exit then
    v-buf rd-dst 2 pick move
    dup rd-dst + to rd-dst
    dup rd-got + to rd-got
    rd-rem swap - to rd-rem
  repeat
  rd-got
;

4 buffer: rng-u32-buf

: random ( -- u32 )
  vrng-configure 0= if 0 exit then
  rng-u32-buf 4 read 4 = if
    rng-u32-buf buf-le-l@
  else
    0
  then
;

: selftest ( -- fail-code )
  vrng-configure 0= if 1 exit then
  rng-u32-buf 4 read 4 = if 0 else 2 then
;

: quiesce ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
;

headerless

0 value va-aph

: vrng-register-alias ( -- )
  cur-phandle ?dup 0= if exit then
  get-pkg-path-xt 0= find-dev-xt 0= or (property)-xt 0= or if drop exit then
  get-pkg-path-xt execute
  " /aliases" find-dev-xt execute 0= if 2drop exit then
  to va-aph
  " rng" va-aph get-package-property if
    encode-string " rng" va-aph (property)-xt execute
  else
    2drop 2drop
  then
;

: virtio-rng-init ( -- )
  " name" has-prop? 0= if " virtio-rng" device-name then
  " rng" device-type
  vrng-read-props
  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then
  vrng-register-alias
;

virtio-rng-init

end0
