\ tag: USB Open Host Controller Interface (OHCI) driver
\
\ FCode driver for PCI USB OHCI host controllers. Allocates HCCA, periodic ED,
\ async ED/TD scratch pool, and interrupt queue rings via IEEE 1275 dma-alloc /
\ dma-map-in, initializes and resets root hub ports, executes control / bulk /
\ interrupt transfers, implements quiesce controller halt, and enumerates
\ USB hubs (usbhub), mass storage (usbmsc), and HID keyboards (usbhid)
\ and mice (usbmouse).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/usb.c, usbohci.c, usbohci_rh.c):
\   Copyright (C) 2014 BALATON Zoltan
\   Copyright (C) 2008-2010 coresystems GmbH
\   Copyright (C) 2010 Patrick Georgi
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ OHCI operational register offsets (OHCI 1.0a Table 7-1)
\ -------------------------------------------------------------------------

h# 00 constant ohci-hc-revision
h# 04 constant ohci-hc-control
h# 08 constant ohci-hc-cmd-status
h# 0c constant ohci-hc-intr-status
h# 10 constant ohci-hc-intr-enable
h# 14 constant ohci-hc-intr-disable
h# 18 constant ohci-hc-hcca
h# 20 constant ohci-hc-ctrl-head-ed
h# 28 constant ohci-hc-bulk-head-ed
h# 34 constant ohci-hc-fm-interval
h# 40 constant ohci-hc-periodic-start
h# 48 constant ohci-hc-rh-desc-a
h# 4c constant ohci-hc-rh-desc-b
h# 54 constant ohci-hc-rh-port-base

\ HcControl bits
h# 00000004 constant hc-ctrl-ple        \ PeriodicListEnable
h# 00000008 constant hc-ctrl-ie         \ IsochronousEnable
h# 00000010 constant hc-ctrl-cle        \ ControlListEnable
h# 00000020 constant hc-ctrl-ble        \ BulkListEnable
h# 000000c0 constant hc-ctrl-hcfs-mask
h# 00000000 constant hc-fs-reset
h# 00000040 constant hc-fs-resume
h# 00000080 constant hc-fs-operational
h# 00000200 constant hc-ctrl-rwc        \ RemoteWakeupConnected

\ HcCommandStatus bits
h# 00000001 constant hc-cmd-hcr         \ HostControllerReset
h# 00000002 constant hc-cmd-clf         \ ControlListFilled
h# 00000004 constant hc-cmd-blf         \ BulkListFilled

\ HcInterruptStatus bits
h# 00000002 constant hc-int-wdh         \ WritebackDoneHead
h# 00000040 constant hc-int-rhsc        \ RootHubStatusChange
h# 80000000 constant hc-int-mie         \ MasterInterruptEnable

\ HcRhPortStatus read/write bits
h# 00000001 constant rh-ccs             \ CurrentConnectStatus / ClearPortEnable
h# 00000002 constant rh-pes             \ PortEnableStatus / SetPortEnable
h# 00000010 constant rh-prs             \ PortResetStatus / SetPortReset
h# 00000200 constant rh-lsda            \ LowSpeedDeviceAttached
h# 00010000 constant rh-csc             \ ConnectStatusChange
h# 00100000 constant rh-prsc            \ PortResetStatusChange

\ ED / TD flags
h# 00000001 constant ed-halted
h# 00000002 constant ed-toggle
h# 00002000 constant ed-lowspeed
h# 00001800 constant ed-dir-from-td
h# 00001000 constant ed-dir-in
h# 00000800 constant ed-dir-out

h# 00000000 constant td-qtype-async
h# 00000001 constant td-qtype-intr
h# 00000000 constant td-pid-setup
h# 00080000 constant td-pid-out
h# 00100000 constant td-pid-in
h# 00e00000 constant td-delay-nointr
h# 01000000 constant td-toggle-data1
h# 02000000 constant td-toggle-from-td
h# e0000000 constant td-cc-noaccess
h# f0000000 constant td-cc-mask

\ USB standard requests & classes
h# 01 constant usb-req-clear-feature
h# 05 constant usb-req-set-address
h# 06 constant usb-req-get-descriptor
h# 09 constant usb-req-set-configuration

h# 01 constant usb-desc-device
h# 02 constant usb-desc-config

h# 03 constant usb-class-hid
h# 08 constant usb-class-msc
h# 09 constant usb-class-hub
1     constant usb-hid-subclass-boot
1     constant usb-hid-proto-kbd
2     constant usb-hid-proto-mouse
h# 06 constant usb-msc-subclass-scsi
h# 50 constant usb-msc-proto-bot

\ DMA pool layout (4 KiB page + 256-byte alignment padding)
h# 1100 constant ohci-pool-alloc-sz
h# 1000 constant ohci-pool-size
h# 0000 constant pool-off-hcca          \ 256 bytes
h# 0100 constant pool-off-ped           \ 16 bytes (periodic dummy ED)
h# 0120 constant pool-off-req           \ 8 bytes (dev_req_t)
h# 0200 constant pool-off-xfer          \ 1024 bytes (control/bulk bounce)
h# 0600 constant pool-off-ed            \ 16 bytes (async ED)
h# 0800 constant pool-off-tds           \ 2048 bytes (up to 128 * 16B TDs)

d# 16   constant ohci-max-ports
d# 8    constant ohci-max-intrq
d# 64   constant intr-td-stride         \ 16B HW TD + SW metadata

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"     (find-xt) value active-pkg-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" usb-properties"    (find-xt) value usb-properties-xt
" usb-node-name"     (find-xt) value usb-node-name-xt
" usb-other-driver"  (find-xt) value usb-other-driver-xt
" pci-bar>pci-addr"   (find-xt) value pci-bar-xt
" find-dev"           (find-xt) value find-dev-xt
" (property)"         (find-xt) value (property)-xt
" get-package-path"   (find-xt) value get-pkg-path-xt
" parent"             (find-xt) value parent-xt
" QUIESCE-add"        (find-xt) value quiesce-add-xt
" (dma-alloc)"        (find-xt) value (dma-alloc)-xt
" (dma-free)"         (find-xt) value (dma-free)-xt
" (dma-map-in)"       (find-xt) value (dma-map-in)-xt
" (dma-map-out)"      (find-xt) value (dma-map-out)-xt
" (dma-sync)"         (find-xt) value (dma-sync)-xt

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
  swap wbsplit
  2 pick 1+ c!
  swap c!
;

: buf-le-l@ ( addr -- u32 )
  dup 3 and if
    dup 2 + buf-le-w@ >r buf-le-w@ r> wljoin
  else
    l@ cpu-be? if lbflip then
  then
  u32-mask and
;

\ The controller follows its lists at any time, so it must not see a part of
\ a new pointer: write aligned ones with a single store.
: buf-le-l! ( u32 addr -- )
  dup 3 and 0= if
    swap u32-mask and cpu-be? if lbflip then swap l! exit
  then
  swap lbsplit
  4 pick 3 + c!
  3 pick 2 + c!
  2 pick 1+ c!
  swap c!
;

\ -------------------------------------------------------------------------
\ Property, parent-call, and DMA helpers
\ -------------------------------------------------------------------------

0 value hc-phandle
0 value hc-parent-ph

: cur-phandle ( -- ph | 0 )
  hc-phandle ?dup if exit then
  active-pkg-xt ?dup if execute ?dup if exit then then
  my-self ?dup if ihandle>phandle else 0 then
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

: has-parent-ih? ( -- flag )
  my-self 0<> if my-parent 0<> exit then
  false
;

: parent-method? ( str len -- xt true | false )
  has-parent-ih? if
    my-parent ihandle>phandle find-method exit
  then
  hc-parent-ph ?dup if
    find-method exit
  then
  2drop false
;

: find-anc-method ( str len -- xt true | false )
  has-parent-ih? if
    my-parent ihandle>phandle find-method if true exit then
    2drop false exit
  then
  hc-parent-ph
  begin ?dup while
    3dup find-method if
      nip nip nip true exit
    then
    parent-xt ?dup if execute else drop 0 then
  repeat
  2drop false
;

: call-up ( ... xt -- ... )
  has-parent-ih? if
    my-parent call-package
  else
    execute
  then
;

: do-dma-alloc ( size -- virt )
  alloc-mem
;

: do-dma-free ( virt size -- )
  free-mem
;

: do-dma-map-in ( virt size -- devaddr )
  has-parent-ih? if
    " dma-map-in" my-parent ihandle>phandle find-method if
      >r 0 r> my-parent call-package exit
    then
  then
  (dma-map-in)-xt ?dup if
    >r 0 r> execute exit
  then
  drop
;

: do-dma-map-out ( virt devaddr size -- )
  has-parent-ih? if
    " dma-map-out" my-parent ihandle>phandle find-method if
      my-parent call-package exit
    then
  then
  (dma-map-out)-xt ?dup if
    execute exit
  then
  3drop
;

: do-dma-sync ( virt devaddr size -- )
  has-parent-ih? if
    " dma-sync" my-parent ihandle>phandle find-method if
      my-parent call-package exit
    then
  then
  (dma-sync)-xt ?dup if
    execute exit
  then
  3drop
;

: run-fcode-module ( str len -- found? )
  eval-mod-xt ?dup if execute else 2drop false then
;

\ -------------------------------------------------------------------------
\ Controller state
\ -------------------------------------------------------------------------

0 value ohci-opreg
0 value ohci-pool-raw
0 value ohci-pool-virt
0 value ohci-pool-phys
0 value ohci-hcca-virt
0 value ohci-hcca-phys
0 value ohci-ped-virt
0 value ohci-ped-phys
0 value ohci-num-ports
0 value ohci-next-addr

create ohci-port-dev ohci-max-ports cells allot
create ohci-intrq-tab ohci-max-intrq cells allot

\ Interrupt queue descriptor offsets (8 cells):
\   +0: dma-raw, +1: dma-virt, +2: dma-phys, +3: dma-sz,
\   +4: td-count, +5: reqsize, +6: ready-head, +7: ready-tail,
\   +8: bounce-buf, +9: addr, +10: ep, +11: speed, +12: mps
d# 13 cells constant intrq-struct-sz

: q-dma-raw@   ( q -- v ) @ ;
: q-dma-raw!   ( v q -- ) ! ;
: q-dma-virt   ( q -- a ) 1 cells + ;
: q-dma-phys   ( q -- a ) 2 cells + ;
: q-dma-sz     ( q -- a ) 3 cells + ;
: q-td-cnt     ( q -- a ) 4 cells + ;
: q-reqsize    ( q -- a ) 5 cells + ;
: q-ready-head ( q -- a ) 6 cells + ;
: q-ready-tail ( q -- a ) 7 cells + ;
: q-bounce     ( q -- a ) 8 cells + ;
: q-addr       ( q -- a ) 9 cells + ;
: q-ep         ( q -- a ) d# 10 cells + ;
: q-speed      ( q -- a ) d# 11 cells + ;
: q-mps        ( q -- a ) d# 12 cells + ;

\ -------------------------------------------------------------------------
\ Operational register & DMA pool helpers
\ -------------------------------------------------------------------------

: opreg@ ( off -- u32 )
  ohci-opreg + le-rl@
;

: opreg! ( u32 off -- )
  ohci-opreg + le-rl!
;

: port@ ( port# -- u32 )
  4 * ohci-hc-rh-port-base + opreg@
;

: port! ( u32 port# -- )
  4 * ohci-hc-rh-port-base + opreg!
;

: pool-virt ( off -- virt )
  ohci-pool-virt +
;

: pool-phys ( off -- phys )
  ohci-pool-phys +
;

: pool-sync ( -- )
  ohci-pool-virt ohci-pool-phys ohci-pool-size do-dma-sync
;

: phys>pool-virt ( phys -- virt | 0 )
  dup ohci-pool-phys u>= over ohci-pool-phys ohci-pool-size + u< and if
    ohci-pool-phys - ohci-pool-virt +
  else
    drop 0
  then
;

\ -------------------------------------------------------------------------
\ Done queue processing (handles both async and interrupt queue TDs)
\ -------------------------------------------------------------------------

: find-intrq-for-phys ( phys -- q td-virt | 0 )
  ohci-max-intrq 0 do
    ohci-intrq-tab i cells + @ ?dup if
      dup q-dma-phys @                 ( phys q qphys )
      2 pick over u>= if
        over q-dma-sz @ + 2 pick u> if ( phys q )
          dup q-dma-phys @ rot swap -  ( q off )
          over q-dma-virt @ +          ( q td-virt )
          unloop exit
        then
      else
        drop
      then
      drop                             ( phys )
    then
  loop
  drop 0
;

0 value dq-phys
0 value dq-next
0 value dq-q
0 value dq-td
0 value dq-rev

: ohci-process-done-queue ( -- )
  pool-sync
  ohci-hc-intr-status opreg@ hc-int-wdh and 0= if exit then
  ohci-hcca-virt h# 84 + buf-le-l@ h# fffffffe and to dq-phys
  0 ohci-hcca-virt h# 84 + buf-le-l!
  hc-int-wdh ohci-hc-intr-status opreg!

  0 to dq-rev
  d# 256                               ( limit )
  begin dq-phys 0<> over 0> and while
    1-
    dq-phys phys>pool-virt ?dup if
      \ Async TD from scratch pool: read next_td, break any stale link, move on
      dup 8 + buf-le-l@ to dq-next
      0 swap 8 + buf-le-l!
      dq-next to dq-phys
    else
      dq-phys find-intrq-for-phys ?dup if
        to dq-td to dq-q
        dq-td 8 + buf-le-l@ to dq-next
        0 dq-td 8 + buf-le-l!
        \ Push onto temporary reverse list using SW cell at td+20
        dq-rev dq-td d# 24 + !
        dq-q   dq-td d# 32 + !
        dq-td  to dq-rev
        dq-next to dq-phys
      else
        0 to dq-phys
      then
    then
  repeat
  drop

  \ Drain reversed list into each queue's FIFO in chronological order
  begin dq-rev 0<> while
    dq-rev to dq-td
    dq-td d# 24 + @ to dq-rev
    dq-td d# 32 + @ to dq-q
    0 dq-td d# 24 + !
    dq-q q-ready-tail @ ?dup if
      dq-td swap d# 24 + !
      dq-td dq-q q-ready-tail !
    else
      dq-td dq-q q-ready-head !
      dq-td dq-q q-ready-tail !
    then
  repeat
;

\ -------------------------------------------------------------------------
\ Control & Bulk transfer helpers
\ -------------------------------------------------------------------------

0 value td-cursor
0 value xfer-ed-v
0 value xfer-ed-p

: alloc-scratch-td ( -- td-virt td-phys )
  td-cursor pool-virt
  dup d# 16 0 fill
  td-cursor pool-phys
  td-cursor d# 16 + to td-cursor
;

0 value ws-ed

: wait-scratch-ed ( ed-virt timeout-ms -- fail? )
  swap to ws-ed                        ( timeout )
  1 swap 0 ?do                         ( fail? )
    ws-ed dup ohci-pool-virt - ohci-pool-phys + d# 16 do-dma-sync
    ws-ed 8 + buf-le-l@                \ head_pointer
    dup ed-halted and if
      drop leave
    then
    h# fffffffc and
    ws-ed 4 + buf-le-l@ = if           \ head == tail ?
      drop 0 leave
    then
    1 ms
  loop
  ohci-process-done-queue
;

0 value ct-addr
0 value ct-speed
0 value ct-mps
0 value ct-dir
0 value ct-req
0 value ct-dbuf
0 value ct-dlen
0 value ct-first-v
0 value ct-first-p
0 value ct-cur-v

: ohci-control-xfer ( addr speed mps dir reqbuf reqlen databuf datalen -- fail? )
  to ct-dlen to ct-dbuf
  drop to ct-req                       \ reqlen is always 8 (reqbuf copied to DMA)
  to ct-dir to ct-mps to ct-speed to ct-addr

  ct-dlen d# 1024 > if 1 exit then

  \ Copy 8-byte setup packet to DMA pool
  ct-req pool-off-req pool-virt 8 move
  ct-dir 0= ct-dlen 0> and if
    ct-dbuf pool-off-xfer pool-virt ct-dlen move
  then

  pool-off-tds to td-cursor

  \ 1. SETUP TD
  alloc-scratch-td to ct-first-p to ct-first-v
  ct-first-v to ct-cur-v
  td-pid-setup td-delay-nointr or td-toggle-from-td or td-cc-noaccess or
  ct-first-v buf-le-l!
  pool-off-req pool-phys dup ct-first-v 4 + buf-le-l!
  7 + ct-first-v d# 12 + buf-le-l!

  \ 2. Optional DATA TD (up to 1024 bytes fits cleanly within 2 pages)
  ct-dlen 0> if
    alloc-scratch-td                   ( td-v td-p )
    ct-cur-v 8 + buf-le-l!
    to ct-cur-v
    ct-dir if td-pid-in else td-pid-out then
    td-delay-nointr or td-cc-noaccess or
    ct-cur-v buf-le-l!
    pool-off-xfer pool-phys dup ct-cur-v 4 + buf-le-l!
    ct-dlen + 1- ct-cur-v d# 12 + buf-le-l!
  then

  \ 3. STATUS TD (opposite PID, DATA1, interrupt delay = 0)
  alloc-scratch-td                     ( td-v td-p )
  ct-cur-v 8 + buf-le-l!
  to ct-cur-v
  ct-dir if td-pid-out else td-pid-in then
  td-toggle-from-td or td-toggle-data1 or td-cc-noaccess or
  ct-cur-v buf-le-l!

  \ 4. Dummy tail TD
  alloc-scratch-td                     ( dummy-v dummy-p )
  dup ct-cur-v 8 + buf-le-l!
  nip                                  ( dummy-p )

  \ Setup async ED
  pool-off-ed pool-virt to xfer-ed-v
  pool-off-ed pool-phys to xfer-ed-p
  xfer-ed-v d# 16 0 fill
  ct-addr h# 7f and
  ed-dir-from-td or
  ct-speed if ed-lowspeed or then
  ct-mps d# 16 lshift or
  xfer-ed-v buf-le-l!
  xfer-ed-v 4 + buf-le-l!              \ tail_pointer = dummy-p
  ct-first-p xfer-ed-v 8 + buf-le-l!   \ head_pointer = first-p

  pool-sync

  xfer-ed-p ohci-hc-ctrl-head-ed opreg!
  ohci-hc-control opreg@ hc-ctrl-cle or ohci-hc-control opreg!
  hc-cmd-clf ohci-hc-cmd-status opreg!

  xfer-ed-v d# 2000 wait-scratch-ed   ( fail? )

  4 ms
  ohci-hc-control opreg@ hc-ctrl-cle invert and ohci-hc-control opreg!
  1 ms

  dup 0= ct-dir 0<> and ct-dlen 0> and if
    pool-sync
    pool-off-xfer pool-virt ct-dbuf ct-dlen move
  then
;

0 value bk-ep
0 value bk-tog-adr
0 value bk-fin?

: ohci-bulk-xfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  to bk-fin? to ct-dlen to ct-dbuf to bk-tog-adr
  to ct-dir to ct-mps to ct-speed to bk-ep to ct-addr

  ct-dlen d# 1024 > if 1 exit then

  ct-dir 0= ct-dlen 0> and if
    ct-dbuf pool-off-xfer pool-virt ct-dlen move
  then

  pool-off-tds to td-cursor
  alloc-scratch-td to ct-first-p to ct-first-v
  ct-first-v to ct-cur-v

  ct-dir if td-pid-in else td-pid-out then
  td-cc-noaccess or
  ct-cur-v buf-le-l!
  ct-dlen 0> if
    pool-off-xfer pool-phys dup ct-cur-v 4 + buf-le-l!
    ct-dlen + 1- ct-cur-v d# 12 + buf-le-l!
  then

  bk-fin? ct-dlen ct-mps mod 0= and ct-dlen 0> and if
    alloc-scratch-td
    ct-cur-v 8 + buf-le-l!
    to ct-cur-v
    ct-dir if td-pid-in else td-pid-out then
    td-cc-noaccess or
    ct-cur-v buf-le-l!
  then

  alloc-scratch-td
  dup ct-cur-v 8 + buf-le-l!
  nip                                  ( dummy-p )

  pool-off-ed pool-virt to xfer-ed-v
  pool-off-ed pool-phys to xfer-ed-p
  xfer-ed-v d# 16 0 fill
  ct-addr h# 7f and
  bk-ep h# 0f and 7 lshift or
  ct-dir if ed-dir-in else ed-dir-out then or
  ct-speed if ed-lowspeed or then
  ct-mps d# 16 lshift or
  xfer-ed-v buf-le-l!
  xfer-ed-v 4 + buf-le-l!
  ct-first-p bk-tog-adr @ if ed-toggle or then
  xfer-ed-v 8 + buf-le-l!

  pool-sync

  xfer-ed-p ohci-hc-bulk-head-ed opreg!
  ohci-hc-control opreg@ hc-ctrl-ble or ohci-hc-control opreg!
  hc-cmd-blf ohci-hc-cmd-status opreg!

  xfer-ed-v d# 2000 wait-scratch-ed   ( fail? )

  4 ms
  ohci-hc-control opreg@ hc-ctrl-ble invert and ohci-hc-control opreg!
  1 ms

  xfer-ed-v 8 + buf-le-l@ ed-toggle and 0<> bk-tog-adr !

  dup 0= ct-dir 0<> and ct-dlen 0> and if
    pool-sync
    pool-off-xfer pool-virt ct-dbuf ct-dlen move
  then
;

\ -------------------------------------------------------------------------
\ Periodic Interrupt Queue management
\ -------------------------------------------------------------------------

0 value ft-dir
0 value ft-rsz
0 value ft-dp
0 value ft-dv

: fill-intr-td ( td-virt data-virt data-phys reqsize q-dir -- )
  to ft-dir to ft-rsz to ft-dp to ft-dv
  dup d# 40 0 fill
  ft-dv over d# 16 + !
  td-qtype-intr
  ft-dir if td-pid-in else td-pid-out then or
  td-cc-noaccess or
  over buf-le-l!
  ft-dp over 4 + buf-le-l!
  ft-dp ft-rsz + 1- swap d# 12 + buf-le-l!
;

0 value iq-q
0 value iq-cnt
0 value iq-rsz
0 value iq-base-v
0 value iq-base-p
0 value iq-td-off
0 value iq-data-off

: intrq-register ( q -- ok? )
  ohci-max-intrq 0 do
    ohci-intrq-tab i cells + @ 0= if
      ohci-intrq-tab i cells + !
      true unloop exit
    then
  loop
  drop false
;

: intrq-unregister ( q -- )
  ohci-max-intrq 0 do
    ohci-intrq-tab i cells + @ over = if
      0 ohci-intrq-tab i cells + !
    then
  loop
  drop
;

\ Chain the endpoints of all queues and let every slot of the
\ HccaInterruptTable point to the first one. The placeholder ends the chain.
\ The controller looks at each endpoint once per frame.
: rebuild-intr-chain ( -- )
  ohci-ped-phys                        ( next-phys )
  0 ohci-max-intrq 1- do
    ohci-intrq-tab i cells + @ ?dup if
      swap over q-dma-virt @ d# 12 + buf-le-l!
      dup q-dma-virt @ over q-dma-phys @ d# 64 do-dma-sync
      q-dma-phys @
    then
  -1 +loop
  d# 32 0 do
    dup ohci-hcca-virt i 4 * + buf-le-l!
  loop
  drop
  pool-sync
;

: ohci-create-intrq ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  drop                                 \ reqtiming (every frame)
  to iq-cnt to iq-rsz
  dup 0<= iq-cnt 0<= or iq-rsz d# 4096 > or if
    3drop drop 0 exit
  then

  intrq-struct-sz alloc-mem dup 0= if
    drop 3drop drop 0 exit
  then
  dup intrq-struct-sz 0 fill
  to iq-q

  iq-q intrq-register 0= if
    iq-q intrq-struct-sz free-mem
    3drop drop 0 exit
  then

  iq-q q-mps !
  iq-q q-speed !
  iq-q q-ep !
  iq-q q-addr !
  iq-cnt iq-q q-td-cnt !
  iq-rsz iq-q q-reqsize !

  \ Layout: [ED: 64B] [(cnt+1) TDs * 64B] [cnt * reqsize data] + 64B align pad
  d# 64 iq-cnt 1+ intr-td-stride * +
  iq-cnt iq-rsz * + d# 64 +
  dup iq-q q-dma-sz !
  do-dma-alloc dup 0= if
    drop iq-q intrq-unregister
    iq-q intrq-struct-sz free-mem 0 exit
  then
  iq-q q-dma-raw!

  iq-q q-dma-raw@ d# 63 + d# 63 invert and to iq-base-v
  iq-base-v iq-q q-dma-sz @ d# 64 - do-dma-map-in to iq-base-p
  iq-base-v iq-q q-dma-virt !
  iq-base-p iq-q q-dma-phys !
  iq-base-v iq-q q-dma-sz @ d# 64 - 0 fill

  iq-rsz alloc-mem iq-q q-bounce !

  d# 64 to iq-td-off
  d# 64 iq-cnt 1+ intr-td-stride * + to iq-data-off

  \ Initialize #reqcount active TDs + 1 dummy TD
  iq-cnt 0 ?do
    iq-base-v iq-td-off i intr-td-stride * + +      ( td-v )
    iq-data-off i iq-rsz * +                         ( td-v d-off )
    dup iq-base-v + swap iq-base-p +                 ( td-v d-virt d-phys )
    iq-rsz true fill-intr-td
  loop

  \ Link TD[i] -> TD[i+1] including final dummy TD[cnt]
  iq-cnt 0 ?do
    iq-base-p iq-td-off i 1+ intr-td-stride * + +
    iq-base-v iq-td-off i intr-td-stride * + + 8 + buf-le-l!
  loop

  \ Initialize ED at iq-base-v
  iq-q q-addr @ h# 7f and
  iq-q q-ep @ h# 0f and 7 lshift or
  ed-dir-in or
  iq-q q-speed @ if ed-lowspeed or then
  iq-q q-mps @ d# 16 lshift or
  iq-base-v buf-le-l!
  iq-base-p iq-td-off iq-cnt intr-td-stride * + +
  iq-base-v 4 + buf-le-l!              \ tail_pointer = dummy TD
  iq-base-p iq-td-off +
  iq-base-v 8 + buf-le-l!              \ head_pointer = first TD

  iq-base-v iq-base-p iq-q q-dma-sz @ d# 64 - do-dma-sync

  rebuild-intr-chain
  iq-q
;

0 value pq-q
0 value pq-td
0 value pq-dum-v
0 value pq-dum-p
0 value pq-dv

: ohci-poll-intrq ( queue -- buf len | 0 )
  to pq-q
  pq-q 0= if 0 exit then
  ohci-process-done-queue

  pq-q q-ready-head @ dup 0= if exit then
  to pq-td

  \ Unlink from ready FIFO
  pq-td d# 24 + @ dup pq-q q-ready-head !
  0= if 0 pq-q q-ready-tail ! then

  \ Copy payload to bounce buffer before requeueing TD
  pq-td d# 16 + @ to pq-dv
  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 64 - do-dma-sync
  pq-dv pq-q q-bounce @ pq-q q-reqsize @ move

  \ Copy into old dummy TD and make pq-td the new dummy TD
  pq-q q-dma-virt @ 4 + buf-le-l@ to pq-dum-p
  pq-dum-p pq-q q-dma-phys @ - pq-q q-dma-virt @ + to pq-dum-v

  pq-dv pq-q q-dma-virt @ - pq-q q-dma-phys @ +     ( data-phys )
  pq-dum-v pq-dv rot pq-q q-reqsize @ true fill-intr-td

  pq-td d# 40 0 fill
  pq-td pq-q q-dma-virt @ - pq-q q-dma-phys @ +     ( new-dummy-p )
  dup pq-dum-v 8 + buf-le-l!
  pq-q q-dma-virt @ 4 + buf-le-l!

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 64 - do-dma-sync

  pq-q q-bounce @ pq-q q-reqsize @
;

: ohci-destroy-intrq ( queue -- )
  dup 0= if drop exit then
  to pq-q
  pq-q intrq-unregister

  rebuild-intr-chain
  2 ms

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 64 - do-dma-map-out
  pq-q q-dma-raw@ pq-q q-dma-sz @ do-dma-free
  pq-q q-bounce @ ?dup if pq-q q-reqsize @ free-mem then
  pq-q intrq-struct-sz free-mem
;

\ -------------------------------------------------------------------------
\ Root hub port reset & USB device enumeration
\ -------------------------------------------------------------------------

: rh-enable-port ( port -- )
  d# 100                               ( port total-half-ms )
  begin dup 0> while
    over port@ rh-ccs and 0= if
      2drop exit
    then
    rh-prs 2 pick port!
    d# 200                             ( port total to )
    begin
      2 pick port@ rh-prs and 0<>
      over 0> and
    while
      1 ms 2 -
    repeat
    2 pick port@ rh-prs and if
      drop 2drop exit
    then
    d# 200 swap - dup d# 20 < if
      2drop 0                          \ QEMU completes reset immediately
    else
      -
    then
    rh-prsc 2 pick port!
  repeat
  2drop
;

0 value enum-adr
0 value enum-spd
0 value enum-mps
0 value enum-class
0 value enum-sub
0 value enum-proto
0 value enum-intf
0 value enum-cfgv
0 value enum-buf

0 value ep-intr-in
0 value ep-intr-mps
0 value ep-intr-int
0 value ep-bulk-in
0 value ep-bulk-in-mps
0 value ep-bulk-out
0 value ep-bulk-out-mps

: usb-alloc-addr ( -- adr | -1 )
  ohci-next-addr dup d# 127 > if
    drop -1 exit
  then
  dup 1+ to ohci-next-addr
;

: usb-set-address ( adr speed -- ok? )
  to enum-spd to enum-adr
  8 alloc-mem >r
  r@ 8 0 fill
  h# 00 r@ c!                          \ host->dev, standard, device
  usb-req-set-address r@ 1+ c!
  enum-adr r@ 2+ buf-le-w!
  d# 50 ms
  0 enum-spd 8 0 r@ 8 0 0 ohci-control-xfer
  r> 8 free-mem
  d# 50 ms
  0=
;

0 value gd-type
0 value gd-len
0 value gd-buf

: usb-get-descriptor ( adr speed mps dtype dlen buf -- ok? )
  to gd-buf to gd-len to gd-type
  to enum-mps to enum-spd to enum-adr
  8 alloc-mem >r
  r@ 8 0 fill
  h# 80 r@ c!
  usb-req-get-descriptor r@ 1+ c!
  gd-type 8 lshift r@ 2+ buf-le-w!
  gd-len r@ 6 + buf-le-w!
  enum-adr enum-spd enum-mps 1 r@ 8 gd-buf gd-len ohci-control-xfer
  r> 8 free-mem
  0=
;

: usb-set-configuration ( adr speed mps cfgval -- ok? )
  to enum-cfgv to enum-mps to enum-spd to enum-adr
  8 alloc-mem >r
  r@ 8 0 fill
  h# 00 r@ c!
  usb-req-set-configuration r@ 1+ c!
  enum-cfgv r@ 2+ buf-le-w!
  enum-adr enum-spd enum-mps 0 r@ 8 0 0 ohci-control-xfer
  r> 8 free-mem
  0=
;

0 value pc-ptr
0 value pc-end
0 value pc-ep-ptr

: parse-usb-config ( cfg-buf cfg-len -- )
  over + to pc-end
  dup c@ + to pc-ptr                   \ skip configuration descriptor
  0 to enum-class
  0 to enum-sub
  0 to enum-proto
  0 to enum-intf
  0 to ep-intr-in
  8 to ep-intr-mps
  d# 10 to ep-intr-int
  0 to ep-bulk-in
  d# 64 to ep-bulk-in-mps
  0 to ep-bulk-out
  d# 64 to ep-bulk-out-mps

  begin pc-ptr pc-end u< while
    pc-ptr c@ dup 2 < if drop exit then
    pc-ptr 1+ c@ case
      4 of                             \ Interface descriptor
        enum-class 0= if
          pc-ptr 2+ c@ to enum-intf
          pc-ptr 5 + c@ to enum-class
          pc-ptr 6 + c@ to enum-sub
          pc-ptr 7 + c@ to enum-proto
        then
      endof
      5 of                             \ Endpoint descriptor
        pc-ptr 3 + c@ h# 03 and case
          2 of                         \ Bulk endpoint
            pc-ptr 2+ c@ dup h# 80 and if
              h# 0f and to ep-bulk-in
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-bulk-in-mps
            else
              h# 0f and to ep-bulk-out
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-bulk-out-mps
            then
          endof
          3 of                         \ Interrupt endpoint
            pc-ptr 2+ c@ dup h# 80 and ep-intr-in 0= and if
              h# 0f and to ep-intr-in
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-intr-mps
              pc-ptr 6 + c@ dup 0= if drop d# 10 then to ep-intr-int
            else
              drop
            then
          endof
        endcase
      endof
    endcase
    pc-ptr + to pc-ptr
  repeat
;

: set-common-child-props ( adr speed mps hub-adr hub-port -- )
  4 pick 4 pick 4 pick usb-properties-xt ?dup if execute else 3drop then
  dup encode-int " reg" property
  encode-int " hub-port" property
  encode-int " hub-address" property
  encode-int " max-packet-size" property
  encode-int " usb-speed" property
  dup encode-int " assigned-address" property
  encode-int " usb-addr" property
  enum-cfgv encode-int " configuration#" property
;

\ A node without a driver, so that somebody can see the device
: attach-other ( adr speed mps hub-adr hub-port -- )
  new-device
  enum-class usb-node-name-xt ?dup if execute else drop " device" then
  device-name
  set-common-child-props
  usb-other-driver-xt ?dup if execute then
  finish-device
;

: attach-usb-child ( adr speed mps hub-adr hub-port -- )
  enum-class case
    usb-class-hub of
      new-device
      " hub" device-name
      " hub" device-type
      1 encode-int " #address-cells" property
      0 encode-int " #size-cells" property
      set-common-child-props
      " usbhub" run-fcode-module drop
      finish-device
    endof

    usb-class-msc of
      enum-sub usb-msc-subclass-scsi =
      enum-proto usb-msc-proto-bot = and
      ep-bulk-in 0<> and ep-bulk-out 0<> and if
        new-device
        " disk" device-name
        " block" device-type
        set-common-child-props
        ep-bulk-in      encode-int " bulk-in-ep" property
        ep-bulk-in-mps  encode-int " bulk-in-mps" property
        ep-bulk-out     encode-int " bulk-out-ep" property
        ep-bulk-out-mps encode-int " bulk-out-mps" property
        enum-intf       encode-int " usb-intf" property
        " usbmsc" run-fcode-module drop
        finish-device
      else
        attach-other
      then
    endof

    usb-class-hid of
      enum-sub usb-hid-subclass-boot =
      enum-proto usb-hid-proto-kbd =
      enum-proto usb-hid-proto-mouse = or and
      ep-intr-in 0<> and if
        new-device
        enum-proto usb-hid-proto-mouse = if " mouse" else " keyboard" then
        2dup device-name device-type
        set-common-child-props
        ep-intr-in  encode-int " intr-in-ep" property
        ep-intr-mps encode-int " intr-in-mps" property
        ep-intr-in  encode-int " usb-ep" property
        ep-intr-mps encode-int " usb-mps" property
        enum-intf   encode-int " usb-intf" property
        ep-intr-int encode-int " usb-interval" property
        enum-proto usb-hid-proto-mouse = if " usbmouse" else " usbhid" then
        run-fcode-module drop
        finish-device
      else
        attach-other
      then
    endof

    >r attach-other r>
  endcase
;

0 value att-adr
0 value att-spd
0 value att-hub
0 value att-hport
0 value att-clen

: ohci-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
  to att-hport to att-hub to att-spd
  usb-alloc-addr dup 0< if exit then
  to att-adr

  att-adr att-spd usb-set-address 0= if
    -1 exit
  then

  d# 64 alloc-mem to enum-buf
  enum-buf d# 64 0 fill
  att-adr att-spd 8 usb-desc-device 8 enum-buf usb-get-descriptor 0= if
    enum-buf d# 64 free-mem -1 exit
  then
  enum-buf 7 + c@ ?dup 0= if 8 then to enum-mps

  att-adr att-spd enum-mps usb-desc-device d# 18 enum-buf usb-get-descriptor 0= if
    enum-buf d# 64 free-mem -1 exit
  then
  enum-buf 4 + c@ to enum-class
  enum-buf d# 17 + c@ 0= if            \ bNumConfigurations == 0
    enum-buf d# 64 free-mem -1 exit
  then

  \ Fetch configuration descriptor header (8 bytes), then full wTotalLength
  enum-buf d# 64 0 fill
  att-adr att-spd enum-mps usb-desc-config 8 enum-buf usb-get-descriptor 0= if
    enum-buf d# 64 free-mem -1 exit
  then
  enum-buf 2+ buf-le-w@ d# 512 min to att-clen
  enum-buf d# 64 free-mem
  att-clen alloc-mem to enum-buf
  enum-buf att-clen 0 fill
  att-adr att-spd enum-mps usb-desc-config att-clen enum-buf usb-get-descriptor 0= if
    enum-buf att-clen free-mem -1 exit
  then

  enum-buf 5 + c@ to enum-cfgv
  enum-buf att-clen parse-usb-config
  enum-buf att-clen free-mem

  att-adr att-spd enum-mps enum-cfgv usb-set-configuration drop

  att-adr att-spd enum-mps att-hub att-hport attach-usb-child
  att-adr
;

: usb-attach-device ( port speed -- adr | -1 )
  swap 1+ 0 swap ohci-enumerate-port
;

: rh-scan-port ( port -- )
  dup ohci-num-ports >= if drop exit then
  dup port@ rh-ccs and 0= if
    -1 swap cells ohci-port-dev + !
    exit
  then
  \ If already attached and no connect change, leave it
  dup cells ohci-port-dev + @ -1 <>
  over port@ rh-csc and 0= and if
    drop exit
  then
  rh-csc over port!
  dup rh-enable-port
  d# 100 ms
  dup port@ rh-pes and 0= if drop exit then
  dup port@ rh-lsda and 0<> if 1 else 0 then
  over swap usb-attach-device
  swap cells ohci-port-dev + !
;

: ohci-rh-poll-ports ( -- )
  ohci-hc-intr-status opreg@ hc-int-rhsc and 0= if exit then
  hc-int-rhsc ohci-hc-intr-status opreg!
  ohci-num-ports 0 ?do
    i rh-scan-port
  loop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 & USB host controller methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  true
;

: close ( -- )
;

: control-transfer ( addr speed mps dir reqbuf reqlen databuf datalen -- fail? )
  ohci-control-xfer
;

: bulk-transfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  ohci-bulk-xfer
;

: create-intr-queue ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  ohci-create-intrq
;

: poll-intr-queue ( queue -- buf len | 0 )
  ohci-poll-intrq
;

: destroy-intr-queue ( queue -- )
  ohci-destroy-intrq
;

: alloc-usb-addr ( -- adr | -1 )
  usb-alloc-addr
;

: register-hub-port ( adr hub-addr hub-port -- )
  2drop drop
;

: usb-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
  ohci-enumerate-port
;

: poll-root-hub ( -- )
  ohci-rh-poll-ports
;

: decode-unit ( str len -- addr )
  0 -rot bounds ?do
    i c@
    dup h# 30 >= over h# 39 <= and if
      h# 30 -
    else
      dup h# 41 >= over h# 46 <= and if
        h# 37 -
      else
        dup h# 61 >= over h# 66 <= and if
          h# 57 -
        else
          drop leave
        then
      then
    then
    swap d# 16 * +
  loop
;

: encode-unit ( addr -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

: quiesce ( -- )
  ohci-opreg 0= if exit then
  \ Destroy any active interrupt queues
  ohci-max-intrq 0 do
    ohci-intrq-tab i cells + @ ?dup if
      ohci-destroy-intrq
    then
  loop
  \ Disable all schedules and interrupts
  0 ohci-hc-control opreg!
  h# ffffffff ohci-hc-intr-disable opreg!
  ohci-num-ports 0 ?do
    rh-ccs i port!                      \ ClearPortEnable
  loop
  hc-cmd-hcr ohci-hc-cmd-status opreg!
  2 ms
  0 ohci-hc-control opreg!
  0 ohci-hc-hcca opreg!
  d# 10 ms
;

headerless

\ -------------------------------------------------------------------------
\ PCI BAR mapping & OHCI hardware initialization
\ -------------------------------------------------------------------------

: ohci-cfg-bdf ( -- bdf )
  " reg" prop-int? if
    h# ffff00 and
  else
    my-space
  then
;

: enable-pci-busmaster ( -- )
  " config-w@" find-anc-method if
    >r ohci-cfg-bdf 4 + r> call-up
    6 or
    " config-w!" find-anc-method if
      >r ohci-cfg-bdf 4 + r> call-up
    else
      drop
    then
  then
;

: map-ohci-bar ( -- addr )
  " address" prop-int? if exit then
  pci-bar-xt ?dup if
    h# 10 swap execute if
      " pci-map-in" find-anc-method if
        call-up
        dup encode-int " address" property
        exit
      then
      drop 2drop drop
    then
  then
  " assigned-addresses" cur-phandle ?dup if
    get-package-property 0= if
      dup d# 20 >= if
        decode-int >r decode-int >r decode-int >r
        decode-int drop decode-int
        2drop 2drop
        r> r> r> h# 1000
        " pci-map-in" find-anc-method if
          call-up
          dup encode-int " address" property
          exit
        then
        2drop 2drop
      else
        2drop
      then
    then
  then
  0
;

0 value init-fm-iv

: ohci-hw-init ( -- )
  ohci-opreg 0= if exit then
  1 to ohci-next-addr
  ohci-port-dev ohci-max-ports cells h# ff fill
  ohci-intrq-tab ohci-max-intrq cells 0 fill

  \ Allocate page-aligned DMA pool for HCCA, periodic ED, and async scratch
  ohci-pool-alloc-sz do-dma-alloc dup to ohci-pool-raw
  dup 0= if drop exit then
  d# 255 + d# 255 invert and to ohci-pool-virt
  ohci-pool-virt ohci-pool-size do-dma-map-in to ohci-pool-phys
  ohci-pool-virt ohci-pool-size 0 fill

  pool-off-hcca pool-virt to ohci-hcca-virt
  pool-off-hcca pool-phys to ohci-hcca-phys
  pool-off-ped  pool-virt to ohci-ped-virt
  pool-off-ped  pool-phys to ohci-ped-phys

  ohci-hc-control opreg@ hc-ctrl-hcfs-mask and
  dup hc-fs-reset = if
    drop
    ohci-hc-control opreg@ hc-ctrl-rwc invert and ohci-hc-control opreg!
    d# 11999 d# 10007 d# 16 lshift or ohci-hc-fm-interval opreg!
    h# 0a001200 ohci-hc-rh-desc-a opreg!
    0 ohci-hc-rh-desc-b opreg!
    1 ms
  else
    hc-fs-operational <> if
      ohci-hc-control opreg@ hc-ctrl-hcfs-mask invert and
      hc-fs-resume or ohci-hc-control opreg!
      1 ms
    then
  then

  ohci-hc-fm-interval opreg@ to init-fm-iv
  hc-cmd-hcr ohci-hc-cmd-status opreg!
  1 ms
  init-fm-iv ohci-hc-fm-interval opreg!

  \ Initialize 32-slot periodic interrupt table to dummy periodic ED
  d# 32 0 do
    ohci-ped-phys ohci-hcca-virt i 4 * + buf-le-l!
  loop
  pool-sync

  ohci-hcca-phys ohci-hc-hcca opreg!
  ohci-hc-control opreg@
  hc-ctrl-ple or hc-ctrl-ie invert and
  ohci-hc-control opreg!

  hc-int-mie ohci-hc-intr-enable opreg!
  hc-int-mie invert ohci-hc-intr-disable opreg!
  h# ffffffff ohci-hc-intr-status opreg!

  init-fm-iv h# 3fff and d# 10 / 9 * ohci-hc-periodic-start opreg!
  ohci-hc-control opreg@
  hc-ctrl-hcfs-mask invert and hc-fs-operational or
  ohci-hc-control opreg!

  d# 100 ms

  \ Probe root hub ports
  ohci-hc-rh-desc-a opreg@ h# ff and
  ohci-max-ports min to ohci-num-ports
  ohci-num-ports 0 ?do
    i rh-enable-port
  loop
  ohci-num-ports 0 ?do
    i rh-scan-port
  loop
;

: set-keylargo-usb-props ( -- )
  " vendor-id" prop-int? if h# 106b = else false then
  " device-id" prop-int? if h# 003f = else false then and 0= if exit then
  0
  hc-parent-ph ?dup if
    child begin dup while
      " AAPL,bus-id" 2 pick get-package-property 0= if
        2drop swap 1+ swap
      then
      peer
    repeat
    drop
  then
  dup 1 and if " usb1u148" else " usb0u048" then
  encode-string " AAPL,clock-id" property
  1+ encode-int " AAPL,bus-id" property
;

: usbohci-init ( -- )
  active-pkg-xt ?dup if execute else 0 then
  dup 0= if drop my-self ?dup if ihandle>phandle else 0 then then
  to hc-phandle
  hc-phandle ?dup if
    parent-xt ?dup if execute to hc-parent-ph else drop then
  then

  " usb" device-name
  " usb" device-type
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  set-keylargo-usb-props

  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then

  enable-pci-busmaster
  map-ohci-bar to ohci-opreg
  ohci-hw-init
;

usbohci-init

end0
