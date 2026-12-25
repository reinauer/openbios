\ tag: VirtIO 1.0 PCI 2D GPU framebuffer driver (virtio-gpu)
\
\ Shared FCode display driver for QEMU virtio-gpu-pci and virtio-vga devices
\ (1af4:1050). Negotiates VIRTIO_F_VERSION_1, queries host display geometry via
\ GET_DISPLAY_INFO, allocates a 32-bpp linear framebuffer backed by a 2D host
\ resource (RESOURCE_CREATE_2D / RESOURCE_ATTACH_BACKING / SET_SCANOUT), and
\ flushes dirty rectangles via TRANSFER_TO_HOST_2D + RESOURCE_FLUSH.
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

h# 01 constant vring-desc-f-next
h# 02 constant vring-desc-f-write
h# 01 constant vring-used-f-no-notify

\ VirtIO GPU 2D command opcodes
h# 0100 constant vgpu-cmd-get-display-info
h# 0101 constant vgpu-cmd-res-create-2d
h# 0103 constant vgpu-cmd-set-scanout
h# 0104 constant vgpu-cmd-res-flush
h# 0105 constant vgpu-cmd-xfer-to-host-2d
h# 0106 constant vgpu-cmd-res-attach-backing

h# 1100 constant vgpu-resp-ok-nodata
h# 1101 constant vgpu-resp-ok-disp-info

d# 16   constant vgpu-max-qsize
d# 4096 constant vring-align
d# 512  constant vgpu-cmd-buf-sz
d# 5000 constant vgpu-timeout-ms
d# 800  constant vgpu-def-w
d# 600  constant vgpu-def-h
d# 1280 constant vgpu-max-w
d# 1024 constant vgpu-max-h

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

: (set-val) ( val str len -- )
  $find if
    " (to)" (find-xt) ?dup if execute else 2drop then
  else
    2drop drop
  then
;

" active-package"    (find-xt) value active-pkg-xt
" QUIESCE-add"       (find-xt) value quiesce-add-xt
" setup-video"       (find-xt) value setup-video-xt
" fb8-draw-rectangle" (find-xt) value fb8-draw-rect-xt
" fb8-fillrect"      (find-xt) value fb8-fillrect-def
" fb8-blitmask"      (find-xt) value fb8-blitmask-def
" fb8-invertrect"    (find-xt) value fb8-invertrect-def
" delete-lines"      (find-xt) value del-lines-def
" insert-lines"      (find-xt) value ins-lines-def
" line-bytes"        (find-xt) value line-bytes-xt
" depth-bytes"       (find-xt) value depth-bytes-xt
" (fb8-fillrect)"    (find-xt) value orig-fillrect-xt
" (fb8-blitmask)"    (find-xt) value orig-blitmask-xt
" (fb8-invertrect)"  (find-xt) value orig-invertrect-xt
" fb8-delete-lines"  (find-xt) value orig-del-lines-xt
" fb8-insert-lines"  (find-xt) value orig-ins-lines-xt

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
\ VirtIO GPU controller & framebuffer state
\ -------------------------------------------------------------------------

fload virtio-pci.fs
false value v-configured?

\ Control queue (VQ 0)
0 value cq-num
0 value cq-desc
0 value cq-avail
0 value cq-used
0 value cq-ring-mem
0 value cq-alloc-mem
0 value cq-ring-sz
0 value cq-ring-iova
0 value cq-used-idx
0 value cq-noff

\ DMA command/response buffer: [0..63] request, [64..511] response
0 value v-cmd-buf
0 value v-cmd-iova

\ Linear 32-bpp framebuffer in DMA memory
0 value vgpu-fb
0 value vgpu-fb-iova
0 value vgpu-fb-sz
0 value vgpu-w
0 value vgpu-h
0 value vgpu-stride
0 value vgpu-open-cnt

: vgpu-read-props ( -- )
  virtio-pci-probe drop
;

: cq-notify ( -- )
  cq-noff v-notify-mult * v-notify-base +
  0 swap le-rw!
;

: vgpu-setup-cq ( -- ok? )
  0 v-common-cfg vpci-q-select + le-rw!
  v-common-cfg vpci-q-size + le-rw@ dup 0= if drop false exit then
  dup vgpu-max-qsize > if
    drop vgpu-max-qsize dup v-common-cfg vpci-q-size + le-rw!
  then
  to cq-num
  v-common-cfg vpci-q-noff + le-rw@ to cq-noff

  cq-num d# 16 * 6 + cq-num 2* +
  vring-align 1- + vring-align 1- invert and   ( uoff )
  dup 6 + cq-num 8 * + vring-align + to cq-ring-sz

  cq-ring-sz do-dma-alloc dup 0= if 2drop false exit then
  dup vring-align 1- + vring-align 1- invert and
  dup to cq-ring-mem
  cq-ring-sz vring-align - do-dma-map-in to cq-ring-iova
  to cq-alloc-mem                              ( uoff )

  cq-ring-mem to cq-desc
  cq-ring-mem cq-num d# 16 * + to cq-avail
  cq-ring-mem + to cq-used

  cq-ring-mem cq-ring-sz vring-align - 0 fill
  vring-used-f-no-notify cq-used buf-le-w!
  0 to cq-used-idx

  cq-ring-iova cell-split
  v-common-cfg vpci-q-deschi + le-rl! v-common-cfg vpci-q-desclo + le-rl!

  cq-ring-iova cq-num d# 16 * + cell-split
  v-common-cfg vpci-q-availhi + le-rl! v-common-cfg vpci-q-availlo + le-rl!

  cq-ring-iova cq-used cq-ring-mem - + cell-split
  v-common-cfg vpci-q-usedhi + le-rl! v-common-cfg vpci-q-usedlo + le-rl!

  1 v-common-cfg vpci-q-enable + le-rw!
  true
;

\ Submit GPU control command in v-cmd-buf[0..req-len-1], receive resp-len bytes
\ into v-cmd-buf[64..], and return response header type (or 0 on timeout).
: vgpu-send-cmd ( req-len resp-len -- resp-type )
  v-cmd-buf v-cmd-iova vgpu-cmd-buf-sz do-dma-sync

  \ Desc 0: request (device-readable, NEXT -> 1)
  v-cmd-iova cell-split cq-desc buf-le-x!
  swap cq-desc 8 + buf-le-l!           ( resp-len )
  vring-desc-f-next cq-desc d# 12 + buf-le-w!
  1 cq-desc d# 14 + buf-le-w!

  \ Desc 1: response (device-writable)
  v-cmd-iova d# 64 + cell-split cq-desc d# 16 + buf-le-x!
  cq-desc d# 16 + 8 + buf-le-l!
  vring-desc-f-write cq-desc d# 16 + d# 12 + buf-le-w!
  0 cq-desc d# 16 + d# 14 + buf-le-w!

  cq-avail 2 + le-rw@
  dup cq-num mod 2* cq-avail 4 + + 0 swap buf-le-w!
  \ The device may look at any time, so the index has to come last,
  \ and with a single store
  cq-ring-mem cq-ring-iova cq-ring-sz vring-align - do-dma-sync
  1+ h# ffff and cq-avail 2 + le-rw!
  cq-ring-mem cq-ring-iova cq-ring-sz vring-align - do-dma-sync
  cq-notify

  get-msecs vgpu-timeout-ms +
  begin
    cq-ring-mem cq-ring-iova cq-ring-sz vring-align - do-dma-sync
    cq-used 2 + le-rw@ cq-used-idx <> if
      drop
      cq-used-idx 1+ h# ffff and to cq-used-idx
      v-cmd-buf v-cmd-iova vgpu-cmd-buf-sz do-dma-sync
      v-cmd-buf d# 64 + buf-le-l@
      exit
    then
    get-msecs over - 0>=
  until
  drop 0
;

: vgpu-zero-req ( type -- )
  v-cmd-buf d# 64 0 fill
  v-cmd-buf buf-le-l!
;

\ Flush dirty rectangle (x y w h) from guest framebuffer to host scanout 0
0 value fl-x
0 value fl-y
0 value fl-w
0 value fl-h

: vgpu-flush-rect ( x y w h -- )
  v-configured? 0= if 2drop 2drop exit then
  to fl-h to fl-w to fl-y to fl-x
  fl-x 0< if fl-w fl-x + to fl-w 0 to fl-x then
  fl-y 0< if fl-h fl-y + to fl-h 0 to fl-y then
  fl-w 0<= fl-h 0<= or if exit then
  fl-x vgpu-w >= fl-y vgpu-h >= or if exit then
  fl-w vgpu-w fl-x - min to fl-w
  fl-h vgpu-h fl-y - min to fl-h
  fl-w 0<= fl-h 0<= or if exit then

  \ Sync framebuffer DMA memory before host transfer
  vgpu-fb fl-y vgpu-stride * +
  vgpu-fb-iova fl-y vgpu-stride * +
  fl-h vgpu-stride * do-dma-sync

  \ 1. VIRTIO_GPU_CMD_TRANSFER_TO_HOST_2D (56B req, 24B resp)
  vgpu-cmd-xfer-to-host-2d vgpu-zero-req
  fl-x v-cmd-buf d# 24 + buf-le-l!
  fl-y v-cmd-buf d# 28 + buf-le-l!
  fl-w v-cmd-buf d# 32 + buf-le-l!
  fl-h v-cmd-buf d# 36 + buf-le-l!
  fl-y vgpu-stride * fl-x 4 * + cell-split v-cmd-buf d# 40 + buf-le-x!
  1 v-cmd-buf d# 48 + buf-le-l!        \ resource_id = 1
  d# 56 d# 24 vgpu-send-cmd drop

  \ 2. VIRTIO_GPU_CMD_RESOURCE_FLUSH (48B req, 24B resp)
  vgpu-cmd-res-flush vgpu-zero-req
  fl-x v-cmd-buf d# 24 + buf-le-l!
  fl-y v-cmd-buf d# 28 + buf-le-l!
  fl-w v-cmd-buf d# 32 + buf-le-l!
  fl-h v-cmd-buf d# 36 + buf-le-l!
  1 v-cmd-buf d# 40 + buf-le-l!        \ resource_id = 1
  d# 48 d# 24 vgpu-send-cmd drop
;

: vgpu-flush-full ( -- )
  0 0 vgpu-w vgpu-h vgpu-flush-rect
;

\ Wrappers around OpenBIOS framebuffer blitters so every console write,
\ logo, cursor blink, and boot-menu draw updates the host display immediately.
0 value wr-x
0 value wr-y
0 value wr-w
0 value wr-h

: (vgpu-fillrect) ( col x y w h -- )
  to wr-h to wr-w to wr-y to wr-x
  wr-x wr-y wr-w wr-h orig-fillrect-xt execute
  wr-x wr-y wr-w wr-h vgpu-flush-rect
;

: (vgpu-invertrect) ( x y w h fg bg -- )
  >r >r
  to wr-h to wr-w to wr-y to wr-x
  wr-x wr-y wr-w wr-h r> r> orig-invertrect-xt execute
  wr-x wr-y wr-w wr-h vgpu-flush-rect
;

: (vgpu-blitmask) ( fbaddr maskaddr w h fg bg -- )
  5 pick frame-buffer-adr - dup 0>= if
    line-bytes-xt execute /mod         ( ... xbytes y )
    to wr-y
    depth-bytes-xt execute / to wr-x
    3 pick to wr-w
    2 pick to wr-h
    orig-blitmask-xt execute
    wr-x wr-y wr-w wr-h vgpu-flush-rect
  else
    drop orig-blitmask-xt execute
  then
;

: (vgpu-delete-lines) ( n -- )
  orig-del-lines-xt execute
  vgpu-flush-full
;

: (vgpu-insert-lines) ( n -- )
  orig-ins-lines-xt execute
  vgpu-flush-full
;

: vgpu-configure ( -- ok? )
  v-configured? if true exit then
  vgpu-read-props
  v-common-cfg 0= v-notify-base 0= or if false exit then

  0 v-common-cfg vpci-status + rb!
  vstat-ack vstat-driver or v-common-cfg vpci-status + rb!

  0 v-common-cfg vpci-dfselect + le-rl!
  0 v-common-cfg vpci-gfselect + le-rl!
  0 v-common-cfg vpci-gf + le-rl!

  1 v-common-cfg vpci-dfselect + le-rl!
  1 v-common-cfg vpci-gfselect + le-rl!
  v-common-cfg vpci-df + le-rl@ 3 and
  v-common-cfg vpci-gf + le-rl!

  vstat-ack vstat-driver or vstat-features-ok or v-common-cfg vpci-status + rb!

  vgpu-setup-cq 0= if
    vstat-failed v-common-cfg vpci-status + rb!
    false exit
  then

  vgpu-cmd-buf-sz do-dma-alloc dup 0= if drop false exit then
  dup to v-cmd-buf
  vgpu-cmd-buf-sz do-dma-map-in to v-cmd-iova

  vstat-ack vstat-driver or vstat-features-ok or vstat-driver-ok or
  v-common-cfg vpci-status + rb!

  \ Query host preferred display mode via GET_DISPLAY_INFO
  vgpu-def-w to vgpu-w
  vgpu-def-h to vgpu-h
  vgpu-cmd-get-display-info vgpu-zero-req
  d# 24 d# 408 vgpu-send-cmd vgpu-resp-ok-disp-info = if
    \ pmodes[0]: resp+24+16 = enabled, resp+24+8 = width, resp+24+12 = height
    v-cmd-buf d# 64 + d# 24 + d# 16 + buf-le-l@ 0<> if
      v-cmd-buf d# 64 + d# 24 + d# 8 + buf-le-l@
      v-cmd-buf d# 64 + d# 24 + d# 12 + buf-le-l@
      over 0> over 0> and if
        vgpu-max-h min to vgpu-h
        vgpu-max-w min to vgpu-w
      else
        2drop
      then
    then
  then

  vgpu-w 4 * to vgpu-stride
  vgpu-stride vgpu-h * to vgpu-fb-sz
  vgpu-fb-sz do-dma-alloc dup 0= if drop false exit then
  dup to vgpu-fb
  vgpu-fb-sz do-dma-map-in to vgpu-fb-iova
  vgpu-fb vgpu-fb-sz h# ff fill

  \ RESOURCE_CREATE_2D: resource_id=1, format=B8G8R8X8 (LE) or X8R8G8B8 (BE)
  vgpu-cmd-res-create-2d vgpu-zero-req
  1 v-cmd-buf d# 24 + buf-le-l!
  cpu-be? if 4 else 2 then v-cmd-buf d# 28 + buf-le-l!
  vgpu-w v-cmd-buf d# 32 + buf-le-l!
  vgpu-h v-cmd-buf d# 36 + buf-le-l!
  d# 40 d# 24 vgpu-send-cmd vgpu-resp-ok-nodata <> if false exit then

  \ RESOURCE_ATTACH_BACKING: attach our contiguous DMA framebuffer
  vgpu-cmd-res-attach-backing vgpu-zero-req
  1 v-cmd-buf d# 24 + buf-le-l!        \ resource_id = 1
  1 v-cmd-buf d# 28 + buf-le-l!        \ nr_entries = 1
  vgpu-fb-iova cell-split v-cmd-buf d# 32 + buf-le-x!
  vgpu-fb-sz v-cmd-buf d# 40 + buf-le-l!
  0 v-cmd-buf d# 44 + buf-le-l!
  d# 48 d# 24 vgpu-send-cmd vgpu-resp-ok-nodata <> if false exit then

  \ SET_SCANOUT: bind resource 1 to scanout 0
  vgpu-cmd-set-scanout vgpu-zero-req
  0 v-cmd-buf d# 24 + buf-le-l!
  0 v-cmd-buf d# 28 + buf-le-l!
  vgpu-w v-cmd-buf d# 32 + buf-le-l!
  vgpu-h v-cmd-buf d# 36 + buf-le-l!
  0 v-cmd-buf d# 40 + buf-le-l!        \ scanout_id = 0
  1 v-cmd-buf d# 44 + buf-le-l!        \ resource_id = 1
  d# 48 d# 24 vgpu-send-cmd vgpu-resp-ok-nodata <> if false exit then

  true to v-configured?
  vgpu-flush-full
  true
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 Display Device Methods
\ -------------------------------------------------------------------------

external

: color! ( r g b index -- )
  2drop 2drop
;

: dimensions ( -- width height )
  vgpu-w vgpu-h
;

: flush-rect ( x y w h -- )
  vgpu-flush-rect
;

: vgpu-draw-rect ( addr x y w h -- )
  to wr-h to wr-w to wr-y to wr-x
  wr-x wr-y wr-w wr-h fb8-draw-rect-xt execute
  wr-x wr-y wr-w wr-h vgpu-flush-rect
;

: selftest ( -- fail-code )
  vgpu-fb 0= if 1 exit then
  vgpu-fb rl@ >r
  h# 12345678 vgpu-fb rl!
  vgpu-fb rl@
  r> vgpu-fb rl!
  h# 12345678 = if 0 else 2 then
;

: quiesce ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
;

headerless

: vgpu-driver-install ( -- )
  vgpu-open-cnt 0= if
    vgpu-fb 0<> if
      vgpu-w      " openbios-video-width"  (set-val)
      vgpu-h      " openbios-video-height" (set-val)
      d# 32       " depth-bits"            (set-val)
      vgpu-stride " line-bytes"            (set-val)
      vgpu-fb to frame-buffer-adr
      default-font set-font
      vgpu-w vgpu-h over char-width / over char-height /
      fb8-install

      \ Hook deferred framebuffer primitives to flush dirty rectangles to host
      ['] (vgpu-fillrect)   " fb8-fillrect"   (set-val)
      ['] (vgpu-blitmask)   " fb8-blitmask"   (set-val)
      ['] (vgpu-invertrect) " fb8-invertrect" (set-val)
      ['] (vgpu-delete-lines) " delete-lines" (set-val)
      ['] (vgpu-insert-lines) " insert-lines" (set-val)
      vgpu-flush-full
    then
  then
  vgpu-open-cnt 1+ to vgpu-open-cnt
;

: vgpu-driver-remove ( -- )
  vgpu-open-cnt 1- 0 max to vgpu-open-cnt
;

: virtio-gpu-init ( -- )
  virtio-pci-probe 0= if exit then
  vgpu-configure 0= if exit then

  " virtio-gpu" device-name
  " display" device-type
  vgpu-w      encode-int " width"     property
  vgpu-h      encode-int " height"    property
  d# 32       encode-int " depth"     property
  vgpu-stride encode-int " linebytes" property
  vgpu-fb     encode-int " address"   property

  setup-video-xt ?dup if execute then
  vgpu-w      " openbios-video-width"  (set-val)
  vgpu-h      " openbios-video-height" (set-val)
  d# 32       " depth-bits"            (set-val)
  vgpu-stride " line-bytes"            (set-val)
  vgpu-fb to frame-buffer-adr

  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then

  ['] vgpu-driver-install is-install
  ['] vgpu-driver-remove  is-remove

  \ Override is-install's draw-rectangle so logo/icon blits flush to host
  " external : draw-rectangle vgpu-draw-rect ;" evaluate
;

virtio-gpu-init

end0
