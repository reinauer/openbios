\ tag: USB eXtensible Host Controller Interface (xHCI) driver
\
\ FCode driver for PCI USB 3 host controllers (class 0x0c0330), written from
\ the Intel xHCI Specification 1.2. Section numbers below refer to that.
\
\ An xHCI controller assigns the addresses of USB devices itself, and knows
\ devices by a slot number. This driver uses the slot number wherever the
\ child drivers have a USB address, so that control-transfer, bulk-transfer
\ and the interrupt queues work like those of the other controllers.
\ The controller also has to know which hub and port a device is behind.
\ usbhub calls address-device and set-hub-info for that.
\
\ Everything is polled, and there is one transfer at a time on an endpoint.
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ Registers (5.3 to 5.6)
\ -------------------------------------------------------------------------

\ Capability registers
h# 00 constant xc-caplength            \ also the version in the upper half
h# 04 constant xc-hcsparams1
h# 08 constant xc-hcsparams2
h# 10 constant xc-hccparams1
h# 14 constant xc-dboff
h# 18 constant xc-rtsoff

\ Operational registers
h# 00 constant xo-usbcmd
h# 04 constant xo-usbsts
h# 08 constant xo-pagesize
h# 18 constant xo-crcr
h# 30 constant xo-dcbaap
h# 38 constant xo-config
h# 400 constant xo-portsc              \ 16 bytes for each port

h# 0001 constant cmd-run
h# 0002 constant cmd-reset
h# 0001 constant sts-halted
h# 0800 constant sts-not-ready

\ Runtime registers of interrupter 0
h# 20 constant xr-iman
h# 28 constant xr-erstsz
h# 30 constant xr-erstba
h# 38 constant xr-erdp

\ PORTSC
h# 00000001 constant port-connected
h# 00000002 constant port-enabled      \ writing 1 disables the port
h# 00000010 constant port-reset
h# 00000200 constant port-power
h# 00020000 constant port-connect-chg
h# 00200000 constant port-reset-chg
h# 00fe0000 constant port-changes      \ writing 1 clears them
h# 80000000 constant port-warm-reset
h# 0e00c200 constant port-keep         \ power, indicators, wake enables

\ Extended capabilities (7)
1 constant xcap-legacy
2 constant xcap-protocol

\ -------------------------------------------------------------------------
\ Transfer request blocks (6.4)
\ -------------------------------------------------------------------------

d# 16  constant /trb
d# 256 constant #trbs                  \ one page
h# 1000 constant /page

: trb-type ( n -- u32 )  d# 10 lshift ;

d# 1  trb-type constant trb-normal
d# 2  trb-type constant trb-setup
d# 3  trb-type constant trb-data
d# 4  trb-type constant trb-status
d# 6  trb-type constant trb-link
d# 9  trb-type constant trb-enable-slot
d# 10 trb-type constant trb-disable-slot
d# 11 trb-type constant trb-address-device
d# 12 trb-type constant trb-configure-ep
d# 13 trb-type constant trb-evaluate-ctx
d# 14 trb-type constant trb-reset-ep
d# 15 trb-type constant trb-stop-ep
d# 16 trb-type constant trb-set-dequeue

d# 32 constant event-transfer
d# 33 constant event-command

h# 00001 constant trb-cycle
h# 00002 constant trb-toggle-cycle
h# 00004 constant trb-isp              \ event for a short packet
h# 00020 constant trb-ioc              \ event on completion
h# 00040 constant trb-idt              \ the data is in the TRB
h# 00200 constant trb-deconfigure
h# 10000 constant trb-dir-in

1     constant cc-success
d# 13 constant cc-short-packet

\ Endpoint types (6.2.3)
2 constant ep-bulk-out
4 constant ep-control
6 constant ep-bulk-in
7 constant ep-intr-in

2 constant ep-state-halted
1 constant ep-state-running

\ Speeds of the child drivers, and those of the controller (7.2.2.1.1)
0 constant usb-speed-full              \ 1
1 constant usb-speed-low               \ 2
2 constant usb-speed-high              \ 3
3 constant usb-speed-super             \ 4 and up

\ USB standard requests & device classes
h# 01 constant usb-req-clear-feature
h# 06 constant usb-req-get-descriptor
h# 09 constant usb-req-set-configuration
h# 0c constant usb-req-set-hub-depth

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

d# 63   constant max-slots
d# 64   constant max-ports
h# 2000 constant /bounce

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
" active-package!"   (find-xt) value active-pkg!-xt
" remove-unit"       (find-xt) value remove-unit-xt
" parent"             (find-xt) value parent-xt
" QUIESCE-add"        (find-xt) value quiesce-add-xt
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

: u32 ( x -- u32 )  h# ffff h# ffff wljoin and ;
: hi32 ( x -- u32 )  /n 8 = if d# 32 rshift u32 else drop 0 then ;

: lohi ( x -- lo hi )  dup u32 swap hi32 ;

: le-rl@ ( addr -- u32 )  rl@ cpu-be? if lbflip then u32 ;
: le-rl! ( u32 addr -- )  swap u32 cpu-be? if lbflip then swap rl! ;

\ The same for memory that the controller reads and writes
: dl@ ( addr -- u32 )  l@ cpu-be? if lbflip then u32 ;
: dl! ( u32 addr -- )  swap u32 cpu-be? if lbflip then swap l! ;
: dx! ( x addr -- )  2dup dl! swap hi32 swap 4 + dl! ;

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-w! ( u16 addr -- )
  swap wbsplit
  2 pick 1+ c!
  swap c!
;

: buf-le-l@ ( addr -- u32 )
  dup buf-le-w@ swap 2+ buf-le-w@ wljoin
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

0 value x-cap
0 value x-op
0 value x-rt
0 value x-db
0 value x-ctx-size                     \ 32 or 64
0 value x-num-slots
0 value x-num-ports
false value x-running?

create port-dev max-ports 1+ cells allot \ slot of the device at a port, or 0

: op@ ( off -- u32 )  x-op + le-rl@ ;
: op! ( u32 off -- )  x-op + le-rl! ;
\ The low half first (5.1)
: opx! ( x off -- )  2dup op! swap hi32 swap 4 + op! ;
: rt! ( u32 off -- )  x-rt + le-rl! ;
: rtx! ( x off -- )  2dup rt! swap hi32 swap 4 + rt! ;

: portsc ( port -- off )  1- 4 lshift xo-portsc + ;
: port@ ( port -- u32 )  portsc op@ ;
: port! ( bits port -- )
  dup port@ port-keep and rot or swap portsc op!
;

\ Wait until the bits of an operational register have a value
0 value wb-off
0 value wb-mask
0 value wb-end
: wait-op ( mask value off ms -- ok? )
  get-msecs + to wb-end
  to wb-off swap to wb-mask            ( value )
  begin
    wb-off op@ wb-mask and over = if drop true exit then
    wb-end get-msecs - 0>
  while
    1 ms
  repeat
  drop false
;

\ -------------------------------------------------------------------------
\ Memory for the controller. It comes in pages, because nothing in there
\ may cross a page boundary.
\ -------------------------------------------------------------------------

\ A block has its virtual address, its bus address and what to free
: blk>virt ( blk -- virt )  @ ;
: blk>phys ( blk -- phys )  cell+ @ ;
: blk>raw  ( blk -- addr )  2 cells + ;
: blk>size ( blk -- addr )  3 cells + ;

: new-block ( size align -- blk )
  4 cells alloc-mem >r
  over + dup do-dma-alloc              ( size align+size raw  R: blk )
  dup r@ blk>raw ! swap r@ blk>size !  ( size raw )
  r@ blk>size @ 2 pick - 1- tuck + swap invert and ( size virt )
  dup r@ !
  2dup swap 0 fill
  swap do-dma-map-in r@ cell+ !
  r>
;

: new-page ( -- blk )  /page /page new-block ;

: free-block ( blk size -- )
  >r dup blk>virt over blk>phys r> do-dma-map-out
  dup blk>raw @ over blk>size @ do-dma-free
  4 cells free-mem
;

: sync-page ( blk -- )
  dup blk>virt swap blk>phys /page do-dma-sync
;

0 value dcbaa                          \ device contexts of the slots
0 value input-ctx
0 value erst
0 value event-page
0 value bounce

\ -------------------------------------------------------------------------
\ Rings of commands and transfers (4.9)
\ -------------------------------------------------------------------------

: ring>blk   ( ring -- addr ) ;
: ring>index ( ring -- addr )  cell+ ;
: ring>cycle ( ring -- addr )  2 cells + ;
3 cells constant /ring

: ring-reset ( ring -- )
  dup ring>blk @ dup blk>virt /page 0 fill sync-page
  0 over ring>index !
  1 swap ring>cycle !
;

: ring-init ( ring -- )
  new-page over ring>blk ! ring-reset
;

0 value rp-ring
0 value rp-trb

\ The cycle bit hands a TRB to the controller. So write it last.
: ring-put ( param.lo param.hi status control ring -- )
  to rp-ring
  rp-ring ring>index @ /trb * rp-ring ring>blk @ blk>virt + to rp-trb
  rp-ring ring>cycle @ or              ( lo hi status control' )
  swap rp-trb 8 + dl!
  swap rp-trb 4 + dl!
  swap rp-trb dl!
  rp-ring ring>blk @ sync-page
  rp-trb d# 12 + dl!
  rp-ring ring>blk @ sync-page
;

: ring-add ( param.lo param.hi status control ring -- )
  dup >r ring-put
  r@ ring>index @ 1+ dup r@ ring>index !
  #trbs 1- = if
    \ The last TRB is a link to the first one
    r@ ring>blk @ blk>phys lohi 0 trb-link trb-toggle-cycle or r@ ring-put
    0 r@ ring>index !
    r@ ring>cycle @ 1 xor r@ ring>cycle !
  then
  r> drop
;

\ Where the next TRB goes, in the format of the dequeue pointers
: ring-next ( ring -- phys|cycle )
  dup ring>index @ /trb * over ring>blk @ blk>phys +
  swap ring>cycle @ or
;

create cmd-ring /ring allot

\ -------------------------------------------------------------------------
\ Slots and endpoints
\ -------------------------------------------------------------------------

\ An endpoint starts with its ring
: ep>on?   ( ep -- addr )  /ring + ;           \ the controller knows it
: ep>done  ( ep -- addr )  /ring 1 cells + + ; \ events that nobody took
: ep>code  ( ep -- addr )  /ring 2 cells + + ;
: ep>queue ( ep -- addr )  /ring 3 cells + + ;
: ep>type  ( ep -- addr )  /ring 4 cells + + ;
: ep>mps   ( ep -- addr )  /ring 5 cells + + ;
: ep>ival  ( ep -- addr )  /ring 6 cells + + ;
/ring 7 cells + constant /ep

: slot>ctx   ( slot -- addr ) ;
: slot>speed ( slot -- addr )  1 cells + ;
: slot>route ( slot -- addr )  2 cells + ;
: slot>depth ( slot -- addr )  3 cells + ;
: slot>root  ( slot -- addr )  4 cells + ;
: slot>tt    ( slot -- addr )  5 cells + ;     \ slot of the hub | port << 8
: slot>id    ( slot -- addr )  6 cells + ;
: slot>eps   ( slot -- addr )  7 cells + ;
: slot>hub   ( slot -- addr )  d# 39 cells + ; \ slot of the hub, or 0
d# 40 cells constant /slot

create slots max-slots 1+ cells allot

: id>slot ( id -- slot | 0 )
  dup 1 max-slots between if cells slots + @ else drop 0 then
;

: slot-ep ( dci slot -- ep | 0 )  slot>eps swap cells + @ ;

\ Make the endpoint if it was never used
: need-ep ( dci slot -- ep )
  2dup slot-ep ?dup if nip nip exit then
  /ep alloc-mem                        ( dci slot ep )
  dup /ep 0 fill
  dup ring-init
  dup 2swap slot>eps swap cells + !
;

\ Device context index of an endpoint (4.5.1)
: ep>dci ( ep# in? -- dci )  if 1 else 0 then swap 2* + ;

: doorbell ( target id -- )  4 * x-db + le-rl! ;

\ -------------------------------------------------------------------------
\ Events (4.9.4)
\ -------------------------------------------------------------------------

0 value ev-index
0 value ev-cycle
0 value ev-trb
0 value cmd-done?
0 value cmd-code
0 value cmd-slot

: q>ep     ( q -- addr ) ;             \ 0 when the device is gone
: q>dci    ( q -- addr )  1 cells + ;
: q>id     ( q -- addr )  2 cells + ;
: q>size   ( q -- addr )  3 cells + ;
: q>count  ( q -- addr )  4 cells + ;
: q>index  ( q -- addr )  5 cells + ;  \ buffer that gets data next
: q>event  ( q -- addr )  6 cells + ;  \ ... and the next one for an event
: q>copy   ( q -- addr )  7 cells + ;
: q>blks   ( q -- addr )  8 cells + ;  \ pages with the buffers
d# 32 constant max-buffers             \ keyboards and mice ask for 20
: q>lens   ( q -- addr )  8 max-buffers + cells + ;  \ how much is in the buffers
: q>users  ( q -- addr )  8 max-buffers 2* + cells + ;  \ besides the first
9 max-buffers 2* + cells constant /queue

\ An event has the number of bytes that are missing in the buffer
: queue-event ( q -- )
  >r
  r@ q>size @ ev-trb 8 + dl@ h# ffffff and - 0 max
  r@ q>event @ cells r@ q>lens + !
  r@ q>event @ 1+ r@ q>count @ mod r> q>event !
;

: transfer-event ( control -- )
  dup d# 24 rshift id>slot ?dup 0= if drop exit then
  swap d# 16 rshift h# 1f and swap slot-ep ?dup 0= if exit then
  ev-trb 8 + dl@ d# 24 rshift over ep>code !
  dup ep>queue @ ?dup if queue-event then
  1 swap ep>done +!
;

: handle-event ( control -- )
  dup d# 10 rshift h# 3f and case
    event-transfer of transfer-event endof
    event-command of
      d# 24 rshift to cmd-slot
      ev-trb 8 + dl@ d# 24 rshift to cmd-code
      true to cmd-done?
    endof
    nip
  endcase
;

: poll-events ( -- )
  begin
    event-page sync-page
    event-page blk>virt ev-index /trb * + to ev-trb
    ev-trb d# 12 + dl@ dup 1 and ev-cycle =
  while
    handle-event
    ev-index 1+ dup #trbs = if drop 0 ev-cycle 1 xor to ev-cycle then
    to ev-index
    \ Tell how far we are, and clear the busy bit
    event-page blk>phys ev-index /trb * + 8 or xr-erdp rtx!
  repeat
  drop
;

: command ( parameter control -- ok? )
  false to cmd-done?
  >r lohi 0 r> cmd-ring ring-add
  0 0 doorbell
  get-msecs d# 3000 +
  begin
    poll-events
    cmd-done? if drop cmd-code cc-success = exit then
    dup get-msecs - 0>
  while repeat
  drop false
;

: id-control ( type id -- control )  d# 24 lshift or ;
: ep-command ( parameter type dci id -- ok? )
  rot swap id-control swap d# 16 lshift or command
;

\ -------------------------------------------------------------------------
\ Contexts (6.2)
\ -------------------------------------------------------------------------

: ctx ( index blk -- addr )  blk>virt swap x-ctx-size * + ;
\ The input context has one more in front, with the flags what to use
: in-slot ( -- addr )  1 input-ctx ctx ;
: in-ep ( dci -- addr )  1+ input-ctx ctx ;

: ep-state ( dci id -- state )
  id>slot slot>ctx @ dup sync-page ctx dl@ 7 and
;

: input-command ( add drop type id -- ok? )
  2swap input-ctx blk>virt dl!
  input-ctx blk>virt 4 + dl!
  input-ctx sync-page
  id-control input-ctx blk>phys swap command
;

: clear-input ( -- )  input-ctx blk>virt /page 0 fill ;

\ Highest endpoint in use
: last-dci ( slot -- dci )
  1 d# 32 2 do
    i 2 pick slot-ep ?dup if ep>on? @ if drop i then then
  loop
  nip
;

\ Start with the slot context that the controller has
: copy-slot-ctx ( id -- )
  clear-input
  id>slot dup slot>ctx @ dup sync-page blk>virt in-slot d# 12 move
  last-dci d# 27 lshift
  in-slot dl@ h# 07ffffff and or in-slot dl!
;

0 value fe-ep

: fill-ep-ctx ( ep dci -- )
  in-ep swap to fe-ep                  ( ctx )
  fe-ep ep>ival @ d# 16 lshift over dl!
  fe-ep ep>mps @ d# 16 lshift fe-ep ep>type @ 3 lshift or 3 2* or over 4 + dl!
  fe-ep ring-next over 8 + dx!
  fe-ep ep>type @ case
    ep-control of 8 endof
    ep-intr-in of fe-ep ep>mps @ dup d# 16 lshift or endof
    h# 400 swap
  endcase
  swap d# 16 + dl!
;

\ -------------------------------------------------------------------------
\ Transfers
\ -------------------------------------------------------------------------

\ After an error, forget what is in the ring (4.6.8 to 4.6.10)
: recover-ep ( dci id -- )
  2dup ep-state case
    ep-state-halted  of 2dup 0 -rot trb-reset-ep -rot ep-command drop endof
    ep-state-running of 2dup 0 -rot trb-stop-ep -rot ep-command drop endof
  endcase
  2dup id>slot slot-ep ring-next -rot trb-set-dequeue -rot ep-command drop
;

0 value we-ep
0 value we-dci
0 value we-id
0 value we-end

: start-ep ( dci id -- )
  2dup id>slot slot-ep 0 swap ep>done !
  doorbell
;

: wait-ep ( dci id ms -- fail? )
  get-msecs + to we-end
  to we-id to we-dci
  we-dci we-id id>slot slot-ep to we-ep
  begin
    poll-events
    we-ep ep>done @ if
      we-ep ep>code @ dup cc-success = swap cc-short-packet = or if
        false
      else
        we-dci we-id recover-ep true
      then
      exit
    then
    we-end get-msecs - 0>
  while repeat
  we-dci we-id recover-ep true
;

\ Make an endpoint known to the controller. If it is already, that starts it
\ over with a data toggle of 0.
: configure-ep ( dci id -- ok? )
  to we-id to we-dci
  we-dci we-id id>slot slot-ep to we-ep
  we-ep ring-reset
  we-ep ep>on? @ if 1 we-dci lshift else 0 then ( drop )
  true we-ep ep>on? !
  we-id copy-slot-ctx
  we-ep we-dci fill-ep-ctx
  1 we-dci lshift 1 or swap            ( add drop )
  trb-configure-ep we-id input-command
  dup we-ep ep>on? !
;

: drop-ep ( dci id -- )
  to we-id to we-dci
  0 trb-stop-ep we-dci we-id ep-command drop
  false we-dci we-id id>slot slot-ep ep>on? !
  we-id copy-slot-ctx
  1 1 we-dci lshift trb-configure-ep we-id input-command drop
;

\ SET_CONFIGURATION starts all endpoints of the device over
: drop-all-eps ( id -- )
  dup id>slot dup last-dci 1 = if 2drop exit then
  d# 32 2 do
    i over slot-ep ?dup if false swap ep>on? ! then
  loop
  drop
  0 swap trb-configure-ep trb-deconfigure or swap id-control command drop
;

: set-ep0-mps ( mps id -- )
  2dup id>slot 1 swap slot-ep ep>mps 2dup @ = if 2drop 2drop exit then !
  nip clear-input
  1 over id>slot slot-ep 1 fill-ep-ctx
  2 0 rot trb-evaluate-ctx swap input-command drop
;

0 value ct-id
0 value ct-dir
0 value ct-req
0 value ct-dbuf
0 value ct-dlen
0 value ct-ring

\ Requests that change what the controller has to know
: after-control ( -- )
  ct-req c@ 0= ct-req 1+ c@ usb-req-set-configuration = and if
    ct-id drop-all-eps exit
  then
  ct-req c@ 2 = ct-req 1+ c@ usb-req-clear-feature = and if
    ct-req 4 + c@ dup h# 0f and swap h# 80 and ep>dci ( dci )
    dup ct-id id>slot slot-ep ?dup if
      ep>on? @ if ct-id configure-ep then
    then
    drop exit
  then
  \ A full speed device tells its packet size in the device descriptor
  ct-req c@ h# 80 = ct-req 1+ c@ usb-req-get-descriptor = and
  ct-req 3 + c@ usb-desc-device = and ct-dlen 8 >= and if
    ct-id id>slot slot>speed @ usb-speed-super < if
      ct-dbuf 7 + c@ dup 8 >= if ct-id set-ep0-mps else drop then
    then
  then
;

: xhci-control-xfer ( id speed mps dir reqbuf reqlen databuf datalen -- fail? )
  to ct-dlen to ct-dbuf
  drop to ct-req to ct-dir 2drop to ct-id
  x-running? 0= ct-id id>slot 0= or ct-dlen /bounce > or if true exit then
  1 ct-id id>slot slot-ep to ct-ring

  ct-dir 0= ct-dlen 0> and if
    ct-dbuf bounce blk>virt ct-dlen move
  then
  bounce blk>virt bounce blk>phys /bounce do-dma-sync

  \ The request itself is the parameter of the setup TRB
  ct-req buf-le-l@ ct-req 4 + buf-le-l@ 8
  ct-dlen if ct-dir if 3 else 2 then else 0 then d# 16 lshift
  trb-setup or trb-idt or ct-ring ring-add
  ct-dlen if
    bounce blk>phys lohi ct-dlen
    trb-data ct-dir if trb-dir-in or then ct-ring ring-add
  then
  0 0 0 trb-status trb-ioc or
  ct-dlen 0<> ct-dir 0<> and 0= if trb-dir-in or then ct-ring ring-add

  1 ct-id start-ep
  1 ct-id d# 2000 wait-ep if true exit then

  ct-dir 0<> ct-dlen 0> and if
    bounce blk>virt bounce blk>phys /bounce do-dma-sync
    bounce blk>virt ct-dbuf ct-dlen move
  then
  after-control
  false
;

0 value bk-id
0 value bk-dci
0 value bk-dir
0 value bk-buf
0 value bk-len
0 value bk-now
0 value bk-mps
0 value bk-ep
false value bk-final?

: bulk-chunk ( len -- fail? )
  to bk-now
  bk-dir 0= if bk-buf bounce blk>virt bk-now move then
  bounce blk>virt bounce blk>phys /bounce do-dma-sync
  bounce blk>phys lohi bk-now trb-normal trb-ioc or trb-isp or bk-ep ring-add
  bk-dci bk-id start-ep
  bk-dci bk-id d# 5000 wait-ep if true exit then
  bk-dir if
    bounce blk>virt bounce blk>phys /bounce do-dma-sync
    bounce blk>virt bk-buf bk-now move
  then
  false
;

\ The controller has the data toggle
: xhci-bulk-xfer
( id ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  to bk-final? to bk-len to bk-buf drop to bk-dir to bk-mps drop
  bk-dir ep>dci to bk-dci to bk-id
  x-running? 0= bk-id id>slot 0= or if true exit then

  bk-dci bk-id id>slot need-ep to bk-ep
  bk-ep ep>on? @ 0= if
    bk-mps bk-ep ep>mps !
    bk-dir if ep-bulk-in else ep-bulk-out then bk-ep ep>type !
    bk-dci bk-id configure-ep 0= if true exit then
  then

  bk-final? bk-len bk-mps mod 0= and   ( finalize? )
  begin bk-len 0> while
    bk-len /bounce min bulk-chunk if drop true exit then
    bk-buf bk-now + to bk-buf
    bk-len bk-now - to bk-len
  repeat
  if 0 bulk-chunk else false then
;

\ -------------------------------------------------------------------------
\ Interrupt queues
\ -------------------------------------------------------------------------

0 value iq
0 value iq-ival
0 value iq-type
0 value iq-mps

\ In steps of 125 us, as a power of two (6.2.3.6)
: interval ( n speed -- exponent )
  usb-speed-high >= if 1 max d# 16 min 1- exit then
  1 max 3 begin over 1 > while 1+ swap 2/ swap repeat nip
  d# 10 min
;

\ A buffer is never in two pages
: buffer>blk ( index q -- offset blk )
  >r
  /page r@ q>size @ / /mod             ( index-in-page page )
  cells r@ q>blks + @
  swap r> q>size @ * swap
;

: arm-buffer ( index q -- )
  >r
  r@ buffer>blk blk>phys + lohi
  r@ q>size @ trb-normal trb-ioc or trb-isp or r> q>ep @ ring-add
;

: arm-queue ( q -- )
  0 over q>index !
  0 over q>event !
  0 over q>ep @ ep>done !
  dup q>count @ 0 ?do i over arm-buffer loop
  dup q>dci @ swap q>id @ doorbell
;

: free-queue ( -- )
  max-buffers 0 do
    i cells iq q>blks + @ ?dup if /page free-block then
  loop
  iq q>copy @ ?dup if iq q>size @ free-mem then
  iq /queue free-mem
;

: create-queue ( id ep speed mps size count interval type -- queue | 0 )
  to iq-type to iq-ival
  /queue alloc-mem to iq
  iq /queue 0 fill
  iq q>count ! iq q>size ! to iq-mps
  iq-type ep-intr-in = if iq-ival swap interval else drop 0 then to iq-ival
  true ep>dci iq q>dci ! iq q>id !
  x-running? 0= iq q>id @ id>slot 0= or
  iq q>size @ 1 /page between 0= or
  iq q>count @ 1 max-buffers between 0= or if
    free-queue 0 exit
  then

  iq q>dci @ iq q>id @ id>slot need-ep iq q>ep !
  iq-mps iq q>ep @ ep>mps !
  iq-type iq q>ep @ ep>type !
  iq-ival iq q>ep @ ep>ival !
  iq q>dci @ iq q>id @ configure-ep 0= if
    free-queue 0 exit
  then

  /page iq q>size @ /                  ( buffers-in-a-page )
  iq q>count @ 1- swap / 1+ 0 do new-page i cells iq q>blks + ! loop
  iq iq q>ep @ ep>queue !
  iq q>size @ alloc-mem iq q>copy !
  iq arm-queue
  iq
;

\ An endpoint has only one queue. Those who open a device while somebody else
\ has it open share that.
: open-queue ( ep id -- queue | 0 )
  id>slot dup 0= if nip exit then      ( ep slot )
  swap true ep>dci swap slot-ep dup if ep>queue @ then
;

: xhci-create-intrq ( id ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  5 pick 7 pick open-queue ?dup if     ( id ep speed mps size count timing queue )
    dup q>size @ 4 pick = over q>count @ 4 pick = and if
      1 over q>users +!
      >r 3drop 2drop 2drop r> exit
    then
    drop
  then
  ep-intr-in create-queue
;

\ The next buffer with data. A queue that had an error starts over.
: queue-ready? ( queue -- flag )
  dup to iq 0= if false exit then
  x-running? 0= iq q>ep @ 0= or if false exit then
  poll-events
  iq q>ep @ ep>done @ 0= if false exit then
  iq q>ep @ ep>code @ dup cc-success = swap cc-short-packet = or 0= if
    iq q>dci @ iq q>id @ recover-ep
    iq arm-queue false exit
  then
  true
;

\ Copy the data, and give the buffer back to the controller
: take-buffer ( addr len -- )
  -1 iq q>ep @ ep>done +!
  iq q>index @ iq buffer>blk dup sync-page
  blk>virt + -rot move
  iq q>index @ iq arm-buffer
  iq q>dci @ iq q>id @ doorbell
  iq q>index @ 1+ iq q>count @ mod iq q>index !
;

: xhci-poll-intrq ( queue -- buf len | 0 )
  queue-ready? 0= if 0 exit then
  iq q>copy @ iq q>size @ take-buffer
  iq q>copy @ iq q>size @
;

: xhci-poll-bulkq ( addr len queue -- actual | -2 )
  queue-ready? 0= if 2drop -2 exit then
  iq q>index @ cells iq q>lens + @ min
  tuck take-buffer
;

: xhci-destroy-intrq ( queue -- )
  ?dup 0= if exit then
  to iq
  iq q>users @ if -1 iq q>users +! exit then
  iq q>ep @ ?dup if
    0 swap ep>queue !
    x-running? if iq q>dci @ iq q>id @ drop-ep then
  then
  free-queue
;

\ -------------------------------------------------------------------------
\ Slots (4.3)
\ -------------------------------------------------------------------------

: enable-slot ( -- id | -1 )
  x-running? 0= if -1 exit then
  0 trb-enable-slot command 0= if -1 exit then
  cmd-slot dup 1 max-slots between 0= if drop -1 exit then
  /slot alloc-mem dup /slot 0 fill     ( id slot )
  2dup slot>id !
  new-page over slot>ctx !
  2dup swap cells slots + !
  over 8 * dcbaa blk>virt +        ( id slot entry )
  swap slot>ctx @ blk>phys swap dx!
  dcbaa sync-page
;

: disable-slot ( id -- )
  dup id>slot 0= if drop exit then
  0 trb-disable-slot 2 pick id-control command drop
  0 over 8 * dcbaa blk>virt + dx! dcbaa sync-page
  dup id>slot
  d# 32 1 do
    i over slot-ep ?dup if
      dup ep>queue @ ?dup if 0 swap q>ep ! then
      dup ring>blk @ /page free-block
      /ep free-mem
    then
  loop
  dup slot>ctx @ /page free-block
  /slot free-mem
  0 swap cells slots + !
;

\ A device is gone, and everything behind it if it was a hub
: release-slot ( id -- )
  dup id>slot 0= if drop exit then
  max-slots 1+ 1 do                    ( id )
    i id>slot ?dup if
      slot>hub @ over = if i recurse then
    then
  loop
  disable-slot
;

0 value ad-id
0 value ad-slot
0 value ad-hub
0 value ad-port
0 value ad-speed

\ hub-id 0 is the controller itself, and the ports count from 1
: xhci-address-device ( id hub-id hub-port speed -- ok? )
  to ad-speed to ad-port id>slot to ad-hub to ad-id
  ad-id id>slot dup 0= if exit then to ad-slot
  ad-speed ad-slot slot>speed !
  ad-hub if
    ad-hub slot>depth @ 1+ ad-slot slot>depth !
    ad-port d# 15 min ad-hub slot>depth @ 1- 4 * lshift
    ad-hub slot>route @ or ad-slot slot>route !
    ad-hub slot>root @ ad-slot slot>root !
    ad-hub slot>id @ ad-slot slot>hub !
    \ A high speed hub translates for slower devices below it
    ad-speed usb-speed-high < if
      ad-hub slot>speed @ usb-speed-high = if
        ad-hub slot>id @ ad-port 8 lshift or
      else
        ad-hub slot>tt @
      then
      ad-slot slot>tt !
    then
  else
    1 ad-slot slot>depth !
    ad-port ad-slot slot>root !
  then

  1 ad-slot need-ep                    ( ep0 )
  ep-control over ep>type !
  ad-speed case
    usb-speed-super of d# 512 endof
    usb-speed-high  of d# 64 endof
    8 swap
  endcase over ep>mps !
  true over ep>on? !

  clear-input
  1 fill-ep-ctx
  ad-slot slot>route @
  ad-speed case
    usb-speed-full of 1 endof
    usb-speed-low  of 2 endof
    1+ dup
  endcase d# 20 lshift or
  1 d# 27 lshift or in-slot dl!
  ad-slot slot>root @ d# 16 lshift in-slot 4 + dl!
  ad-slot slot>tt @ in-slot 8 + dl!
  3 0 trb-address-device ad-id input-command
  d# 10 ms
;

\ A SuperSpeed hub finds its port number in the route string of a packet. So
\ it has to know how many hubs are above it (USB 3.2, 10.16.2.9).
: set-hub-depth ( id -- )
  8 alloc-mem >r
  r@ 8 0 fill
  h# 20 r@ c!
  usb-req-set-hub-depth r@ 1+ c!
  dup id>slot slot>depth @ 1- r@ 2+ buf-le-w!
  usb-speed-super d# 512 0 r@ 8 0 0 xhci-control-xfer drop
  r> 8 free-mem
;

\ The controller has to know the hubs, to schedule what is behind them
: xhci-set-hub-info ( id #ports think-time -- )
  2 pick id>slot 0= if 3drop exit then
  2 pick copy-slot-ctx
  2 pick id>slot slot>speed @ usb-speed-high = if
    d# 16 lshift in-slot 8 + dl@ or in-slot 8 + dl!
  else
    drop
  then
  d# 24 lshift in-slot 4 + dl@ h# 00ffffff and or in-slot 4 + dl!
  in-slot dl@ h# 04000000 or in-slot dl!
  1 0 2 pick trb-configure-ep swap input-command drop
  dup id>slot slot>speed @ usb-speed-super = if set-hub-depth else drop then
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

0 value ep-intr-in#
0 value ep-intr-mps
0 value ep-intr-int
0 value ep-bulk-in#
0 value ep-bulk-in-mps
0 value ep-bulk-out#
0 value ep-bulk-out-mps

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
  enum-adr enum-spd enum-mps 1 r@ 8 gd-buf gd-len xhci-control-xfer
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
  enum-adr enum-spd enum-mps 0 r@ 8 0 0 xhci-control-xfer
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
  0 to ep-intr-in#
  8 to ep-intr-mps
  d# 10 to ep-intr-int
  0 to ep-bulk-in#
  d# 512 to ep-bulk-in-mps
  0 to ep-bulk-out#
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
              h# 0f and to ep-bulk-in#
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-bulk-in-mps
            else
              h# 0f and to ep-bulk-out#
              pc-ptr 4 + buf-le-w@ h# 07ff and to ep-bulk-out-mps
            then
          endof
          3 of
            pc-ptr 2+ c@ dup h# 80 and ep-intr-in# 0= and if
              h# 0f and to ep-intr-in#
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
      ep-bulk-in# 0<> and ep-bulk-out# 0<> and if
        new-device
        " disk" device-name
        " block" device-type
        set-common-child-props
        ep-bulk-in#      encode-int " bulk-in-ep" property
        ep-bulk-in-mps  encode-int " bulk-in-mps" property
        ep-bulk-out#     encode-int " bulk-out-ep" property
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
      ep-intr-in# 0<> and if
        new-device
        enum-proto usb-hid-proto-mouse = if " mouse" else " keyboard" then
        2dup device-name device-type
        set-common-child-props
        ep-intr-in#  encode-int " intr-in-ep" property
        ep-intr-mps encode-int " intr-in-mps" property
        ep-intr-in#  encode-int " usb-ep" property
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

0 value att-id
0 value att-spd
0 value att-mps
0 value att-hub
0 value att-hport

: read-descriptors ( -- ok? )
  enum-buf d# 64 0 fill
  att-id att-spd att-mps usb-desc-device 8 enum-buf usb-get-descriptor 0= if
    false exit
  then
  att-spd usb-speed-super < if enum-buf 7 + c@ to att-mps then
  att-id att-spd att-mps usb-desc-device d# 18 enum-buf usb-get-descriptor
  0= if false exit then
  enum-buf d# 17 + c@ 0= if false exit then
  att-id att-spd att-mps usb-desc-config 9 enum-buf usb-get-descriptor 0= if
    false exit
  then
  enum-buf 2+ buf-le-w@ d# 512 min to enum-clen
  att-id att-spd att-mps usb-desc-config enum-clen enum-buf usb-get-descriptor
  0= if false exit then
  enum-buf 5 + c@ to enum-cfgv
  enum-buf enum-clen parse-usb-config
  true
;

: xhci-enumerate-port ( speed hub-id hub-port -- id | -1 )
  to att-hport to att-hub to att-spd
  enable-slot dup 0< if exit then to att-id
  att-id att-hub att-hport att-spd xhci-address-device 0= if
    att-id disable-slot -1 exit
  then
  att-spd usb-speed-super = if d# 512 else
    att-spd usb-speed-high = if d# 64 else 8 then
  then to att-mps
  d# 512 alloc-mem to enum-buf
  read-descriptors
  enum-buf d# 512 free-mem
  0= if att-id disable-slot -1 exit then

  att-id att-spd att-mps enum-cfgv usb-set-configuration drop
  \ usbhub calls us for its children, and changes these values
  att-id
  att-id att-spd att-mps att-hub att-hport attach-usb-child
;

\ -------------------------------------------------------------------------
\ Ports of the controller
\ -------------------------------------------------------------------------

: port-speed ( port -- speed )
  port@ d# 10 rshift h# 0f and case
    1 of usb-speed-full endof
    2 of usb-speed-low endof
    3 of usb-speed-high endof
    usb-speed-super swap
  endcase
;

: wait-enabled ( port -- ok? )
  d# 200 0 do
    dup port@ dup port-reset-chg and swap port-enabled and and if
      drop true unloop exit
    then
    1 ms
  loop
  port@ port-enabled and 0<>
;

\ A USB 3 port enables itself. All others need a reset for that.
: enable-port ( port -- ok? )
  dup port@ port-enabled and if drop true exit then
  port-reset over port!
  dup wait-enabled if
    port-changes swap port! d# 10 ms true exit
  then
  dup port-warm-reset swap port!
  dup wait-enabled
  port-changes rot port! d# 10 ms
;

: port-used? ( port -- flag )
  cells port-dev + @ 0<>
;

: start-port ( port -- )
  port-changes over port!
  dup enable-port 0= if drop exit then
  dup port-speed 0 2 pick xhci-enumerate-port ( port id )
  dup 0< if drop 0 then
  swap cells port-dev + !
;

: stop-port ( port -- )
  dup cells port-dev + dup @ release-slot 0 swap !
  hc-phandle remove-unit-xt ?dup if execute else 2drop then
;

false value rescan?                    \ not the first scan
false value changed?

\ After the first scan, only look at ports that report a change. A device
\ that does not work would slow down each scan otherwise.
: scan-port ( port -- )
  dup port@                            ( port status )
  dup port-connect-chg and 0<>
  over port-connected and 0= 3 pick port-used? and or
                                       ( port status change? )
  rescan? if
    dup 0= if 3drop exit then
    true to changed?
  then
  2 pick port-used? and if             ( port status )
    \ The device that was there is gone
    over stop-port
  then
  port-connected and 0= if             ( port )
    port-changes swap port! exit
  then
  dup port-used? if drop else start-port then
;

: scan-ports ( -- )
  x-running? 0= if exit then
  x-num-ports 1+ 1 ?do i scan-port loop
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

: control-transfer ( id speed mps dir reqbuf reqlen databuf datalen -- fail? )
  xhci-control-xfer
;

: bulk-transfer
( id ep speed mps dir toggle-addr databuf datalen finalize? -- fail? )
  xhci-bulk-xfer
;

: create-intr-queue ( id ep speed mps reqsize reqcount reqtiming -- queue | 0 )
  xhci-create-intrq
;

: poll-intr-queue ( queue -- buf len | 0 )
  xhci-poll-intrq
;

: destroy-intr-queue ( queue -- )
  xhci-destroy-intrq
;

\ Queues for packets that arrive at any time. destroy-intr-queue frees them.
: create-bulk-queue ( id ep speed mps size count -- queue | 0 )
  0 ep-bulk-in create-queue
;

: poll-bulk-queue ( addr len queue -- actual | -2 )
  xhci-poll-bulkq
;

: alloc-usb-addr ( -- id | -1 )
  enable-slot
;

\ The other controllers leave it to usbhub to set the address of a device
: sets-address? ( -- flag )
  true
;

\ usbhub calls this for devices that are gone
: release-device ( id -- )
  release-slot
;

: address-device ( id hub-id hub-port speed -- ok? )
  xhci-address-device
;

: set-hub-info ( id #ports think-time -- )
  xhci-set-hub-info
;

: usb-enumerate-port ( speed hub-id hub-port -- id | -1 )
  xhci-enumerate-port
;

\ New devices become children of the active package
: rescan ( -- changed? )
  x-running? 0= active-pkg!-xt 0= or if false exit then
  active-pkg-xt execute >r
  hc-phandle active-pkg!-xt execute
  true to rescan?
  false to changed?
  ['] scan-ports catch drop
  r> active-pkg!-xt execute
  changed?
;

: poll-root-hub ( -- )
  rescan drop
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

\ Leave the controller to the operating system as after a reset
: quiesce ( -- )
  x-running? 0= if exit then
  false to x-running?
  xo-usbcmd op@ cmd-run invert and xo-usbcmd op!
  sts-halted sts-halted xo-usbsts d# 100 wait-op drop
  cmd-reset xo-usbcmd op!
  cmd-reset 0 xo-usbcmd d# 1000 wait-op drop
  sts-not-ready 0 xo-usbsts d# 1000 wait-op drop
;

headerless

\ -------------------------------------------------------------------------
\ Initialization (4.2)
\ -------------------------------------------------------------------------

\ Take the controller from a BIOS that uses it (7.1)
: take-ownership ( cap -- )
  dup le-rl@ h# 00010000 and if
    dup le-rl@ h# 01000000 or over le-rl!
    d# 1000 0 do
      dup le-rl@ h# 00010000 and 0= if leave then
      1 ms
    loop
  then
  \ No system management interrupts any more
  4 + dup le-rl@ h# 000e1fee and h# e0000000 or swap le-rl!
;

: walk-capabilities ( -- )
  x-cap xc-hccparams1 + le-rl@ d# 16 rshift 2 lshift
  ?dup 0= if exit then
  x-cap +                              ( cap )
  begin
    dup le-rl@ dup h# ff and xcap-legacy = if over take-ownership then
    8 rshift h# ff and ?dup
  while
    2 lshift +
  repeat
  drop
;

: page-size ( -- n )
  xo-pagesize op@ h# ffff and ?dup 0= if /page exit then
  dup negate and d# 12 lshift
;

\ Memory for the controller's own use (4.20)
: setup-scratchpad ( -- )
  x-cap xc-hcsparams2 + le-rl@
  dup d# 21 rshift h# 1f and 5 lshift swap d# 27 rshift h# 1f and or
  d# 512 min ?dup 0= if exit then
  new-page swap                        ( array n )
  0 do
    page-size dup new-block blk>phys
    over blk>virt i 8 * + dx!
  loop
  dup sync-page
  blk>phys dcbaa blk>virt dx!
  dcbaa sync-page
;

: xhci-start ( -- ok? )
  xo-usbcmd op@ cmd-run invert and xo-usbcmd op!
  sts-halted sts-halted xo-usbsts d# 100 wait-op drop
  cmd-reset xo-usbcmd op!
  1 ms
  cmd-reset 0 xo-usbcmd d# 1000 wait-op 0= if false exit then
  sts-not-ready 0 xo-usbsts d# 1000 wait-op 0= if false exit then

  x-num-slots xo-config op!
  new-page to dcbaa
  setup-scratchpad
  dcbaa blk>phys xo-dcbaap opx!
  cmd-ring ring-init
  cmd-ring ring-next xo-crcr opx!

  new-page to event-page
  0 to ev-index 1 to ev-cycle
  new-page to erst
  event-page blk>phys erst blk>virt dx!
  #trbs erst blk>virt 8 + dl!
  erst sync-page
  1 xr-erstsz rt!
  event-page blk>phys xr-erdp rtx!
  erst blk>phys xr-erstba rtx!

  new-page to input-ctx
  \ A TRB cannot cross 64 KiB, so align the buffer to its size
  /bounce /bounce new-block to bounce

  xo-usbcmd op@ cmd-run or xo-usbcmd op!
  sts-halted 0 xo-usbsts d# 100 wait-op
;

: xhci-hw-init ( -- )
  x-cap 0= if exit then
  x-cap xc-caplength + le-rl@
  dup u32 h# ffff h# ffff wljoin = if drop exit then
  h# ff and x-cap + to x-op
  x-cap xc-rtsoff + le-rl@ h# 1f invert and x-cap + to x-rt
  x-cap xc-dboff + le-rl@ 3 invert and x-cap + to x-db
  x-cap xc-hcsparams1 + le-rl@
  dup h# ff and max-slots min to x-num-slots
  d# 24 rshift max-ports min to x-num-ports
  x-cap xc-hccparams1 + le-rl@ 4 and if d# 64 else d# 32 then to x-ctx-size
  slots max-slots 1+ cells 0 fill
  port-dev max-ports 1+ cells 0 fill

  walk-capabilities
  xhci-start 0= if ." usbxhci: the controller does not start" cr exit then
  true to x-running?

  x-num-ports 1+ 1 ?do
    i port@ port-power and 0= if port-power i port! then
  loop
  d# 100 ms                            \ until devices are connected
  scan-ports
;

\ "address" has a second cell if it is above 4 GiB
: registers ( -- addr | 0 )
  " address" cur-phandle ?dup 0= if 2drop 0 exit then
  get-package-property if 0 exit then
  dup 8 < if decode-int nip nip exit then
  decode-int -rot decode-int nip nip   ( hi lo )
  swap d# 32 lshift or
;

0 value xbar-lo
0 value xbar-mid
0 value xbar-hi
0 value xbar-sz

: xhci-pci-setup ( -- )
  my-space 4 + " config-w@" $call-parent
  6 or
  my-space 4 + " config-w!" $call-parent
;

: map-xhci-bar0 ( -- addr | 0 )
  registers ?dup if exit then
  " assigned-addresses" get-my-property if 0 exit then
  begin dup d# 20 >= while
    decode-phys to xbar-hi to xbar-mid to xbar-lo
    decode-int drop decode-int         ( prop' len' sz )
    xbar-hi h# ff and h# 10 = if
      to xbar-sz 2drop
      xbar-lo xbar-mid xbar-hi xbar-sz " pci-map-in" $call-parent
      dup d# 16 rshift d# 16 rshift ?dup if
        encode-int 2 pick encode-int encode+ " address" property
      else
        dup encode-int " address" property
      then
      exit
    then
    drop
  repeat
  2drop 0
;

: usbxhci-init ( -- )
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

  xhci-pci-setup
  map-xhci-bar0 to x-cap
  xhci-hw-init
;

usbxhci-init

end0
