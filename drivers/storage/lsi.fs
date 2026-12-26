\ tag: LSI 53C810 PCI SCSI HBA driver
\
\ Shared parameterized FCode driver for the LSI/Symbios 53C810 PCI SCSI
\ controller. Configures MMIO registers, SCRIPTS DMA instructions, and
\ indirect descriptor tables via dma-alloc/dma-map-in, scans SCSI IDs 0..7
\ via INQUIRY / TEST UNIT READY / READ CAPACITY, creates child sd@id block
\ nodes with READ(10) / deblocker / disk-label interposition, and registers
\ disk/hd/cdrom/cd aliases.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2018 Mark Cave-Ayland <mark.cave-ayland@ilande.co.uk>
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ LSI 53C810 registers, SCSI phases, and opcodes
\ -------------------------------------------------------------------------

0 constant phase-do
1 constant phase-di
2 constant phase-cmd
3 constant phase-st
6 constant phase-mo
7 constant phase-mi

h# 0c constant lsi-dstat
h# 10 constant lsi-dsa
h# 14 constant lsi-istat0
h# 2c constant lsi-dsp
h# 42 constant lsi-sist0
h# 43 constant lsi-sist1

h# 01 constant lsi-istat0-dip
h# 02 constant lsi-istat0-sip
h# 40 constant lsi-istat0-srst

h# 00 constant lsi-off-msg-out
h# 02 constant lsi-off-cmd
h# 10 constant lsi-off-status
h# 12 constant lsi-off-msg-in
h# 20 constant lsi-off-data

h# 00 constant scsi-tur
h# 12 constant scsi-inquiry
h# 25 constant scsi-read-capacity
h# 28 constant scsi-read-10

0 constant scsi-type-disk
5 constant scsi-type-rom

d# 512  constant lsi-blk-size
d# 4096 constant lsi-max-xfer

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" evaluate"         (find-xt) value evaluate-xt
" is-user-word"     (find-xt) value is-user-word-xt
" is-call-parent"   (find-xt) value is-call-parent-xt
" is-deblocker"     (find-xt) value is-deblocker-xt
" (dma-alloc)"      (find-xt) value (dma-alloc)-xt
" (dma-free)"       (find-xt) value (dma-free)-xt
" (dma-map-in)"     (find-xt) value (dma-map-in)-xt
" (dma-map-out)"    (find-xt) value (dma-map-out)-xt
" (dma-sync)"       (find-xt) value (dma-sync)-xt

: buf-le-l! ( u32 addr -- )
  swap lbsplit                         ( addr b0 b1 b2 b3 )
  4 pick 3 + c!
  3 pick 2 + c!
  2 pick 1+ c!
  swap c!
;

: buf-be-l@ ( addr -- u32 )
  dup 3 + c@
  over 2 + c@
  2 pick 1+ c@
  3 pick c@
  bljoin nip
;

\ -------------------------------------------------------------------------
\ Property & DMA helpers
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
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

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

: do-dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if
    my-parent call-package exit
  then
  (dma-alloc)-xt ?dup if
    execute exit
  then
  alloc-mem
;

: do-dma-free ( virt size -- )
  " dma-free" parent-method? if
    my-parent call-package exit
  then
  (dma-free)-xt ?dup if
    execute exit
  then
  free-mem
;

: do-dma-map-in ( virt size cacheable? -- devaddr )
  " dma-map-in" parent-method? if
    my-parent call-package exit
  then
  (dma-map-in)-xt ?dup if
    execute exit
  then
  2drop
;

: do-dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if
    my-parent call-package exit
  then
  (dma-map-out)-xt ?dup if
    execute exit
  then
  3drop
;

: do-dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if
    my-parent call-package exit
  then
  (dma-sync)-xt ?dup if
    execute exit
  then
  3drop
;

\ -------------------------------------------------------------------------
\ Per-controller LSI state & per-target table (8 targets x 4 cells)
\ -------------------------------------------------------------------------

0 value lsi-mmio
0 value lsi-scripts
0 value lsi-scripts-iova
0 value lsi-table
0 value lsi-table-iova
0 value lsi-buf
0 value lsi-buf-iova
false value lsi-init?

headerless

create lsi-targets d# 32 cells allot
lsi-targets d# 32 cells 0 fill

: sd-slot ( id -- addr )
  4 * cells lsi-targets +
;

: sd-present@ ( id -- flag )  sd-slot @ ;
: sd-present! ( f id -- )     sd-slot ! ;
: sd-media@   ( id -- m )     sd-slot 1 cells + @ ;
: sd-media!   ( m id -- )     sd-slot 1 cells + ! ;
: sd-bs@      ( id -- bs )    sd-slot 2 cells + @ ;
: sd-bs!      ( bs id -- )    sd-slot 2 cells + ! ;
: sd-sectors@ ( id -- n )     sd-slot 3 cells + @ ;
: sd-sectors! ( n id -- )     sd-slot 3 cells + ! ;

0 value probe-id

\ -------------------------------------------------------------------------
\ MMIO register & SCRIPTS helpers
\ -------------------------------------------------------------------------

: lsi-rb@ ( off -- val )
  lsi-mmio + rb@ h# ff and
;

: lsi-rb! ( val off -- )
  lsi-mmio + rb!
;

: lsi-rl-le! ( val off -- )
  lsi-mmio + >r
  dup h# ff and            r@    rb!
  dup 8 rshift h# ff and   r@ 1+ rb!
  dup d# 16 rshift h# ff and r@ 2 + rb!
  d# 24 rshift h# ff and   r> 3 + rb!
;

: lsi-reset ( -- )
  lsi-istat0-srst lsi-istat0 lsi-rb!
  0 lsi-istat0 lsi-rb!
  lsi-table-iova lsi-dsa lsi-rl-le!
;

: script! ( val idx -- )
  4 * lsi-scripts + buf-le-l!
;

\ Indirect table field offsets:
\   +0x00 id, +0x04 id_addr, +0x08 msg_out_len, +0x0c msg_out_ptr,
\   +0x10 cmd_len, +0x14 cmd_ptr, +0x18 data_in_len, +0x1c data_in_ptr,
\   +0x20 status_len, +0x24 status_ptr, +0x28 msg_in_len, +0x2c msg_in_ptr
: tbl! ( val off -- )
  lsi-table + buf-le-l!
;

: lsi-init-scripts ( -- )
  \ 1 - INQUIRY / READ CAPACITY (script index 0x00..0x0f)
  h# 47000000                         0 script!   h# 00 1 script!
  h# 10000000 phase-mo  d# 24 lshift or 2 script! h# 08 3 script!
  h# 10000000 phase-cmd d# 24 lshift or 4 script! h# 10 5 script!
  h# 10000000 phase-di  d# 24 lshift or 6 script! h# 18 7 script!
  h# 10000000 phase-st  d# 24 lshift or 8 script! h# 20 9 script!
  h# 10000000 phase-mi  d# 24 lshift or h# 0a script! h# 28 h# 0b script!
  h# 48000000                         h# 0c script! h# 00 h# 0d script!
  h# 98080000                         h# 0e script! 0    h# 0f script!

  \ 2 - TEST UNIT READY (script index 0x10..0x1d)
  h# 47000000                         h# 10 script! h# 00 h# 11 script!
  h# 10000000 phase-mo  d# 24 lshift or h# 12 script! h# 08 h# 13 script!
  h# 10000000 phase-cmd d# 24 lshift or h# 14 script! h# 10 h# 15 script!
  h# 10000000 phase-st  d# 24 lshift or h# 16 script! h# 20 h# 17 script!
  h# 10000000 phase-mi  d# 24 lshift or h# 18 script! h# 28 h# 19 script!
  h# 48000000                         h# 1a script! h# 00 h# 1b script!
  h# 98080000                         h# 1c script! 0    h# 1d script!

  \ 3 - READ(10) (script index 0x20..0x33)
  h# 47000000                         h# 20 script! h# 00 h# 21 script!
  h# 10000000 phase-mo  d# 24 lshift or h# 22 script! h# 08 h# 23 script!
  h# 10000000 phase-cmd d# 24 lshift or h# 24 script! h# 10 h# 25 script!
  h# 10000000 phase-mi  d# 24 lshift or h# 26 script! h# 28 h# 27 script!
  h# 98080000                         h# 28 script! 0    h# 29 script!
  h# 50000000                         h# 2a script! h# 00 h# 2b script!
  h# 10000000 phase-mi  d# 24 lshift or h# 2c script! h# 28 h# 2d script!
  h# 10000000 phase-di  d# 24 lshift or h# 2e script! h# 18 h# 2f script!
  h# 48000000                         h# 30 script! h# 00 h# 31 script!
  h# 98080000                         h# 32 script! 0    h# 33 script!

  lsi-scripts lsi-scripts-iova h# 100 do-dma-sync
;

: lsi-init-table ( -- )
  lsi-buf-iova lsi-off-msg-out + h# 0c tbl!
  lsi-buf-iova lsi-off-cmd     + h# 14 tbl!
  lsi-buf-iova lsi-off-data    + h# 1c tbl!
  lsi-buf-iova lsi-off-status  + h# 24 tbl!
  lsi-buf-iova lsi-off-msg-in  + h# 2c tbl!
  lsi-table-iova lsi-dsa lsi-rl-le!
;

: lsi-wait-irq ( -- err? )
  0
  h# 100000 0 do
    drop
    lsi-istat0 lsi-rb@
    dup 0<> if leave then
  loop                                 ( istat )
  dup 0= if drop true exit then

  dup lsi-istat0-sip and if
    lsi-sist0 lsi-rb@
    lsi-sist1 lsi-rb@
    over 0<> if
      2drop drop lsi-reset true exit
    then
    0<> or if
      drop true exit
    then
  then

  lsi-istat0-dip and if
    lsi-dstat lsi-rb@ h# 7f and 4 <> if
      lsi-reset true exit
    then
  then
  false
;

: lsi-run-script ( script-word-idx -- err? )
  lsi-table lsi-table-iova h# 30 do-dma-sync
  lsi-buf   lsi-buf-iova   h# 1000 do-dma-sync
  4 * lsi-scripts-iova + lsi-dsp lsi-rl-le!
  lsi-wait-irq
  lsi-buf lsi-buf-iova h# 1000 do-dma-sync
;

\ -------------------------------------------------------------------------
\ SCSI target commands
\ -------------------------------------------------------------------------

: lsi-prep-cmd ( id jump-idx cmd-len data-len msg-in-len -- )
  h# 28 tbl!                           \ msg_in_len
  h# 18 tbl!                           \ data_in_len
  h# 10 tbl!                           \ cmd_len
  4 * lsi-scripts-iova + 4 tbl!        \ id_addr
  d# 16 lshift 0 tbl!                  \ id
  1 h# 20 tbl!                         \ status_len = 1
  1 8 tbl!                             \ msg_out_len = 1
  h# 80 lsi-buf lsi-off-msg-out + c!
;

: lsi-inquiry ( id -- ok? )
  to probe-id
  lsi-buf lsi-off-cmd + 7 0 fill
  scsi-inquiry lsi-buf lsi-off-cmd + c!
  d# 36 lsi-buf lsi-off-cmd + 4 + c!

  probe-id 2 6 d# 36 1 lsi-prep-cmd
  0 lsi-run-script if
    false probe-id sd-present!
    -1 probe-id sd-media!
    false exit
  then

  true probe-id sd-present!
  lsi-buf lsi-off-data + c@ probe-id sd-media!
  true
;

: lsi-tur ( id -- ok? )
  to probe-id
  lsi-buf lsi-off-cmd + 7 0 fill
  scsi-tur lsi-buf lsi-off-cmd + c!
  probe-id h# 12 6 0 1 lsi-prep-cmd
  h# 10 lsi-run-script 0=
;

: lsi-read-capacity ( id -- ok? )
  to probe-id
  lsi-buf lsi-off-cmd + d# 10 0 fill
  scsi-read-capacity lsi-buf lsi-off-cmd + c!
  probe-id 2 d# 10 8 1 lsi-prep-cmd
  0 lsi-run-script if
    0 probe-id sd-sectors!
    0 probe-id sd-bs!
    false exit
  then

  lsi-buf lsi-off-data +
  dup 4 + buf-be-l@ dup 0= if drop lsi-blk-size then
  dup probe-id sd-bs!
  swap buf-be-l@ 1+ swap lsi-blk-size / dup 1 < if drop 1 then *
  probe-id sd-sectors!
  true
;

: (lsi-read-sector) ( scsi-blk id -- err? )
  to probe-id
  lsi-buf lsi-off-cmd + d# 10 0 fill
  scsi-read-10 lsi-buf lsi-off-cmd + c!
  dup d# 24 rshift h# ff and lsi-buf lsi-off-cmd + 2 + c!
  dup d# 16 rshift h# ff and lsi-buf lsi-off-cmd + 3 + c!
  dup 8 rshift h# ff and lsi-buf lsi-off-cmd + 4 + c!
  h# ff and lsi-buf lsi-off-cmd + 5 + c!
  1 lsi-buf lsi-off-cmd + 8 + c!

  probe-id h# 22 d# 10 probe-id sd-bs@ 2 lsi-prep-cmd
  h# 20 lsi-run-script if true exit then

  \ Reselect and transfer data
  1 h# 28 tbl!
  probe-id sd-bs@ h# 18 tbl!
  lsi-table lsi-table-iova h# 30 do-dma-sync
  lsi-scripts-iova h# 2a 4 * + lsi-dsp lsi-rl-le!
  lsi-wait-irq
  lsi-buf lsi-buf-iova h# 1000 do-dma-sync
;

\ After a reset, a target answers the next command with a unit attention
\ condition instead of data. TEST UNIT READY takes it away.
: lsi-read-sector ( scsi-blk id -- err? )
  true -rot
  3 0 do                               ( err? scsi-blk id )
    2dup (lsi-read-sector) 0= if
      rot drop false -rot leave
    then
    5 0 do
      dup lsi-tur if leave then
    loop
  loop
  2drop
;

: lsi-configure ( -- ok? )
  lsi-init? if true exit then

  " mmio" prop-int? if
    to lsi-mmio
  else
    " address" prop-int? if
      to lsi-mmio
    else
      0 to lsi-mmio
    then
  then
  lsi-mmio 0= if false exit then

  h# 1000 do-dma-alloc dup 0= if drop false exit then
  dup to lsi-buf h# 1000 0 do-dma-map-in to lsi-buf-iova

  h# 100 do-dma-alloc dup 0= if drop false exit then
  dup to lsi-scripts h# 100 0 do-dma-map-in to lsi-scripts-iova

  h# 30 do-dma-alloc dup 0= if drop false exit then
  dup to lsi-table h# 30 0 do-dma-map-in to lsi-table-iova

  lsi-init-scripts
  lsi-init-table
  true to lsi-init?
  true
;

: lsi-probe-target ( id -- ok? )
  lsi-configure 0= if drop false exit then
  dup lsi-inquiry 0= if drop false exit then
  false
  5 0 do
    over lsi-tur if drop true leave then
  loop
  0= if drop false exit then
  lsi-read-capacity
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 LSI SCSI HBA & child-support methods
\ -------------------------------------------------------------------------

create lsi-unit-buf d# 32 allot

external

: open ( -- flag )
  true
;

: close ( -- )
;

: decode-unit ( str len -- lun target )
  base @ >r hex
  parse-2int
  r> base !
;

: encode-unit ( lun target -- str len )
  base @ >r hex
  swap
  <# u#s drop h# 2c hold u#s u#>
  r> base !
  d# 31 min
  tuck lsi-unit-buf swap move
  lsi-unit-buf swap
;

overload
: dma-alloc ( size -- virt )
  do-dma-alloc
;

: dma-free ( virt size -- )
  do-dma-free
;

: dma-map-in ( virt size cacheable? -- devaddr )
  do-dma-map-in
;

: dma-map-out ( virt devaddr size -- )
  do-dma-map-out
;

: dma-sync ( virt devaddr size -- )
  do-dma-sync
;

: (sd-probe-unit) ( id -- flag )
  dup 0< over 7 > or if drop false exit then
  dup sd-present@ if
    dup sd-bs@ 0<> if drop true exit then
  then
  lsi-probe-target
;

: (sd-block-size) ( -- n )
  lsi-blk-size
;

: (sd-#blocks) ( id -- n )
  sd-sectors@
;

: (sd-max-transfer) ( -- n )
  lsi-max-xfer
;

0 instance value rb-dest
0 instance value rb-blk
0 instance value rb-rem
0 instance value rb-cnt
0 instance value rb-id
0 instance value rb-spb
0 instance value rb-pos

: (sd-read-blocks) ( addr blk# #blks id -- #actual )
  dup 0< over 7 > or if 2drop 2drop 0 exit then
  to rb-id
  rb-id sd-bs@ dup 0= if drop 3drop 0 exit then
  lsi-blk-size / dup 1 < if drop 1 then to rb-spb

  dup 0<= if 3drop 0 exit then
  dup to rb-cnt
  to rb-rem
  to rb-blk
  to rb-dest

  begin rb-rem 0> while
    rb-blk rb-id sd-sectors@ u>= if
      rb-cnt rb-rem - exit
    then
    rb-blk rb-spb /mod                 ( mod-rem div-sect )
    swap lsi-blk-size * to rb-pos      ( div-sect )
    rb-id lsi-read-sector if 0 exit then
    begin
      rb-rem 0>
      rb-pos rb-spb lsi-blk-size * < and
      rb-blk rb-id sd-sectors@ u< and
    while
      lsi-buf lsi-off-data + rb-pos +
      rb-dest lsi-blk-size move
      rb-pos lsi-blk-size + to rb-pos
      rb-dest lsi-blk-size + to rb-dest
      rb-rem 1- to rb-rem
      rb-blk 1+ to rb-blk
    repeat
  repeat
  rb-cnt
;

: show-children ( -- )
  lsi-configure 0= if exit then
  7 0 do
    i lsi-inquiry if
      ."   Target " i . ." Unit 0   "
      lsi-buf lsi-off-data + c@ h# 1f and case
        scsi-type-disk of ." Disk     " endof
        1              of ." Tape     " endof
        scsi-type-rom  of ." CDROM    " endof
        ." Device   "
      endcase
      lsi-buf lsi-off-data + 8 + d# 28 bounds do
        i c@ dup bl < over h# 7e > or if drop bl then emit
      loop
      cr
    then
  loop
;

: selftest ( -- fail-code )
  lsi-configure 0= if 1 exit then
  lsi-istat0 lsi-rb@ h# ff = if 2 exit then
  0
  7 0 do
    i sd-present@ if
      i lsi-inquiry 0= if drop 3 leave then
    then
  loop
;

headerless

\ -------------------------------------------------------------------------
\ Child sd@id node creation & alias registration
\ -------------------------------------------------------------------------

0 value lsi-gstate

: (get-lsi-gstate) ( -- addr )
  lsi-gstate
;

: lsi-ensure-gstate ( -- addr )
  " (lsi-gstate)" $find if
    execute
  else
    2drop
    2 cells alloc-mem dup 2 cells 0 fill to lsi-gstate
    is-user-word-xt ?dup if
      " (lsi-gstate)" ['] (get-lsi-gstate) 3 pick execute
      drop
    then
    lsi-gstate
  then
;

0 value la-aph

: lsi-set-alias-if-missing ( path-a path-l alias-a alias-l -- )
  find-dev-xt 0= if 2drop 2drop exit then
  " /aliases" find-dev-xt execute if
    to la-aph
    2dup la-aph get-package-property if
      2swap encode-string 2swap la-aph
      (property)-xt ?dup if execute else drop 2drop 2drop then
    else
      2drop 2drop 2drop
    then
  else
    2drop 2drop
  then
;

0 value la-path
0 value la-plen
0 value la-num
0 value la-buf
0 value la-dlen
0 value la-cd?

: lsi-register-aliases ( path-a path-l is-cd? -- )
  to la-cd?
  to la-plen to la-path
  lsi-ensure-gstate
  la-cd? if cell+ then
  dup @ to la-num
  la-num 1+ swap !

  d# 20 alloc-mem to la-buf
  la-cd? if " cdrom" else " disk" then
  dup >r la-buf swap move
  base @ >r decimal
  la-num <# u#s u#>
  r> base !
  d# 10 min to la-dlen
  la-buf r@ + la-dlen move
  la-path la-plen la-buf la-dlen r> + lsi-set-alias-if-missing

  la-cd? if " cd" else " hd" then
  dup >r la-buf swap move
  base @ >r decimal
  la-num <# u#s u#>
  r> base !
  d# 10 min to la-dlen
  la-buf r@ + la-dlen move
  la-path la-plen la-buf la-dlen r> + lsi-set-alias-if-missing
  la-buf d# 20 free-mem

  la-cd? if
    la-path la-plen " cd" lsi-set-alias-if-missing
    la-path la-plen " cdrom" lsi-set-alias-if-missing
  else
    la-path la-plen " hd" lsi-set-alias-if-missing
    la-path la-plen " disk" lsi-set-alias-if-missing
  then
;

: lsi-eval ( str len -- )
  evaluate-xt ?dup if execute else 2drop then
;

: install-child-dma ( -- )
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  else
    " external" lsi-eval
    " : dma-alloc "(22 20)dma-alloc"(22) $call-parent ;" lsi-eval
    " : dma-free "(22 20)dma-free"(22) $call-parent ;" lsi-eval
    " : dma-map-in "(22 20)dma-map-in"(22) $call-parent ;" lsi-eval
    " : dma-map-out "(22 20)dma-map-out"(22) $call-parent ;" lsi-eval
    " : dma-sync "(22 20)dma-sync"(22) $call-parent ;" lsi-eval
  then
;

: install-sd-methods ( id -- )
  " value lsi-unit" lsi-eval
  is-deblocker-xt ?dup if
    execute
  else
    " external" lsi-eval
    " 0 instance value deblocker" lsi-eval
    " : open-deblocker "(22 20)deblocker"(22) find-package if 0 0 rot open-package else 0 then to deblocker ;" lsi-eval
    " : close-deblocker deblocker ?dup if close-package 0 to deblocker then ;" lsi-eval
    " : read deblocker ?dup if "(22 20)read"(22) rot $call-method else 2drop -1 then ;" lsi-eval
    " : seek deblocker ?dup if "(22 20)seek"(22) rot $call-method else 2drop -1 then ;" lsi-eval
    " : write deblocker ?dup if "(22 20)write"(22) rot $call-method else 2drop -1 then ;" lsi-eval
    " : tell deblocker ?dup if "(22 20)tell"(22) rot $call-method else 0 0 then ;" lsi-eval
  then
  " external" lsi-eval
  " : block-size "(22 20)(sd-block-size)"(22) $call-parent ;" lsi-eval
  " : #blocks lsi-unit "(22 20)(sd-#blocks)"(22) $call-parent ;" lsi-eval
  " : max-transfer "(22 20)(sd-max-transfer)"(22) $call-parent ;" lsi-eval
  " : read-blocks lsi-unit "(22 20)(sd-read-blocks)"(22) $call-parent ;" lsi-eval
  " : load "(22 20)(load-dev)"(22) $find if my-self swap execute else 2drop drop 0 then ;" lsi-eval
  " : selftest lsi-unit "(22 20)(sd-probe-unit)"(22) $call-parent if 0 else 1 then ;" lsi-eval
  " : close close-deblocker ;" lsi-eval
  " : open lsi-unit "(22 20)(sd-probe-unit)"(22) $call-parent 0= if false exit then open-deblocker "(22 20)disk-label"(22) find-package if my-args rot interpose then true ;" lsi-eval
;

: lsi-add-sd-node ( id -- )
  dup >r
  new-device
  " sd" device-name
  " block" device-type
  r@ encode-int 0 encode-int encode+ " reg" property
  install-child-dma
  r@ install-sd-methods
  cur-phandle get-pkg-path-xt ?dup if
    execute
    r@ sd-media@ scsi-type-rom = lsi-register-aliases
  else
    drop
  then
  finish-device
  r> drop
;

0 value lsi-bar-reg
0 value lsi-bar-sz
0 value lsi-bar-lo
0 value lsi-bar-mid
0 value lsi-bar-hi

: lsi-map-bar ( bar-reg size -- virt )
  to lsi-bar-sz to lsi-bar-reg
  " assigned-addresses" get-my-property if 0 exit then
  begin dup d# 20 >= while
    decode-phys to lsi-bar-hi to lsi-bar-mid to lsi-bar-lo
    decode-int drop decode-int drop
    lsi-bar-hi h# ff and lsi-bar-reg = if
      2drop
      lsi-bar-lo lsi-bar-mid lsi-bar-hi lsi-bar-sz " pci-map-in" $call-parent
      exit
    then
  repeat
  2drop 0
;

: lsi-pci-setup ( -- )
  " mmio" has-prop? if exit then
  my-space 4 + " config-w@" $call-parent
  6 or
  my-space 4 + " config-w!" $call-parent
  h# 14 h# 400 lsi-map-bar ?dup if
    dup encode-int " address" property
    encode-int " mmio" property
  then
  h# 18 h# 400 lsi-map-bar ?dup if
    encode-int " ram" property
  then
;

: lsi-driver-init ( -- )
  lsi-pci-setup
  " lsi53c810" device-name
  " scsi" device-type
  " #address-cells" has-prop? 0= if
    2 encode-int " #address-cells" property
  then
  " #size-cells" has-prop? 0= if
    0 encode-int " #size-cells" property
  then

  lsi-configure 0= if exit then

  8 0 do
    i lsi-probe-target if
      i lsi-add-sd-node
    then
  loop
;

lsi-driver-init

end0
