\ tag: SPARC sun4m NCR53C9x (ESP) SBus SCSI HBA & DVMA driver
\
\ FCode driver for Sun SBus ESP (NCR53C9x) SCSI host adapter and espdma
\ DVMA engine. Scans SCSI targets 0..7 over DVMA, builds Solaris 2.6
\ SPARC32 compatible sd / st child nodes with deblocker and disk-label
\ interposition, and exports IEEE 1275 block and SCSI transport methods.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/esp.c) and FCode (drivers/esp.fs):
\   Copyright (C) 2005 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ NCR53C9x (ESP) & espdma DVMA register constants (esp.h, dma.h, scsi.h)
\ -------------------------------------------------------------------------

h# 00       constant esp-tclow
h# 04       constant esp-tcmed
h# 08       constant esp-fdata
h# 0c       constant esp-cmd
h# 10       constant esp-status
h# 10       constant esp-busid
h# 14       constant esp-intrpt
h# 14       constant esp-timeout
h# 1c       constant esp-fifo
h# 20       constant esp-config
h# 24       constant esp-clkfact
h# 40       constant esp-reg-size
h# 40       constant esp-prop-size

h# 01       constant esp-cmd-flush
h# 00       constant esp-cmd-nop
h# 02       constant esp-cmd-rc
h# 03       constant esp-cmd-rb
h# 10       constant esp-cmd-ti
h# 11       constant esp-cmd-iccseq
h# 12       constant esp-cmd-mok
h# 42       constant esp-cmd-sela
h# 80       constant esp-cmd-dma

h# 07       constant esp-stat-pmask
h# 10       constant esp-stat-tcnt
h# 80 constant esp-stat-intr

h# 08       constant esp-intr-fdone
h# 10       constant esp-intr-bserv
h# 20       constant esp-intr-dc
h# e0       constant esp-intr-bad            \ also bus reset, illegal command
h# f8       constant esp-intr-any
7           constant esp-own-config          \ our SCSI ID, and no parity

h# 00       constant dma-cond-reg
h# 04       constant dma-st-addr
h# 10       constant dma-reg-size

h# f0000000 constant dma-device-id
h# 00000100 constant dma-st-write
h# 00000200 constant dma-enable
h# 00000080 constant dma-reset               \ of the SCSI controller, too
h# 00000040 constant dma-drain
h# 00000020 constant dma-invalidate
h# 00000001 constant dma-intr
h# 00000002 constant dma-error
h# 00000400 constant dma-pending             \ a transfer on SBus
h# 0000000c constant dma-pack-count        \ bytes that are not in memory yet

h# 00       constant scsi-tur
h# 12       constant scsi-inquiry
h# 1b       constant scsi-start-stop
h# 25       constant scsi-read-cap
h# 28       constant scsi-read-10
h# 2a       constant scsi-write-10

h# 00       constant scsi-type-disk
h# 01       constant scsi-type-tape
h# 05       constant scsi-type-rom
h# 07       constant scsi-type-mod

h# 1000     constant esp-buf-size
d# 512      constant esp-blk-size
h# 10000    constant esp-max-xfer
h# 02625a00 constant esp-clk-freq
h# 58       constant esp-scsi-opts
h# 24       constant esp-intr-val
d# 1000000  constant esp-irq-timeout
d# 10000    value esp-irq-msecs              \ that many tries take minutes on real hardware
d# 2000     constant esp-scan-msecs          \ while looking for targets
d# 20000    constant esp-start-msecs         \ until a disk turns

headerless

\ -------------------------------------------------------------------------
\ Optional firmware word lookups
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"    (find-xt) value active-pkg-xt
" active-package!"   (find-xt) value active-pkg!-xt
" find-dev"          (find-xt) value find-dev-xt
" open-dev"          (find-xt) value open-dev-xt
" close-dev"         (find-xt) value close-dev-xt
" (property)"        (find-xt) value (property)-xt
" ofmem-map-io"      (find-xt) value ofmem-map-io-xt
" (ofmem-map-io)"    (find-xt) value ofmem-map-io2-xt
" is-deblocker"      (find-xt) value is-deblocker-xt
" is-call-parent"    (find-xt) value is-call-parent-xt
" (is-user-word)"    (find-xt) value is-user-word-xt
" (dma-alloc)"       (find-xt) value (dma-alloc)-xt
" (dma-free)"        (find-xt) value (dma-free)-xt
" (dma-map-in)"      (find-xt) value (dma-map-in)-xt
" (dma-map-out)"     (find-xt) value (dma-map-out)-xt
" (dma-sync)"        (find-xt) value (dma-sync)-xt

\ -------------------------------------------------------------------------
\ Controller & target state
\ -------------------------------------------------------------------------

0 value esp-regs
0 value dma-regs
0 value dma-rev
0 value esp-buf
0 value esp-buf-dvma
0 value esp-slot
0 value esp-off
0 value dma-off

create sd-present  d# 64 cells allot
create sd-media    d# 64 cells allot
create sd-bs       d# 64 cells allot
create sd-sectors  d# 64 cells allot

create esp-unit-buf  d# 32 allot
create esp-path-buf  d# 80 allot
create esp-alias-buf d# 48 allot

: sd-present@ ( id -- flag ) h# 3f and cells sd-present + @ ;
: sd-present! ( flag id -- ) h# 3f and cells sd-present + ! ;
: sd-media@   ( id -- type ) h# 3f and cells sd-media + @ ;
: sd-media!   ( type id -- ) h# 3f and cells sd-media + ! ;
: sd-bs@      ( id -- bs )   h# 3f and cells sd-bs + @ ;
: sd-bs!      ( bs id -- )   h# 3f and cells sd-bs + ! ;
: sd-sectors@ ( id -- n )    h# 3f and cells sd-sectors + @ ;
: sd-sectors! ( n id -- )    h# 3f and cells sd-sectors + ! ;

\ On sun4 and sun4c the DMA controller is not above the SCSI controller, and
\ the chips of a sun4 are not on SBus
false value sun4c?
false value sun4?
false value sun4d?
false value 600mp?

: sbus$ ( -- path$ )
  sun4? if " /obio" exit then
  sun4d? if " /io-unit/sbi" exit then
  sun4c? if " /sbus" else " /iommu/sbus" then
;
: esp$ ( -- path$ )
  sun4? if " /obio/esp" exit then
  sun4d? if " /io-unit/sbi/dma/esp" exit then
  600mp? if " /iommu/sbus/dma/esp" exit then
  sun4c? if " /sbus/esp" else " /iommu/sbus/espdma/esp" then
;
: dma$ ( -- path$ )
  sun4? if " /obio/dma" exit then
  sun4d? if " /io-unit/sbi/dma" exit then
  600mp? if " /iommu/sbus/dma" exit then
  sun4c? if " /sbus/dma" else " /iommu/sbus/espdma" then
;

\ -------------------------------------------------------------------------
\ Helpers for packages, properties, and registers
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: set-active-pkg ( ph -- )
  active-pkg!-xt ?dup if execute else drop then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if
    execute
  else
    2drop false
  then
;

: do-open-dev ( str len -- ih | 0 )
  open-dev-xt ?dup if
    execute exit
  then
  do-find-dev if
    0 0 rot open-package
  else
    0
  then
;

: do-close-dev ( ih -- )
  dup 0= if drop exit then
  close-dev-xt ?dup if
    execute
  else
    close-package
  then
;

: set-node-prop ( prop-addr prop-len name-str name-len ph -- )
  (property)-xt ?dup if
    execute
  else
    drop 2drop 2drop
  then
;

: set-alias ( path-str path-len alias-str alias-len -- )
  " /aliases" do-find-dev if
    >r 2swap encode-string 2swap r> set-node-prop
  else
    2drop 2drop
  then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

: fmt-scsi-unit ( lo hi buf -- str len )
  >r
  base @ >r hex
  swap                                 ( hi lo )
  <# u#s drop h# 2c hold u#s u#>       ( str len )
  r> base !
  d# 31 min
  tuck r@ swap move
  r> swap
;

: be32@ ( addr -- u32 )
  dup 3 + c@
  over 2 + c@
  2 pick 1+ c@
  3 pick c@
  bljoin
  nip
;

: esp-reg@ ( off -- val )
  esp-regs + rb@
;

: esp-reg! ( val off -- )
  esp-regs + rb!
;

: dma-reg@ ( off -- val )
  dma-regs + rl@
;

: dma-reg! ( val off -- )
  dma-regs + rl!
;

: sbus-map-region ( off slot size -- virt )
  sbus$ do-find-dev if
    " map-in" 2 pick find-method if
      nip
      sbus$ do-open-dev ?dup if
        >r r@ call-package
        r> do-close-dev
        exit
      else
        drop
      then
    else
      drop
    then
  then
  " map-in" parent-method? if
    my-parent call-package exit
  then
  ofmem-map-io-xt ?dup if
    >r swap drop swap d# 28 lshift + swap r> execute exit
  then
  2drop drop 0
;

\ -------------------------------------------------------------------------
\ DVMA delegation & synchronization
\ -------------------------------------------------------------------------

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

: esp-sync-buf ( -- )
  esp-buf if
    esp-buf esp-buf-dvma esp-buf-size do-dma-sync
  then
;

\ -------------------------------------------------------------------------
\ NCR53C9x SCSI command execution over espdma DVMA
\ -------------------------------------------------------------------------

\ Behind the data in esp-buf
h# fc0      constant sense-offset
h# ff0      constant cmd-offset
d# 18       constant /sense

create cdb d# 12 allot
d# 12 value /cdb

0 value cmd-target                     \ target, LUN in the bits 3 to 5
0 value cmd-len
0 value cmd-status                     \ from the target
0 value cmd-stat
0 value cmd-intr
0 value cmd-dir                        \ dma-st-write for data from the target
0 value data-dvma
0 value data-left
false value esp-timeout?
false value no-target?                 \ nobody has answered
0 value esp-reset-msecs

\ Reading the interrupt register clears the status register, so the status
\ must be read first. It is left in cmd-stat. The first version of the chip
\ does not show an interrupt there, but the DMA controller does. Read the
\ status only when the interrupt is there: it can change up to that moment.
: esp-wait-irq ( -- intr | 0 )
  0 get-msecs                          ( intr start )
  esp-irq-timeout 0 do
    dma-cond-reg dma-reg@
    dup dma-error and if drop leave then
    dma-intr and 0<>
    esp-status esp-reg@ esp-stat-intr and 0<> or if
      esp-status esp-reg@ to cmd-stat
      esp-intrpt esp-reg@
      dup esp-intr-any and if
        rot drop swap leave
      then
      drop
    then
    get-msecs over - esp-irq-msecs > if leave then
  loop
  drop
  dup 0= to esp-timeout?
;

\ The controller may still fetch something, and must not be disturbed then
: dma-wait ( -- )
  d# 100 0 do
    dma-cond-reg dma-reg@ dma-pending and 0= if leave then
    1 ms
  loop
;

\ Forget what an earlier transfer has left
: dma-stop ( -- )
  dma-wait
  dma-cond-reg dma-reg@ dma-enable dma-st-write or invert and
  dup dma-invalidate or dma-cond-reg dma-reg!
  dma-cond-reg dma-reg!
;

\ The controller collects bytes to words. Get the last ones into memory.
: dma-flush ( -- )
  dma-cond-reg dma-reg@
  dup dma-pack-count and 0= if drop exit then
  dma-drain or dma-cond-reg dma-reg!
  d# 1000 0 do
    dma-cond-reg dma-reg@ dma-pack-count and 0= if leave then
  loop
;

\ A target that does not exist does not answer for 250 ms. The timeout counts
\ 8192 times the clock factor, which stands for 5 MHz.
: esp-reset ( -- )
  \ After power-on nobody has done that for us
  dma-wait
  dma-cond-reg dma-reg@ dma-reset or dma-cond-reg dma-reg!
  1 ms
  dma-cond-reg dma-reg@ dma-reset dma-enable or invert and
  dma-cond-reg dma-reg!
  1 ms

  esp-cmd-rc esp-cmd esp-reg!
  esp-cmd-nop esp-cmd-dma or esp-cmd esp-reg!
  " clock-frequency" esp$ do-find-dev 0= if 0 then get-package-property if
    esp-clk-freq
  else
    decode-int nip nip
  then
  d# 4999999 + d# 5000000 /  2 max 7 and esp-clkfact esp-reg!
  d# 153 esp-timeout esp-reg!
  esp-own-config esp-config esp-reg!
;

\ A target that stops in the middle of a command keeps the bus, and then all
\ others seem to be missing, too. A reset frees it. It also ends what a kernel
\ has agreed on with the targets, such as synchronous transfers.
: esp-bus-reset ( -- )
  esp-reset
  esp-cmd-rb esp-cmd esp-reg!
  get-msecs to esp-reset-msecs
  d# 500 ms
  esp-status esp-reg@ drop
  esp-intrpt esp-reg@ drop
  esp-cmd-flush esp-cmd esp-reg!
;

\ Some disks need seconds after a reset before they answer
: after-reset? ( -- flag ) get-msecs esp-reset-msecs - d# 5000 < ;

\ The chip counts the bytes down that it still wants
: esp-count! ( n -- )
  lbsplit 2drop esp-tcmed esp-reg! esp-tclow esp-reg!
;
: esp-count@ ( -- n )
  cmd-stat esp-stat-tcnt and if 0 exit then
  esp-tclow esp-reg@ esp-tcmed esp-reg@ bwjoin
;

: esp-wait ( -- ok? )
  esp-wait-irq dup to cmd-intr
  dup 0<> swap esp-intr-bad and 0= and
;

: esp-dma-cmd ( dvma len dir command -- ok? )
  >r >r
  dma-stop
  esp-count!  dma-st-addr dma-reg!
  r> dma-enable or dma-cond-reg dma-reg!
  esp-intrpt esp-reg@ drop
  r> esp-cmd-dma or esp-cmd esp-reg!
  esp-wait
;

: esp-command ( command -- ok? ) esp-cmd esp-reg! esp-wait ;
: esp-flush ( -- ) esp-cmd-flush esp-cmd esp-reg! ;

: data-phase ( dir -- ok? )
  dup cmd-dir <> data-left 0= or if drop false exit then
  >r data-dvma data-left r@ esp-cmd-ti esp-dma-cmd
  r> if dma-flush then
  esp-count@ data-left over - data-dvma + to data-dvma
  to data-left
;

\ The target did not take all of the command at once
: command-phase ( -- ok? )
  esp-count@ esp-fifo esp-reg@ h# 1f and +   ( left )
  esp-flush
  dup 0= over cmd-len >= or if drop false exit then
  esp-buf-dvma cmd-offset + cmd-len + over - swap
  0 esp-cmd-ti esp-dma-cmd
;

\ There is nothing that we would have to say
: message-out ( -- ok? )
  dma-stop esp-flush
  8 esp-fdata esp-reg!  esp-cmd-ti esp-command
;

\ We do not allow to disconnect, so no message matters here
: message-in ( -- ok? )
  dma-stop esp-flush
  esp-cmd-ti esp-command if
    esp-fdata esp-reg@ drop
    esp-cmd-mok esp-command
  else false then
;

\ Get the status and the message, and let the target go
: status-phase ( -- ok? )
  dma-stop esp-flush
  esp-cmd-iccseq esp-command cmd-intr esp-intr-fdone and 0<> and if
    esp-fdata esp-reg@ h# 3e and to cmd-status
    esp-fdata esp-reg@ drop
    esp-cmd-mok esp-command drop
    false to esp-timeout?
    true
  else false then
;

\ The target says what comes next. A command with an error, or one that has
\ less data than we want, goes on to the status earlier.
: follow-phases ( -- ok? )
  h# 20 0 do
    cmd-stat esp-stat-pmask and case
      0 of 0 data-phase endof
      1 of dma-st-write data-phase endof
      2 of command-phase endof
      3 of status-phase unloop exit endof
      6 of message-out endof
      7 of message-in endof
      false swap
    endcase
    0= if false unloop exit then
  loop
  false
;

: run-cdb ( -- ok? )
  false to esp-timeout?  false to no-target?
  esp-regs 0= dma-regs 0= or esp-buf 0= or if false exit then
  \ The logical unit is only in the message. The bits for it in the command
  \ mean something else for newer disks.
  cmd-target 3 rshift 7 and h# 80 or esp-buf cmd-offset + c!
  cdb esp-buf cmd-offset 1+ + /cdb move
  /cdb 1+ to cmd-len
  esp-sync-buf

  dma-stop esp-flush
  cmd-target 7 and esp-busid esp-reg!
  esp-buf-dvma cmd-offset + cmd-len 0 esp-cmd-sela esp-dma-cmd if
    follow-phases
  else
    cmd-intr esp-intr-dc and 0<> to no-target?
    false
  then
  no-target? 0= over 0= and if esp-bus-reset then
  esp-sync-buf
;

\ A kernel has left the chip and the targets with its own settings
: esp-restore ( -- )
  esp-config esp-reg@ esp-own-config <> if esp-bus-reset then
;

\ -------------------------------------------------------------------------
\ SCSI commands. The data is in the first part of esp-buf.
\ -------------------------------------------------------------------------

: lun# ( id -- lun ) 3 rshift 7 and ;

\ No target 7, as that is the controller, and only the unit 0 of old targets
: unit-possible? ( id -- flag )
  dup 7 and 7 = if drop false exit then
  dup lun# if 7 and sd-present@ 2 = else drop true then
;

0 value cap-bs
0 value cap-lba

: cdb! ( opcode -- )
  cdb d# 12 0 fill  dup cdb c!
  h# 20 < if 6 else d# 10 then to /cdb
;

: copy-cdb ( cmd-addr cmd-len -- ) d# 12 min dup to /cdb cdb swap move ;

: sense ( -- addr ) esp-buf sense-offset + ;
: sense-key ( -- n ) sense 2+ c@ h# f and ;
: sense-code ( -- n ) sense d# 12 + c@ ;

create saved-cdb d# 12 allot
0 value retry-dvma
0 value retry-len
0 value retry-dir
0 value data-moved
false value hw-ok?

: get-sense ( -- ok? )
  cmd-status /cdb
  cdb saved-cdb d# 12 move
  sense /sense 0 fill
  3 cdb!  /sense cdb 4 + c!
  esp-buf-dvma sense-offset + to data-dvma
  /sense to data-left  dma-st-write to cmd-dir
  run-cdb cmd-status 0= and
  saved-cdb cdb d# 12 move
  swap to /cdb swap to cmd-status
;

\ One try. The result is 0 for success, 1 for an error that may go away, and
\ -1 for all others.
: try-cdb ( -- result )
  retry-dvma to data-dvma  retry-len to data-left  retry-dir to cmd-dir
  0 sense c!
  run-cdb dup to hw-ok? 0= if no-target? if -1 else 1 then exit then
  retry-len data-left - to data-moved
  cmd-status 0= if 0 exit then
  cmd-status 2 <> if 1 exit then       \ busy, or reserved
  get-sense 0= if 1 exit then
  \ A filemark, the end of a tape, or a record with another length
  sense 2+ c@ h# e0 and if -1 exit then
  sense-key case
    0 of 1 endof
    1 of 0 endof                       \ corrected by the target
    2 of
      \ No medium, or the disk waits for the command to start
      sense-code h# 3a =
      sense-code 4 = sense d# 13 + c@ 2 = and or if -1 else 1 then
    endof
    6 of 1 endof                       \ after a reset or with a new medium
    h# b of 1 endof
    -1 swap
  endcase
;

\ Give up after some time, but not before the fourth try
: run-command ( dvma len dir msecs target -- err )
  to cmd-target get-msecs + >r
  to retry-dir to retry-len to retry-dvma
  0                                    ( tries  R: end )
  begin
    try-cdb dup 0<= if r> drop nip exit then drop
    1+ dup 4 >= get-msecs r@ - 0>= and if r> 2drop -1 exit then
    dup 1 > if d# 100 ms then
  again
;

: read-data ( len msecs target -- err )
  >r >r esp-buf-dvma swap dma-st-write r> r> run-command
;
: no-data ( msecs target -- err ) >r >r 0 0 0 r> r> run-command ;

: esp-inquiry ( id -- ok? )
  >r
  esp-buf d# 36 0 fill
  scsi-inquiry cdb!  d# 36 cdb 4 + c!
  d# 36 0 r@ read-data 0=  esp-buf c@ h# 7f <> and if
    \ 2 for a target with SCSI-2, which knows whether it has a logical unit
    esp-buf 2+ c@ 7 and 2 >= if 2 else 1 then r@ sd-present!
    esp-buf c@ h# 1f and r> sd-media!
    true
  else
    0 r@ sd-present!
    -1 r> sd-media!
    false
  then
;

: esp-tur ( msecs id -- ok? ) scsi-tur cdb! no-data 0= ;

: esp-read-cap ( id -- ok? )
  >r
  scsi-read-cap cdb!
  8 d# 1000 r@ read-data if
    0 r@ sd-bs!
    0 r> sd-sectors!
    false exit
  then

  esp-buf 4 + be32@ to cap-bs
  esp-buf be32@ 1+ to cap-lba
  cap-bs 0= if
    esp-blk-size to cap-bs
  then
  cap-bs r@ sd-bs!
  cap-lba cap-bs esp-blk-size / dup 1 < if drop 1 then *
  r> sd-sectors!
  true
;

: rw-cdb ( sect opcode -- )
  cdb!
  lbsplit cdb 2+ c! cdb 3 + c! cdb 4 + c! cdb 5 + c!
  1 cdb 8 + c!
;

: esp-read-sector ( sect id -- err )
  swap scsi-read-10 rw-cdb
  dup sd-bs@ d# 10000 rot read-data
  data-moved retry-len <> or
;

: esp-write-sector ( sect id -- err )
  swap scsi-write-10 rw-cdb
  >r esp-buf-dvma r@ sd-bs@ 0 d# 10000 r> run-command
;

\ Many disks start when the power comes on, others wait for this command
: esp-start ( id -- )
  scsi-start-stop cdb!  1 cdb 4 + c!
  esp-irq-msecs >r  esp-start-msecs to esp-irq-msecs
  esp-start-msecs swap no-data drop
  r> to esp-irq-msecs
;

: esp-ready? ( id -- flag )
  0 over esp-tur if drop true exit then
  no-target? sense-key 2 <> or sense-code h# 3a = or if drop false exit then
  dup esp-start
  esp-start-msecs swap esp-tur
;

: esp-capacity ( id -- ok? )
  dup sd-media@ scsi-type-tape = if
    0 swap sd-bs!
    true exit
  then
  esp-read-cap
;

\ For the scan: do not wait for anything
: esp-probe-target ( id -- ok? )
  dup esp-inquiry 0= if drop false exit then
  0 over esp-tur 0= if 0 swap sd-bs! false exit then
  esp-capacity
;

\ The disk may have been stopped since the scan, or there is another medium
: esp-open-target ( id -- ok? )
  esp-restore
  begin dup esp-inquiry 0= while
    after-reset? 0= if drop false exit then
    d# 100 ms
  repeat
  dup esp-ready? 0= if 0 swap sd-bs! false exit then
  esp-capacity
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 ESP SCSI controller & child-support methods
\ -------------------------------------------------------------------------

0 instance value rb-dest
0 instance value rb-blk
0 instance value rb-rem
0 instance value rb-cnt
0 instance value rb-id
0 instance value rb-spb
0 instance value rb-pos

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
  esp-unit-buf fmt-scsi-unit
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
  dup 0< over h# 3f > or if drop false exit then
  esp-open-target
;

: (sd-block-size) ( id -- n )
  dup 0< over h# 3f > or if drop esp-blk-size exit then
  sd-bs@ ?dup 0= if esp-blk-size then
;

\ sd-sectors counts units of 512 bytes, whatever the block size is
: (sd-#blocks) ( id -- n )
  dup sd-sectors@
  swap (sd-block-size) esp-blk-size / 1 max /
;

: (sd-max-transfer) ( -- n )
  esp-max-xfer
;

0 instance value rb-bs

: rb-start ( addr blk# #blks id -- ok? )
  dup 0< over h# 3f > or if 2drop 2drop false exit then
  dup to rb-id sd-bs@ to rb-bs
  dup to rb-cnt to rb-rem
  to rb-blk to rb-dest
  rb-bs 0<> rb-cnt 0> and
;

: rb-next ( -- )
  rb-dest rb-bs + to rb-dest
  rb-rem 1- to rb-rem
  rb-blk 1+ to rb-blk
;

: (sd-read-blocks) ( addr blk# #blks id -- #actual )
  rb-start 0= if 0 exit then
  begin rb-rem 0> while
    rb-blk rb-id esp-read-sector if 0 exit then
    esp-buf rb-dest rb-bs move
    rb-next
  repeat
  rb-cnt
;

: (sd-write-blocks) ( addr blk# #blks id -- #actual )
  rb-start 0= if 0 exit then
  begin rb-rem 0> while
    rb-dest esp-buf rb-bs move
    rb-blk rb-id esp-write-sector if rb-cnt rb-rem - exit then
    rb-next
  repeat
  rb-cnt
;

: (sd-eject) ( id -- )
  scsi-start-stop cdb!
  2 cdb 4 + c!                         \ LoEj=1, Start=0
  0 swap no-data drop
;

\ Commands for a target, as in the recommended practice for SCSI-3
instance variable spi-target
instance variable spi-msecs

: set-address ( unit# target# -- )
  7 and swap 7 and 3 lshift or spi-target !
;

: set-timeout ( msecs -- ) spi-msecs ! ;

: max-transfer ( -- n ) h# fe00 ;

headerless

0 value ec-buf
0 value ec-len
0 value ec-dir
0 value ec-dvma

: with-timeout ( xt -- ?? )
  esp-irq-msecs >r
  spi-msecs @ ?dup if to esp-irq-msecs then
  execute
  r> to esp-irq-msecs
;

: ec-start ( buf-addr buf-len dir cmd-addr cmd-len -- )
  copy-cdb
  to ec-dir to ec-len to ec-buf
  spi-target @ to cmd-target
  ec-len if
    ec-buf ec-len false do-dma-map-in to ec-dvma
    ec-buf ec-dvma ec-len do-dma-sync
  else 0 to ec-dvma then
  ec-dvma to retry-dvma  ec-len to retry-len
  ec-dir if dma-st-write else 0 then to retry-dir
;

: ec-end ( -- )
  ec-len if
    ec-buf ec-dvma ec-len do-dma-sync
    ec-buf ec-dvma ec-len do-dma-map-out
  then
;

: (execute-command) ( -- hw-err? | statbyte 0 )
  retry-dvma to data-dvma  retry-len to data-left  retry-dir to cmd-dir
  run-cdb if cmd-status 0 else true then
;

\ Like for the commands of our own, but without a limit in time
: (retry-command) ( #retries -- 0 | hw-err? stat | sensebuf 0 stat )
  begin
    try-cdb dup 0= if nip exit then
    0< over 0= or if
      drop
      hw-ok? if sense 0 cmd-status else true -1 then exit
    then
    dup 0> if 1- then
    d# 100 ms
  again
;

external

: execute-command
  ( buf-addr buf-len dir cmd-addr cmd-len -- hw-err? | statbyte 0 )
  ec-start ['] (execute-command) with-timeout ec-end
;

: retry-command
  ( buf-addr buf-len dir cmd-addr cmd-len #retries -- 0 | hw-err? stat |
    sensebuf 0 stat )
  >r ec-start r> ['] (retry-command) with-timeout ec-end
;

: no-data-command ( cmd-addr -- error? )
  >r 0 0 false r> 6 -1 retry-command
  dup if drop 0= if drop then true then
;

: short-data-command ( data-len cmd-addr cmd-len -- error? | data-addr 0 )
  copy-cdb
  spi-target @ to cmd-target
  esp-buf-dvma to retry-dvma  h# ff min to retry-len
  dma-st-write to retry-dir
  -1 ['] (retry-command) with-timeout
  dup if drop 0= if drop then true else esp-buf swap then
;

: diagnose ( -- error-code | 0 )
  0 spi-target @ esp-tur 0= if ." The device is not ready" cr 1 exit then
  h# 1d cdb!  4 cdb 1+ c!
  d# 10000 spi-target @ no-data
;

: reset ( -- ) esp-regs if esp-bus-reset then ;

: show-children ( -- )
  esp-buf 0= if exit then
  esp-restore
  d# 64 0 do
    i unit-possible? if i esp-inquiry else false then if
      ."   Target " i 7 and . ." Unit " i lun# . ."   "
      esp-buf c@ h# 1f and case
        scsi-type-disk of ." Disk     " endof
        scsi-type-tape of ." Tape     " endof
        scsi-type-rom  of ." CDROM    " endof
        ." Device   "
      endcase
      esp-buf 8 + d# 28 bounds do
        i c@ dup bl < over h# 7e > or if drop bl then emit
      loop
      cr
    then
  loop
;

: selftest ( -- fail-code )
  esp-regs 0= dma-regs 0= esp-buf 0= or or if 1 exit then
  esp-status esp-reg@ h# ff = if 2 exit then
  0
  7 0 do
    i sd-present@ if
      i esp-inquiry 0= if drop 3 leave then
    then
  loop
;

headerless

\ -------------------------------------------------------------------------
\ Legacy compatibility words & child node / alias builders
\ -------------------------------------------------------------------------

: install-user-word ( xt name-str name-len -- )
  is-user-word-xt ?dup if
    >r rot r> execute
  else
    2drop drop
  then
;

: esp-install-compat-words ( -- )
  ['] decode-unit " decode-unit-scsi" install-user-word
  ['] encode-unit " encode-unit-scsi" install-user-word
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
    " external" evaluate
    " : dma-alloc "(22 20)dma-alloc"(22) $call-parent ;" evaluate
    " : dma-free "(22 20)dma-free"(22) $call-parent ;" evaluate
    " : dma-map-in "(22 20)dma-map-in"(22) $call-parent ;" evaluate
    " : dma-map-out "(22 20)dma-map-out"(22) $call-parent ;" evaluate
    " : dma-sync "(22 20)dma-sync"(22) $call-parent ;" evaluate
  then
;

: install-unit ( -- )
  " external" evaluate
  " : unit# my-unit 7 and swap 7 and 3 lshift or ;" evaluate
;

: install-sd-methods ( -- )
  install-unit
  is-deblocker-xt ?dup if
    execute
  else
    " external" evaluate
    " 0 instance value deblocker" evaluate
    " : open-deblocker "(22 20)deblocker"(22) find-package if 0 0 rot open-package else 0 then to deblocker ;" evaluate
    " : close-deblocker deblocker ?dup if close-package 0 to deblocker then ;" evaluate
    " : read deblocker ?dup if "(22 20)read"(22) rot $call-method else 2drop -1 then ;" evaluate
    " : seek deblocker ?dup if "(22 20)seek"(22) rot $call-method else 2drop -1 then ;" evaluate
    " : write deblocker ?dup if "(22 20)write"(22) rot $call-method else 2drop -1 then ;" evaluate
    " : tell deblocker ?dup if "(22 20)tell"(22) rot $call-method else 0 0 then ;" evaluate
  then
  " external" evaluate
  " : block-size unit# "(22 20)(sd-block-size)"(22) $call-parent ;" evaluate
  " : #blocks unit# "(22 20)(sd-#blocks)"(22) $call-parent ;" evaluate
  " : max-transfer "(22 20)(sd-max-transfer)"(22) $call-parent ;" evaluate
  " : read-blocks unit# "(22 20)(sd-read-blocks)"(22) $call-parent ;" evaluate
  " : write-blocks unit# "(22 20)(sd-write-blocks)"(22) $call-parent ;" evaluate
  " : spin-up unit# "(22 20)(sd-probe-unit)"(22) $call-parent drop ;" evaluate
  " : reset "(22 20)reset"(22) $call-parent ;" evaluate
  " : load "(22 20)(load-dev)"(22) $find if my-self swap execute else 2drop drop 0 then ;" evaluate
  " : selftest unit# "(22 20)(sd-probe-unit)"(22) $call-parent if 0 else 1 then ;" evaluate
  " : close close-deblocker ;" evaluate
  " : open unit# "(22 20)(sd-probe-unit)"(22) $call-parent 0= if false exit then open-deblocker "(22 20)disk-label"(22) find-package if my-args rot interpose then true ;" evaluate
;

: install-st-methods ( -- )
  " external" evaluate
  " : open my-unit nip "(22 20)(sd-probe-unit)"(22) $call-parent ;" evaluate
  " : close ;" evaluate
  " : read 2drop -1 ;" evaluate
  " : seek 2drop -1 ;" evaluate
;

\ String builders for /iommu/sbus/espdma/esp/<child>@<id>,0 and aliases
0 value fn-id
0 value fn-p
0 value al-p

: build-child-path ( id type$ -- path$ )
  rot to fn-id
  esp$ dup to fn-p
  esp-path-buf swap move
  h# 2f esp-path-buf fn-p + c!
  fn-p 1+ to fn-p
  dup >r
  esp-path-buf fn-p + swap move
  fn-p r> + to fn-p
  h# 40 esp-path-buf fn-p + c!
  fn-p 1+ to fn-p
  h# 30 fn-id 7 and + esp-path-buf fn-p + c!
  fn-p 1+ to fn-p
  ascii , esp-path-buf fn-p + c!
  fn-id lun# ascii 0 + esp-path-buf fn-p 1+ + c!
  fn-p 2 + to fn-p
  esp-path-buf fn-p
;

: fmt-idx-alias ( prefix$ idx -- alias$ )
  base @ >r decimal
  <# u#s u#>                           ( prefix$ idx$ )
  r> base !
  2swap                                ( idx$ prefix$ )
  dup to al-p
  esp-alias-buf swap move
  tuck esp-alias-buf al-p + swap move
  al-p + to al-p
  esp-alias-buf al-p
;

: fmt-obp-sd-alias ( id suffix$ -- alias$ )
  rot to fn-id
  " sd(0," dup to al-p
  esp-alias-buf swap move
  h# 30 fn-id 7 and + esp-alias-buf al-p + c!
  al-p 1+ to al-p
  " ,0)" esp-alias-buf al-p + swap move
  al-p 3 + to al-p
  dup ?dup if
    >r esp-alias-buf al-p + swap move
    al-p r> + to al-p
  else
    2drop
  then
  esp-alias-buf al-p
;

0 value esp-disk-cnt
0 value esp-cd-cnt
0 value esp-tape-cnt
0 value al-path-str
0 value al-path-len
0 value al-id

: add-sd-aliases ( id path$ -- )
  to al-path-len to al-path-str to al-id
  al-id sd-media@ scsi-type-rom = if
    esp-cd-cnt 0= if
      al-path-str al-path-len " cdrom" set-alias
      al-path-str al-path-len " cd" set-alias
    then
    al-path-str al-path-len " cdrom" esp-cd-cnt fmt-idx-alias set-alias
    al-path-str al-path-len " cd"    esp-cd-cnt fmt-idx-alias set-alias
    esp-cd-cnt 1+ to esp-cd-cnt
  else
    esp-disk-cnt 0= if
      al-path-str al-path-len " disk" set-alias
      al-path-str al-path-len " hd" set-alias
    then
    al-path-str al-path-len " disk" esp-disk-cnt fmt-idx-alias set-alias
    al-path-str al-path-len " hd"   esp-disk-cnt fmt-idx-alias set-alias
    esp-disk-cnt 1+ to esp-disk-cnt
  then
  al-id lun# if exit then
  al-path-str al-path-len al-id 0 0     fmt-obp-sd-alias set-alias
  al-path-str al-path-len al-id " @0,0" fmt-obp-sd-alias set-alias
;

: add-st-aliases ( id path$ -- )
  to al-path-len to al-path-str drop
  esp-tape-cnt 0= if
    al-path-str al-path-len " tape" set-alias
  then
  al-path-str al-path-len " tape" esp-tape-cnt fmt-idx-alias set-alias
  al-path-str al-path-len " st"   esp-tape-cnt fmt-idx-alias set-alias
  esp-tape-cnt 1+ to esp-tape-cnt
;

\ -------------------------------------------------------------------------
\ Hardware setup, DVMA allocation, and bus scan
\ -------------------------------------------------------------------------

0 value esp-saved-pkg
0 value esp-saved-self

: read-reg-pair ( ph -- off slot true | false )
  " reg" rot get-package-property if false exit then
  dup d# 12 >= if
    decode-int -rot decode-int -rot 2drop
    swap true                          ( off slot true )
  else
    2drop false
  then
;

: esp-detect-regs ( -- )
  dma$ do-find-dev if
    read-reg-pair if
      to esp-slot
      to dma-off
    then
  then
  esp$ do-find-dev if
    read-reg-pair if
      to esp-slot
      to esp-off
    then
  then
  \ Fall back to sun4m slot 5 MACIO defaults if reg was not populated
  esp-off 0= dma-off 0= and if
    5 to esp-slot
    h# 08400000 to dma-off
    h# 08800000 to esp-off
  then
;

: esp-setup-node-props ( -- )
  esp$ do-find-dev if
    set-active-pkg
  then
  " name" has-prop? 0= if
    " esp" device-name
  then
  " device_type" has-prop? 0= if
    " scsi" device-type
  then

  \ Keeps Solaris from synchronous transfers and tagged commands, which not
  \ every QEMU can do. Real machines do not have this property.
  " fw-cfg-read-i16" (find-xt) if
    esp-scsi-opts encode-int " scsi-options" property
  then
  " intr" has-prop? 0= if
    esp-intr-val encode-int 0 encode-int encode+ " intr" property
  then
  " clock-frequency" has-prop? 0= if
    esp-clk-freq encode-int " clock-frequency" property
  then
  " reg" has-prop? 0= if
    esp-off esp-slot esp-prop-size encode-phys encode-int encode+
    " reg" property
  then
  " #address-cells" has-prop? 0= if
    2 encode-int " #address-cells" property
  then
  " #size-cells" has-prop? 0= if
    0 encode-int " #size-cells" property
  then
;

\ The controller itself is target 7. A disk may not be ready for the first
\ scan after power-on, so others only look for those that have been missing.
false value late?

: esp-scan-targets ( -- )
  esp-irq-msecs  esp-scan-msecs to esp-irq-msecs
  begin
    false
    d# 64 0 do
      i sd-present@ 0= if
        i unit-possible? if i esp-probe-target drop then
      then
      i sd-present@ or
    loop
    0= after-reset? and late? and        ( nothing-yet? )
  while
    d# 100 ms
  repeat
  to esp-irq-msecs
;

: esp-make-children ( -- )
  0 to esp-disk-cnt
  0 to esp-cd-cnt
  0 to esp-tape-cnt

  d# 64 0 do
    i sd-present@ if
      esp$ do-find-dev if
        set-active-pkg
        i sd-media@ scsi-type-tape = if
          i " st" build-child-path do-find-dev if
            drop
          else
            new-device
            " st" device-name
            " byte" device-type
            i 7 and encode-int i lun# encode-int encode+ " reg" property
            install-child-dma
            install-st-methods
            finish-device
          then
          i i " st" build-child-path add-st-aliases
        else
          i " sd" build-child-path do-find-dev if
            drop
          else
            new-device
            " sd" device-name
            " block" device-type
            i 7 and encode-int i lun# encode-int encode+ " reg" property
            install-child-dma
            install-sd-methods
            i sd-media@ scsi-type-rom = if
              " : eject unit# "(22 20)(sd-eject)"(22) $call-parent ;" evaluate
            then
            finish-device
          then
          i i " sd" build-child-path add-sd-aliases
        then
      then
    then
  loop
;

: esp-new-target? ( -- flag )
  false
  d# 64 0 do
    i sd-present@ if
      i i sd-media@ scsi-type-tape = if " st" else " sd" then
      build-child-path do-find-dev if drop else drop true leave then
    then
  loop
;

external

\ Add the disks that were not ready before. This is not "rescan", which the boot
\ menu calls all the time to look for USB devices.
: scan-late ( -- )
  esp-regs 0= esp-buf 0= or if exit then
  esp-restore
  true to late?
  esp-scan-targets
  esp-new-target? if
    active-pkg-xt ?dup if execute else 0 then
    esp-make-children
    set-active-pkg
  then
;

headerless

: esp-init ( -- )
  active-pkg-xt ?dup if execute else 0 then to esp-saved-pkg
  my-self to esp-saved-self

  " /io-unit" do-find-dev if drop true to sun4d? then
  sun4d? 0= if
    " /iommu" do-find-dev if drop else true to sun4c? then
  then
  sun4c? if " /sbus" do-find-dev if drop else true to sun4? then then
  " /iommu/sbus/dma" do-find-dev if drop true to 600mp? then
  esp-install-compat-words
  esp-detect-regs
  esp-setup-node-props

  dma-off esp-slot dma-reg-size sbus-map-region to dma-regs
  esp-off esp-slot esp-reg-size sbus-map-region to esp-regs

  dma-regs 0= esp-regs 0= or if
    esp-saved-self " to my-self" evaluate
    esp-saved-pkg set-active-pkg
    exit
  then

  dma-cond-reg dma-reg@ dma-device-id and to dma-rev

  \ Open ESP node as my-self so DVMA calls traverse espdma -> sbus -> iommu
  esp$ do-open-dev ?dup if
    " to my-self" evaluate
  then

  esp-buf-size do-dma-alloc to esp-buf
  esp-buf if
    esp-buf esp-buf-size 1 do-dma-map-in to esp-buf-dvma
  then

  \ The targets may still know a kernel that ran before us
  esp-bus-reset

  esp-buf esp-buf-dvma and if
    esp-scan-targets
    esp-make-children
  then

  my-self esp-saved-self <> if
    my-self ?dup if do-close-dev then
    esp-saved-self " to my-self" evaluate
  then
  esp-saved-pkg set-active-pkg
;

esp-init

end0
