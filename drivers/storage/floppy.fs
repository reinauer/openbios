\ tag: Intel 82077AA / 82072A Floppy Disk Controller driver
\
\ Shared parameterized FCode driver for 82072A/82077AA/82078 FDC across
\ SPARC32 obio (SUNW,fdtwo MMIO), SPARC64 EBus (fdthree), and x86/amd64
\ ISA (/isa/floppy0 PIO at 0x3f0). Uses non-DMA polled FIFO transfers,
\ exposes read-blocks, block-size (512), max-transfer (18*512), and
\ deblocker + disk-label interposition.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver: drivers/floppy.c
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ FDC register offsets, DOR/MSR/ST0 bits, and commands (floppy.c)
\ -------------------------------------------------------------------------

0 constant fd-status-a
1 constant fd-status-b
2 constant fd-dor
3 constant fd-tdr
4 constant fd-status
4 constant fd-dsr
5 constant fd-data
7 constant fd-dir
7 constant fd-dcr

h# 04 constant dor-no-reset
h# 08 constant dor-dma-en

h# 10 constant status-busy
h# 20 constant status-non-dma
h# 40 constant status-dir
h# 80 constant status-ready

h# 03 constant st0-ds
h# 04 constant st0-ha
h# 20 constant st0-se
h# c0 constant st0-intr
h# 00 constant st0-intr-ok
h# 40 constant st0-intr-error

h# 10 constant st1-or

\ FDC commands
h# 03 constant fd-cmd-specify
h# 07 constant fd-cmd-recalibrate
h# 08 constant fd-cmd-sensei
h# 0e constant fd-cmd-dumpregs
h# 0f constant fd-cmd-seek
h# 12 constant fd-cmd-perpendicular
h# 13 constant fd-cmd-configure
h# 14 constant fd-cmd-unlock
h# 18 constant fd-cmd-partid
h# 26 constant fd-cmd-read               \ READ with SKip deleted (single-track)

\ FDC version constants
h# 00 constant fdc-none
h# 10 constant fdc-unknown
h# 20 constant fdc-8272a
h# 40 constant fdc-82072
h# 45 constant fdc-82072a
h# 51 constant fdc-82077-orig
h# 52 constant fdc-82077
h# 5f constant fdc-82078-unkn
h# 60 constant fdc-82078
h# 62 constant fdc-s82078b
h# 63 constant fdc-87306

\ 1.44 MiB 3.5" geometry
d# 2880 constant disk-h1440-size
d# 18   constant disk-h1440-sect
d# 2    constant disk-h1440-head
d# 80   constant disk-h1440-track
h# 1b   constant disk-h1440-gap
h# 00   constant disk-h1440-rate

d# 512  constant fd-blk-size
d# 9216 constant fd-max-xfer           \ 18 * 512 (one track)
h# 3f0  constant def-fd-iobase
d# 16   constant max-replies

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & property helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" ioc@"           (find-xt) value ioc@-xt
" ioc!"           (find-xt) value ioc!-xt
" active-package" (find-xt) value active-pkg-xt
" QUIESCE-add"    (find-xt) value quiesce-add-xt
" (load-dev)"     (find-xt) value (load-dev)-xt

: do-ioc@ ( port -- val )  ioc@-xt ?dup if execute else drop 0 then ;
: do-ioc! ( val port -- )  ioc!-xt ?dup if execute else 2drop then ;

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

\ -------------------------------------------------------------------------
\ FDC controller & per-instance drive state
\ -------------------------------------------------------------------------

def-fd-iobase value fdc-base
false         value fdc-mmio?
0             value fdc-shift
0             value fd-drive
false         value fdc-init?

false         value fdc-in-sync?
-1            value fdc-spec1
-1            value fdc-spec2
-1            value fdc-dtr
dor-no-reset  value fdc-dor
fdc-unknown   value fdc-version
0             value fd-track
0             instance value deblk-ih

d# 16 buffer: fd-reply
d# 12 buffer: fd-cmdbuf

\ -------------------------------------------------------------------------
\ Parameterized register accessors
\ -------------------------------------------------------------------------

: fdc-b@ ( reg -- val )
  fdc-shift lshift fdc-base +
  fdc-mmio? if rb@ else do-ioc@ then
  h# ff and
;

: fdc-b! ( val reg -- )
  fdc-shift lshift fdc-base +
  fdc-mmio? if rb! else do-ioc! then
;

: set-dor ( mask data -- old-dor )
  fdc-dor >r
  r@ rot and or h# ff and
  dup r@ <> if
    dup to fdc-dor
    fd-dor fdc-b!
  else
    drop
  then
  r>
;

: wait-til-ready ( -- status | -1 )
  h# 10000 0 do
    fd-status fdc-b@
    dup status-ready and if
      unloop exit
    then
    drop
  loop
  -1
;

: output-byte ( byte -- ok? )
  wait-til-ready dup 0< if 2drop false exit then
  status-ready status-dir or status-non-dma or and
  status-ready <> if
    drop false exit
  then
  fd-data fdc-b!
  true
;

0 instance value res-max

\ Read up to max-replies result bytes into fd-reply. Returns count or -1.
: result-bytes ( max -- count | -1 )
  to res-max
  0
  begin dup res-max < while
    wait-til-ready dup 0< if
      2drop -1 exit
    then
    status-dir status-ready or status-busy or status-non-dma or and
    dup status-busy invert and status-ready = if
      drop exit
    then
    status-dir status-ready or status-busy or = if
      fd-data fdc-b@
      over fd-reply + c!
      1+
    else
      drop -1 exit
    then
  repeat
;

: need-more-output? ( -- flag )
  wait-til-ready dup 0< if drop false exit then
  status-ready status-dir or status-non-dma or and
  status-ready = if
    true exit
  then
  max-replies result-bytes drop
  false
;

: output-cmd ( buf count -- ok? )
  0 ?do
    dup i + c@ output-byte 0= if
      drop false unloop exit
    then
  loop
  drop true
;

: output-new-cmd ( buf count -- ok? )
  over c@ output-byte 0= if 2drop false exit then
  need-more-output? 0= if 2drop false exit then
  1 ?do
    dup i + c@ output-byte 0= if
      drop false unloop exit
    then
  loop
  drop true
;

: collect-interrupt ( -- )
  max-replies result-bytes 0= if
    4 0 do
      fd-cmd-sensei output-byte 0= if leave then
      max-replies result-bytes
      2 = if
        fd-reply c@ h# 83 and fd-drive = if leave then
      then
    loop
    fd-status fdc-b@ drop
  then
;

\ -------------------------------------------------------------------------
\ FDC configuration, reset, and version probing
\ -------------------------------------------------------------------------

: fdc-set-dtr ( rate -- )
  3 and
  fdc-in-sync? over fdc-dtr = and if drop exit then
  dup fd-dcr fdc-b!
  to fdc-dtr
  5 ms
;

: fdc-configure ( -- ok? )
  fd-cmd-configure fd-cmdbuf c!
  0                fd-cmdbuf 1+ c!
  \ 0 EIS EFIFO POLL(1=disable) FIFOTHR(10)
  h# 1a            fd-cmdbuf 2 + c!
  0                fd-cmdbuf 3 + c!
  fd-cmdbuf 4 output-new-cmd
;

: fdc-specify ( -- )
  \ 1.44M 500kbps: SRT=4ms -> 0x0c, HUT=16ms -> 0x01, HLT=16ms -> 0x08, NDMA=1
  fd-cmd-specify fd-cmdbuf c!
  h# c1          fd-cmdbuf 1+ c!
  h# 11          fd-cmdbuf 2 + c!       \ (8 << 1) | 1
  fdc-in-sync? 0=
  fdc-spec1 fd-cmdbuf 1+ c@ <> or
  fdc-spec2 fd-cmdbuf 2 + c@ <> or if
    fd-cmdbuf 3 output-cmd if
      fd-cmdbuf 1+ c@ to fdc-spec1
      fd-cmdbuf 2 + c@ to fdc-spec2
    then
  then
;

: reset-fdc ( -- )
  false to fdc-in-sync?
  fdc-version fdc-82072a >= if
    fdc-dtr 3 and h# 80 or fd-dsr fdc-b!
  else
    fdc-dor dor-no-reset invert and fd-dor fdc-b!
    1 ms
    fdc-dor fd-dor fdc-b!
  then
  max-replies result-bytes drop
;

: set-drive ( drive -- )
  3 and
  1 over 4 + lshift                    \ spin-up selected motor
  or                                   \ select drive
  h# 0c swap set-dor drop
  d# 400 ms
;

: floppy-motor-off ( drive -- )
  3 and
  1 swap 4 + lshift invert h# ff and
  0 set-dor drop
;

: floppy-recalibrate ( -- )
  d# 10 0 do
    fd-cmd-recalibrate fd-cmdbuf c!
    fd-drive           fd-cmdbuf 1+ c!
    fd-cmdbuf 2 output-cmd if
      d# 320 ms
      fd-cmd-sensei output-byte if
        max-replies result-bytes 2 = if
          fd-reply c@ st0-intr and st0-intr-ok =
          fd-reply c@ st0-se and 0<> and
          fd-reply 1+ c@ 0= and if
            0 to fd-track
            unloop exit
          then
        then
      then
    then
  loop
  0 to fd-track
;

: floppy-seek ( track -- ok? )
  dup fd-track = if drop true exit then
  dup fd-track - abs 1+                ( track dist )
  fd-cmd-seek fd-cmdbuf c!
  fd-drive    fd-cmdbuf 1+ c!
  over        fd-cmdbuf 2 + c!
  fd-cmdbuf 3 output-cmd 0= if 2drop false exit then
  4 * ms
  fd-cmd-sensei output-byte 0= if drop false exit then
  max-replies result-bytes 2 <> if drop false exit then
  fd-reply c@ st0-intr and st0-intr-ok =
  fd-reply c@ st0-se and 0<> and
  fd-reply 1+ c@ 2 pick = and
  dup if swap to fd-track else nip then
;

: get-fdc-version ( -- ver )
  fd-cmd-dumpregs output-byte 0= if fdc-none exit then
  max-replies result-bytes             ( bytes )
  dup 0<= if drop fdc-none exit then
  dup 1 = fd-reply c@ h# 80 = and if drop fdc-8272a exit then
  d# 10 <> if fdc-unknown exit then
  fdc-configure 0= if fdc-82072 exit then
  fd-cmd-perpendicular output-byte drop
  need-more-output? if
    0 output-byte drop
  else
    fdc-82072a exit
  then
  fd-cmd-unlock output-byte drop
  max-replies result-bytes
  dup 1 = fd-reply c@ h# 80 = and if drop fdc-82077-orig exit then
  1 <> fd-reply c@ 0<> or if fdc-unknown exit then
  fd-cmd-partid output-byte drop
  max-replies result-bytes 1 <> if fdc-unknown exit then
  fd-reply c@ dup h# 80 = if drop fdc-82077 exit then
  5 rshift
  case
    0 of fdc-82078 endof
    1 of fdc-82078 endof
    2 of fdc-s82078b endof
    3 of fdc-87306 endof
    fdc-82078-unkn swap
  endcase
;

: floppy-reset ( -- )
  fd-drive floppy-motor-off
  reset-fdc
  disk-h1440-rate fdc-set-dtr
  collect-interrupt
  fdc-configure drop
  fdc-specify
  fd-drive set-drive
  floppy-recalibrate
  true to fdc-in-sync?
;

\ -------------------------------------------------------------------------
\ Sector read (non-DMA FIFO transfer)
\ -------------------------------------------------------------------------

: fd-read-ok? ( head -- ok? )
  7 result-bytes 7 <> if drop false exit then
  fd-reply c@ st0-intr and
  dup st0-intr-ok = if
    drop true
  else
    st0-intr-error =
    fd-reply 1+ c@ st1-or = and
    fd-reply 2 + c@ 0= and
  then
  fd-reply c@ st0-ha and 2 rshift rot = and
  fd-reply c@ st0-ds and fd-drive = and
;

0 instance value rs-dest
0 instance value rs-boff
0 instance value rs-len
0 instance value rs-end
0 instance value rs-max
0 instance value rs-got
0 instance value rs-sec
0 instance value rs-head
0 instance value rs-trk

: floppy-read-sectors ( dest byte-off len sector head track -- actual | -1 )
  to rs-trk
  to rs-head
  to rs-sec
  to rs-len
  to rs-boff
  to rs-dest
  rs-boff rs-len + to rs-end
  disk-h1440-sect rs-sec - 1+ fd-blk-size * to rs-max
  rs-boff rs-max >= if
    0 exit
  then

  fd-cmd-read h# 40 or         fd-cmdbuf c!    \ MFM | SK | READ
  rs-head 2 lshift fd-drive or fd-cmdbuf 1+ c!
  rs-trk                       fd-cmdbuf 2 + c!
  rs-head                      fd-cmdbuf 3 + c!
  rs-sec                       fd-cmdbuf 4 + c!
  2                            fd-cmdbuf 5 + c!  \ N=2 -> 512 bytes
  disk-h1440-sect              fd-cmdbuf 6 + c!
  disk-h1440-gap               fd-cmdbuf 7 + c!
  h# ff                        fd-cmdbuf 8 + c!

  fd-cmdbuf 9 output-cmd 0= if
    -1 exit
  then

  \ Wait for execution phase: STATUS_READY | STATUS_NON_DMA
  h# 10000 0 do
    fd-status fdc-b@ status-ready status-non-dma or and
    status-ready status-non-dma or = if leave then
  loop

  0 to rs-got
  rs-max 0 ?do
    wait-til-ready dup 0< if drop leave then
    status-ready status-dir or status-non-dma or and
    status-ready status-dir or status-non-dma or <> if leave then
    fd-data fdc-b@
    i rs-boff >= i rs-end < and if
      rs-dest i rs-boff - + c!
    else
      drop
    then
    i 1+ to rs-got
  loop

  \ Drain any remaining FIFO bytes before result phase
  h# 10000 0 do
    fd-status fdc-b@ status-non-dma and 0= if leave then
    fd-data fdc-b@ drop
  loop

  rs-head fd-read-ok?
  rs-got rs-max = and if
    rs-max rs-boff - rs-len min
  else
    -1
  then
;

0 instance value fr-dest
0 instance value fr-off
0 instance value fr-rem
0 instance value fr-done

: floppy-read-once ( dest offset len -- actual | -1 )
  swap fd-blk-size /mod                ( dest len byte-off sector-off )
  disk-h1440-sect /mod                 ( dest len byte-off s0 div )
  swap 1+                              ( dest len byte-off div sector )
  swap disk-h1440-head /mod            ( dest len byte-off sector head div2 )
  disk-h1440-track mod                 ( dest len byte-off sector head track )
  dup floppy-seek 0= if
    3drop 3drop -1 exit
  then
  >r >r >r                             ( dest len byte-off  R: track head sector )
  swap r> r> r>                        ( dest byte-off len sector head track )
  floppy-read-sectors
  dup 0< if floppy-reset then
;

: floppy-read ( dest offset len -- actual | -1 )
  to fr-rem
  to fr-off
  to fr-dest
  0 to fr-done
  begin fr-done fr-rem < while
    -1
    3 0 do
      drop
      fr-dest fr-done + fr-off fr-rem fr-done - floppy-read-once
      dup 0> if leave then
    loop
    dup 0<= if
      drop
      fr-done ?dup 0= if -1 then exit
    then
    dup fr-off + to fr-off
    fr-done + to fr-done
  repeat
  fr-done
;

\ -------------------------------------------------------------------------
\ Configuration (SPARC32 obio MMIO vs SPARC64/x86/amd64 PIO)
\ -------------------------------------------------------------------------

: floppy-configure ( -- )
  " reg-shift" prop-int? if to fdc-shift else 0 to fdc-shift then
  " unit" prop-int? if 3 and to fd-drive else 0 to fd-drive then

  " mmio?" prop-int? if
    0<> to fdc-mmio?
  else
    " address" prop-int? if
      h# 10000 u>= to fdc-mmio?
    else
      false to fdc-mmio?
    then
  then

  " address" prop-int? if
    to fdc-base
  else
    " io-base" prop-int? if
      to fdc-base
    else
      fdc-mmio? if
        my-self if
          my-address my-space 8 " map-in" $call-parent
        else
          def-fd-iobase
        then
      else
        my-self if
          my-address ?dup 0= if def-fd-iobase then
        else
          def-fd-iobase
        then
      then
      to fdc-base
    then
  then
;

: floppy-hw-init ( -- ok? )
  fdc-init? if true exit then
  false to fdc-in-sync?
  -1 to fdc-spec1
  -1 to fdc-spec2
  -1 to fdc-dtr
  dor-no-reset to fdc-dor
  fdc-unknown to fdc-version

  reset-fdc
  get-fdc-version dup to fdc-version
  fdc-none = if false exit then
  floppy-reset
  true to fdc-init?
  true
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 block device methods
\ -------------------------------------------------------------------------

external

: block-size ( -- n )
  fd-blk-size
;

: #blocks ( -- u )
  disk-h1440-size
;

: max-transfer ( -- n )
  fd-max-xfer
;

0 instance value rb-cnt

: read-blocks ( addr blk# #blks -- #actual )
  dup 0<= if 3drop 0 exit then
  floppy-hw-init 0= if 3drop 0 exit then
  fd-blk-size * swap fd-blk-size * swap ( addr byte-off byte-len )
  floppy-read
  dup 0< if drop 0 else fd-blk-size / then
;

: open ( -- flag )
  floppy-configure
  floppy-hw-init 0= if false exit then
  0 0 " deblocker" $open-package dup 0= if
    drop false exit
  then
  to deblk-ih

  " disk-label" find-package if
    my-args rot interpose
  then
  true
;

: close ( -- )
  deblk-ih ?dup if
    close-package
    0 to deblk-ih
  then
;

: read ( addr len -- actual )
  deblk-ih ?dup if
    " read" rot $call-method
  else
    2drop -1
  then
;

: seek ( pos.lo pos.hi -- status )
  deblk-ih ?dup if
    " seek" rot $call-method
  else
    2drop -1
  then
;

: tell ( -- pos.lo pos.hi )
  deblk-ih ?dup if
    " tell" rot $call-method
  else
    0 0
  then
;

: load ( addr -- size )
  (load-dev)-xt ?dup if
    my-self swap execute
  else
    drop 0
  then
;

\ The drives of Suns have a motor for it, which is not the one of a fourth drive
: eject ( -- )
  floppy-configure
  fdc-mmio? if
    fd-drive set-drive
    fdc-dor h# 80 or fd-dor fdc-b!
    1 ms
    fdc-dor fd-dor fdc-b!
  then
  fd-drive floppy-motor-off
  false to fdc-in-sync?
;

: selftest ( -- fail-code )
  floppy-configure
  false to fdc-init?
  floppy-hw-init 0= if 1 exit then
  fd-status fdc-b@ status-ready and 0= if 2 exit then
  0
;

: quiesce ( -- )
  fdc-init? if
    fd-drive floppy-motor-off
  then
;

headerless

\ -------------------------------------------------------------------------
\ Device node initialization
\ -------------------------------------------------------------------------

: floppy-driver-init ( -- )
  " name" has-prop? 0= if
    " floppy" device-name
  then
  " device_type" has-prop? 0= if
    " block" device-type
  then
  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then
  floppy-configure
;

floppy-driver-init

end0
