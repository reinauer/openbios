\ tag: NVM Express controller driver
\
\ Shared FCode driver for PCI Express SSDs (NVM Express 1.0 and later).
\ Creates a child node for each namespace. Commands run one at a time,
\ polled, on one admin queue and one I/O queue.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ Registers
\ -------------------------------------------------------------------------

h# 00 constant r-cap                   \ 64 bits
h# 0c constant r-intms
h# 14 constant r-cc
h# 1c constant r-csts
h# 24 constant r-aqa
h# 28 constant r-asq
h# 30 constant r-acq
h# 1000 constant r-doorbells

h# 00460001 constant cc-enable         \ entries of 64 and 16 bytes, 4 KiB pages
h# 1 constant csts-ready
h# 2 constant csts-fatal

\ Admin commands
h# 01 constant adm-create-sq
h# 05 constant adm-create-cq
h# 06 constant adm-identify
h# 09 constant adm-set-features

\ I/O commands
h# 00 constant io-flush
h# 01 constant io-write
h# 02 constant io-read

\ -------------------------------------------------------------------------
\ Memory: one page each for the queues, the list of pages of a transfer, and
\ the data of identify commands
\ -------------------------------------------------------------------------

h# 1000 constant /page
0 constant pg-asq
1 constant pg-acq
2 constant pg-iosq
3 constant pg-iocq
4 constant pg-prp
5 constant pg-data
6 constant #pages

d# 16 constant /queue                  \ entries
d# 32 constant max-disks
h# 100000 constant max-data            \ what fits in one page of pointers
d# 30000 constant cmd-timeout

headerless

fload pci-disk.fs

0 value regs
false value configured?
0 value db-stride
0 value ready-timeout

0 value mem-raw
0 value mem
0 value mem-iova

0 value /max-transfer
false value cache?

: nv@ ( reg -- u32 )  regs + le-rl@ ;
: nv! ( u32 reg -- )  regs + le-rl! ;

: page-virt ( n -- virt )  /page * mem + ;
: page-iova ( n -- iova )  /page * mem-iova + ;
: page-sync ( n -- )  dup page-virt swap page-iova /page do-dma-sync ;

\ -------------------------------------------------------------------------
\ Queues: 0 is the admin queue, 1 the I/O queue
\ -------------------------------------------------------------------------

create sq-tail 2 cells allot
create cq-head 2 cells allot
create cq-phase 2 cells allot

0 value cur-q
0 value cur-sqe

: q@ ( array -- n )  cur-q cells + @ ;
: q! ( n array -- )  cur-q cells + ! ;

: doorbell! ( value cq? -- )
  if 1 else 0 then cur-q 2* + db-stride * r-doorbells + nv!
;

: sqe! ( u32 index -- )  4 * cur-sqe + mem-l! ;
: sqe-a! ( addr index -- )  4 * cur-sqe + mem-a! ;

: new-command ( nsid opcode q -- )
  to cur-q
  cur-q 2* page-virt sq-tail q@ h# 40 * + to cur-sqe
  cur-sqe h# 40 0 fill
  sq-tail q@ d# 16 lshift or 0 sqe!    \ the slot is also the identifier
  1 sqe!
;

: cqe ( -- addr )  cur-q 2* 1+ page-virt cq-head q@ d# 16 * + ;

: controller-off ( -- )
  0 r-cc nv!
  get-msecs ready-timeout +
  begin
    r-csts nv@ csts-ready and 0=
    over expired? or
  until
  drop
  false to configured?
;

\ The controller inverts the phase bit each time it goes through the queue
: wait-entry ( -- ok? )
  get-msecs cmd-timeout +
  begin
    cur-q 2* 1+ page-sync
    cqe d# 12 + mem-l@ d# 16 rshift 1 and cq-phase q@ = if
      drop true exit
    then
    r-csts nv@ csts-fatal and if drop false exit then
    dup expired?
  until
  drop false
;

: run-command ( -- error? )
  cur-q 2* page-sync
  sq-tail q@ 1+ /queue mod dup sq-tail q!
  false doorbell!
  wait-entry 0= if
    \ The command may still be running, and must not write to memory later
    controller-off
    true exit
  then
  cqe d# 12 + mem-l@ d# 17 rshift h# 7ff and 0<>
  cq-head q@ 1+ dup /queue = if
    drop 0
    1 cq-phase q@ - cq-phase q!
  then
  dup cq-head q! true doorbell!
;

\ The result of a command is in the first cell of the entry before the head
: identify ( nsid what -- error? )
  swap adm-identify 0 new-command
  d# 10 sqe!
  pg-data page-iova 6 sqe-a!
  pg-data page-virt /page 0 fill
  pg-data page-sync
  run-command
  pg-data page-sync
;

: data ( offset -- addr )  pg-data page-virt + ;

: create-queues ( -- ok? )
  \ One queue of each kind
  0 adm-set-features 0 new-command
  7 d# 10 sqe!
  run-command drop

  0 adm-create-cq 0 new-command
  pg-iocq page-iova 6 sqe-a!
  /queue 1- d# 16 lshift 1 or d# 10 sqe!
  1 d# 11 sqe!                         \ one contiguous piece, no interrupts
  run-command if false exit then

  0 adm-create-sq 0 new-command
  pg-iosq page-iova 6 sqe-a!
  /queue 1- d# 16 lshift 1 or d# 10 sqe!
  h# 10001 d# 11 sqe!                  \ completion queue 1
  run-command 0=
;

: alloc-pages ( -- ok? )
  mem if true exit then
  #pages 1+ /page * do-dma-alloc dup 0= if exit then
  dup to mem-raw
  /page 1- + /page 1- invert and to mem
  mem #pages /page * do-dma-map-in to mem-iova
  true
;

: identify-controller ( -- ok? )
  0 1 identify if false exit then
  d# 77 data c@                        ( limit: a power of 2 in pages )
  dup 0= over 8 > or if drop 8 then
  /page swap lshift max-data min to /max-transfer
  d# 525 data c@ 1 and 0<> to cache?
  true
;

: configure ( -- ok? )
  configured? if true exit then
  regs 0= if false exit then
  r-csts nv@ u32-mask = if false exit then
  r-cap 4 + nv@
  dup d# 16 rshift h# f and if drop false exit then \ no pages of 4 KiB
  h# f and 4 swap lshift to db-stride
  r-cap nv@ d# 24 rshift 1+ d# 500 * to ready-timeout
  alloc-pages 0= if false exit then

  controller-off
  mem #pages /page * 0 fill
  mem mem-iova #pages /page * do-dma-sync
  2 0 do
    0 sq-tail i cells + !
    0 cq-head i cells + !
    1 cq-phase i cells + !
  loop
  u32-mask r-intms nv!
  /queue 1- dup d# 16 lshift or r-aqa nv!
  pg-asq page-iova regs r-asq + le-ra!
  pg-acq page-iova regs r-acq + le-ra!
  cc-enable r-cc nv!
  get-msecs ready-timeout +
  begin
    r-csts nv@ dup csts-fatal and if 2drop false exit then
    csts-ready and 0=
  while
    dup expired? if drop controller-off false exit then
  repeat
  drop
  true to configured?
  create-queues 0= if controller-off false exit then
  identify-controller 0= if controller-off false exit then
  true
;

\ -------------------------------------------------------------------------
\ Transfers
\ -------------------------------------------------------------------------

0 value prp-next

\ The first pointer can start anywhere in a page. The second is the next
\ page, or a list of all other pages.
: build-prps ( -- )
  xc-iova 6 sqe-a!
  xc-iova /page 1- invert and /page + to prp-next
  xc-iova xc-len + prp-next -          ( bytes in other pages )
  dup 0<= if drop exit then
  dup /page <= if drop prp-next 8 sqe-a! exit then
  /page 1- + /page / 0 do
    prp-next pg-prp page-virt i 8 * + mem-a!
    prp-next /page + to prp-next
  loop
  pg-prp page-sync
  pg-prp page-iova 8 sqe-a!
;

0 value rw-lba
0 value rw-count

external

: open ( -- ok? )
  configure
;

: close ( -- )
;

: unit-alias ( -- str len )  " nvme" ;

: unit-info ( nsid -- blocks block-size max-transfer )
  configure 0= if drop 0 d# 512 0 exit then
  0 identify if 0 d# 512 0 exit then
  0 data mem-n@
  d# 26 data c@ h# f and 4 * d# 128 + data mem-l@ ( blocks format )
  \ Blocks with metadata, or of an impossible size, cannot be used
  dup h# ffff and 0<> swap d# 16 rshift h# ff and
  tuck 9 d# 16 between 0= or if 2drop 0 d# 512 0 exit then
  1 swap lshift
  /max-transfer
;

: unit-rw ( addr len block count write? nsid -- error? )
  >r to xc-write? to rw-count to rw-lba to xc-len to xc-addr r>
  configure 0= if drop true exit then
  xc-addr 3 and 0<> data-in 0= if drop true exit then
  xc-write? if io-write else io-read then 1 new-command
  build-prps
  rw-lba d# 10 sqe-a!
  rw-count 1- d# 12 sqe!
  run-command
  data-out
;

: unit-flush ( nsid -- )
  cache? configured? and 0= if drop exit then
  io-flush 1 new-command
  run-command drop
;

\ Stop all DMA before an operating system takes over
: quiesce ( -- )
  configured? if controller-off then
;

: selftest ( -- error? )
  configure 0=
;

headerless

create ns-list max-disks /l* allot

: probe-disks ( -- )
  ns-list max-disks /l* 0 fill
  0 1 identify if exit then
  d# 516 data mem-l@                   ( number of namespaces )
  0 2 identify if
    \ Version 1.0 does not have the list of the ones that exist
    max-disks min 0 ?do i 1+ ns-list i la+ l! loop
  else
    drop
    max-disks 0 do 0 i la+ data mem-l@ ns-list i la+ l! loop
  then
  max-disks 0 do
    ns-list i la+ l@ ?dup 0= if leave then
    dup unit-info 2drop if add-disk else drop then
  loop
;

: nvme-init ( -- )
  " nvme" device-name
  " nvme" device-type
  map-registers dup 0= if drop exit then to regs
  controller-properties
  configure 0= if exit then
  quiesce-add-xt ?dup if cur-phandle swap execute then
  probe-disks
;

nvme-init

end0
