\ tag: USB Enhanced Host Controller Interface (EHCI 1.0) driver
\
\ Clean-room FCode driver for PCI USB EHCI 1.0 host controllers (class 0x0c0320)
\ derived from the Intel EHCI Specification 1.0 and IEEE Std 1275-1994 USB Bus
\ Binding. Maps MMIO BAR0, reads CAPLENGTH/HCSPARAMS/HCCPARAMS, clears BIOS
\ ownership (EECP), allocates 64-byte-capable QHs/qTDs and Periodic Frame List
\ via dma-alloc / dma-map-in / dma-sync, performs HS port reset and companion
\ release, supports split transactions for FS/LS devices behind HS hubs, executes
\ control / bulk / interrupt transfers, implements quiesce controller halt, and
\ enumerates USB hub, mass-storage, and HID boot keyboard child nodes.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ EHCI 1.0 Capability & Operational register offsets
\ -------------------------------------------------------------------------

\ Capability registers (from BAR0 base)
h# 00 constant ehci-cap-caplength       \ 8-bit
h# 04 constant ehci-cap-hcsparams       \ 32-bit
h# 08 constant ehci-cap-hccparams       \ 32-bit

\ Operational registers (from ehci-opreg = BAR0 + CAPLENGTH)
h# 00 constant ehci-op-usbcmd
h# 04 constant ehci-op-usbsts
h# 08 constant ehci-op-usbintr
h# 10 constant ehci-op-ctrldssegment
h# 14 constant ehci-op-periodicbase
h# 18 constant ehci-op-asynclistaddr
h# 40 constant ehci-op-configflag
h# 44 constant ehci-op-portsc0

\ USBCMD bits
h# 00000001 constant ehci-cmd-rs        \ Run/Stop
h# 00000002 constant ehci-cmd-hcreset   \ Host Controller Reset
h# 00000010 constant ehci-cmd-pse       \ Periodic Schedule Enable
h# 00000020 constant ehci-cmd-ase       \ Asynchronous Schedule Enable
h# 00000040 constant ehci-cmd-iaad      \ Interrupt on Async Advance Doorbell
h# 00080000 constant ehci-cmd-itc8      \ Interrupt Threshold = 8 microframes

\ USBSTS bits
h# 00000020 constant ehci-sts-iaa       \ Interrupt on Async Advance (R/WC)
h# 00001000 constant ehci-sts-hch       \ HCHalted

\ PORTSC bits
h# 00000001 constant ehci-port-ccs      \ Current Connect Status
h# 00000002 constant ehci-port-csc      \ Connect Status Change (R/WC)
h# 00000004 constant ehci-port-ped      \ Port Enable/Disabled
h# 00000008 constant ehci-port-pedc     \ Port Enable Change (R/WC)
h# 00000100 constant ehci-port-pr       \ Port Reset
h# 00000c00 constant ehci-port-ls-mask  \ Line Status [11:10]
h# 00000400 constant ehci-port-ls-k     \ K-state (Low-Speed device)
h# 00001000 constant ehci-port-pp       \ Port Power
h# 00002000 constant ehci-port-po       \ Port Owner (1 = companion HC)

\ PCI configuration offsets
h# 04 constant pci-reg-command
h# 10 constant pci-reg-bar0

\ QH / qTD descriptor constants (128B QHs & 64B qTDs cover 64-bit extensions)
h# 00000001 constant ehci-ptr-term      \ Terminate
h# 00000002 constant ehci-typ-qh        \ Type = QH

h# 00000040 constant qtd-sts-halted
h# 00000080 constant qtd-sts-active
h# 0000007c constant qtd-sts-err-mask   \ Halted|DBE|Babble|XactErr|MissedMicroFrame
h# 00000000 constant qtd-pid-out
h# 00000100 constant qtd-pid-in
h# 00000200 constant qtd-pid-setup
h# 00000c00 constant qtd-cerr3
h# 80000000 constant qtd-toggle-dt

h# 00004000 constant qh-ep-dtc         \ Data Toggle Control from qTD
h# 00008000 constant qh-ep-h           \ Head of Reclamation List
h# 08000000 constant qh-ep-ctrl        \ Control Endpoint Flag (FS/LS)
h# 40000000 constant qh-ep-rl4         \ NAK Reload Count = 4
h# 40000000 constant qh-cap-mult1      \ 1 transaction per microframe

\ USB speeds
0 constant usb-speed-full
1 constant usb-speed-low
2 constant usb-speed-high

\ USB standard requests & device classes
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

\ DMA layout: 4 KiB align pad + 4 KiB Periodic List + 8 KiB QHs/qTDs + 8 KiB bounce
h# 6000 constant ehci-dma-alloc-sz
h# 5000 constant ehci-dma-size
h# 0000 constant ehci-off-fl            \ 1024 * 4B = 4096B (4 KiB aligned)
h# 1000 constant ehci-off-qh0           \ 128B idle async reclamation head QH
h# 1080 constant ehci-off-qh1           \ 128B active async QH
h# 1100 constant ehci-off-req           \ 8B SETUP packet
h# 1140 constant ehci-off-qtds          \ up to 123 * 64B qTDs
h# 3000 constant ehci-off-bounce        \ 8192B control/bulk bounce buffer

d# 128  constant ehci-qh-stride
d# 64   constant ehci-qtd-stride
d# 8    constant ehci-max-intrq
d# 16   constant ehci-max-ports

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
" parent"             (find-xt) value parent-xt
" QUIESCE-add"        (find-xt) value quiesce-add-xt
" (dma-map-in)"       (find-xt) value (dma-map-in)-xt
" (dma-map-out)"      (find-xt) value (dma-map-out)-xt
" (dma-sync)"         (find-xt) value (dma-sync)-xt
" pci-l@"             (find-xt) value pci-l@-xt
" pci-l!"             (find-xt) value pci-l!-xt
" pci-w@"             (find-xt) value pci-w@-xt
" pci-w!"             (find-xt) value pci-w!-xt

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
0 value anc-ph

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
  0 to anc-ph
  has-parent-ih? if
    my-parent ihandle>phandle
    2 pick 2 pick 2 pick find-method if
      swap to anc-ph >r 2drop r> true exit
    then
    drop
  then
  hc-parent-ph dup 0= if
    drop has-parent-ih? if my-parent ihandle>phandle else 0 then
  then
  begin ?dup while
    3dup find-method if
      >r to anc-ph 2drop r> true exit
    then
    parent-xt ?dup if execute else drop 0 then
  repeat
  2drop false
;

: call-up ( ... xt -- ... )
  has-parent-ih? if
    anc-ph my-parent ihandle>phandle = if
      my-parent call-package exit
    then
  then
  execute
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

0     value ehci-cap
0     value ehci-opreg
0     value ehci-dma-raw
0     value ehci-dma-virt
0     value ehci-dma-phys
0     value ehci-num-ports
false value ehci-ppc?
false value ehci-64ac?
1     value ehci-next-addr

create ehci-port-dev ehci-max-ports cells allot
create ehci-intrq-tab ehci-max-intrq cells allot
\ Per-device HS hub split routing: (hub-port << 8) | hub-addr
create ehci-dev-hub d# 128 cells allot

\ Interrupt queue descriptor (14 cells)
d# 14 cells constant intrq-struct-sz

: q-dma-raw@ ( q -- v ) @ ;
: q-dma-raw! ( v q -- ) ! ;
: q-dma-virt ( q -- a ) 1 cells + ;
: q-dma-phys ( q -- a ) 2 cells + ;
: q-dma-sz   ( q -- a ) 3 cells + ;
: q-td-cnt   ( q -- a ) 4 cells + ;
: q-reqsize  ( q -- a ) 5 cells + ;
: q-cur-idx  ( q -- a ) 6 cells + ;
: q-toggle   ( q -- a ) 7 cells + ;
: q-bounce   ( q -- a ) 8 cells + ;
: q-addr     ( q -- a ) 9 cells + ;
: q-ep       ( q -- a ) d# 10 cells + ;
: q-speed    ( q -- a ) d# 11 cells + ;
: q-mps      ( q -- a ) d# 12 cells + ;
: q-prev-idx ( q -- a ) d# 13 cells + ;

\ -------------------------------------------------------------------------
\ Operational register & DMA pool accessors
\ -------------------------------------------------------------------------

: opreg@ ( off -- u32 )
  ehci-opreg + le-rl@
;

: opreg! ( u32 off -- )
  ehci-opreg + le-rl!
;

: port@ ( port# -- u32 )
  4 * ehci-op-portsc0 + opreg@
;

: port! ( u32 port# -- )
  4 * ehci-op-portsc0 + opreg!
;

: dma-virt ( off -- virt )
  ehci-dma-virt +
;

: dma-phys ( off -- phys )
  ehci-dma-phys +
;

: dma-sync-all ( -- )
  ehci-dma-virt ehci-dma-phys ehci-dma-size do-dma-sync
;

: qh0-v ( -- v ) ehci-off-qh0 dma-virt ;
: qh0-p ( -- p ) ehci-off-qh0 dma-phys ;
: qh1-v ( -- v ) ehci-off-qh1 dma-virt ;
: qh1-p ( -- p ) ehci-off-qh1 dma-phys ;

: set-dev-hub ( adr hub-addr hub-port -- )
  8 lshift swap h# 7f and or
  swap h# 7f and cells ehci-dev-hub + !
;

: get-dev-hub ( adr -- hub-addr hub-port )
  h# 7f and cells ehci-dev-hub + @
  dup h# 7f and
  swap 8 rshift h# 7f and
;

\ -------------------------------------------------------------------------
\ qTD & QH construction and Asynchronous Schedule execution
\ -------------------------------------------------------------------------

0 value qtd-cursor

: alloc-async-qtd ( -- qtd-v qtd-p )
  qtd-cursor dma-virt
  dup ehci-qtd-stride 0 fill
  qtd-cursor dma-phys
  qtd-cursor ehci-qtd-stride + to qtd-cursor
;

0 value fb-v
0 value fb-p
0 value fb-len
0 value fb-idx

: fill-qtd-bufs ( qtd-v buf-phys len -- )
  to fb-len to fb-p to fb-v
  fb-len 0<= if exit then
  fb-p fb-v d# 12 + buf-le-l!
  \ Advance to next 4 KiB page boundary for buffer[1..4]
  fb-p h# fff and d# 4096 swap -       ( first-page-bytes )
  fb-len swap - to fb-len
  fb-p h# fff invert and d# 4096 + to fb-p
  1 to fb-idx
  begin fb-len 0> fb-idx 5 < and while
    fb-p fb-v d# 12 fb-idx 4 * + + buf-le-l!
    fb-p d# 4096 + to fb-p
    fb-len d# 4096 - to fb-len
    fb-idx 1+ to fb-idx
  repeat
;

0 value sq-addr
0 value sq-ep
0 value sq-spd
0 value sq-mps
0 value sq-ctrl?
0 value sq-ha
0 value sq-hp

: build-qh-common ( qh-v addr ep speed mps ctrl? periodic? -- )
  >r                                   ( qh-v addr ep speed mps ctrl?  R: per? )
  to sq-ctrl? to sq-mps to sq-spd to sq-ep to sq-addr
  dup ehci-qh-stride 0 fill

  \ Endpoint Characteristics (+0x04)
  sq-addr h# 7f and
  sq-ep h# 0f and 8 lshift or
  sq-spd 3 and d# 12 lshift or
  qh-ep-dtc or
  sq-mps h# 7ff and d# 16 lshift or
  sq-ctrl? sq-spd usb-speed-high <> and if qh-ep-ctrl or then
  r@ 0= if qh-ep-rl4 or then
  over 4 + buf-le-l!

  \ Endpoint Capabilities (+0x08): split fields for FS/LS devices behind HS hub
  qh-cap-mult1
  r> if h# 01 or then                  \ uFrame S-mask for interrupt
  sq-spd usb-speed-high <> if
    sq-addr get-dev-hub to sq-hp to sq-ha
    h# 1c00 or                         \ uFrame C-mask (microframes 2, 3, 4)
    sq-ha h# 7f and d# 16 lshift or
    sq-hp h# 7f and d# 23 lshift or
  then
  over 8 + buf-le-l!
  ehci-ptr-term over d# 20 + buf-le-l! \ overlay.alt_next_qtd = Terminate
  drop
;

: ring-async-doorbell ( -- )
  ehci-op-usbsts opreg@ ehci-sts-iaa and if
    ehci-sts-iaa ehci-op-usbsts opreg!
  then
  ehci-op-usbcmd opreg@ ehci-cmd-iaad or ehci-op-usbcmd opreg!
  d# 200 0 do
    ehci-op-usbsts opreg@ ehci-sts-iaa and if
      ehci-sts-iaa ehci-op-usbsts opreg!
      leave
    then
    1 ms
  loop
;

0 value wq-last-v
0 value wq-err?

: exec-async-qh ( first-qtd-p last-qtd-v timeout-ms -- fail? )
  ehci-op-usbsts opreg@ ehci-sts-iaa and if
    ehci-sts-iaa ehci-op-usbsts opreg!
  then
  swap to wq-last-v
  swap qh1-v d# 16 + buf-le-l!         \ qh1.overlay.next_qtd = first-qtd-p
  ehci-ptr-term qh1-v d# 20 + buf-le-l!

  \ Insert qh1 into circular async schedule: qh0 -> qh1 -> qh0
  qh0-p ehci-typ-qh or qh1-v buf-le-l!
  dma-sync-all
  qh1-p ehci-typ-qh or qh0-v buf-le-l!
  dma-sync-all

  false to wq-err?
  0 ?do
    dma-sync-all
    qh1-v d# 24 + buf-le-l@            \ overlay.token
    dup qtd-sts-err-mask and if
      drop true to wq-err? leave
    then
    drop
    wq-last-v 8 + buf-le-l@            \ last_qtd.token
    dup qtd-sts-active and 0= if
      qtd-sts-err-mask and 0<> if
        true to wq-err?
      then
      leave
    then
    drop
    1 ms
  loop

  dma-sync-all
  wq-last-v 8 + buf-le-l@ qtd-sts-active and if
    true to wq-err?
  then

  \ Unlink qh1 and wait for HC async advance doorbell before reusing qTDs
  qh0-p ehci-typ-qh or qh0-v buf-le-l!
  dma-sync-all
  ring-async-doorbell

  wq-err? if 1 else 0 then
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
0 value ct-last-v

: ehci-control-xfer ( addr speed mps dir reqbuf reqlen databuf datalen -- fail? )
  to ct-dlen to ct-dbuf
  drop to ct-req
  to ct-dir to ct-mps to ct-speed to ct-addr

  ct-dlen d# 8192 > if 1 exit then
  ct-mps 1 < if 8 to ct-mps then

  ct-req ehci-off-req dma-virt 8 move
  ct-dir 0= ct-dlen 0> and if
    ct-dbuf ehci-off-bounce dma-virt ct-dlen move
  then

  ehci-off-qtds to qtd-cursor

  \ 1. SETUP qTD (dt = 0)
  alloc-async-qtd to ct-first-p to ct-first-v
  ct-first-v to ct-last-v
  ehci-ptr-term ct-last-v buf-le-l!
  ehci-ptr-term ct-last-v 4 + buf-le-l!
  qtd-sts-active qtd-pid-setup or qtd-cerr3 or 8 d# 16 lshift or
  ct-last-v 8 + buf-le-l!
  ct-last-v ehci-off-req dma-phys 8 fill-qtd-bufs

  \ 2. Optional DATA qTD (dt = 1, up to 8 KiB fits in 1 qTD via buf_ptr[0..4])
  ct-dlen 0> if
    alloc-async-qtd                    ( qtd-v qtd-p )
    ct-last-v buf-le-l!
    to ct-last-v
    ehci-ptr-term ct-last-v buf-le-l!
    ehci-ptr-term ct-last-v 4 + buf-le-l!
    qtd-toggle-dt qtd-sts-active or qtd-cerr3 or
    ct-dir if qtd-pid-in else qtd-pid-out then or
    ct-dlen d# 16 lshift or
    ct-last-v 8 + buf-le-l!
    ct-last-v ehci-off-bounce dma-phys ct-dlen fill-qtd-bufs
  then

  \ 3. STATUS qTD (dt = 1, 0 bytes, opposite PID)
  alloc-async-qtd                      ( qtd-v qtd-p )
  ct-last-v buf-le-l!
  to ct-last-v
  ehci-ptr-term ct-last-v buf-le-l!
  ehci-ptr-term ct-last-v 4 + buf-le-l!
  qtd-toggle-dt qtd-sts-active or qtd-cerr3 or
  ct-dir if qtd-pid-out else qtd-pid-in then or
  ct-last-v 8 + buf-le-l!

  qh1-v ct-addr 0 ct-speed ct-mps true false build-qh-common

  ct-first-p ct-last-v d# 2000 exec-async-qh  ( fail? )

  dup 0= ct-dir 0<> and ct-dlen 0> and if
    dma-sync-all
    ehci-off-bounce dma-virt ct-dbuf ct-dlen move
  then
;

0 value bk-ep
0 value bk-tog-adr
0 value bk-fin?
0 value bk-total
0 value bk-done
0 value bk-batch
0 value bk-tog
0 value bk-fail?

: ehci-bulk-chunk ( len -- fail? )
  to ct-dlen
  ehci-off-qtds to qtd-cursor
  alloc-async-qtd to ct-first-p to ct-first-v
  ct-first-v to ct-last-v

  ehci-ptr-term ct-last-v buf-le-l!
  ehci-ptr-term ct-last-v 4 + buf-le-l!
  qtd-sts-active qtd-cerr3 or
  ct-dir if qtd-pid-in else qtd-pid-out then or
  ct-dlen d# 16 lshift or
  bk-tog if qtd-toggle-dt or then
  ct-last-v 8 + buf-le-l!
  ct-last-v ehci-off-bounce dma-phys ct-dlen fill-qtd-bufs

  qh1-v ct-addr bk-ep ct-speed ct-mps false false build-qh-common
  ct-first-p ct-last-v d# 2000 exec-async-qh

  \ Read back post-transfer data toggle from QH overlay token bit 31
  qh1-v d# 24 + buf-le-l@ qtd-toggle-dt and 0<> if 1 else 0 then to bk-tog
;

: ehci-bulk-xfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  to bk-fin? to bk-total to ct-dbuf to bk-tog-adr
  to ct-dir to ct-mps to ct-speed to bk-ep to ct-addr

  ct-mps 1 < if d# 512 to ct-mps then
  bk-tog-adr @ 0<> if 1 else 0 then to bk-tog
  0 to bk-done
  0 to bk-fail?

  begin bk-done bk-total < bk-fail? 0= and while
    bk-total bk-done - d# 8192 min to bk-batch

    ct-dir 0= if
      ct-dbuf bk-done + ehci-off-bounce dma-virt bk-batch move
    then

    bk-batch ehci-bulk-chunk to bk-fail?
    bk-fail? 0= if
      ct-dir 0<> if
        ehci-off-bounce dma-virt ct-dbuf bk-done + bk-batch move
      then
      bk-done bk-batch + to bk-done
    then
  repeat

  bk-fail? 0= bk-fin? and if
    bk-total ct-mps mod 0= if
      0 ehci-bulk-chunk to bk-fail?
    then
  then

  bk-tog bk-tog-adr !
  bk-fail?
;

\ -------------------------------------------------------------------------
\ Periodic Interrupt Queue management
\ -------------------------------------------------------------------------

: rebuild-periodic-list ( -- )
  ehci-ptr-term                        ( next-ptr )
  ehci-max-intrq 1- 0 swap do
    ehci-intrq-tab i cells + @ ?dup if
      dup q-dma-virt @
      rot swap buf-le-l!
      q-dma-phys @ ehci-typ-qh or
    then
  -1 +loop

  \ Link every 8th frame (8 ms polling cadence) to periodic QH chain
  d# 1024 0 do
    dup ehci-off-fl i 4 * + dma-virt buf-le-l!
  8 +loop
  drop
  dma-sync-all

  \ Enable Periodic Schedule when at least one interrupt queue is active
  ehci-off-fl dma-virt buf-le-l@ ehci-ptr-term and if
    ehci-op-usbcmd opreg@ ehci-cmd-pse invert and ehci-op-usbcmd opreg!
  else
    ehci-op-usbcmd opreg@ ehci-cmd-pse or ehci-op-usbcmd opreg!
  then
;

: intrq-register ( q -- ok? )
  ehci-max-intrq 0 do
    ehci-intrq-tab i cells + @ 0= if
      ehci-intrq-tab i cells + !
      true unloop exit
    then
  loop
  drop false
;

: intrq-unregister ( q -- )
  ehci-max-intrq 0 do
    ehci-intrq-tab i cells + @ over = if
      0 ehci-intrq-tab i cells + !
    then
  loop
  drop
;

0 value iq-q
0 value iq-cnt
0 value iq-rsz
0 value iq-base-v
0 value iq-base-p
0 value iq-td-off

: arm-intr-qtd ( q idx -- )
  to iq-td-off to iq-q
  iq-q q-dma-virt @ ehci-qh-stride + iq-td-off ehci-qtd-stride * +
  dup ehci-qtd-stride 0 fill
  ehci-ptr-term over buf-le-l!
  ehci-ptr-term over 4 + buf-le-l!
  qtd-sts-active qtd-pid-in or qtd-cerr3 or
  iq-q q-reqsize @ d# 16 lshift or
  iq-q q-toggle @ if qtd-toggle-dt or then
  over 8 + buf-le-l!
  iq-q q-dma-phys @ ehci-qh-stride + iq-q q-td-cnt @ ehci-qtd-stride * +
  iq-td-off iq-q q-reqsize @ * +
  iq-q q-reqsize @ fill-qtd-bufs
  iq-q q-toggle @ 1 xor iq-q q-toggle !
;

: ehci-create-intrq ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  drop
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
  0 iq-q q-cur-idx !
  iq-cnt 1- iq-q q-prev-idx !
  0 iq-q q-toggle !

  \ Layout: [QH: 128B] [cnt * 64B qTDs] [cnt * reqsize data] + 64B align pad
  ehci-qh-stride iq-cnt ehci-qtd-stride * + iq-cnt iq-rsz * + d# 64 +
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

  iq-base-v iq-q q-addr @ iq-q q-ep @ iq-q q-speed @ iq-q q-mps @
  false true build-qh-common

  iq-cnt 0 ?do
    iq-q i arm-intr-qtd
  loop
  iq-cnt 1- 0 ?do
    iq-base-p ehci-qh-stride + i 1+ ehci-qtd-stride * +
    iq-base-v ehci-qh-stride + i ehci-qtd-stride * + buf-le-l!
  loop

  iq-base-p ehci-qh-stride + iq-base-v d# 16 + buf-le-l!
  ehci-ptr-term iq-base-v d# 20 + buf-le-l!
  iq-base-v iq-base-p iq-q q-dma-sz @ d# 64 - do-dma-sync

  rebuild-periodic-list
  iq-q
;

0 value pq-q
0 value pq-idx
0 value pq-td-v
0 value pq-td-p
0 value pq-prev-v

: ehci-poll-intrq ( queue -- buf len | 0 )
  to pq-q
  pq-q 0= if 0 exit then

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 64 - do-dma-sync

  pq-q q-cur-idx @ to pq-idx
  pq-q q-dma-virt @ ehci-qh-stride + pq-idx ehci-qtd-stride * + to pq-td-v
  pq-td-v 8 + buf-le-l@

  dup qtd-sts-active and if
    drop 0 exit
  then

  qtd-sts-err-mask and 0= if
    pq-q q-dma-virt @ ehci-qh-stride + pq-q q-td-cnt @ ehci-qtd-stride * +
    pq-idx pq-q q-reqsize @ * +
    pq-q q-bounce @ pq-q q-reqsize @ move
    true
  else
    false
  then
  >r

  pq-q pq-idx arm-intr-qtd
  pq-q q-dma-phys @ ehci-qh-stride + pq-idx ehci-qtd-stride * + to pq-td-p

  pq-q q-prev-idx @ to iq-td-off
  pq-q q-dma-virt @ ehci-qh-stride + iq-td-off ehci-qtd-stride * + to pq-prev-v
  pq-td-p pq-prev-v buf-le-l!

  pq-q q-dma-virt @ d# 16 + buf-le-l@ ehci-ptr-term and if
    pq-td-p pq-q q-dma-virt @ d# 16 + buf-le-l!
  then

  pq-idx pq-q q-prev-idx !
  pq-idx 1+ pq-q q-td-cnt @ mod pq-q q-cur-idx !

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 64 - do-dma-sync

  r> if
    pq-q q-bounce @ pq-q q-reqsize @
  else
    0
  then
;

: ehci-destroy-intrq ( queue -- )
  dup 0= if drop exit then
  to pq-q
  pq-q intrq-unregister
  rebuild-periodic-list
  2 ms

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 64 - do-dma-map-out
  pq-q q-dma-raw@ pq-q q-dma-sz @ do-dma-free
  pq-q q-bounce @ ?dup if pq-q q-reqsize @ free-mem then
  pq-q intrq-struct-sz free-mem
;

\ -------------------------------------------------------------------------
\ USB device enumeration (Hub / Mass Storage / HID boot keyboard and mouse)
\ -------------------------------------------------------------------------

0 value enum-adr
0 value enum-spd
0 value enum-mps
0 value enum-class
0 value enum-sub
0 value enum-proto
0 value enum-intf
0 value enum-cfgv
0 value enum-buf
0 value enum-clen

0 value ep-intr-in
0 value ep-intr-mps
0 value ep-intr-int
0 value ep-bulk-in
0 value ep-bulk-in-mps
0 value ep-bulk-out
0 value ep-bulk-out-mps

: usb-alloc-addr ( -- adr | -1 )
  ehci-next-addr dup d# 127 > if
    drop -1 exit
  then
  dup 1+ to ehci-next-addr
;

: usb-set-address ( adr speed -- ok? )
  to enum-spd to enum-adr
  8 alloc-mem >r
  r@ 8 0 fill
  h# 00 r@ c!
  usb-req-set-address r@ 1+ c!
  enum-adr r@ 2+ buf-le-w!
  d# 50 ms
  0 enum-spd enum-spd usb-speed-high = if d# 64 else 8 then
  0 r@ 8 0 0 ehci-control-xfer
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
  enum-adr enum-spd enum-mps 1 r@ 8 gd-buf gd-len ehci-control-xfer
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
  enum-adr enum-spd enum-mps 0 r@ 8 0 0 ehci-control-xfer
  r> 8 free-mem
  0=
;

0 value pc-ptr
0 value pc-end

: parse-usb-config ( cfg-buf cfg-len -- )
  over + to pc-end
  dup c@ + to pc-ptr
  0 to enum-class
  0 to enum-sub
  0 to enum-proto
  0 to enum-intf
  0 to ep-intr-in
  8 to ep-intr-mps
  d# 10 to ep-intr-int
  0 to ep-bulk-in
  d# 512 to ep-bulk-in-mps
  0 to ep-bulk-out
  d# 512 to ep-bulk-out-mps

  begin pc-ptr pc-end u< while
    pc-ptr c@ dup 2 < if drop exit then
    pc-ptr 1+ c@ case
      4 of
        enum-class 0= if
          pc-ptr 2+ c@ to enum-intf
          pc-ptr 5 + c@ to enum-class
          pc-ptr 6 + c@ to enum-sub
          pc-ptr 7 + c@ to enum-proto
        then
      endof
      5 of
        pc-ptr 3 + c@ h# 03 and case
          2 of
            pc-ptr 2+ c@ dup h# 80 and if
              h# 0f and to ep-bulk-in
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-bulk-in-mps
            else
              h# 0f and to ep-bulk-out
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-bulk-out-mps
            then
          endof
          3 of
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
0 value att-mps
0 value att-hub
0 value att-hport

: ehci-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
  to att-hport to att-hub to att-spd
  usb-alloc-addr dup 0< if exit then
  to att-adr

  \ Register split-transaction hub routing for both addr 0 and assigned addr
  0       att-hub att-hport set-dev-hub
  att-adr att-hub att-hport set-dev-hub

  att-adr att-spd usb-set-address 0= if
    -1 exit
  then

  att-spd usb-speed-high = if d# 64 else 8 then to att-mps
  d# 64 alloc-mem to enum-buf
  enum-buf d# 64 0 fill
  att-adr att-spd att-mps usb-desc-device 8 enum-buf usb-get-descriptor 0= if
    enum-buf d# 64 free-mem -1 exit
  then
  enum-buf 7 + c@ ?dup 0<> if to att-mps then

  att-adr att-spd att-mps usb-desc-device d# 18 enum-buf usb-get-descriptor 0= if
    enum-buf d# 64 free-mem -1 exit
  then
  enum-buf 4 + c@ to enum-class
  enum-buf d# 17 + c@ 0= if
    enum-buf d# 64 free-mem -1 exit
  then

  enum-buf d# 64 0 fill
  att-adr att-spd att-mps usb-desc-config 8 enum-buf usb-get-descriptor 0= if
    enum-buf d# 64 free-mem -1 exit
  then
  enum-buf 2+ buf-le-w@ d# 512 min to enum-clen
  enum-buf d# 64 free-mem
  enum-clen alloc-mem to enum-buf
  enum-buf enum-clen 0 fill
  att-adr att-spd att-mps usb-desc-config enum-clen enum-buf usb-get-descriptor 0= if
    enum-buf enum-clen free-mem -1 exit
  then

  enum-buf 5 + c@ to enum-cfgv
  enum-buf enum-clen parse-usb-config
  enum-buf enum-clen free-mem

  att-adr att-spd att-mps enum-cfgv usb-set-configuration drop

  att-adr att-spd att-mps att-hub att-hport attach-usb-child
  att-adr
;

\ -------------------------------------------------------------------------
\ Root hub port reset, companion handoff, & scanning
\ -------------------------------------------------------------------------

: ehci-release-companion ( port -- )
  dup port@ ehci-port-po or
  ehci-port-csc ehci-port-pedc or invert and
  swap port!
;

: ehci-reset-port ( port -- hs-ok? )
  dup port@ ehci-port-ls-mask and ehci-port-ls-k = if
    ehci-release-companion false exit
  then

  \ Assert Port Reset (PR = 1, PED = 0), wait 50ms, then clear PR
  dup port@ ehci-port-ped ehci-port-csc or ehci-port-pedc or invert and
  ehci-port-pr or over port!
  d# 50 ms
  dup port@ ehci-port-pr ehci-port-csc or ehci-port-pedc or invert and
  over port!
  2 ms

  d# 20 0 do
    dup port@ ehci-port-pr and 0= if leave then
    1 ms
  loop

  dup port@ ehci-port-ped and 0= if
    dup port@ ehci-port-ccs and if
      ehci-release-companion
    else
      drop
    then
    false exit
  then
  drop true
;

: rh-scan-port ( port -- )
  dup ehci-num-ports >= if drop exit then
  dup port@ dup ehci-port-po and if 2drop exit then
  ehci-port-ccs and 0= if
    -1 swap cells ehci-port-dev + !
    exit
  then
  dup cells ehci-port-dev + @ -1 <>
  over port@ ehci-port-csc and 0= and if
    drop exit
  then

  \ Clear CSC/PEDC status change bits
  dup port@ ehci-port-csc ehci-port-pedc or or over port!
  dup ehci-reset-port 0= if drop exit then

  usb-speed-high 0 2 pick 1+ ehci-enumerate-port
  swap cells ehci-port-dev + !
;

: ehci-rh-poll-ports ( -- )
  ehci-num-ports 0 ?do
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
  ehci-control-xfer
;

: bulk-transfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  ehci-bulk-xfer
;

: create-intr-queue ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  ehci-create-intrq
;

: poll-intr-queue ( queue -- buf len | 0 )
  ehci-poll-intrq
;

: destroy-intr-queue ( queue -- )
  ehci-destroy-intrq
;

: alloc-usb-addr ( -- adr | -1 )
  usb-alloc-addr
;

: register-hub-port ( adr hub-addr hub-port -- )
  set-dev-hub
;

: usb-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
  ehci-enumerate-port
;

: poll-root-hub ( -- )
  ehci-rh-poll-ports
;

0 value du-val

: decode-unit ( str len -- addr )
  0 to du-val
  0 ?do
    dup i + c@
    dup h# 30 >= over h# 39 <= and if
      h# 30 - du-val d# 16 * + to du-val
    else
      dup h# 41 >= over h# 46 <= and if
        h# 37 - du-val d# 16 * + to du-val
      else
        dup h# 61 >= over h# 66 <= and if
          h# 57 - du-val d# 16 * + to du-val
        else
          drop leave
        then
      then
    then
  loop
  drop du-val
;

: encode-unit ( addr -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

: quiesce ( -- )
  ehci-opreg 0= if exit then
  ehci-max-intrq 0 do
    ehci-intrq-tab i cells + @ ?dup if
      ehci-destroy-intrq
    then
  loop
  ehci-op-usbcmd opreg@
  ehci-cmd-rs ehci-cmd-ase or ehci-cmd-pse or invert and
  ehci-op-usbcmd opreg!
  d# 20 0 do
    ehci-op-usbsts opreg@ ehci-sts-hch and if leave then
    1 ms
  loop
  0 ehci-op-configflag opreg!
  0 ehci-op-usbintr opreg!
  ehci-cmd-hcreset ehci-op-usbcmd opreg!
  d# 20 0 do
    ehci-op-usbcmd opreg@ ehci-cmd-hcreset and 0= if leave then
    1 ms
  loop
  0 ehci-op-periodicbase opreg!
  0 ehci-op-asynclistaddr opreg!
;

headerless

\ -------------------------------------------------------------------------
\ PCI BAR0 mapping, BIOS handoff, & EHCI initialization
\ -------------------------------------------------------------------------

: ehci-cfg-bdf ( -- bdf )
  " reg" prop-int? if
    h# ffff00 and
  else
    my-space
  then
;

: pci-cfg-w@ ( reg -- val )
  " config-w@" find-anc-method if
    >r ehci-cfg-bdf + r> call-up exit
  then
  pci-w@-xt ?dup if
    ehci-cfg-bdf 8 rshift h# ffff and rot rot execute exit
  then
  drop 0
;

: pci-cfg-w! ( val reg -- )
  " config-w!" find-anc-method if
    >r ehci-cfg-bdf + r> call-up exit
  then
  pci-w!-xt ?dup if
    ehci-cfg-bdf 8 rshift h# ffff and -rot rot execute exit
  then
  2drop
;

: pci-cfg-l@ ( reg -- val )
  " config-l@" find-anc-method if
    >r ehci-cfg-bdf + r> call-up exit
  then
  pci-l@-xt ?dup if
    ehci-cfg-bdf 8 rshift h# ffff and rot rot execute exit
  then
  drop 0
;

: pci-cfg-l! ( val reg -- )
  " config-l!" find-anc-method if
    >r ehci-cfg-bdf + r> call-up exit
  then
  pci-l!-xt ?dup if
    ehci-cfg-bdf 8 rshift h# ffff and -rot rot execute exit
  then
  2drop
;

: ehci-pci-setup ( -- )
  \ Enable Memory Space (bit 1) and Bus Master (bit 2)
  pci-reg-command pci-cfg-w@ 6 or pci-reg-command pci-cfg-w!
;

: map-ehci-bar0 ( -- addr )
  " address" prop-int? if exit then
  pci-bar-xt ?dup if
    pci-reg-bar0 swap execute if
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

0 value ehci-eecp

: ehci-take-ownership ( -- )
  ehci-cap ehci-cap-hccparams + le-rl@
  dup 1 and 0<> to ehci-64ac?
  8 rshift h# ff and to ehci-eecp
  ehci-eecp h# 40 < if exit then
  ehci-eecp pci-cfg-l@
  dup h# ff and 1 = if
    dup h# 00010000 and if             \ BIOS Owned Semaphore set
      h# 01000000 or ehci-eecp pci-cfg-l!
      d# 20 0 do
        ehci-eecp pci-cfg-l@ h# 00010000 and 0= if leave then
        1 ms
      loop
    else
      drop
    then
  else
    drop
  then
;

: ehci-hw-init ( -- )
  ehci-cap 0= if exit then
  ehci-cap ehci-cap-caplength + rb@ ehci-cap + to ehci-opreg
  ehci-cap ehci-cap-hcsparams + le-rl@
  dup h# 0f and ehci-max-ports min to ehci-num-ports
  h# 10 and 0<> to ehci-ppc?

  ehci-take-ownership

  1 to ehci-next-addr
  ehci-port-dev ehci-max-ports cells h# ff fill
  ehci-intrq-tab ehci-max-intrq cells 0 fill
  ehci-dev-hub d# 128 cells 0 fill

  \ Stop and reset EHCI controller
  ehci-op-usbcmd opreg@ ehci-cmd-rs invert and ehci-op-usbcmd opreg!
  d# 20 0 do
    ehci-op-usbsts opreg@ ehci-sts-hch and if leave then
    1 ms
  loop
  ehci-cmd-hcreset ehci-op-usbcmd opreg!
  d# 50 0 do
    ehci-op-usbcmd opreg@ ehci-cmd-hcreset and 0= if leave then
    1 ms
  loop

  ehci-64ac? if
    0 ehci-op-ctrldssegment opreg!
  then
  0 ehci-op-usbintr opreg!

  ehci-dma-alloc-sz do-dma-alloc dup to ehci-dma-raw
  dup 0= if drop exit then
  h# fff + h# fff invert and to ehci-dma-virt
  ehci-dma-virt ehci-dma-size do-dma-map-in to ehci-dma-phys
  ehci-dma-virt ehci-dma-size 0 fill

  \ Initialize Periodic Frame List to Terminate (1)
  d# 1024 0 do
    ehci-ptr-term ehci-off-fl i 4 * + dma-virt buf-le-l!
  loop

  \ Initialize idle Async Reclamation Head QH0 (H=1, self-loop, halted)
  qh0-p ehci-typ-qh or qh0-v buf-le-l!
  qh-ep-h qh-ep-dtc or qh0-v 4 + buf-le-l!
  qh-cap-mult1 qh0-v 8 + buf-le-l!
  ehci-ptr-term qh0-v d# 16 + buf-le-l!
  ehci-ptr-term qh0-v d# 20 + buf-le-l!
  qtd-sts-halted qh0-v d# 24 + buf-le-l!
  dma-sync-all

  ehci-off-fl dma-phys ehci-op-periodicbase opreg!
  qh0-p ehci-op-asynclistaddr opreg!

  \ Start controller with Async Schedule enabled, then route ports to EHCI
  ehci-cmd-itc8 ehci-cmd-ase or ehci-cmd-rs or ehci-op-usbcmd opreg!
  1 ehci-op-configflag opreg!
  d# 20 ms

  ehci-ppc? if
    ehci-num-ports 0 ?do
      i port@ ehci-port-pp or i port!
    loop
    d# 20 ms
  then

  ehci-rh-poll-ports
;

: usbehci-init ( -- )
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

  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then

  ehci-pci-setup
  map-ehci-bar0 to ehci-cap
  ehci-hw-init
;

usbehci-init

end0
