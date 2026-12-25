\ tag: USB Universal Host Controller Interface (UHCI 1.1) driver
\
\ Clean-room FCode driver for PCI USB UHCI 1.1 host controllers (class 0x0c0300)
\ derived from the Intel UHCI Design Guide 1.1 and IEEE Std 1275-1994 USB Bus
\ Binding. Allocates the 1024-entry Frame List, QH/TD descriptor pool, and
\ bounce buffer via dma-alloc / dma-map-in / dma-sync, disables legacy SMI
\ support (USBLEGSUP), resets root hub ports, executes control / bulk /
\ interrupt transfers, implements quiesce controller halt, and enumerates
\ USB hub, mass-storage, and HID boot keyboard child nodes.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ UHCI 1.1 I/O register offsets & bit definitions
\ -------------------------------------------------------------------------

h# 00 constant uhci-usbcmd              \ 16-bit R/W
h# 02 constant uhci-usbsts              \ 16-bit R/WC
h# 04 constant uhci-usbintr             \ 16-bit R/W
h# 06 constant uhci-frnum               \ 16-bit R/W
h# 08 constant uhci-frbaseadd           \ 32-bit R/W
h# 0c constant uhci-sofmod              \ 8-bit R/W
h# 10 constant uhci-portsc1             \ 16-bit R/WC
h# 12 constant uhci-portsc2             \ 16-bit R/WC

\ USBCMD bits
h# 0001 constant uhci-cmd-rs            \ Run/Stop
h# 0002 constant uhci-cmd-hcreset       \ Host Controller Reset
h# 0004 constant uhci-cmd-greset        \ Global Reset
h# 0040 constant uhci-cmd-cf            \ Configure Flag
h# 0080 constant uhci-cmd-maxp          \ Max Packet = 64 bytes

\ USBSTS bits
h# 0020 constant uhci-sts-hch           \ Host Controller Halted

\ PORTSC bits
h# 0001 constant uhci-port-ccs          \ Current Connect Status
h# 0002 constant uhci-port-csc          \ Connect Status Change (R/WC)
h# 0004 constant uhci-port-pe           \ Port Enabled
h# 0008 constant uhci-port-pec          \ Port Enable Change (R/WC)
h# 0080 constant uhci-port-valid        \ Always 1 on valid UHCI port
h# 0100 constant uhci-port-lsda         \ Low-Speed Device Attached
h# 0200 constant uhci-port-pr           \ Port Reset

\ PCI configuration offsets
h# 04 constant pci-reg-command
h# 20 constant pci-reg-bar4
h# c0 constant pci-reg-usblegsup

\ Frame List / QH / TD flags
h# 00000001 constant uhci-ptr-term      \ Terminate
h# 00000002 constant uhci-ptr-qh        \ QH Select
h# 00000004 constant uhci-ptr-vf        \ Depth-First

h# 00800000 constant td-ctrl-active
h# 00400000 constant td-ctrl-stall
h# 00360000 constant td-ctrl-err-mask   \ DBE | Babble | CRC/Timeout | Bitstuff
h# 04000000 constant td-ctrl-ls
h# 18000000 constant td-ctrl-cerr3
h# 20000000 constant td-ctrl-spd

h# 2d constant usb-pid-setup
h# 69 constant usb-pid-in
h# e1 constant usb-pid-out

\ USB standard requests & device classes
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

\ DMA layout: 4 KiB align pad + 4 KiB Frame List + 4 KiB QH/TD pool + 4 KiB bounce
h# 4000 constant uhci-dma-alloc-sz
h# 3000 constant uhci-dma-size
h# 0000 constant uhci-off-fl            \ 1024 * 4B = 4096B (4 KiB aligned)
h# 1000 constant uhci-off-skel-qh       \ 16B periodic skeleton QH
h# 1010 constant uhci-off-async-qh      \ 16B async QH
h# 1020 constant uhci-off-req           \ 8B SETUP packet
h# 1040 constant uhci-off-tds           \ up to 126 * 32B TDs
h# 2000 constant uhci-off-bounce        \ 4096B control/bulk bounce buffer

d# 32   constant uhci-td-stride
d# 64   constant uhci-max-batch-tds
d# 8    constant uhci-max-intrq
2       constant uhci-max-ports

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness / I/O helpers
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
" iow@"               (find-xt) value iow@-xt
" iow!"               (find-xt) value iow!-xt
" iol@"               (find-xt) value iol@-xt
" iol!"               (find-xt) value iol!-xt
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

0 value anc-ph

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

0     value uhci-base
false value uhci-mmio?
0     value uhci-dma-raw
0     value uhci-dma-virt
0     value uhci-dma-phys
0     value uhci-num-ports
1     value uhci-next-addr

create uhci-port-dev uhci-max-ports cells allot
create uhci-intrq-tab uhci-max-intrq cells allot

\ Interrupt queue descriptor (14 cells):
\   +0: dma-raw, +1: dma-virt, +2: dma-phys, +3: dma-sz,
\   +4: td-cnt, +5: reqsize, +6: cur-idx, +7: toggle,
\   +8: bounce, +9: addr, +10: ep, +11: speed, +12: mps, +13: prev-idx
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
\ Register & DMA pool accessors (supports both PIO ports & mapped MMIO)
\ -------------------------------------------------------------------------

: uhci-w@ ( off -- u16 )
  uhci-base +
  uhci-mmio? if
    le-rw@
  else
    iow@-xt ?dup if execute else drop 0 then
    h# ffff and
  then
;

: uhci-w! ( u16 off -- )
  uhci-base +
  uhci-mmio? if
    le-rw!
  else
    iow!-xt ?dup if execute else 2drop then
  then
;

: uhci-l@ ( off -- u32 )
  uhci-base +
  uhci-mmio? if
    le-rl@
  else
    iol@-xt ?dup if execute else drop 0 then
    u32-mask and
  then
;

: uhci-l! ( u32 off -- )
  uhci-base +
  uhci-mmio? if
    le-rl!
  else
    iol!-xt ?dup if execute else 2drop then
  then
;

: port-off ( port# -- reg )
  2* uhci-portsc1 +
;

: port@ ( port# -- u16 )
  port-off uhci-w@
;

: port! ( u16 port# -- )
  port-off uhci-w!
;

: dma-virt ( off -- virt )
  uhci-dma-virt +
;

: dma-phys ( off -- phys )
  uhci-dma-phys +
;

: dma-sync-all ( -- )
  uhci-dma-virt uhci-dma-phys uhci-dma-size do-dma-sync
;

: skel-qh-v  ( -- v ) uhci-off-skel-qh  dma-virt ;
: skel-qh-p  ( -- p ) uhci-off-skel-qh  dma-phys ;
: async-qh-v ( -- v ) uhci-off-async-qh dma-virt ;
: async-qh-p ( -- p ) uhci-off-async-qh dma-phys ;

\ -------------------------------------------------------------------------
\ TD construction & async transfer engine
\ -------------------------------------------------------------------------

0 value td-cursor
0 value td-v-tmp
0 value td-p-tmp

: alloc-async-td ( -- td-virt td-phys )
  td-cursor dma-virt
  dup uhci-td-stride 0 fill
  td-cursor dma-phys
  td-cursor uhci-td-stride + to td-cursor
;

\ Build token dword: PID | (addr<<8) | (ep<<15) | (toggle<<19) | (maxlen<<21)
: make-uhci-token ( pid addr ep toggle len -- token )
  dup 0= if
    drop h# 7ff
  else
    1- h# 7ff and
  then
  d# 21 lshift >r                      ( pid addr ep tog  R: lenbits )
  if h# 80000 else 0 then              ( pid addr ep togbit )
  swap h# 0f and d# 15 lshift or
  swap h# 7f and 8 lshift or
  or r> or
;

\ Build ctrl_status dword: ActLen=0x7ff | Active | CERR=3 | [LS] | [SPD]
: make-uhci-ctrl ( speed spd? -- ctrl )
  h# 7ff td-ctrl-active or td-ctrl-cerr3 or
  swap if td-ctrl-spd or then
  swap if td-ctrl-ls  or then
;

: fill-async-td ( td-v link-p ctrl token buf-p -- )
  >r >r >r                             ( td-v link-p  R: buf-p token ctrl )
  over buf-le-l!
  r> over 4 + buf-le-l!
  r> over 8 + buf-le-l!
  r> swap d# 12 + buf-le-l!
;

\ Wait until async-qh reaches Terminate or any TD stops with an error
0 value wt-first-v
0 value wt-last-v
0 value wt-cur-v
0 value wt-err?
0 value wt-done?

: wait-async-qh ( first-td-v last-td-v timeout-ms -- fail? )
  swap to wt-last-v
  swap to wt-first-v                   ( timeout )
  false to wt-err?
  false to wt-done?
  0 ?do
    dma-sync-all
    async-qh-v 4 + buf-le-l@ uhci-ptr-term and if
      true to wt-done?
    then
    wt-done? 0= if
      wt-first-v to wt-cur-v
      begin wt-cur-v wt-last-v u<= while
        wt-cur-v 4 + buf-le-l@
        dup td-ctrl-active and 0= if
          td-ctrl-stall td-ctrl-err-mask or and 0<> if
            true to wt-err?
            true to wt-done?
          then
        else
          drop
        then
        wt-cur-v uhci-td-stride + to wt-cur-v
      repeat
    then
    wt-done? if leave then
    1 ms
  loop
  dma-sync-all
  wt-err? 0= if
    wt-first-v to wt-cur-v
    begin wt-cur-v wt-last-v u<= while
      wt-cur-v 4 + buf-le-l@
      dup td-ctrl-active and 0= if
        td-ctrl-stall td-ctrl-err-mask or and 0<> if
          true to wt-err?
        then
      else
        drop
      then
      wt-cur-v uhci-td-stride + to wt-cur-v
    repeat
    async-qh-v 4 + buf-le-l@ uhci-ptr-term and 0= if
      wt-last-v 4 + buf-le-l@ td-ctrl-active and if
        true to wt-err?
      then
    then
  then
  uhci-ptr-term async-qh-v 4 + buf-le-l!
  dma-sync-all
  wt-err? if 1 else 0 then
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
0 value ct-tog
0 value ct-rem
0 value ct-off
0 value ct-chunk

: uhci-control-xfer ( addr speed mps dir reqbuf reqlen databuf datalen -- fail? )
  to ct-dlen to ct-dbuf
  drop to ct-req                       \ reqlen is always 8
  to ct-dir to ct-mps to ct-speed to ct-addr

  ct-dlen d# 4096 > if 1 exit then
  ct-mps 1 < if 8 to ct-mps then

  ct-req uhci-off-req dma-virt 8 move
  ct-dir 0= ct-dlen 0> and if
    ct-dbuf uhci-off-bounce dma-virt ct-dlen move
  then

  uhci-off-tds to td-cursor
  alloc-async-td to ct-first-p to ct-first-v
  ct-first-v to ct-last-v

  \ 1. SETUP TD (toggle = 0)
  ct-last-v
  uhci-ptr-term
  ct-speed false make-uhci-ctrl
  usb-pid-setup ct-addr 0 0 8 make-uhci-token
  uhci-off-req dma-phys
  fill-async-td

  \ 2. DATA TDs (DATA1, alternating toggle)
  1 to ct-tog
  ct-dlen to ct-rem
  0 to ct-off
  begin ct-rem 0> while
    ct-rem ct-mps min to ct-chunk
    alloc-async-td                     ( td-v td-p )
    uhci-ptr-vf or ct-last-v buf-le-l! \ link previous TD -> this TD
    to ct-last-v
    ct-last-v
    uhci-ptr-term
    ct-speed ct-dir 0<> make-uhci-ctrl
    ct-dir if usb-pid-in else usb-pid-out then
    ct-addr 0 ct-tog ct-chunk make-uhci-token
    uhci-off-bounce ct-off + dma-phys
    fill-async-td

    ct-tog 1 xor to ct-tog
    ct-off ct-chunk + to ct-off
    ct-rem ct-chunk - to ct-rem
  repeat

  \ 3. STATUS TD (opposite direction, DATA1, 0-byte)
  alloc-async-td                       ( td-v td-p )
  uhci-ptr-vf or ct-last-v buf-le-l!
  to ct-last-v
  ct-last-v
  uhci-ptr-term
  ct-speed false make-uhci-ctrl
  ct-dir if usb-pid-out else usb-pid-in then
  ct-addr 0 1 0 make-uhci-token
  0
  fill-async-td

  \ Attach to async-qh
  dma-sync-all
  ct-first-p async-qh-v 4 + buf-le-l!
  dma-sync-all

  ct-first-v ct-last-v d# 2000 wait-async-qh  ( fail? )

  dup 0= ct-dir 0<> and ct-dlen 0> and if
    dma-sync-all
    uhci-off-bounce dma-virt ct-dbuf ct-dlen move
  then
;

0 value bk-ep
0 value bk-tog-adr
0 value bk-fin?
0 value bk-total
0 value bk-done
0 value bk-batch
0 value bk-ntds
0 value bk-fail?

: uhci-bulk-batch ( len -- fail? )
  to ct-rem
  0 to ct-off
  uhci-off-tds to td-cursor
  0 to ct-first-v
  0 to ct-last-v

  \ Build at least 1 TD (handles zero-length packet cleanly)
  begin
    ct-rem ct-mps min to ct-chunk
    alloc-async-td                     ( td-v td-p )
    ct-first-v 0= if
      over to ct-first-v
      to ct-first-p
    else
      uhci-ptr-vf or ct-last-v buf-le-l!
    then
    to ct-last-v
    ct-last-v
    uhci-ptr-term
    ct-speed ct-dir 0<> make-uhci-ctrl
    ct-dir if usb-pid-in else usb-pid-out then
    ct-addr bk-ep ct-tog ct-chunk make-uhci-token
    ct-chunk if uhci-off-bounce ct-off + dma-phys else 0 then
    fill-async-td

    ct-tog 1 xor to ct-tog
    ct-off ct-chunk + to ct-off
    ct-rem ct-chunk - to ct-rem
    ct-rem 0<=
  until

  dma-sync-all
  ct-first-p async-qh-v 4 + buf-le-l!
  dma-sync-all

  ct-first-v ct-last-v d# 2000 wait-async-qh
;

: uhci-bulk-xfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  to bk-fin? to bk-total to ct-dbuf to bk-tog-adr
  to ct-dir to ct-mps to ct-speed to bk-ep to ct-addr

  ct-mps 1 < if d# 64 to ct-mps then
  bk-tog-adr @ 0<> if 1 else 0 then to ct-tog
  0 to bk-done
  0 to bk-fail?

  begin bk-done bk-total < bk-fail? 0= and while
    bk-total bk-done - d# 4096 min
    ct-mps uhci-max-batch-tds * min to bk-batch

    ct-dir 0= if
      ct-dbuf bk-done + uhci-off-bounce dma-virt bk-batch move
    then

    bk-batch uhci-bulk-batch to bk-fail?
    bk-fail? 0= if
      ct-dir 0<> if
        uhci-off-bounce dma-virt ct-dbuf bk-done + bk-batch move
      then
      bk-done bk-batch + to bk-done
    then
  repeat

  bk-fail? 0= bk-fin? and if
    \ Zero-length termination packet when finalize? is requested
    bk-total ct-mps mod 0= if
      0 uhci-bulk-batch to bk-fail?
    then
  then

  ct-tog bk-tog-adr !
  bk-fail?
;

\ -------------------------------------------------------------------------
\ Periodic Interrupt Queue management
\ -------------------------------------------------------------------------

: rebuild-intr-chain ( -- )
  async-qh-p uhci-ptr-qh or            ( next-ptr )
  uhci-max-intrq 1- 0 swap do
    uhci-intrq-tab i cells + @ ?dup if
      dup q-dma-virt @                 ( next-ptr q q-qh-v )
      rot swap buf-le-l!               ( q )
      q-dma-phys @ uhci-ptr-qh or      ( next-ptr' )
    then
  -1 +loop
  skel-qh-v buf-le-l!
  dma-sync-all
;

: intrq-register ( q -- ok? )
  uhci-max-intrq 0 do
    uhci-intrq-tab i cells + @ 0= if
      uhci-intrq-tab i cells + !
      true unloop exit
    then
  loop
  drop false
;

: intrq-unregister ( q -- )
  uhci-max-intrq 0 do
    uhci-intrq-tab i cells + @ over = if
      0 uhci-intrq-tab i cells + !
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
0 value iq-data-off

: arm-intr-td ( q idx -- )
  to iq-td-off to iq-q                 ( reuse iq-td-off as idx )
  iq-q q-dma-virt @ d# 32 + iq-td-off uhci-td-stride * +
  uhci-ptr-term
  iq-q q-speed @ false make-uhci-ctrl
  usb-pid-in
  iq-q q-addr @
  iq-q q-ep @
  iq-q q-toggle @
  iq-q q-reqsize @
  make-uhci-token
  iq-q q-dma-phys @ d# 32 + iq-q q-td-cnt @ uhci-td-stride * +
  iq-td-off iq-q q-reqsize @ * +
  fill-async-td
  iq-q q-toggle @ 1 xor iq-q q-toggle !
;

: uhci-create-intrq ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  drop                                 \ reqtiming (every 1ms frame in skeleton)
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

  \ Layout: [QH: 32B] [cnt * 32B TDs] [cnt * reqsize data] + 32B align pad
  d# 32 iq-cnt uhci-td-stride * + iq-cnt iq-rsz * + d# 32 +
  dup iq-q q-dma-sz !
  do-dma-alloc dup 0= if
    drop iq-q intrq-unregister
    iq-q intrq-struct-sz free-mem 0 exit
  then
  iq-q q-dma-raw!

  iq-q q-dma-raw@ d# 31 + d# 31 invert and to iq-base-v
  iq-base-v iq-q q-dma-sz @ d# 32 - do-dma-map-in to iq-base-p
  iq-base-v iq-q q-dma-virt !
  iq-base-p iq-q q-dma-phys !
  iq-base-v iq-q q-dma-sz @ d# 32 - 0 fill

  iq-rsz alloc-mem iq-q q-bounce !

  \ Arm all TDs in chain
  iq-cnt 0 ?do
    iq-q i arm-intr-td
  loop
  iq-cnt 1- 0 ?do
    iq-base-p d# 32 + i 1+ uhci-td-stride * +
    iq-base-v d# 32 + i uhci-td-stride * + buf-le-l!
  loop

  \ Initialize QH element -> TD[0]
  uhci-ptr-term iq-base-v buf-le-l!
  iq-base-p d# 32 + iq-base-v 4 + buf-le-l!
  iq-base-v iq-base-p iq-q q-dma-sz @ d# 32 - do-dma-sync

  rebuild-intr-chain
  iq-q
;

0 value pq-q
0 value pq-idx
0 value pq-td-v
0 value pq-td-p
0 value pq-prev-v

: uhci-poll-intrq ( queue -- buf len | 0 )
  to pq-q
  pq-q 0= if 0 exit then

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 32 - do-dma-sync

  pq-q q-cur-idx @ to pq-idx
  pq-q q-dma-virt @ d# 32 + pq-idx uhci-td-stride * + to pq-td-v
  pq-td-v 4 + buf-le-l@

  dup td-ctrl-active and if
    drop 0 exit
  then

  td-ctrl-stall td-ctrl-err-mask or and 0= if
    \ Copy completed report to bounce buffer
    pq-q q-dma-virt @ d# 32 + pq-q q-td-cnt @ uhci-td-stride * +
    pq-idx pq-q q-reqsize @ * +
    pq-q q-bounce @ pq-q q-reqsize @ move
    true
  else
    false
  then
  >r                                   ( R: valid? )

  \ Re-arm this TD at the tail of the interrupt chain
  pq-q pq-idx arm-intr-td
  pq-q q-dma-phys @ d# 32 + pq-idx uhci-td-stride * + to pq-td-p

  pq-q q-prev-idx @ to iq-td-off
  pq-q q-dma-virt @ d# 32 + iq-td-off uhci-td-stride * + to pq-prev-v
  pq-td-p pq-prev-v buf-le-l!

  pq-q q-dma-virt @ 4 + buf-le-l@ uhci-ptr-term and if
    pq-td-p pq-q q-dma-virt @ 4 + buf-le-l!
  then

  pq-idx pq-q q-prev-idx !
  pq-idx 1+ pq-q q-td-cnt @ mod pq-q q-cur-idx !

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 32 - do-dma-sync

  r> if
    pq-q q-bounce @ pq-q q-reqsize @
  else
    0
  then
;

: uhci-destroy-intrq ( queue -- )
  dup 0= if drop exit then
  to pq-q
  pq-q intrq-unregister
  rebuild-intr-chain
  2 ms

  pq-q q-dma-virt @ pq-q q-dma-phys @ pq-q q-dma-sz @ d# 32 - do-dma-map-out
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
0 value enum-hub
0 value enum-hport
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
  uhci-next-addr dup d# 127 > if
    drop -1 exit
  then
  dup 1+ to uhci-next-addr
;

: usb-set-address ( adr speed -- ok? )
  to enum-spd to enum-adr
  8 alloc-mem >r
  r@ 8 0 fill
  h# 00 r@ c!
  usb-req-set-address r@ 1+ c!
  enum-adr r@ 2+ buf-le-w!
  d# 50 ms
  0 enum-spd 8 0 r@ 8 0 0 uhci-control-xfer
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
  enum-adr enum-spd enum-mps 1 r@ 8 gd-buf gd-len uhci-control-xfer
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
  enum-adr enum-spd enum-mps 0 r@ 8 0 0 uhci-control-xfer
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
        ep-bulk-in     encode-int " bulk-in-ep" property
        ep-bulk-in-mps encode-int " bulk-in-mps" property
        ep-bulk-out    encode-int " bulk-out-ep" property
        ep-bulk-out-mps encode-int " bulk-out-mps" property
        enum-intf      encode-int " usb-intf" property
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

: uhci-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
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
  enum-buf 7 + c@ ?dup 0= if 8 then to att-mps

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
\ Root hub port reset & scanning (PORTSC1 / PORTSC2)
\ -------------------------------------------------------------------------

: rh-reset-port ( port -- )
  dup port@ uhci-port-valid and 0= if drop exit then
  uhci-port-pr over port@ or over port!
  d# 50 ms
  uhci-port-pr invert over port@ and over port!
  d# 10 ms
  \ Clear CSC and PEC, then enable port
  uhci-port-csc uhci-port-pec or over port@ or over port!
  uhci-port-pe over port@ or over port!
  d# 20 ms
  drop
;

: rh-scan-port ( port -- )
  dup uhci-num-ports >= if drop exit then
  dup port@ dup uhci-port-valid and 0= if 2drop exit then
  uhci-port-ccs and 0= if
    -1 swap cells uhci-port-dev + !
    exit
  then
  dup cells uhci-port-dev + @ -1 <>
  over port@ uhci-port-csc and 0= and if
    drop exit
  then

  dup rh-reset-port
  dup port@ dup uhci-port-ccs and 0= swap uhci-port-pe and 0= or if
    drop exit
  then
  dup port@ uhci-port-lsda and 0<> if 1 else 0 then
  over 0 swap 1+ uhci-enumerate-port   ( port adr )
  swap cells uhci-port-dev + !
;

: uhci-rh-poll-ports ( -- )
  uhci-num-ports 0 ?do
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
  uhci-control-xfer
;

: bulk-transfer ( addr ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  uhci-bulk-xfer
;

: create-intr-queue ( addr ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  uhci-create-intrq
;

: poll-intr-queue ( queue -- buf len | 0 )
  uhci-poll-intrq
;

: destroy-intr-queue ( queue -- )
  uhci-destroy-intrq
;

: alloc-usb-addr ( -- adr | -1 )
  usb-alloc-addr
;

: register-hub-port ( adr hub-addr hub-port -- )
  2drop drop
;

: usb-enumerate-port ( speed hub-addr hub-port -- adr | -1 )
  uhci-enumerate-port
;

: poll-root-hub ( -- )
  uhci-rh-poll-ports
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
  uhci-base 0= if exit then
  uhci-max-intrq 0 do
    uhci-intrq-tab i cells + @ ?dup if
      uhci-destroy-intrq
    then
  loop
  0 uhci-usbcmd uhci-w!
  d# 10 0 do
    uhci-usbsts uhci-w@ uhci-sts-hch and if leave then
    1 ms
  loop
  0 uhci-usbintr uhci-w!
  uhci-cmd-hcreset uhci-usbcmd uhci-w!
  2 ms
  0 uhci-usbcmd uhci-w!
  0 uhci-frbaseadd uhci-l!
;

headerless

\ -------------------------------------------------------------------------
\ PCI BAR4 mapping, legacy SMI disable, & UHCI initialization
\ -------------------------------------------------------------------------

: uhci-cfg-bdf ( -- bdf )
  " reg" prop-int? if
    h# ffff00 and
  else
    my-space
  then
;

: pci-cfg-w@ ( reg -- val )
  " config-w@" find-anc-method if
    >r uhci-cfg-bdf rot + r> call-up exit
  then
  pci-w@-xt ?dup if
    uhci-cfg-bdf 8 rshift h# ffff and rot rot execute exit
  then
  drop 0
;

: pci-cfg-w! ( val reg -- )
  " config-w!" find-anc-method if
    >r uhci-cfg-bdf + r> call-up exit
  then
  pci-w!-xt ?dup if
    uhci-cfg-bdf 8 rshift h# ffff and -rot rot execute exit
  then
  2drop
;

: uhci-pci-setup ( -- )
  \ Enable I/O Space (bit 0) and Bus Master (bit 2)
  pci-reg-command pci-cfg-w@ 5 or pci-reg-command pci-cfg-w!
  \ Disable BIOS legacy USB keyboard/mouse SMI support (USBLEGSUP)
  h# 8f00 pci-reg-usblegsup pci-cfg-w!
;

0 value bar-hi
0 value bar-mid
0 value bar-lo
0 value bar-sz

: map-uhci-bar4 ( -- )
  " address" prop-int? if
    to uhci-base true to uhci-mmio? exit
  then
  " io-base" prop-int? if
    to uhci-base false to uhci-mmio? exit
  then

  pci-bar-xt ?dup if
    pci-reg-bar4 swap execute if       ( lo mid hi sz )
      " pci-map-in" find-anc-method if
        call-up
        dup h# 10000 u>= if
          to uhci-base true to uhci-mmio?
          uhci-base encode-int " address" property
          exit
        else
          to uhci-base false to uhci-mmio?
          exit
        then
      then
      drop 2drop to uhci-base false to uhci-mmio? exit
    then
  then

  " assigned-addresses" cur-phandle ?dup if
    get-package-property 0= if
      begin dup d# 20 >= while
        decode-int to bar-hi
        decode-int to bar-mid
        decode-int to bar-lo
        decode-int drop
        decode-int to bar-sz
        bar-hi h# ff and pci-reg-bar4 = if
          2drop
          bar-lo bar-mid bar-hi bar-sz
          " pci-map-in" find-anc-method if
            call-up
            dup h# 10000 u>= if
              to uhci-base true to uhci-mmio?
              uhci-base encode-int " address" property
              exit
            else
              to uhci-base false to uhci-mmio?
              exit
            then
          then
          drop 2drop to uhci-base false to uhci-mmio? exit
        then
      repeat
      2drop
    then
  then
  0 to uhci-base
;

0 value uhci-p0
0 value uhci-p1

: uhci-hw-init ( -- )
  uhci-base 0= if exit then
  1 to uhci-next-addr
  uhci-port-dev uhci-max-ports cells h# ff fill
  uhci-intrq-tab uhci-max-intrq cells 0 fill

  uhci-dma-alloc-sz do-dma-alloc dup to uhci-dma-raw
  dup 0= if drop exit then
  h# fff + h# fff invert and to uhci-dma-virt
  uhci-dma-virt uhci-dma-size do-dma-map-in to uhci-dma-phys
  uhci-dma-virt uhci-dma-size 0 fill

  \ Global reset, then Host Controller reset
  uhci-cmd-greset uhci-usbcmd uhci-w!
  d# 50 ms
  0 uhci-usbcmd uhci-w!
  d# 10 ms
  uhci-cmd-hcreset uhci-usbcmd uhci-w!
  d# 10 0 do
    uhci-usbcmd uhci-w@ uhci-cmd-hcreset and 0= if leave then
    1 ms
  loop

  0 uhci-usbintr uhci-w!
  0 uhci-frnum uhci-w!
  h# 40 uhci-sofmod uhci-w!

  \ Setup skeleton periodic QH -> async QH -> Terminate
  async-qh-p uhci-ptr-qh or skel-qh-v buf-le-l!
  uhci-ptr-term skel-qh-v 4 + buf-le-l!
  uhci-ptr-term async-qh-v buf-le-l!
  uhci-ptr-term async-qh-v 4 + buf-le-l!

  \ Fill 1024-entry Frame List with skeleton periodic QH pointer
  skel-qh-p uhci-ptr-qh or
  d# 1024 0 do
    dup uhci-off-fl i 4 * + dma-virt buf-le-l!
  loop
  drop
  dma-sync-all

  uhci-off-fl dma-phys uhci-frbaseadd uhci-l!

  \ Start UHCI controller (Run | Configure Flag | 64-byte Max Packet)
  uhci-cmd-rs uhci-cmd-cf or uhci-cmd-maxp or uhci-usbcmd uhci-w!
  d# 20 ms

  \ Count valid UHCI root ports (max 2)
  0 to uhci-num-ports
  0 port@ dup h# ffff <> swap uhci-port-valid and 0<> and if
    1 to uhci-num-ports
    1 port@ dup h# ffff <> swap uhci-port-valid and 0<> and if
      2 to uhci-num-ports
    then
  then

  uhci-rh-poll-ports
;

: usbuhci-init ( -- )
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

  uhci-pci-setup
  map-uhci-bar4
  uhci-hw-init
;

usbuhci-init

end0
