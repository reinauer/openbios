\ tag: AHCI Serial ATA host controller driver
\
\ Shared FCode driver for Serial ATA controllers with the AHCI register
\ interface (AHCI 1.3.1). Creates a child node for the device on each port
\ and runs one command at a time, polled, in command slot 0.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ Registers (AHCI 1.3.1, section 3)
\ -------------------------------------------------------------------------

h# 00 constant hba-cap
h# 04 constant hba-ghc
h# 0c constant hba-pi
h# 24 constant hba-cap2
h# 28 constant hba-bohc

h# 80000000 constant cap-s64a          \ 64-bit addresses
h# 80000000 constant ghc-ae            \ AHCI enable
h# 00000002 constant ghc-ie            \ interrupt enable
h# 00000001 constant cap2-boh          \ BIOS/OS handoff supported
h# 00000001 constant bohc-bos          \ owned by the BIOS
h# 00000002 constant bohc-oos          \ owned by the OS

h# 100 constant hba-ports
h# 080 constant /port

h# 00 constant px-clb                  \ command list
h# 08 constant px-fb                   \ received FIS
h# 10 constant px-is
h# 14 constant px-ie
h# 18 constant px-cmd
h# 20 constant px-tfd
h# 24 constant px-sig
h# 28 constant px-ssts
h# 2c constant px-sctl
h# 30 constant px-serr
h# 38 constant px-ci

h# 00000001 constant cmd-st            \ process the command list
h# 00000002 constant cmd-sud           \ spin up device
h# 00000004 constant cmd-pod           \ power on device
h# 00000010 constant cmd-fre           \ FIS receive enable
h# 00004000 constant cmd-fr            \ FIS receive running
h# 00008000 constant cmd-cr            \ command list running
h# 10000000 constant cmd-active        \ interface power state: active

h# 00000088 constant tfd-busy          \ BSY or DRQ
h# 00000001 constant tfd-err
h# 78000000 constant is-errors         \ TFES, HBFS, HBDS, IFS

\ -------------------------------------------------------------------------
\ Memory of a port (section 4). Only the first command slot is used, but
\ the command list has a fixed size.
\ -------------------------------------------------------------------------

h# 000 constant mem-list
h# 400 constant mem-fis
h# 500 constant mem-table              \ command FIS
h# 540 constant mem-acmd               \ ATAPI command
h# 580 constant mem-prd                \ one data region
h# 600 constant /mem
h# 400 constant mem-align
h# 090 constant /table

d# 32 constant max-ports
d# 500 constant stop-timeout
d# 10000 constant ready-timeout
d# 30000 constant cmd-timeout

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"      (find-xt) value active-pkg-xt
" QUIESCE-add"         (find-xt) value quiesce-add-xt
" is-call-parent"      (find-xt) value is-call-parent-xt
" $eval-fcode-module"  (find-xt) value eval-mod-xt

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

: buf-le-l! ( u32 addr -- )
  4 bounds do
    dup h# ff and i c!
    8 rshift
  loop
  drop
;

\ A 64-bit little-endian address
: buf-le-a! ( u addr -- )
  2dup buf-le-l!
  swap d# 16 rshift d# 16 rshift swap 4 + buf-le-l!
;

\ -------------------------------------------------------------------------
\ Properties and DMA
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false exit then
  decode-int nip nip true
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: parent-method? ( str len -- xt true | false )
  my-parent ?dup 0= if 2drop false exit then
  ihandle>phandle find-method
;

: do-dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if my-parent call-package else alloc-mem then
;

: do-dma-free ( virt size -- )
  " dma-free" parent-method? if my-parent call-package else free-mem then
;

: do-dma-map-in ( virt size -- devaddr )
  " dma-map-in" parent-method? if
    >r false r> my-parent call-package
  else
    drop
  then
;

: do-dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if my-parent call-package else 3drop then
;

: do-dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if my-parent call-package else 3drop then
;

\ -------------------------------------------------------------------------
\ Ports
\ -------------------------------------------------------------------------

0 value hba
false value configured?

\ Per port: allocated memory, aligned memory, its device address
create port-raw  max-ports cells allot
create port-virt max-ports cells allot
create port-iova max-ports cells allot
port-raw  max-ports cells 0 fill
port-virt max-ports cells 0 fill
port-iova max-ports cells 0 fill

0 value cur-port
0 value cur-regs
0 value cur-mem
0 value cur-iova

: hba@ ( reg -- u32 )  hba + le-rl@ ;
: hba! ( u32 reg -- )  hba + le-rl! ;
: px@  ( reg -- u32 )  cur-regs + le-rl@ ;
: px!  ( u32 reg -- )  cur-regs + le-rl! ;

: px-set   ( bits reg -- )  dup px@ rot or swap px! ;
: px-clear ( bits reg -- )  dup px@ rot invert and swap px! ;

: select-port ( port -- )
  dup to cur-port
  dup /port * hba-ports + hba + to cur-regs
  dup cells port-virt + @ to cur-mem
  cells port-iova + @ to cur-iova
;

: port-implemented? ( port -- flag )
  1 swap lshift hba-pi hba@ and 0<>
;

: expired? ( deadline -- flag )
  get-msecs swap - 0>
;

: wait-clear ( mask reg msecs -- ok? )
  get-msecs + -rot                     ( deadline mask reg )
  begin
    2dup px@ and 0= if 3drop true exit then
    2 pick expired?
  until
  3drop false
;

: link-up? ( -- flag )
  px-ssts px@ h# f and 3 =
;

: wait-link ( deadline -- up? )
  begin
    link-up? if drop true exit then
    dup expired?
  until
  drop false
;

: clear-errors ( -- )
  u32-mask px-serr px!
  u32-mask px-is px!
;

\ Section 10.1.2: stop the command list before the FIS receive area
: port-stop ( -- ok? )
  cmd-st px-cmd px-clear
  cmd-cr px-cmd stop-timeout wait-clear
  cmd-fre px-cmd px-clear
  cmd-fr px-cmd stop-timeout wait-clear and
;

: port-start ( -- )
  cmd-st px-cmd px-set
;

: wait-ready ( -- ok? )
  tfd-busy px-tfd ready-timeout wait-clear
;

\ COMRESET (section 10.4.2), with the command list stopped
: port-reset ( -- ok? )
  px-sctl px@ h# f invert and
  dup 1 or px-sctl px!
  2 ms
  px-sctl px!
  get-msecs d# 1000 + wait-link 0= if false exit then
  clear-errors
  wait-ready
;

\ Restart the command list after an error (section 6.2.2)
: port-recover ( -- )
  cmd-st px-cmd px-clear
  cmd-cr px-cmd stop-timeout wait-clear drop
  clear-errors
  px-tfd px@ tfd-busy and if port-reset drop then
  port-start
;

: port-alloc ( port -- ok? )
  dup cells port-raw + @ if drop true exit then
  /mem mem-align + do-dma-alloc dup 0= if 2drop false exit then
  2dup swap cells port-raw + !
  mem-align 1- + mem-align 1- invert and
  2dup swap cells port-virt + !
  /mem do-dma-map-in swap cells port-iova + !
  true
;

: port-free ( port -- )
  dup cells port-virt + dup @ 0 rot !
  over cells port-iova + dup @ 0 rot !
  /mem do-dma-map-out
  cells port-raw + dup @ 0 rot !
  /mem mem-align + do-dma-free
;

\ Give the port its memory and power up the device
: port-setup ( port -- )
  dup port-alloc 0= if drop exit then
  select-port
  port-stop drop
  0 px-ie px!
  cur-mem /mem 0 fill
  cur-mem cur-iova /mem do-dma-sync
  cur-iova mem-list +
  dup px-clb px! d# 16 rshift d# 16 rshift px-clb 4 + px!
  cur-iova mem-fis +
  dup px-fb px! d# 16 rshift d# 16 rshift px-fb 4 + px!
  clear-errors
  cmd-fre cmd-sud or cmd-pod or cmd-active or px-cmd px-set
;

\ Is there a device, and does it accept commands?
: port-attach ( deadline port -- ok? )
  dup cells port-virt + @ 0= if 2drop false exit then
  select-port
  wait-link 0= if false exit then
  clear-errors
  wait-ready 0= if
    port-reset 0= if false exit then
  then
  port-start
  true
;

\ -------------------------------------------------------------------------
\ Controller
\ -------------------------------------------------------------------------

\ Section 10.6.3
: take-ownership ( -- )
  hba-cap2 hba@ cap2-boh and 0= if exit then
  hba-bohc hba@ bohc-oos or hba-bohc hba!
  get-msecs d# 2000 +
  begin
    hba-bohc hba@ bohc-bos and 0=
    over expired? or
  until
  drop
;

: configure ( -- ok? )
  configured? if true exit then
  hba 0= if false exit then
  hba-cap hba@ u32-mask = if false exit then
  take-ownership
  hba-ghc hba@ ghc-ae or ghc-ie invert and hba-ghc hba!

  max-ports 0 do
    i port-implemented? if i port-setup then
  loop
  \ All links come up at the same time
  get-msecs d# 200 +
  max-ports 0 do
    i port-implemented? if
      dup i port-attach 0= if
        i cells port-raw + @ if
          i select-port port-stop drop
          i port-free
        then
      then
    then
  loop
  drop
  true dup to configured?
;

\ -------------------------------------------------------------------------
\ Commands
\ -------------------------------------------------------------------------

0 value xc-addr
0 value xc-buf
0 value xc-iova
0 value xc-len
0 value xc-write?
0 value xc-lba

: table! ( byte offset -- )  cur-mem mem-table + + c! ;

\ Start a host to device register FIS
: new-fis ( command -- )
  cur-mem mem-table + /table 0 fill
  h# 27 0 table!
  h# 80 1 table!
  2 table!
;

: build-header ( atapi? -- )
  if h# 20 else 0 then
  xc-write? if h# 40 or then
  5 or                                 ( flags ) \ length of the FIS in cells
  xc-len if h# 10000 or then           \ one data region
  cur-mem mem-list + buf-le-l!
  0 cur-mem mem-list + 4 + buf-le-l!
  cur-iova mem-table + cur-mem mem-list + 8 + buf-le-a!
;

: wait-command ( -- error? )
  get-msecs cmd-timeout +
  begin
    px-is px@ is-errors and if drop true exit then
    px-ci px@ 1 and 0= if
      drop
      px-is px@ is-errors and
      px-tfd px@ tfd-err and or 0<> exit
    then
    dup expired?
  until
  drop true
;

: issue ( atapi? -- error? )
  build-header
  xc-len if
    xc-buf xc-len do-dma-map-in to xc-iova
    xc-iova cur-mem mem-prd + buf-le-a!
    xc-len 1- cur-mem mem-prd + d# 12 + buf-le-l!
    xc-buf xc-iova xc-len do-dma-sync
  then
  cur-mem cur-iova /mem do-dma-sync
  clear-errors
  1 px-ci px!
  wait-command
  dup if port-recover then
  xc-len if
    xc-buf xc-iova xc-len do-dma-sync
    xc-buf xc-iova xc-len do-dma-map-out
  then
;

\ Data has to start at an even address, and some controllers cannot reach
\ memory above 4 GiB
: bounce? ( -- flag )
  xc-len 0= if false exit then
  xc-addr 1 and if true exit then
  xc-addr xc-len + 1- d# 16 rshift d# 16 rshift 0<>
  hba-cap hba@ cap-s64a and 0= and
;

: run-command ( atapi? -- error? )
  xc-addr to xc-buf
  bounce? 0= if issue exit then
  xc-len do-dma-alloc dup 0= if 2drop true exit then
  to xc-buf
  xc-write? if xc-addr xc-buf xc-len move then
  issue
  dup 0= xc-write? 0= and if xc-buf xc-addr xc-len move then
  xc-buf xc-len do-dma-free
;

: usable-port? ( port -- flag )
  dup max-ports u< 0= if drop false exit then
  select-port
  configured? cur-mem 0<> and
;

external

: open ( -- ok? )
  configure
;

: close ( -- )
;

: decode-unit ( str len -- port )
  base @ >r hex
  $number if 0 then
  r> base !
;

: encode-unit ( port -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

\ The signature tells ATA from ATAPI devices
: port-signature ( port -- signature )
  usable-port? if px-sig px@ else u32-mask then
;

\ len is even and at most 4 MiB
: ata-command ( addr len write? lba count command port -- error? )
  usable-port? 0= if 3drop 3drop true exit then
  dup new-fis
  h# 40 swap                           ( ... lba count device command )
  dup h# c8 = swap h# ca = or if       \ 28-bit commands
    2 pick d# 24 rshift h# f and or
  then
  7 table!
  dup h# ff and d# 12 table!
  8 rshift h# ff and d# 13 table!
  to xc-lba
  3 0 do
    xc-lba h# ff and i 4 + table!
    xc-lba 8 rshift to xc-lba
  loop
  3 0 do
    xc-lba h# ff and i 8 + table!
    xc-lba 8 rshift to xc-lba
  loop
  to xc-write? to xc-len to xc-addr
  false run-command
;

\ Only for commands without data or that read. cdb has 12 bytes.
: atapi-command ( addr len cdb port -- error? )
  usable-port? 0= if 3drop true exit then
  h# a0 new-fis
  cur-mem mem-acmd + d# 12 move
  to xc-len to xc-addr
  false to xc-write?
  xc-len if 1 3 table! then            \ transfer the data with DMA
  true run-command
;

\ Stop all DMA before an operating system takes over
: quiesce ( -- )
  configured? 0= if exit then
  max-ports 0 do
    i usable-port? if port-stop drop then
  loop
  false to configured?
;

: selftest ( -- error? )
  configure 0=
;

headerless

\ -------------------------------------------------------------------------
\ Device nodes
\ -------------------------------------------------------------------------

: install-dma-relays ( -- )
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  then
;

: probe-ports ( -- )
  max-ports 0 do
    i usable-port? if
      new-device
      i encode-int " reg" property
      install-dma-relays
      " sata-disk" eval-mod-xt ?dup if execute drop else 2drop then
      finish-device
    then
  loop
;

0 value ahci-bar-lo
0 value ahci-bar-mid
0 value ahci-bar-hi
0 value ahci-bar-sz

: ahci-pci-setup ( -- addr )
  " address" prop-int? if ?dup if exit then then
  my-space 4 + " config-w@" $call-parent
  6 or
  my-space 4 + " config-w!" $call-parent
  " assigned-addresses" get-my-property if 0 exit then
  begin dup d# 20 >= while
    decode-phys to ahci-bar-hi to ahci-bar-mid to ahci-bar-lo
    decode-int drop decode-int         ( prop' len' sz )
    ahci-bar-hi h# ff and h# 24 = if
      to ahci-bar-sz 2drop
      ahci-bar-lo ahci-bar-mid ahci-bar-hi ahci-bar-sz " pci-map-in" $call-parent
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

: ahci-init ( -- )
  ahci-pci-setup dup 0= if drop exit then to hba
  " sata" device-name
  " sata" device-type
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  install-dma-relays
  configure 0= if exit then
  quiesce-add-xt ?dup if cur-phandle swap execute then
  probe-ports
;

ahci-init

end0
