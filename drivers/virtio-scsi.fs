\ tag: VirtIO 1.0 PCI SCSI HBA driver (virtio-scsi)
\
\ Shared FCode driver for QEMU virtio-scsi-pci devices (1af4:1004 transitional
\ and 1af4:1048 modern). Configures requestq (VQ 2), scans targets 0..7 LUN 0
\ via SCSI INQUIRY / TEST UNIT READY / READ CAPACITY(10), creates child disk
\ and cdrom block nodes with deblocker + disk-label interposition, and exposes
\ per-target block-size, #blocks, and read-blocks methods.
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

d# 16    constant vscsi-max-qsize
d# 4096  constant vring-align
d# 51    constant vscsi-req-sz         \ sizeof(virtio_scsi_cmd_req)
d# 108   constant vscsi-resp-sz        \ sizeof(virtio_scsi_cmd_resp)
d# 256   constant vscsi-scratch-sz     \ req(64) + resp(128) + small data(64)
h# 10000 constant vscsi-max-xfer
d# 10000 constant vscsi-timeout-ms

d# 8     constant vscsi-max-targets
5        constant scsi-type-rom

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" find-dev"         (find-xt) value find-dev-xt
" active-package"   (find-xt) value active-pkg-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" QUIESCE-add"      (find-xt) value quiesce-add-xt
" evaluate"         (find-xt) value evaluate-xt
" is-deblocker"     (find-xt) value is-deblocker-xt
" is-call-parent"   (find-xt) value is-call-parent-xt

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

: buf-le-l! ( u32 addr -- )
  swap lbsplit 4 pick 3 + c! 3 pick 2 + c! 2 pick 1+ c! swap c!
;

: buf-le-x! ( lo32 hi32 addr -- )
  dup >r 4 + buf-le-l! r> buf-le-l!
;

: buf-be-l@ ( addr -- u32 )
  dup 3 + c@ over 2 + c@ 2 pick 1+ c@ 3 pick c@ bljoin nip
;

: buf-be-l! ( u32 addr -- )
  swap lbsplit 4 pick c! 3 pick 1+ c! 2 pick 2 + c! swap 3 + c!
;

: buf-be-w! ( u16 addr -- )
  swap wbsplit 2 pick c! swap 1+ c!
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
\ VirtIO SCSI HBA & per-target state
\ -------------------------------------------------------------------------

fload virtio-pci.fs
false value v-configured?

\ Request queue (VQ 2)
0 value rq-num
0 value rq-desc
0 value rq-avail
0 value rq-used
0 value rq-ring-mem
0 value rq-alloc-mem
0 value rq-ring-sz
0 value rq-ring-iova
0 value rq-used-idx
0 value rq-noff

\ DMA scratch: [0..63] cmd_req, [64..191] cmd_resp, [192..255] small data-in
0 value v-scratch
0 value v-scratch-iova

\ Per-target geometry (8 targets)
create tgt-present vscsi-max-targets cells allot
create tgt-type    vscsi-max-targets cells allot
create tgt-bs      vscsi-max-targets cells allot
create tgt-nblks   vscsi-max-targets cells allot

: vscsi-read-props ( -- )
  virtio-pci-probe drop
;

: rq-notify ( -- )
  rq-noff v-notify-mult * v-notify-base +
  2 swap le-rw!
;

: vscsi-setup-rq ( -- ok? )
  \ Select VQ 2 (requestq)
  2 v-common-cfg vpci-q-select + le-rw!
  v-common-cfg vpci-q-size + le-rw@ dup 0= if drop false exit then
  dup vscsi-max-qsize > if
    drop vscsi-max-qsize dup v-common-cfg vpci-q-size + le-rw!
  then
  to rq-num
  v-common-cfg vpci-q-noff + le-rw@ to rq-noff

  rq-num d# 16 * 6 + rq-num 2* +
  vring-align 1- + vring-align 1- invert and   ( uoff )
  dup 6 + rq-num 8 * + vring-align + to rq-ring-sz

  rq-ring-sz do-dma-alloc dup 0= if 2drop false exit then
  dup vring-align 1- + vring-align 1- invert and
  dup to rq-ring-mem
  rq-ring-sz vring-align - do-dma-map-in to rq-ring-iova
  to rq-alloc-mem                              ( uoff )

  rq-ring-mem to rq-desc
  rq-ring-mem rq-num d# 16 * + to rq-avail
  rq-ring-mem + to rq-used

  rq-ring-mem rq-ring-sz vring-align - 0 fill
  vring-used-f-no-notify rq-used buf-le-w!
  0 to rq-used-idx

  rq-ring-iova cell-split
  v-common-cfg vpci-q-deschi + le-rl! v-common-cfg vpci-q-desclo + le-rl!

  rq-ring-iova rq-num d# 16 * + cell-split
  v-common-cfg vpci-q-availhi + le-rl! v-common-cfg vpci-q-availlo + le-rl!

  rq-ring-iova rq-used rq-ring-mem - + cell-split
  v-common-cfg vpci-q-usedhi + le-rl! v-common-cfg vpci-q-usedlo + le-rl!

  1 v-common-cfg vpci-q-enable + le-rw!
  true
;

: vscsi-configure ( -- ok? )
  v-configured? if true exit then
  vscsi-read-props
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

  vscsi-setup-rq 0= if
    vstat-failed v-common-cfg vpci-status + rb!
    false exit
  then

  vscsi-scratch-sz do-dma-alloc dup 0= if drop false exit then
  dup to v-scratch
  vscsi-scratch-sz do-dma-map-in to v-scratch-iova

  vstat-ack vstat-driver or vstat-features-ok or vstat-driver-ok or
  v-common-cfg vpci-status + rb!
  true to v-configured?
  true
;

\ -------------------------------------------------------------------------
\ SCSI Command Execution over requestq (VQ 2)
\ -------------------------------------------------------------------------

0 value sc-data-iova
0 value sc-data-len
false value sc-write?                   \ the data goes to the device

\ Execute prepared CDB in v-scratch[19..50] for target `tid` with an optional
\ data buffer (data-iova data-len).
: vscsi-exec ( tid data-iova data-len -- ok? )
  to sc-data-len to sc-data-iova
  \ Fill lun[8] = { 1, tid, 0x40, 0, 0, 0, 0, 0 }
  1 v-scratch c!
  v-scratch 1+ c!
  h# 40 v-scratch 2 + c!
  0 v-scratch 3 + c!
  0 v-scratch 4 + buf-le-l!
  \ Clear response area
  v-scratch d# 64 + d# 128 0 fill
  h# ff v-scratch d# 64 + d# 10 + c!
  h# ff v-scratch d# 64 + d# 11 + c!
  v-scratch v-scratch-iova vscsi-scratch-sz do-dma-sync

  \ Desc 0: virtio_scsi_cmd_req (51B, device-readable, NEXT -> 1)
  v-scratch-iova cell-split rq-desc buf-le-x!
  vscsi-req-sz rq-desc 8 + buf-le-l!
  vring-desc-f-next rq-desc d# 12 + buf-le-w!
  \ Data to the device comes before the response, data from it after that
  sc-write? if 2 else 1 then rq-desc d# 14 + buf-le-w!

  \ Desc 1: virtio_scsi_cmd_resp (108B, device-writable)
  v-scratch-iova d# 64 + cell-split rq-desc d# 16 + buf-le-x!
  vscsi-resp-sz rq-desc d# 16 + 8 + buf-le-l!
  sc-data-len 0> if
    vring-desc-f-write sc-write? 0= if vring-desc-f-next or then
    rq-desc d# 16 + d# 12 + buf-le-w!
    sc-write? if 0 else 2 then rq-desc d# 16 + d# 14 + buf-le-w!
    \ Desc 2: data buffer
    sc-data-iova cell-split rq-desc d# 32 + buf-le-x!
    sc-data-len rq-desc d# 32 + 8 + buf-le-l!
    sc-write? if vring-desc-f-next else vring-desc-f-write then
    rq-desc d# 32 + d# 12 + buf-le-w!
    sc-write? if 1 else 0 then rq-desc d# 32 + d# 14 + buf-le-w!
  else
    vring-desc-f-write rq-desc d# 16 + d# 12 + buf-le-w!
    0 rq-desc d# 16 + d# 14 + buf-le-w!
  then

  \ Publish chain head (0) into avail ring and notify VQ 2
  rq-avail 2 + le-rw@
  dup rq-num mod 2* rq-avail 4 + + 0 swap buf-le-w!
  \ The device may look at any time, so the index has to come last,
  \ and with a single store
  rq-ring-mem rq-ring-iova rq-ring-sz vring-align - do-dma-sync
  1+ h# ffff and rq-avail 2 + le-rw!
  rq-ring-mem rq-ring-iova rq-ring-sz vring-align - do-dma-sync
  rq-notify

  get-msecs vscsi-timeout-ms +
  begin
    rq-ring-mem rq-ring-iova rq-ring-sz vring-align - do-dma-sync
    rq-used 2 + le-rw@ rq-used-idx <> if
      drop
      rq-used-idx 1+ h# ffff and to rq-used-idx
      v-scratch v-scratch-iova vscsi-scratch-sz do-dma-sync
      \ Check response == 0 (VIRTIO_SCSI_S_OK) and status == 0 (GOOD)
      v-scratch d# 64 + d# 11 + c@ 0=
      v-scratch d# 64 + d# 10 + c@ 0= and
      exit
    then
    get-msecs over - 0>=
  until
  drop false
;

: clear-cdb ( -- )
  v-scratch d# 64 0 fill
;

: vscsi-inquiry ( tid -- ptype true | false )
  clear-cdb
  h# 12 v-scratch d# 19 + c!           \ SCSI INQUIRY
  d# 36 v-scratch d# 23 + c!           \ allocation length = 36
  v-scratch-iova d# 192 + d# 36 vscsi-exec 0= if false exit then
  v-scratch d# 192 + c@ dup h# e0 and h# 60 = if drop false exit then
  h# 1f and true
;

: vscsi-tur ( tid -- ok? )
  clear-cdb
  \ CDB[0] = 0x00 TEST UNIT READY
  0 0 vscsi-exec
;

: vscsi-read-cap ( tid -- bs nblks true | false )
  clear-cdb
  h# 25 v-scratch d# 19 + c!           \ SCSI READ CAPACITY(10)
  v-scratch-iova d# 192 + 8 vscsi-exec 0= if false exit then
  v-scratch d# 192 + 4 + buf-be-l@     ( bs )
  v-scratch d# 192 + buf-be-l@ 1+      ( bs nblks )
  over 0= if 2drop false exit then
  true
;

0 value rb-tid
0 value rb-addr
0 value rb-blk
0 value rb-cnt
0 value rb-bs
0 value rb-iova
0 value rb-bytes

: vscsi-rw-chunk ( addr blk# #blks tid write? -- ok? )
  >r to rb-tid to rb-cnt to rb-blk to rb-addr
  tgt-bs rb-tid cells + @ to rb-bs
  rb-cnt rb-bs * to rb-bytes
  rb-addr rb-bytes do-dma-map-in to rb-iova

  clear-cdb
  r@ if h# 2a else h# 28 then          \ SCSI WRITE(10) or READ(10)
  v-scratch d# 19 + c!
  rb-blk v-scratch d# 21 + buf-be-l!   \ LBA (BE u32)
  rb-cnt v-scratch d# 26 + buf-be-w!   \ Transfer length (BE u16)
  rb-addr rb-iova rb-bytes do-dma-sync
  r> to sc-write?
  rb-tid rb-iova rb-bytes vscsi-exec   ( ok? )
  false to sc-write?
  rb-addr rb-iova rb-bytes do-dma-sync
  rb-addr rb-iova rb-bytes do-dma-map-out
;

: vscsi-probe-target ( tid -- ok? )
  vscsi-configure 0= if drop false exit then
  dup vscsi-inquiry 0= if drop false exit then
  over tgt-type swap cells + !
  \ Retry TEST UNIT READY up to 4 times (clears initial Unit Attention)
  false
  4 0 do
    over vscsi-tur if drop true leave then
  loop
  0= if drop false exit then
  dup vscsi-read-cap 0= if drop false exit then
  2 pick tgt-nblks swap cells + !
  over tgt-bs swap cells + !
  true swap tgt-present swap cells + !
  true
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 HBA & child-support methods
\ -------------------------------------------------------------------------

create vscsi-unit-buf d# 32 allot

external

: open ( -- flag )
  vscsi-configure
;

: close ( -- )
;

: decode-unit ( str len -- lun target )
  base @ >r hex parse-2int r> base !
;

: encode-unit ( lun target -- str len )
  base @ >r hex
  swap <# u#s drop h# 2c hold u#s u#>
  r> base !
  d# 31 min tuck vscsi-unit-buf swap move
  vscsi-unit-buf swap
;

overload
: dma-alloc ( size -- virt )
  do-dma-alloc
;

: dma-free ( virt size -- )
  do-dma-free
;

: dma-map-in ( virt size cacheable? -- devaddr )
  " dma-map-in" parent-method? if my-parent call-package else 2drop then
;

: dma-map-out ( virt devaddr size -- )
  do-dma-map-out
;

: dma-sync ( virt devaddr size -- )
  do-dma-sync
;

: (vscsi-probe) ( tid -- ok? )
  dup 0< over vscsi-max-targets >= or if drop false exit then
  dup tgt-present swap cells + @ if drop true exit then
  vscsi-probe-target
;

: (vscsi-bs) ( tid -- bs )
  tgt-bs swap cells + @
;

: (vscsi-nblks) ( tid -- nblks )
  tgt-nblks swap cells + @
;

: (vscsi-max-xfer) ( -- n )
  vscsi-max-xfer
;

0 value rbs-done
0 value rbs-tid
0 value rbs-bs
false value rbs-write?

headerless

: vscsi-rw-blocks ( addr blk# #blks tid write? -- #actual )
  to rbs-write? to rbs-tid
  dup 0<= if 3drop 0 exit then
  v-configured? 0= if 3drop 0 exit then
  tgt-bs rbs-tid cells + @ dup 0<= if drop 3drop 0 exit then
  to rbs-bs
  0 to rbs-done                        ( addr blk# rem )
  begin dup 0> while
    dup vscsi-max-xfer rbs-bs / min    ( addr blk# rem chunk )
    3 pick 3 pick 2 pick rbs-tid rbs-write? vscsi-rw-chunk 0= if
      drop 3drop rbs-done exit
    then
    dup rbs-done + to rbs-done
    dup >r -
    swap r@ + swap
    rot r> rbs-bs * + -rot
  repeat
  3drop rbs-done
;

external

: (vscsi-read-blocks) ( addr blk# #blks tid -- #actual )
  false vscsi-rw-blocks
;

: (vscsi-write-blocks) ( addr blk# #blks tid -- #actual )
  true vscsi-rw-blocks
;

: quiesce ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
;

headerless

\ -------------------------------------------------------------------------
\ Child disk/cdrom node construction & /aliases registration
\ -------------------------------------------------------------------------

0 value va-aph

: set-alias-if-missing ( path-a path-l alias-a alias-l -- )
  find-dev-xt 0= if 2drop 2drop exit then
  " /aliases" find-dev-xt execute if
    to va-aph
    2dup va-aph get-package-property if
      2swap encode-string 2swap va-aph
      (property)-xt ?dup if execute else drop 2drop 2drop then
    else
      2drop 2drop 2drop
    then
  else
    2drop 2drop
  then
;

: vscsi-eval ( str len -- )
  evaluate-xt ?dup if execute else 2drop then
;

: install-child-methods ( tid -- )
  " value vscsi-unit" vscsi-eval
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  then
  is-deblocker-xt ?dup if execute then
  " external" vscsi-eval
  " : block-size vscsi-unit "(22 20)(vscsi-bs)"(22) $call-parent ;" vscsi-eval
  " : #blocks vscsi-unit "(22 20)(vscsi-nblks)"(22) $call-parent ;" vscsi-eval
  " : max-transfer "(22 20)(vscsi-max-xfer)"(22) $call-parent ;" vscsi-eval
  " : read-blocks vscsi-unit "(22 20)(vscsi-read-blocks)"(22) $call-parent ;" vscsi-eval
  " : write-blocks vscsi-unit "(22 20)(vscsi-write-blocks)"(22) $call-parent ;" vscsi-eval
  " : load "(22 20)(load-dev)"(22) $find if my-self swap execute else 2drop drop 0 then ;" vscsi-eval
  " : selftest vscsi-unit "(22 20)(vscsi-probe)"(22) $call-parent if 0 else 1 then ;" vscsi-eval
  " : close close-deblocker ;" vscsi-eval
  " : open vscsi-unit "(22 20)(vscsi-probe)"(22) $call-parent 0= if false exit then open-deblocker "(22 20)disk-label"(22) find-package if my-args rot interpose then true ;" vscsi-eval
;

0 value cd-flag

: vscsi-add-child ( tid -- )
  dup tgt-type swap cells + @ scsi-type-rom = to cd-flag
  dup >r
  new-device
  cd-flag if
    " cdrom" device-name
    0 0 " cdrom" property
  else
    " disk" device-name
  then
  " block" device-type
  r@ encode-int 0 encode-int encode+ " reg" property
  r@ install-child-methods
  cur-phandle get-pkg-path-xt ?dup if
    execute
    cd-flag if
      2dup " cd"    set-alias-if-missing
           " cdrom" set-alias-if-missing
    else
      2dup " hd"    set-alias-if-missing
           " disk"  set-alias-if-missing
    then
  else
    drop
  then
  finish-device
  r> drop
;

: virtio-scsi-init ( -- )
  virtio-pci-probe 0= if exit then
  " virtio-scsi" device-name
  " scsi" device-type
  2 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then
  vscsi-configure 0= if exit then
  vscsi-max-targets 0 do
    i vscsi-probe-target if
      i vscsi-add-child
    then
  loop
;

virtio-scsi-init

end0
