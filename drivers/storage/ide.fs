\ tag: ATA / ATAPI IDE disk and CD-ROM driver
\
\ Shared parameterized FCode driver for ATA (CHS/LBA28/LBA48) and ATAPI
\ (CD-ROM) devices across legacy PIO (x86, amd64, sparc64, ppc PReP),
\ PCI-ATA, and MacIO MMIO ATA (ppc Heathrow/KeyLargo). Provides
\ read-blocks, write-blocks, block-size, max-transfer, quiesce, and
\ deblocker + disk-label interposition.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2004 Jens Axboe <axboe@suse.de>
\   Copyright (C) 2005 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ ATA / ATAPI register offsets, status bits, and opcodes (IEEE 1275 / ATA)
\ -------------------------------------------------------------------------

0 constant ide-reg-data
1 constant ide-reg-error
1 constant ide-reg-feature
2 constant ide-reg-nsector
3 constant ide-reg-sector
4 constant ide-reg-lcyl
5 constant ide-reg-hcyl
6 constant ide-reg-current
7 constant ide-reg-status
7 constant ide-reg-command
8 constant ide-reg-control
8 constant ide-reg-astatus

\ Control & Device/Head bits
h# 02 constant idecon-nien
h# 04 constant idecon-srst
h# 00 constant idehead-dev0
h# 10 constant idehead-dev1
h# 40 constant idehead-lba

\ Status bits
h# 01 constant stat-err
h# 08 constant stat-drq
h# 20 constant stat-wrerr
h# 40 constant stat-ready
h# 80 constant stat-busy

\ ATA opcodes
h# 20 constant ata-read
h# 24 constant ata-read-ext
h# 30 constant ata-write
h# 34 constant ata-write-ext
h# ec constant ata-identify
h# a0 constant ata-packet
h# a1 constant ata-identify-packet

\ ATAPI opcodes
h# 00 constant atapi-tur
h# 03 constant atapi-req-sense
h# 1b constant atapi-start-stop
h# 25 constant atapi-read-capacity
h# 28 constant atapi-read-10

h# 02 constant atapi-sense-not-ready

\ Drive types & addressing modes
0 constant type-unknown
1 constant type-ata
2 constant type-atapi

1 constant addr-chs
2 constant addr-lba28
3 constant addr-lba48

h# 1f0 constant def-ide-iobase
h# 3f6 constant def-ide-ctlbase

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" ioc@"               (find-xt) value ioc@-xt
" iow@"               (find-xt) value iow@-xt
" ioc!"               (find-xt) value ioc!-xt
" iow!"               (find-xt) value iow!-xt
" active-package"     (find-xt) value active-pkg-xt
" find-dev"           (find-xt) value find-dev-xt
" get-package-path"   (find-xt) value get-pkg-path-xt
" (property)"         (find-xt) value (property)-xt
" (is-user-word)"     (find-xt) value is-user-word-xt
" is-call-parent"     (find-xt) value is-call-parent-xt
" evaluate"           (find-xt) value evaluate-xt
" QUIESCE-add"        (find-xt) value quiesce-add-xt

: do-ioc@ ( port -- val )  ioc@-xt ?dup if execute else drop 0 then ;
: do-iow@ ( port -- val )  iow@-xt ?dup if execute else drop 0 then ;
: do-ioc! ( val port -- )  ioc!-xt ?dup if execute else 2drop then ;
: do-iow! ( val port -- )  iow!-xt ?dup if execute else 2drop then ;

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-w! ( u16 addr -- )
  swap wbsplit                         ( addr lo hi )
  2 pick 1+ c!
  swap c!
;

: buf-le-l@ ( addr -- u32 )
  dup buf-le-w@ swap 2+ buf-le-w@ wljoin
;

: buf-be-l@ ( addr -- u32 )
  dup 3 + c@
  over 2 + c@
  2 pick 1+ c@
  3 pick c@
  bljoin nip
;

\ -------------------------------------------------------------------------
\ Property inspection helpers
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if
    execute ?dup if exit then
  then
  my-self ?dup if
    ihandle>phandle exit
  then
  0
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

\ -------------------------------------------------------------------------
\ Per-drive record layout (17 cells) and active drive pointer
\ -------------------------------------------------------------------------

0 value cur-drv

0  cells constant off-io-base
1  cells constant off-ctl-base
2  cells constant off-mmio?
3  cells constant off-shift
4  cells constant off-unit
5  cells constant off-sel-ptr
6  cells constant off-present?
7  cells constant off-probed?
8  cells constant off-type
9  cells constant off-addr-mode
10 cells constant off-bs
11 cells constant off-max-sec
12 cells constant off-sectors-lo
13 cells constant off-sectors-hi
14 cells constant off-heads
15 cells constant off-spt
16 cells constant off-cyls
d# 17 cells constant drv-rec-size

: ide-io-base     ( -- n )  cur-drv off-io-base     + @ ;
: ide-ctl-base    ( -- n )  cur-drv off-ctl-base    + @ ;
: ide-mmio?       ( -- f )  cur-drv off-mmio?       + @ ;
: ide-shift       ( -- n )  cur-drv off-shift       + @ ;
: ide-unit        ( -- n )  cur-drv off-unit        + @ ;
: ide-selected    ( -- n )  cur-drv off-sel-ptr     + @ @ ;
: drv-present?    ( -- f )  cur-drv off-present?    + @ ;
: drv-probed?     ( -- f )  cur-drv off-probed?     + @ ;
: drv-type        ( -- n )  cur-drv off-type        + @ ;
: drv-addr-mode   ( -- n )  cur-drv off-addr-mode   + @ ;
: drv-bs          ( -- n )  cur-drv off-bs          + @ ;
: drv-max-sec     ( -- n )  cur-drv off-max-sec     + @ ;
: drv-sectors-lo  ( -- n )  cur-drv off-sectors-lo  + @ ;
: drv-sectors-hi  ( -- n )  cur-drv off-sectors-hi  + @ ;
: drv-heads       ( -- n )  cur-drv off-heads       + @ ;
: drv-spt         ( -- n )  cur-drv off-spt         + @ ;

: !ide-io-base    ( n -- )  cur-drv off-io-base     + ! ;
: !ide-ctl-base   ( n -- )  cur-drv off-ctl-base    + ! ;
: !ide-mmio?      ( f -- )  cur-drv off-mmio?       + ! ;
: !ide-shift      ( n -- )  cur-drv off-shift       + ! ;
: !ide-unit       ( n -- )  cur-drv off-unit        + ! ;
: !ide-sel-ptr    ( a -- )  cur-drv off-sel-ptr     + ! ;
: !ide-selected   ( n -- )  cur-drv off-sel-ptr     + @ ! ;
: !drv-present?   ( f -- )  cur-drv off-present?    + ! ;
: !drv-probed?    ( f -- )  cur-drv off-probed?     + ! ;
: !drv-type       ( n -- )  cur-drv off-type        + ! ;
: !drv-addr-mode  ( n -- )  cur-drv off-addr-mode   + ! ;
: !drv-bs         ( n -- )  cur-drv off-bs          + ! ;
: !drv-max-sec    ( n -- )  cur-drv off-max-sec     + ! ;
: !drv-sectors-lo ( n -- )  cur-drv off-sectors-lo  + ! ;
: !drv-sectors-hi ( n -- )  cur-drv off-sectors-hi  + ! ;
: !drv-heads      ( n -- )  cur-drv off-heads       + ! ;
: !drv-spt        ( n -- )  cur-drv off-spt         + ! ;
: !drv-cyls       ( n -- )  cur-drv off-cyls        + ! ;

\ Scratch state for current ATA/ATAPI transfer (non-reentrant across single xfer)
0 value tf-feat
0 value tf-nsec
0 value tf-sec
0 value tf-lcyl
0 value tf-hcyl
0 value tf-head
0 value tf-cmd
0 value tf-stat

0 value pkt-cdb
0 value pkt-buf
0 value pkt-len
0 value pkt-write?

0 value xf-addr
0 value xf-blk
0 value xf-nblks
0 value xf-write?
0 value xf-done
false value pio-write?
0 value atapi-cdb
0 value id-buf

\ -------------------------------------------------------------------------
\ Parameterized register & 16-bit data accessors
\ -------------------------------------------------------------------------

: ide-port-addr ( reg# -- addr )
  dup ide-reg-control = if
    drop
    ide-mmio? if
      ide-reg-control ide-shift lshift ide-io-base +
    else
      ide-ctl-base
    then
  else
    ide-shift lshift ide-io-base +
  then
;

: ide-b@ ( reg# -- val )
  ide-port-addr
  ide-mmio? if rb@ else do-ioc@ then
  h# ff and
;

: ide-b! ( val reg# -- )
  ide-port-addr
  ide-mmio? if rb! else do-ioc! then
;

\ Optional block transfers for port I/O ( port buf bytes -- )
" (port-insw)"  $find 0= if 2drop 0 then value port-insw-xt
" (port-outsw)" $find 0= if 2drop 0 then value port-outsw-xt

: ide-insw ( buf bytes -- )
  ide-mmio? if
    ide-reg-data ide-port-addr -rot     ( port buf bytes )
    2/ 0 ?do
      over rw@ over w!
      2+
    loop
    2drop
  else port-insw-xt if
    ide-reg-data ide-port-addr -rot
    port-insw-xt execute
  else
    ide-reg-data ide-port-addr -rot     ( port buf bytes )
    2/ 0 ?do
      over do-iow@ over buf-le-w!
      2+
    loop
    2drop
  then then
;

: ide-outsw ( buf bytes -- )
  ide-mmio? if
    ide-reg-data ide-port-addr -rot
    2/ 0 ?do
      dup w@ 2 pick rw!
      2+
    loop
    2drop
  else port-outsw-xt if
    ide-reg-data ide-port-addr -rot
    port-outsw-xt execute
  else
    ide-reg-data ide-port-addr -rot
    2/ 0 ?do
      dup buf-le-w@ 2 pick do-iow!
      2+
    loop
    2drop
  then then
;

\ Each access to the alternate status register takes at least 100 ns
: ide-400ns ( -- )
  ide-reg-astatus ide-b@ drop
  ide-reg-astatus ide-b@ drop
  ide-reg-astatus ide-b@ drop
  ide-reg-astatus ide-b@ drop
;

\ Wait until BUSY clears (up to 5s). Returns ( stat err? ).
: ide-wait-stat ( ok-mask bad-mask -- stat err? )
  ide-400ns
  0                                    ( ok-mask bad-mask stat )
  d# 6000 0 do
    drop
    ide-reg-status ide-b@
    dup stat-busy and 0= if leave then
    \ Data usually follows within microseconds, so do not sleep at first
    i d# 1000 >= if 1 ms then
  loop                                 ( ok-mask bad-mask stat )
  dup to tf-stat
  dup rot and if
    nip true exit
  then
  over 0= if
    nip false exit
  then
  tuck and 0=
;

: ide-select-drive ( -- err? )
  0 stat-busy ide-wait-stat nip if true exit then
  ide-unit ide-selected = if false exit then
  ide-unit if idehead-dev1 else idehead-dev0 then
  ide-reg-current ide-b!
  ide-400ns
  0 stat-busy ide-wait-stat nip if true exit then
  ide-unit !ide-selected
  false
;

: ide-write-tf ( -- )
  idecon-nien ide-reg-control ide-b!
  tf-feat ide-reg-feature ide-b!
  tf-nsec ide-reg-nsector ide-b!
  tf-sec  ide-reg-sector  ide-b!
  tf-lcyl ide-reg-lcyl    ide-b!
  tf-hcyl ide-reg-hcyl    ide-b!
  tf-head ide-unit if idehead-dev1 or then ide-reg-current ide-b!
  tf-cmd  ide-reg-command ide-b!
  ide-400ns
;

: ide-clear-tf ( -- )
  0 to tf-feat  0 to tf-nsec  0 to tf-sec
  0 to tf-lcyl  0 to tf-hcyl  0 to tf-head  0 to tf-cmd
;

\ -------------------------------------------------------------------------
\ ATA PIO data-in / data-out protocols
\ -------------------------------------------------------------------------

: ide-wait-ready-for-cmd ( -- err? )
  d# 1000 0 do
    ide-reg-status ide-b@
    drv-type type-ata = if
      dup stat-busy stat-ready or and stat-ready = if
        drop false unloop exit
      then
    else
      dup stat-busy and 0= if
        drop false unloop exit
      then
    then
    drop
    1 ms
  loop
  true
;

: ide-do-pio-xfer ( buf bytes write? -- err? )
  to pio-write?
  begin dup 0> while
    dup drv-bs min                     ( buf rem chunk )
    0 stat-busy stat-err or ide-wait-stat if
      drop 2drop drop true exit
    then
    stat-busy stat-drq or and stat-drq <> if
      2drop drop true exit
    then
    2 pick over
    pio-write? if ide-outsw else ide-insw then
    dup >r
    -
    swap r> + swap
    ide-400ns
  repeat
  2drop
  pio-write? if
    0 stat-busy stat-err or ide-wait-stat nip
  else
    false
  then
;

: ide-pio-data-in ( buf bytes -- err? )
  ide-select-drive if 2drop true exit then
  ide-wait-ready-for-cmd if 2drop true exit then
  ide-write-tf
  false ide-do-pio-xfer
;

\ -------------------------------------------------------------------------
\ ATAPI packet protocol & CD-ROM commands
\ -------------------------------------------------------------------------

: ide-atapi-pkt-once ( cdb buf len write? -- err? )
  to pkt-write?
  to pkt-len
  to pkt-buf
  to pkt-cdb

  ide-select-drive if true exit then
  ide-wait-ready-for-cmd if true exit then

  ide-clear-tf
  pkt-len dup h# ffff > if drop h# ffff then
  dup h# ff and to tf-lcyl
  8 rshift h# ff and to tf-hcyl
  ata-packet to tf-cmd
  ide-write-tf

  0 stat-busy stat-err or ide-wait-stat if
    drop true exit
  then
  stat-busy stat-drq or and stat-drq <> if
    true exit
  then

  pkt-cdb d# 12 ide-outsw

  0 stat-busy stat-err or ide-wait-stat if
    drop true exit
  then

  pkt-len 0= if
    drop false exit
  then

  stat-busy stat-drq or and stat-drq <> if
    true exit
  then

  begin
    pkt-len 0>
  while
    ide-reg-lcyl ide-b@
    ide-reg-hcyl ide-b@ wljoin         ( byte-count )
    dup 0= if
      drop
      0 stat-busy stat-err or ide-wait-stat if drop true exit then
      drop false exit
    then
    pkt-len min                        ( xfer )
    pkt-buf over
    pkt-write? if ide-outsw else ide-insw then
    dup pkt-buf + to pkt-buf
    pkt-len swap - to pkt-len
    0 stat-busy stat-err or ide-wait-stat if drop true exit then
    stat-busy stat-drq or and 0= if
      false exit
    then
  repeat
  false
;

: ide-atapi-sense ( -- key asc err? )
  d# 12 alloc-mem                      ( s-cdb )
  d# 18 alloc-mem                      ( s-cdb s-buf )
  over d# 12 0 fill
  atapi-req-sense 2 pick c!
  d# 18 2 pick 4 + c!
  over over d# 18 false ide-atapi-pkt-once if
    d# 18 free-mem d# 12 free-mem
    0 0 true exit
  then
  dup 2 + c@ h# 0f and
  over d# 12 + c@
  rot d# 18 free-mem
  rot d# 12 free-mem
  false
;

: ide-atapi-packet ( cdb buf len write? -- err? )
  drv-type type-atapi <> if 2drop 2drop true exit then
  over h# ffff > if 2drop 2drop true exit then
  d# 6 0 do
    2over 2over ide-atapi-pkt-once 0= if
      2drop 2drop false unloop exit
    then
    ide-atapi-sense
    nip nip 0= if
      2drop 2drop true unloop exit
    then
    d# 1000 ms
  loop
  2drop 2drop true
;

: ide-atapi-ready? ( -- ok? )
  d# 12 alloc-mem to atapi-cdb
  atapi-cdb d# 12 0 fill
  atapi-tur atapi-cdb c!
  atapi-cdb 0 0 false ide-atapi-packet if
    atapi-cdb d# 12 free-mem false exit
  then

  atapi-cdb d# 12 0 fill
  atapi-start-stop atapi-cdb c!
  1 atapi-cdb 4 + c!
  atapi-cdb 0 0 false ide-atapi-packet if
    atapi-cdb d# 12 free-mem false exit
  then

  8 alloc-mem                          ( cap )
  atapi-cdb d# 12 0 fill
  atapi-read-capacity atapi-cdb c!
  atapi-cdb over 8 false ide-atapi-packet if
    8 free-mem atapi-cdb d# 12 free-mem
    h# 1fffff !drv-sectors-lo
    d# 2048 !drv-bs
    false exit
  then

  dup buf-be-l@ 1+ !drv-sectors-lo
  0 !drv-sectors-hi
  dup 4 + buf-be-l@ ?dup 0= if d# 2048 then !drv-bs
  8 free-mem atapi-cdb d# 12 free-mem
  true
;

\ -------------------------------------------------------------------------
\ Probe, reset, and IDENTIFY
\ -------------------------------------------------------------------------

: ide-soft-reset ( -- )
  idecon-nien idecon-srst or ide-reg-control ide-b!
  ide-400ns
  idecon-nien ide-reg-control ide-b!
  ide-400ns
  0 stat-busy ide-wait-stat 2drop
  -1 !ide-selected
  ide-select-drive drop
;

: ide-probe-drive ( -- )
  drv-probed? if exit then
  true !drv-probed?
  false !drv-present?
  type-unknown !drv-type

  ide-reg-status ide-b@ h# ff = if exit then
  ide-select-drive if exit then

  h# 55 ide-reg-nsector ide-b!
  h# aa ide-reg-sector  ide-b!
  h# aa ide-reg-nsector ide-b!
  h# 55 ide-reg-sector  ide-b!
  h# 55 ide-reg-nsector ide-b!
  h# aa ide-reg-sector  ide-b!

  ide-reg-nsector ide-b@ h# 55 <> if exit then
  ide-reg-sector  ide-b@ h# aa <> if exit then

  true !drv-present?
  ide-soft-reset

  ide-select-drive if false !drv-present? exit then
  ide-reg-nsector ide-b@ 1 <> ide-reg-sector ide-b@ 1 <> or if
    false !drv-present? exit
  then

  ide-reg-lcyl ide-b@
  ide-reg-hcyl ide-b@
  ide-reg-status ide-b@                ( cl ch st )
  2 pick h# 14 = 2 pick h# eb = and if
    3drop type-atapi !drv-type
  else
    rot 0= rot 0= and swap 0<> and if
      type-ata !drv-type
    else
      false !drv-present? exit
    then
  then

  d# 512 alloc-mem dup d# 512 0 fill to id-buf
  ide-clear-tf
  drv-type type-atapi = if
    ata-identify-packet
  else
    ata-identify
  then
  to tf-cmd

  id-buf d# 512 ide-pio-data-in if
    id-buf d# 512 free-mem
    false !drv-present? exit
  then

  drv-type type-atapi = if
    d# 2048 !drv-bs
    d# 31 !drv-max-sec
    h# 7fffffff !drv-sectors-lo
    0 !drv-sectors-hi
  else
    d# 512 !drv-bs
    d# 255 !drv-max-sec
    id-buf d# 166 + buf-le-w@ h# 0400 and
    id-buf d# 172 + buf-le-w@ h# 0400 and and if
      addr-lba48 !drv-addr-mode
      id-buf d# 200 + buf-le-l@ !drv-sectors-lo
      id-buf d# 204 + buf-le-l@ !drv-sectors-hi
    else
      id-buf d# 99 + c@ 2 and if
        addr-lba28 !drv-addr-mode
      else
        addr-chs !drv-addr-mode
      then
      id-buf d# 120 + buf-le-l@ !drv-sectors-lo
      0 !drv-sectors-hi
    then
    id-buf 2 + buf-le-w@ !drv-cyls
    id-buf 6 + buf-le-w@ dup 0= if drop d# 16 then !drv-heads
    id-buf d# 12 + buf-le-w@ dup 0= if drop d# 63 then !drv-spt
  then
  id-buf d# 512 free-mem
;

\ -------------------------------------------------------------------------
\ ATA & ATAPI chunk read/write
\ -------------------------------------------------------------------------

: ide-setup-lba28 ( blk nsec cmd -- )
  to tf-cmd
  h# ff and to tf-nsec
  0 to tf-feat
  dup h# ff and to tf-sec
  8 rshift dup h# ff and to tf-lcyl
  8 rshift dup h# ff and to tf-hcyl
  8 rshift h# 0f and idehead-lba or to tf-head
;

: ide-setup-chs ( blk nsec cmd -- )
  to tf-cmd
  h# ff and to tf-nsec
  0 to tf-feat
  drv-spt u/mod
  swap 1+ to tf-sec
  drv-heads u/mod
  dup h# ff and to tf-lcyl
  8 rshift h# ff and to tf-hcyl
  h# 0f and to tf-head
;

: ide-write-tasklet-48 ( blk nsec cmd -- )
  to tf-cmd
  idecon-nien ide-reg-control ide-b!
  \ HOB bytes first
  0 ide-reg-feature ide-b!
  dup 8 rshift h# ff and ide-reg-nsector ide-b!
  over d# 24 rshift h# ff and ide-reg-sector ide-b!
  0 ide-reg-lcyl ide-b!
  0 ide-reg-hcyl ide-b!
  \ Low bytes
  0 ide-reg-feature ide-b!
  h# ff and ide-reg-nsector ide-b!
  dup h# ff and ide-reg-sector ide-b!
  dup 8 rshift h# ff and ide-reg-lcyl ide-b!
  d# 16 rshift h# ff and ide-reg-hcyl ide-b!
  drop
  idehead-lba ide-unit if idehead-dev1 or then ide-reg-current ide-b!
  tf-cmd ide-reg-command ide-b!
  ide-400ns
;

: ide-ata-xfer ( addr blk# #blks write? -- err? )
  to xf-write?
  to xf-nblks
  to xf-blk
  to xf-addr

  ide-select-drive if true exit then
  ide-wait-ready-for-cmd if true exit then

  xf-blk h# 10000000 u>= xf-nblks d# 255 > or
  drv-addr-mode addr-lba48 = and if
    xf-blk xf-nblks
    xf-write? if ata-write-ext else ata-read-ext then
    ide-write-tasklet-48
  else
    xf-blk xf-nblks
    xf-write? if ata-write else ata-read then
    drv-addr-mode addr-chs = if ide-setup-chs else ide-setup-lba28 then
    ide-write-tf
  then

  xf-addr xf-nblks drv-bs * xf-write? ide-do-pio-xfer
;

: ide-atapi-read-chunk ( addr blk# #blks -- err? )
  d# 12 alloc-mem >r
  r@ d# 12 0 fill
  atapi-read-10 r@ c!
  over d# 24 rshift h# ff and r@ 2 + c!
  over d# 16 rshift h# ff and r@ 3 + c!
  over 8 rshift h# ff and r@ 4 + c!
  over h# ff and r@ 5 + c!
  dup 8 rshift h# ff and r@ 7 + c!
  dup h# ff and r@ 8 + c!

  r@                                   ( addr blk# #blks cdb )
  3 pick                               ( addr blk# #blks cdb addr )
  2 pick drv-bs *                      ( addr blk# #blks cdb addr bytes )
  false ide-atapi-packet               ( addr blk# #blks err? )
  r> d# 12 free-mem
  >r 3drop r>
;

\ -------------------------------------------------------------------------
\ Shared runtime primitives called by lightweight per-drive method stubs
\ -------------------------------------------------------------------------

: (ide-bs) ( drv -- n )
  cur-drv >r to cur-drv
  drv-bs
  r> to cur-drv
;

: (ide-#blocks) ( drv -- u )
  cur-drv >r to cur-drv
  drv-present? 0= if
    -1
  else
    drv-sectors-hi 0<> if
      0 1- h# ffff h# ffff wljoin u> if
        drv-sectors-lo drv-sectors-hi d# 16 lshift d# 16 lshift or
      else
        -1
      then
    else
      drv-sectors-lo
    then
  then
  r> to cur-drv
;

: (ide-max-xfer) ( drv -- n )
  cur-drv >r to cur-drv
  drv-max-sec drv-bs *
  r> to cur-drv
;

: (ide-rd-blks-cur) ( addr blk# #blks -- #actual )
  dup 0<= if 3drop 0 exit then
  drv-present? 0= if 3drop 0 exit then
  0 to xf-done
  begin dup 0> while
    dup drv-max-sec min                ( addr blk# rem chunk )
    3 pick 3 pick 2 pick                 ( addr blk# rem chunk addr blk# chunk )
    drv-type type-ata = if
      false ide-ata-xfer
    else
      ide-atapi-read-chunk
    then
    if
      drop 3drop xf-done exit
    then
    dup xf-done + to xf-done
    dup >r
    -
    swap r@ + swap
    rot r> drv-bs * + -rot
  repeat
  3drop xf-done
;

: (ide-rd-blks) ( addr blk# #blks drv -- #actual )
  cur-drv >r to cur-drv
  (ide-rd-blks-cur)
  r> to cur-drv
;

: (ide-wr-blks-cur) ( addr blk# #blks -- #actual )
  dup 0<= if 3drop 0 exit then
  drv-present? 0= drv-type type-ata <> or if 3drop 0 exit then
  0 to xf-done
  begin dup 0> while
    dup drv-max-sec min                ( addr blk# rem chunk )
    3 pick 3 pick 2 pick
    true ide-ata-xfer if
      drop 3drop xf-done exit
    then
    dup xf-done + to xf-done
    dup >r
    -
    swap r@ + swap
    rot r> drv-bs * + -rot
  repeat
  3drop xf-done
;

: (ide-wr-blks) ( addr blk# #blks drv -- #actual )
  cur-drv >r to cur-drv
  (ide-wr-blks-cur)
  r> to cur-drv
;

: (ide-open-cur) ( -- deblk-ih | 0 )
  drv-present? 0= if 0 exit then
  drv-type type-atapi = if
    ide-atapi-ready? 0= if 0 exit then
  then
  0 0 " deblocker" $open-package dup 0= if
    exit
  then
  " disk-label" find-package if
    my-args rot interpose
  then
;

: (ide-open) ( drv -- deblk-ih | 0 )
  cur-drv >r to cur-drv
  (ide-open-cur)
  r> to cur-drv
;

: (ide-quiesce) ( drv -- )
  cur-drv >r to cur-drv
  drv-present? if
    ide-select-drive drop
    ide-soft-reset
  then
  r> to cur-drv
;

: (ide-eject) ( drv -- )
  cur-drv >r to cur-drv
  drv-present? drv-type type-atapi = and if
    d# 12 alloc-mem >r
    r@ d# 12 0 fill
    atapi-start-stop r@ c!
    2 r@ 4 + c!                        \ LoEj=1, Start=0
    r@ 0 0 false ide-atapi-packet drop
    r> d# 12 free-mem
  then
  r> to cur-drv
;

: (ide-selftest) ( drv -- fail-code )
  cur-drv >r to cur-drv
  drv-present? if
    drv-bs alloc-mem ?dup if
      dup 0 1 (ide-rd-blks-cur) 1 = if 0 else 3 then
      swap drv-bs free-mem
    else
      2
    then
  else
    1
  then
  r> to cur-drv
;

: (ide-read) ( addr len deblk-ih -- actual )
  ?dup if " read" rot $call-method else 2drop -1 then
;

: (ide-write) ( addr len deblk-ih -- actual )
  ?dup if " write" rot $call-method else 2drop -1 then
;

: (ide-seek) ( lo hi deblk-ih -- status )
  ?dup if " seek" rot $call-method else 2drop -1 then
;

: (ide-tell) ( deblk-ih -- lo hi )
  ?dup if " tell" rot $call-method else 0 0 then
;

\ -------------------------------------------------------------------------
\ Lightweight method stubs evaluated on channel & drive nodes
\ -------------------------------------------------------------------------

: ide-eval ( str len -- )
  evaluate-xt ?dup if execute else 2drop then
;

: ide-bind-channel ( -- )
  " external" ide-eval
  " : open true ;" ide-eval
  " : close ;" ide-eval
  " : decode-unit 0 -rot bounds ?do i c@ dup h# 30 >= over h# 39 <= and if h# 30 - else dup h# 41 >= over h# 46 <= and if h# 37 - else dup h# 61 >= over h# 66 <= and if h# 57 - else drop leave then then then swap d# 16 * + loop ;" ide-eval
  " : encode-unit base @ >r hex <# u#s u#> r> base ! ;" ide-eval
;

\ Sun has the drives of both channels below the controller, at target,lun.
: ide-bind-controller ( -- )
  2 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  " external" ide-eval
  " : open true ;" ide-eval
  " : close ;" ide-eval
  " : decode-unit 2 parse-nhex ;" ide-eval
  " : encode-unit base @ >r hex swap <# u#s drop h# 2c hold u#s u#> r> base ! ;" ide-eval
;

: ide-bind-drive ( drv -- )
  " value ide-drv" ide-eval
  " 0 instance value deblk-ih" ide-eval
  " external" ide-eval
  " : block-size ide-drv (ide-bs) ;" ide-eval
  " : #blocks ide-drv (ide-#blocks) ;" ide-eval
  " : max-transfer ide-drv (ide-max-xfer) ;" ide-eval
  " : read-blocks ide-drv (ide-rd-blks) ;" ide-eval
  " : write-blocks ide-drv (ide-wr-blks) ;" ide-eval
  " : open ide-drv (ide-open) to deblk-ih deblk-ih 0<> ;" ide-eval
  " : close deblk-ih ?dup if close-package 0 to deblk-ih then ;" ide-eval
  " : read deblk-ih (ide-read) ;" ide-eval
  " : write deblk-ih (ide-write) ;" ide-eval
  " : seek deblk-ih (ide-seek) ;" ide-eval
  " : tell deblk-ih (ide-tell) ;" ide-eval
  " : load "(22 20)(load-dev)"(22) $find if my-self swap execute else 2drop drop 0 then ;" ide-eval
  " : quiesce ide-drv (ide-quiesce) ;" ide-eval
  " : selftest ide-drv (ide-selftest) ;" ide-eval
  drv-type type-atapi = if
    " : eject ide-drv (ide-eject) ;" ide-eval
  then
;

\ -------------------------------------------------------------------------
\ Multi-channel / multi-drive probing, aliases, and device node init
\ -------------------------------------------------------------------------

0 value ide-gstate

: (get-ide-gstate) ( -- addr )
  ide-gstate
;

: ide-ensure-gstate ( -- addr )
  " (ide-gstate)" $find if
    execute
  else
    2drop
    2 cells alloc-mem dup 2 cells 0 fill to ide-gstate
    -1 ide-gstate cell+ !
    is-user-word-xt ?dup if
      " (ide-gstate)" ['] (get-ide-gstate) 3 pick execute
      drop
    then
    ide-gstate
  then
;

: ide-install-dma-relays ( -- )
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  then
;

0 value ia-aph

: ide-set-alias-if-missing ( path-a path-l alias-a alias-l -- )
  " /aliases" find-dev-xt ?dup if execute else 2drop false then if
    to ia-aph
    2dup ia-aph get-package-property if
      2swap encode-string 2swap ia-aph
      (property)-xt ?dup if execute else drop 2drop 2drop then
    else
      2drop 2drop 2drop
    then
  else
    2drop 2drop
  then
;

0 value ia-path
0 value ia-plen
0 value ia-num
0 value ia-buf
0 value ia-dlen
0 value ia-cd?

: ide-register-drive-aliases ( path-a path-l is-cd? -- )
  to ia-cd?
  to ia-plen to ia-path
  ide-ensure-gstate
  dup @ to ia-num
  ia-num 1+ swap !

  d# 16 alloc-mem to ia-buf
  " ide" ia-buf swap move
  base @ >r decimal
  ia-num <# u#s u#>
  r> base !
  d# 12 min to ia-dlen
  ia-buf 3 + ia-dlen move
  ia-path ia-plen ia-buf ia-dlen 3 + ide-set-alias-if-missing
  ia-buf d# 16 free-mem

  ia-cd? if
    ia-path ia-plen " cd" ide-set-alias-if-missing
    ia-path ia-plen " cdrom" ide-set-alias-if-missing
  else
    ia-path ia-plen " hd" ide-set-alias-if-missing
    ia-path ia-plen " disk" ide-set-alias-if-missing
  then
;

0 value ch-io
0 value ch-ctl
0 value ch-mmio?
0 value ch-shift
0 value ch-sel

: ide-read-channel-cfg ( -- )
  " reg-shift" prop-int? if to ch-shift else 0 to ch-shift then

  " mmio?" prop-int? if
    0<> to ch-mmio?
  else
    " AAPL,address" has-prop? if
      true to ch-mmio?
    else
      " address" prop-int? if
        h# 10000 u>= to ch-mmio?
      else
        false to ch-mmio?
      then
    then
  then

  ch-mmio? if
    " reg-shift" has-prop? 0= if 4 to ch-shift then
  then

  " AAPL,address" prop-int? if
    to ch-io
  else
    " address" prop-int? if
      to ch-io
    else
      " io-base" prop-int? if
        to ch-io
      else
        def-ide-iobase to ch-io
      then
    then
  then

  " ctl-base" prop-int? if
    to ch-ctl
  else
    ch-io h# 170 = if
      h# 376
    else
      ch-io h# 206 +
    then
    to ch-ctl
  then
;

-1 value ch-target                      \ target of drive 0, or -1

: ide-probe-drives ( -- )
  1 cells alloc-mem dup to ch-sel
  -1 swap !

  2 0 do
    drv-rec-size alloc-mem dup drv-rec-size 0 fill
    to cur-drv
    ch-io    !ide-io-base
    ch-ctl   !ide-ctl-base
    ch-mmio? !ide-mmio?
    ch-shift !ide-shift
    i        !ide-unit
    ch-sel   !ide-sel-ptr
    d# 512   !drv-bs
    d# 255   !drv-max-sec
    addr-lba28 !drv-addr-mode
    d# 16    !drv-heads
    d# 63    !drv-spt

    ide-probe-drive
    drv-present? if
      new-device
      ch-target -1 = if
        i encode-int
      else
        ch-target i + encode-int 0 encode-int encode+
      then
      " reg" property
      drv-type type-atapi = if " cdrom" else " disk" then device-name
      \ Solaris finds its driver by this
      drv-type type-atapi = if " ide-cdrom" else " ide-disk" then
      encode-string " compatible" property
      " block" device-type
      cur-drv ide-bind-drive
      quiesce-add-xt ?dup if
        cur-phandle swap execute
      then
      cur-phandle get-pkg-path-xt ?dup if
        execute drv-type type-atapi = ide-register-drive-aliases
      else
        drop
      then
      finish-device
    else
      cur-drv drv-rec-size free-mem
    then
  loop
;

: (ide-probe-chan) ( -- )
  ide-install-dma-relays
  ide-bind-channel
  ide-read-channel-cfg
  -1 to ch-target
  ide-probe-drives
;

0 value pb-io0
0 value pb-ctl0
0 value pb-io1
0 value pb-ctl1
0 value pb-name-a
0 value pb-name-l
0 value pb-type-a
0 value pb-type-l
0 value pb-first
0 value pb-irq?
0 value pb-io
0 value pb-ctl
0 value pb-cidx

: (ide-probe-bus) ( io0 ctl0 io1 ctl1 name-a name-l type-a type-l first-unit irq? -- )
  to pb-irq?
  to pb-first
  to pb-type-l
  to pb-type-a
  to pb-name-l
  to pb-name-a
  to pb-ctl1
  to pb-io1
  to pb-ctl0
  to pb-io0

  ide-ensure-gstate cell+ dup @ -1 = if
    pb-first swap !
  else
    drop
  then

  2 0 do
    i 0= if pb-io0 pb-ctl0 else pb-io1 pb-ctl1 then
    to pb-ctl to pb-io
    ide-ensure-gstate cell+ dup @ dup to pb-cidx 1+ swap !
    pb-io 0<> if
      pb-io ide-reg-status + do-ioc@ h# ff <> if
        new-device
        pb-name-a pb-name-l device-name
        pb-type-a pb-type-l device-type
        pb-cidx encode-int 0 encode-int encode+ 0 encode-int encode+
        " reg" property
        1 encode-int " #address-cells" property
        0 encode-int " #size-cells" property
        pb-irq? if
          d# 14 encode-int 0 encode-int encode+ " interrupts" property
        then
        0 encode-int " mmio?" property
        pb-io encode-int " io-base" property
        pb-ctl encode-int " ctl-base" property
        (ide-probe-chan)
        finish-device
      then
    then
  loop
;

\ Without nodes for the channels
: ide-probe-targets ( io0 ctl0 io1 ctl1 -- )
  ide-install-dma-relays
  ide-bind-controller
  false to ch-mmio?
  0 to ch-shift
  0 to ch-target
  2swap 2 0 do
    to ch-ctl to ch-io
    ch-io 0<> if
      ch-io ide-reg-status + do-ioc@ h# ff <> if ide-probe-drives then
    then
    2 to ch-target
  loop
;

: ide-register-globals ( -- )
  is-user-word-xt ?dup if
    " (ide-bs)"        ['] (ide-bs)        3 pick execute
    " (ide-#blocks)"   ['] (ide-#blocks)   3 pick execute
    " (ide-max-xfer)"  ['] (ide-max-xfer)  3 pick execute
    " (ide-rd-blks)"   ['] (ide-rd-blks)   3 pick execute
    " (ide-wr-blks)"   ['] (ide-wr-blks)   3 pick execute
    " (ide-open)"      ['] (ide-open)      3 pick execute
    " (ide-quiesce)"   ['] (ide-quiesce)   3 pick execute
    " (ide-eject)"     ['] (ide-eject)     3 pick execute
    " (ide-selftest)"  ['] (ide-selftest)  3 pick execute
    " (ide-read)"      ['] (ide-read)      3 pick execute
    " (ide-write)"     ['] (ide-write)     3 pick execute
    " (ide-seek)"      ['] (ide-seek)      3 pick execute
    " (ide-tell)"      ['] (ide-tell)      3 pick execute
    " (ide-probe-chan)" ['] (ide-probe-chan) 3 pick execute
    " (ide-probe-bus)" ['] (ide-probe-bus) 3 pick execute
    drop
  then
;

0 value pbi-reg
0 value pbi-hi
0 value pbi-lo

: pci-io-bar@ ( bar-reg -- base | 0 )
  to pbi-reg
  " assigned-addresses" get-my-property if 0 exit then
  begin dup d# 20 >= while
    decode-int to pbi-hi
    decode-int drop
    decode-int to pbi-lo
    decode-int drop
    decode-int drop
    pbi-hi h# ff and pbi-reg = if
      2drop pbi-lo h# 0f invert and exit
    then
  repeat
  2drop 0
;

: str= ( a1 l1 a2 l2 -- flag )
  rot over <> if 3drop false exit then
  comp 0=
;

: node-prop-has? ( val-a val-l prop-a prop-l path-a path-l -- flag )
  find-dev-xt ?dup 0= if 2drop 2drop 2drop false exit then
  execute 0= if 2drop 2drop false exit then
  get-package-property if 2drop false exit then
  begin dup 0> while
    decode-string                      ( va vl prop' len' s l )
    5 pick 5 pick str= if
      2drop 2drop true exit
    then
  repeat
  2drop 2drop false
;

: ide-probe-pci ( -- )
  " ide" device-name
  " ide" device-type
  h# 10 pci-io-bar@
  h# 14 pci-io-bar@ 2+
  h# 18 pci-io-bar@
  h# 1c pci-io-bar@ 2+
  " sun4u" " compatible" " /" node-prop-has? if
    ide-probe-targets exit
  then
  " device-tree" " name" " /" node-prop-has? if
    " ata" " ata" 1 0
  else
    " ide" " ide" 0
    " pci-host-ecam-generic" " compatible" " /pci" node-prop-has? if
      0
    else
      1
    then
  then
  (ide-probe-bus)
;

: ide-driver-init ( -- )
  ide-register-globals
  " io-base" has-prop?
  " address" has-prop? or
  " AAPL,address" has-prop? or if
    (ide-probe-chan)
  else
    " assigned-addresses" has-prop? if
      ide-probe-pci
    else
      " name" has-prop? 0= if
        " ide" device-name
      then
    then
  then
;

ide-driver-init

end0
