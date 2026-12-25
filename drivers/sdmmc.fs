\ tag: SD host controller driver, for eMMC chips and SD cards
\
\ Shared FCode driver for controllers with the standard register interface
\ (SD Host Controller Simplified Specification) that support ADMA2. It
\ creates a child node for the chip or card in the first slot, and uses the
\ modes up to 52 MHz, which need no tuning for the board.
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

h# 04 constant r-blksize               \ 16 bits
h# 06 constant r-blkcnt                \ 16
h# 08 constant r-arg
h# 0c constant r-mode                  \ 16
h# 0e constant r-cmd                   \ 16
h# 10 constant r-response              \ 4 x 32
h# 24 constant r-present
h# 28 constant r-hostctl               \ 8
h# 29 constant r-power                 \ 8
h# 2c constant r-clock                 \ 16
h# 2e constant r-timeout               \ 8
h# 2f constant r-reset                 \ 8
h# 30 constant r-int                   \ 16
h# 32 constant r-err                   \ 16
h# 34 constant r-inten                 \ 16
h# 36 constant r-erren                 \ 16
h# 38 constant r-sigen
h# 40 constant r-caps
h# 58 constant r-adma
h# fe constant r-version               \ 16

h# 1 constant reset-all
h# 2 constant reset-cmd
h# 4 constant reset-data

h# 0001 constant int-command
h# 0002 constant int-transfer
h# 8000 constant int-error

\ Command register: kind of response and data
h# 00 constant rsp-none
h# 09 constant rsp-long
h# 02 constant rsp-ocr                 \ R3 and R4 have no checksum
h# 1a constant rsp-r1
h# 1b constant rsp-busy
h# 20 constant with-data

h# 80000 constant caps-adma2
h# 40000 constant caps-8bit
h# 200000 constant caps-highspeed

d# 512 constant /block
h# 80000 constant /max-transfer
h# 8000 constant /piece                \ of data in an ADMA2 descriptor
h# 100 constant /table
h# 200 constant /data
/table /data + constant /mem

headerless

fload pci-disk.fs

0 value regs
false value configured?
0 value caps

0 value mem-raw
0 value mem                            \ descriptor table, then a data block
0 value mem-iova

false value mmc?                       \ eMMC, not SD
false value block-addresses?           \ not byte addresses
0 value rca                            \ address of the card, upper half
0 value blocks
0 value hostctl
create csd 4 cells allot

: rb  ( reg -- u8 )   regs + rb@ ;
: rb> ( u8 reg -- )   regs + rb! ;
: rw  ( reg -- u16 )  regs + le-rw@ ;
: rw> ( u16 reg -- )  regs + le-rw! ;
: r32 ( reg -- u32 )  regs + le-rl@ ;
: r32> ( u32 reg -- ) regs + le-rl! ;

: data ( offset -- addr )  mem /table + + ;

\ -------------------------------------------------------------------------
\ Host controller
\ -------------------------------------------------------------------------

: host-reset ( bits -- ok? )
  dup r-reset rb>
  get-msecs d# 200 +                   ( bits deadline )
  begin
    over r-reset rb and 0= if 2drop true exit then
    dup expired?
  until
  2drop false
;

: base-khz ( -- khz )
  caps 8 rshift r-version rw h# ff and 2 >= if h# ff else h# 3f then and
  dup 0= if drop d# 200 then           \ the controller does not know
  d# 1000 *
;

\ The clock is the base clock, or divided by twice the divisor. Before
\ version 3 the divisor is a power of two.
: divisor ( khz -- n )
  base-khz                             ( khz base )
  2dup >= if 2drop 0 exit then
  swap 2* tuck 1- + swap /             ( n )
  r-version rw h# ff and 2 >= if h# 3ff min exit then
  1 begin 2dup > while 2* repeat nip h# 80 min
;

: set-clock ( khz -- ok? )
  0 r-clock rw>
  divisor
  dup h# ff and 8 lshift swap 8 rshift 3 and 6 lshift or 1 or
  dup r-clock rw>
  get-msecs d# 200 +                   ( clock deadline )
  begin
    r-clock rw 2 and 0=
  while
    dup expired? if 2drop false exit then
  repeat
  drop
  4 or r-clock rw>
  1 ms
  true
;

: hostctl! ( bits -- )
  dup to hostctl r-hostctl rb>
;

: power-on ( -- )
  0 r-power rb>
  caps h# 01000000 and if h# e else    \ 3.3 V
  caps h# 02000000 and if h# c else    \ 3.0 V
  h# a then then                       \ 1.8 V
  dup r-power rb>
  1 or r-power rb>
  d# 10 ms
;

: host-init ( -- ok? )
  reset-all host-reset 0= if false exit then
  r-caps r32 to caps
  caps caps-adma2 and 0= if false exit then
  h# 10 hostctl!                       \ ADMA2, one data line
  power-on
  h# e r-timeout rb>
  h# 01ff r-inten rw>
  h# 03ff r-erren rw>
  0 r-sigen r32>
  d# 400 set-clock
;

\ -------------------------------------------------------------------------
\ Commands
\ -------------------------------------------------------------------------

0 value cmd-flags
d# 1000 value cmd-timeout

: wait-present ( mask -- ok? )
  get-msecs cmd-timeout +
  begin
    over r-present r32 and 0= if 2drop true exit then
    dup expired?
  until
  2drop false
;

: wait-int ( bit -- ok? )
  get-msecs cmd-timeout +
  begin
    r-int rw
    dup int-error and if 3drop false exit then
    2 pick and if 2drop true exit then
    dup expired?
  until
  2drop false
;

: recover ( -- )
  reset-cmd host-reset drop
  reset-data host-reset drop
  h# ffff r-int rw>
  h# ffff r-err rw>
;

: command ( arg command flags -- error? )
  to cmd-flags
  cmd-flags rsp-busy = cmd-flags with-data and 0<> or if 3 else 1 then
  wait-present 0= if recover 2drop true exit then
  h# ffff r-int rw>
  h# ffff r-err rw>
  swap r-arg r32>
  8 lshift cmd-flags or r-cmd rw>
  int-command wait-int
  cmd-flags rsp-busy = cmd-flags with-data and 0<> or if
    dup if drop int-transfer wait-int then
  then
  dup 0= if recover then
  0=
;

: response ( -- u32 )  r-response r32 ;

: app-command ( arg command flags -- error? )
  rca d# 55 rsp-r1 command if 3drop true exit then
  command
;

\ -------------------------------------------------------------------------
\ Data
\ -------------------------------------------------------------------------

0 value bd-iova
0 value bd-left
0 value bd-entry

: build-table ( -- )
  xc-iova to bd-iova
  xc-len to bd-left
  mem to bd-entry
  begin bd-left while
    bd-left /piece min                 ( size )
    dup d# 16 lshift h# 21 or          \ valid, transfer
    over bd-left = if 2 or then        \ the last one
    bd-entry mem-l!
    bd-iova bd-entry 4 + mem-l!
    bd-iova over + to bd-iova
    bd-left swap - to bd-left
    bd-entry 8 + to bd-entry
  repeat
  mem mem-iova /table do-dma-sync
;

\ ADMA2 has 32-bit addresses, and needs data at multiples of 4
: bounce? ( -- flag )
  xc-addr 3 and 0<>
  xc-addr xc-len + 1- hi32 0<> or
;

0 value dc-app?

\ Data of a small command goes to xc-addr as well, which can be mem
: data-command ( arg command size -- error? )
  bounce? data-in 0= if 3drop true exit then
  build-table
  mem-iova r-adma r32>
  r-blksize rw>
  xc-len r-blksize rw / dup r-blkcnt rw> ( arg command count )
  1 > if h# 26 else 0 then             \ several blocks, stop by itself
  1 or xc-write? 0= if h# 10 or then
  r-mode rw>
  d# 10000 to cmd-timeout
  rsp-r1 with-data or
  dc-app? if app-command else command then
  d# 1000 to cmd-timeout
  data-out
;

\ Read a register of the card to the data block
: read-register ( arg command size -- error? )
  0 data to xc-addr
  dup to xc-len
  false to xc-write?
  data-command
;

\ Wait until the card is in the state for transfers, and check its status
: wait-card ( -- ok? )
  get-msecs d# 10000 +
  begin
    rca d# 13 rsp-r1 command if drop false exit then
    response h# 1f00 and h# 900 = if   \ ready, transfer state
      drop response h# fdf90080 and 0= exit
    then
    dup expired?
  until
  drop false
;

\ -------------------------------------------------------------------------
\ Starting a card
\ -------------------------------------------------------------------------

\ Bits of the CSD, which the controller stores without its last byte
: csd-bits ( low count -- n )
  >r 8 - d# 32 /mod                    ( bit index )
  dup cells csd + @ 2 pick rshift
  swap 1+ dup 4 < if cells csd + @ else drop 0 then
  rot d# 32 swap - dup d# 32 < if lshift else 2drop 0 then or
  1 r> lshift 1- and
;

: read-csd ( -- error? )
  rca 9 rsp-long command dup if exit then
  4 0 do i 4 * r-response + r32 csd i cells + ! loop
;

\ Capacity of old cards, up to 2 GB
: csd-blocks ( -- n )
  d# 62 d# 12 csd-bits 1+
  d# 47 3 csd-bits 2 + lshift
  d# 80 4 csd-bits 9 - lshift
;

: identify-card ( -- error? )
  0 2 rsp-long command
;

: select-card ( -- error? )
  rca 7 rsp-busy command if true exit then
  wait-card 0= if true exit then
  block-addresses? if false exit then
  /block d# 16 rsp-r1 command
;

: 4-lines ( -- )
  hostctl 2 or hostctl!
;

: high-speed ( khz -- )
  hostctl 4 or hostctl!
  set-clock drop
;

\ SD ----------------------------------------------------------------------

: sd-start ( -- ok? )
  0 to rca
  0 0 rsp-none command if false exit then
  2 ms
  h# 1aa 8 rsp-r1 command if 0 else
    response h# fff and h# 1aa = if h# 40000000 else 0 then
  then                                 ( capacity-bit )
  get-msecs d# 1000 +
  begin
    over h# ff8000 or d# 41 rsp-ocr app-command if 2drop false exit then
    response h# 80000000 and 0=
  while
    dup expired? if 2drop false exit then
    d# 10 ms
  repeat
  2drop
  response h# 40000000 and 0<> to block-addresses?
  true
;

\ Function 1 of group 1 is the mode with 50 MHz
: sd-high-speed ( -- )
  caps caps-highspeed and 0= if exit then
  h# 80fffff1 6 h# 40 read-register if exit then
  d# 16 data c@ h# f and 1 = if d# 50000 high-speed then
;

: sd-init ( -- ok? )
  sd-start 0= if false exit then
  false to mmc?
  identify-card if false exit then
  0 3 rsp-r1 command if false exit then
  response h# ffff0000 and to rca
  read-csd if false exit then
  d# 126 2 csd-bits case
    0 of csd-blocks endof
    1 of d# 48 d# 22 csd-bits 1+ d# 10 lshift endof
    0 swap
  endcase
  to blocks
  d# 25000 set-clock 0= if false exit then
  select-card if false exit then
  2 6 rsp-r1 app-command 0= if 4-lines then
  sd-high-speed
  true
;

\ eMMC --------------------------------------------------------------------

d# 179 constant ext-partition
d# 183 constant ext-buswidth
d# 185 constant ext-timing
d# 212 constant ext-blocks

: read-extcsd ( -- error? )
  0 8 /block read-register
;

: mmc-switch ( value index -- ok? )
  d# 16 lshift swap 8 lshift or h# 03000000 or
  6 rsp-busy command if false exit then
  wait-card
;

\ Try a number of data lines, and see if data arrives
: try-lines ( value bits -- ok? )
  hostctl >r
  swap ext-buswidth mmc-switch 0= if drop r> drop false exit then
  hostctl or hostctl!
  read-extcsd 0= if
    ext-blocks data mem-l@ blocks = if r> drop true exit then
  then
  r> hostctl!
  0 ext-buswidth mmc-switch drop
  false
;

: mmc-init ( -- ok? )
  0 to rca
  0 0 rsp-none command if false exit then
  2 ms
  get-msecs d# 1000 +
  begin
    h# 40ff8080 1 rsp-ocr command if drop false exit then
    response h# 80000000 and 0=
  while
    dup expired? if drop false exit then
    d# 10 ms
  repeat
  drop
  response h# 40000000 and 0<> to block-addresses?
  true to mmc?
  identify-card if false exit then
  h# 10000 to rca                      \ we choose the address
  rca 3 rsp-r1 command if false exit then
  read-csd if false exit then
  d# 122 4 csd-bits 4 < if             \ before version 4
    csd-blocks to blocks
    d# 20000 set-clock 0= if false exit then
    select-card 0= exit
  then
  d# 25000 set-clock 0= if false exit then
  select-card if false exit then
  read-extcsd if false exit then
  ext-blocks data mem-l@ to blocks

  \ An earlier program may have selected a boot partition
  ext-partition data c@ dup 7 and if
    h# f8 and ext-partition mmc-switch 0= if false exit then
  else
    drop
  then
  caps caps-highspeed and if
    1 ext-timing mmc-switch if d# 52000 high-speed then
  then
  caps caps-8bit and if 2 h# 20 try-lines else false then
  0= if 1 2 try-lines drop then
  blocks 0<>
;

\ -------------------------------------------------------------------------
\ Controller
\ -------------------------------------------------------------------------

: alloc-mem-block ( -- ok? )
  mem if true exit then
  /mem 8 + do-dma-alloc dup 0= if exit then
  dup to mem-raw
  7 + 7 invert and to mem
  mem /mem do-dma-map-in to mem-iova
  true
;

\ A slot for a chip on the board cannot have an SD card
: embedded? ( -- flag )
  caps d# 30 rshift 1 =
;

: configure ( -- ok? )
  configured? if true exit then
  regs 0= if false exit then
  r-present r32 u32-mask = if false exit then
  alloc-mem-block 0= if false exit then
  mem-iova hi32 if false exit then
  host-init 0= if false exit then
  embedded? if false else sd-init then
  dup 0= if
    drop host-init if mmc-init else false then
  then
  dup to configured?
  dup 0= if 0 r-clock rw> 0 r-power rb> then
;

external

: open ( -- ok? )
  configure
;

: close ( -- )
;

: unit-alias ( -- str len )  mmc? if " mmc" else " sd" then ;

: unit-info ( unit -- blocks block-size max-transfer )
  drop
  configure if blocks else 0 then
  /block /max-transfer
;

: unit-rw ( addr len block count write? unit -- error? )
  drop to xc-write? drop swap to xc-len swap to xc-addr ( block )
  configure 0= if drop true exit then
  block-addresses? 0= if /block * then
  xc-write? if d# 24 else d# 17 then
  xc-len /block > if 1+ then
  /block data-command
  dup if
    \ Leave the state in which the card sends or receives data
    0 d# 12 rsp-busy command drop
  then
  wait-card 0= or
;

\ All data is on the medium when a write is finished
: unit-flush ( unit -- )
  drop
;

\ Stop the controller before an operating system takes over
: quiesce ( -- )
  configured? if
    reset-all host-reset drop
    false to configured?
  then
;

: selftest ( -- error? )
  configure 0=
;

headerless

: sdmmc-init ( -- )
  " mmc" device-name
  " mmc" device-type
  map-registers dup 0= if drop exit then to regs
  controller-properties
  configure 0= if exit then
  quiesce-add-xt ?dup if cur-phandle swap execute then
  0 add-disk
;

sdmmc-init

end0
