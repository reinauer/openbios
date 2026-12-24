\ tag: USB Mass Storage Bulk-Only Transport (BOT 1.0) + SCSI block driver
\
\ Shared clean-room FCode driver for USB Mass Storage devices (class 0x08,
\ subclass 0x06 SCSI transparent, protocol 0x50 Bulk-Only Transport).
\ Implements CBW/CSW Bulk-Only Transport with endpoint-halt and BOT reset
\ recovery, SCSI INQUIRY / TEST UNIT READY / REQUEST SENSE / READ CAPACITY /
\ READ(10), IEEE 1275 block device methods, /aliases registration, and
\ deblocker + disk-label interposition.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ USB Mass Storage BOT 1.0 & SCSI Transparent constants
\ -------------------------------------------------------------------------

h# 01 constant usb-req-clear-feature
h# 06 constant usb-req-get-descriptor
h# ff constant msc-req-bot-reset

h# 02 constant usb-desc-config

\ CBW / CSW signatures and sizes
h# 43425355 constant bot-cbw-sig        \ 'USBC' (LE on wire)
h# 53425355 constant bot-csw-sig        \ 'USBS' (LE on wire)
d# 31       constant bot-cbw-len
d# 13       constant bot-csw-len
h# 80       constant bot-flag-in
h# 00       constant bot-flag-out

0 constant bot-stat-ok
1 constant bot-stat-fail
2 constant bot-stat-phase

\ SCSI opcodes
h# 00 constant scsi-tur
h# 03 constant scsi-req-sense
h# 12 constant scsi-inquiry
h# 25 constant scsi-read-capacity
h# 28 constant scsi-read-10
h# 2a constant scsi-write-10

d# 512   constant def-msc-blksize
h# 10000 constant msc-max-xfer          \ 64 KiB max-transfer
d# 1024  constant msc-bulk-chunk        \ max bytes per HC bulk-transfer call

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
" (load-dev)"       (find-xt) value (load-dev)-xt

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

: buf-le-l! ( u32 addr -- )
  swap lbsplit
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
\ Property & parent-call helpers
\ -------------------------------------------------------------------------

0 value node-phandle

: cur-phandle ( -- ph | 0 )
  node-phandle ?dup if exit then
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

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

\ -------------------------------------------------------------------------
\ Per-instance USB Mass Storage state
\ -------------------------------------------------------------------------

0     instance value msc-addr
0     instance value msc-speed
8     instance value msc-mps0
0     instance value msc-intf
0     instance value msc-in-ep
d# 64 instance value msc-in-mps
0     instance value msc-out-ep
d# 64 instance value msc-out-mps
0     instance value msc-hub-addr
0     instance value msc-hub-port

variable msc-in-toggle
variable msc-out-toggle
1 instance value msc-tag

def-msc-blksize instance value msc-blk-size
0     instance value msc-nblks
false instance value msc-ready?
0     instance value deblk-ih

d# 32 instance buffer: msc-cbw
d# 16 instance buffer: msc-csw
d# 36 instance buffer: msc-scratch

\ -------------------------------------------------------------------------
\ USB control, bulk, and BOT recovery helpers
\ -------------------------------------------------------------------------

0 instance value ct-req
0 instance value ct-dir
0 instance value ct-dbuf
0 instance value ct-dlen
0 instance value ct-xt

: msc-ctrl-req ( dir bmreq breq wval widx databuf datalen -- ok? )
  " control-transfer" parent-method? 0= if
    3drop 3drop drop false exit
  then
  to ct-xt
  to ct-dlen to ct-dbuf
  8 alloc-mem to ct-req
  ct-req 8 0 fill
  ct-req 4 + buf-le-w!                 \ wIndex
  ct-req 2+ buf-le-w!                  \ wValue
  ct-req 1+ c!                         \ bRequest
  ct-req c!                            \ bmRequestType
  to ct-dir
  ct-dlen ct-req 6 + buf-le-w!         \ wLength
  msc-addr msc-speed msc-mps0 ct-dir
  ct-req 8 ct-dbuf ct-dlen
  ct-xt my-parent call-package 0=
  ct-req 8 free-mem
;

: msc-clear-halt ( ep dir-in? -- )
  if h# 80 or msc-in-toggle else msc-out-toggle then
  0 swap !
  0 h# 02 usb-req-clear-feature 0 rot 0 0 msc-ctrl-req drop
;

: msc-bot-reset ( -- )
  0 h# 21 msc-req-bot-reset 0 msc-intf 0 0 msc-ctrl-req drop
  msc-in-ep  true  msc-clear-halt
  msc-out-ep false msc-clear-halt
  d# 10 ms
;

0 instance value bx-buf
0 instance value bx-rem
0 instance value bx-ep
0 instance value bx-mps
0 instance value bx-dir
0 instance value bx-tog
0 instance value bx-xt
0 instance value bx-chunk

: msc-bulk-xfer ( ep mps dir-in? tog-adr buf len -- fail? )
  dup 0<= if 3drop 3drop 0 exit then
  " bulk-transfer" parent-method? 0= if
    3drop 3drop 1 exit
  then
  to bx-xt
  to bx-rem to bx-buf to bx-tog to bx-dir to bx-mps to bx-ep

  begin bx-rem 0> while
    bx-rem msc-bulk-chunk min to bx-chunk
    msc-addr bx-ep msc-speed bx-mps bx-dir bx-tog bx-buf bx-chunk 0
    bx-xt my-parent call-package if
      1 exit
    then
    bx-chunk bx-buf + to bx-buf
    bx-rem bx-chunk - to bx-rem
  repeat
  0
;

\ -------------------------------------------------------------------------
\ Fallback endpoint discovery from USB Configuration Descriptor
\ -------------------------------------------------------------------------

0 instance value pd-ptr
0 instance value pd-end
0 instance value pd-buf
0 instance value pd-len

: msc-discover-endpoints ( -- )
  msc-in-ep 0<> msc-out-ep 0<> and if exit then
  msc-addr 0= if exit then
  my-self 0= if exit then
  my-parent 0= if exit then

  9 alloc-mem to pd-buf
  pd-buf 9 0 fill
  1 h# 80 usb-req-get-descriptor usb-desc-config 8 lshift 0 pd-buf 9
  msc-ctrl-req 0= if
    pd-buf 9 free-mem exit
  then
  pd-buf 2+ buf-le-w@ d# 512 min to pd-len
  pd-buf 9 free-mem
  pd-len 9 < if exit then

  pd-len alloc-mem to pd-buf
  pd-buf pd-len 0 fill
  1 h# 80 usb-req-get-descriptor usb-desc-config 8 lshift 0 pd-buf pd-len
  msc-ctrl-req 0= if
    pd-buf pd-len free-mem exit
  then

  pd-buf pd-len + to pd-end
  pd-buf dup c@ + to pd-ptr
  begin pd-ptr pd-end u< while
    pd-ptr c@ dup 2 < if
      drop pd-end to pd-ptr
    else
      pd-ptr 1+ c@ case
        4 of
          pd-ptr 5 + c@ h# 08 = if
            pd-ptr 2+ c@ to msc-intf
          then
        endof
        5 of
          pd-ptr 3 + c@ h# 03 and 2 = if \ Bulk endpoint
            pd-ptr 2+ c@ dup h# 80 and if
              h# 0f and to msc-in-ep
              pd-ptr 4 + buf-le-w@ h# 07ff and to msc-in-mps
            else
              h# 0f and to msc-out-ep
              pd-ptr 4 + buf-le-w@ h# 07ff and to msc-out-mps
            then
          then
        endof
      endcase
      pd-ptr + to pd-ptr
    then
  repeat
  pd-buf pd-len free-mem
;

: msc-configure ( -- )
  " assigned-address" prop-int? if
    to msc-addr
  else
    " usb-addr" prop-int? if to msc-addr else 0 to msc-addr then
  then
  " usb-speed" prop-int? if to msc-speed else 0 to msc-speed then
  " max-packet-size" prop-int? if
    to msc-mps0
  else
    " usb-mps" prop-int? if
      to msc-mps0
    else
      msc-speed 2 = if d# 64 else 8 then to msc-mps0
    then
  then
  " usb-intf"     prop-int? if to msc-intf     else 0     to msc-intf     then
  " bulk-in-ep"   prop-int? if to msc-in-ep    else 0     to msc-in-ep    then
  " bulk-in-mps"  prop-int? if to msc-in-mps   else d# 64 to msc-in-mps   then
  " bulk-out-ep"  prop-int? if to msc-out-ep   else 0     to msc-out-ep   then
  " bulk-out-mps" prop-int? if to msc-out-mps  else d# 64 to msc-out-mps  then
  " hub-address"  prop-int? if to msc-hub-addr else 0     to msc-hub-addr then
  " hub-port"     prop-int? if to msc-hub-port else 0     to msc-hub-port then
  msc-discover-endpoints
;

\ -------------------------------------------------------------------------
\ Bulk-Only Transport (BOT) command execution
\ -------------------------------------------------------------------------

0 instance value bt-cdb
0 instance value bt-clen
0 instance value bt-dbuf
0 instance value bt-dlen
0 instance value bt-dir-in?

: msc-read-csw ( -- status )
  msc-csw bot-csw-len 0 fill
  msc-in-ep msc-in-mps 1 msc-in-toggle msc-csw bot-csw-len msc-bulk-xfer if
    msc-in-ep true msc-clear-halt
    msc-in-ep msc-in-mps 1 msc-in-toggle msc-csw bot-csw-len msc-bulk-xfer if
      msc-bot-reset -1 exit
    then
  then

  msc-csw buf-le-l@ bot-csw-sig <>
  msc-csw 4 + buf-le-l@ msc-tag <> or if
    msc-bot-reset -1 exit
  then

  msc-csw d# 12 + c@
  dup bot-stat-phase = if
    drop msc-bot-reset -1 exit
  then
;

\ Execute SCSI CDB over BOT 1.0. Returns bCSWStatus (0=ok, 1=fail, -1=transport err).
: msc-bot-cmd ( cdb cdb-len data-buf data-len dir-in? -- status )
  to bt-dir-in?
  to bt-dlen
  to bt-dbuf
  h# 0f and dup 1 < if drop 1 then to bt-clen
  to bt-cdb

  msc-in-ep 0= msc-out-ep 0= or if -1 exit then

  msc-tag 1+ to msc-tag
  msc-cbw bot-cbw-len 0 fill
  bot-cbw-sig msc-cbw buf-le-l!
  msc-tag     msc-cbw 4 + buf-le-l!
  bt-dlen     msc-cbw 8 + buf-le-l!
  bt-dir-in? if bot-flag-in else bot-flag-out then msc-cbw d# 12 + c!
  0           msc-cbw d# 13 + c!
  bt-clen     msc-cbw d# 14 + c!
  bt-cdb      msc-cbw d# 15 + bt-clen move

  \ 1. Command phase (CBW)
  msc-out-ep msc-out-mps 0 msc-out-toggle msc-cbw bot-cbw-len msc-bulk-xfer if
    msc-bot-reset -1 exit
  then

  \ 2. Optional Data phase
  bt-dlen 0> if
    bt-dir-in? if
      msc-in-ep msc-in-mps 1 msc-in-toggle bt-dbuf bt-dlen msc-bulk-xfer if
        msc-in-ep true msc-clear-halt
      then
    else
      msc-out-ep msc-out-mps 0 msc-out-toggle bt-dbuf bt-dlen msc-bulk-xfer if
        msc-out-ep false msc-clear-halt
      then
    then
  then

  \ 3. Status phase (CSW)
  msc-read-csw
;

\ -------------------------------------------------------------------------
\ SCSI Transparent Command Set
\ -------------------------------------------------------------------------

d# 16 instance buffer: scsi-cdb

: scsi-do-inquiry ( -- ok? )
  scsi-cdb d# 16 0 fill
  scsi-inquiry scsi-cdb c!
  d# 36        scsi-cdb 4 + c!
  msc-scratch d# 36 0 fill
  scsi-cdb 6 msc-scratch d# 36 true msc-bot-cmd
  bot-stat-ok =
;

: scsi-do-request-sense ( -- sense-key asc ok? )
  scsi-cdb d# 16 0 fill
  scsi-req-sense scsi-cdb c!
  d# 18          scsi-cdb 4 + c!
  msc-scratch d# 18 0 fill
  scsi-cdb d# 6 msc-scratch d# 18 true msc-bot-cmd
  bot-stat-ok <> if 0 0 false exit then
  msc-scratch 2 + c@ h# 0f and
  msc-scratch d# 12 + c@
  true
;

: scsi-do-tur ( -- ok? )
  5 0 do
    scsi-cdb d# 16 0 fill
    scsi-tur scsi-cdb c!
    scsi-cdb 6 0 0 true msc-bot-cmd
    dup bot-stat-ok = if
      drop true unloop exit
    then
    bot-stat-fail = if
      scsi-do-request-sense if
        \ Sense 0x06 = Unit Attention (retry); 0x02 with ASC!=0x3a = becoming ready
        over 6 = if
          2drop
        else
          swap 2 = swap h# 3a <> and if
            d# 200 ms
          else
            false unloop exit
          then
        then
      else
        2drop
      then
    then
    d# 50 ms
  loop
  false
;

: scsi-do-read-capacity ( -- ok? )
  scsi-cdb d# 16 0 fill
  scsi-read-capacity scsi-cdb c!
  msc-scratch 8 0 fill
  scsi-cdb d# 10 msc-scratch 8 true msc-bot-cmd
  bot-stat-ok <> if false exit then

  msc-scratch buf-be-l@ 1+ to msc-nblks
  msc-scratch 4 + buf-be-l@ ?dup 0= if def-msc-blksize then to msc-blk-size
  true
;

false instance value rw-write?

: scsi-rw-10-chunk ( addr blk# #blks -- ok? )
  scsi-cdb d# 16 0 fill
  rw-write? if scsi-write-10 else scsi-read-10 then scsi-cdb c!
  over lbsplit
  scsi-cdb 2 + c!
  scsi-cdb 3 + c!
  scsi-cdb 4 + c!
  scsi-cdb 5 + c!
  dup wbsplit
  scsi-cdb 7 + c!
  scsi-cdb 8 + c!
  nip                                  ( addr #blks )
  msc-blk-size *                       ( addr bytes )
  scsi-cdb d# 10 2swap rw-write? 0= msc-bot-cmd
  bot-stat-ok =
;

: msc-init-device ( -- ok? )
  msc-ready? if true exit then
  msc-configure
  msc-addr 0= msc-in-ep 0= or msc-out-ep 0= or if
    false exit
  then
  0 msc-in-toggle !
  0 msc-out-toggle !
  scsi-do-inquiry 0= if false exit then
  scsi-do-tur 0= if false exit then
  scsi-do-read-capacity 0= if false exit then
  true to msc-ready?
  true
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 block device methods
\ -------------------------------------------------------------------------

external

: block-size ( -- n )
  msc-blk-size
;

: #blocks ( -- n )
  msc-init-device drop
  msc-nblks
;

: max-transfer ( -- n )
  msc-max-xfer
;

0 instance value rb-done

headerless

: rw-blocks ( addr blk# #blks -- #actual )
  dup 0<= if 3drop 0 exit then
  msc-init-device 0= if 3drop 0 exit then
  0 to rb-done
  begin dup 0> while
    dup max-transfer block-size / 1 max min  ( addr blk# rem chunk )
    3 pick 3 pick 2 pick                 ( addr blk# rem chunk addr blk# chunk )
    scsi-rw-10-chunk 0= if
      drop 3drop rb-done exit
    then
    dup rb-done + to rb-done
    dup >r
    -
    swap r@ + swap
    rot r> block-size * + -rot
  repeat
  3drop rb-done
;

external

: read-blocks ( addr blk# #blks -- #actual )
  false to rw-write? rw-blocks
;

: write-blocks ( addr blk# #blks -- #actual )
  true to rw-write? rw-blocks
;

: open ( -- flag )
  msc-init-device 0= if false exit then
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

: write ( addr len -- actual )
  deblk-ih ?dup if
    " write" rot $call-method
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

: load ( addr -- size )
  deblk-ih ?dup if
    ihandle>phandle " load" rot find-method if
      deblk-ih call-package exit
    then
  then
  (load-dev)-xt ?dup if
    my-self swap execute
  else
    drop 0
  then
;

overload
: dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if
    my-parent call-package
  else
    alloc-mem
  then
;

: dma-free ( virt size -- )
  " dma-free" parent-method? if
    my-parent call-package
  else
    free-mem
  then
;

headerless

\ -------------------------------------------------------------------------
\ Device node & /aliases initialization
\ -------------------------------------------------------------------------

0 value sa-ph
0 value sa-aph

: usbmsc-set-alias ( alias-str alias-len -- )
  cur-phandle ?dup 0= if 2drop exit then
  to sa-ph
  get-pkg-path-xt 0= find-dev-xt 0= or (property)-xt 0= or if
    2drop exit
  then
  " /aliases" find-dev-xt execute 0= if
    2drop exit
  then
  to sa-aph
  2dup sa-aph get-package-property if
    sa-ph get-pkg-path-xt execute
    encode-string 2swap
    sa-aph (property)-xt execute
  else
    2drop 2drop
  then
;

: usbmsc-init ( -- )
  active-pkg-xt ?dup if execute else 0 then
  dup 0= if drop my-self ?dup if ihandle>phandle else 0 then then
  to node-phandle
  " name" has-prop? 0= if " disk" device-name then
  " device_type" has-prop? 0= if " block" device-type then
  msc-configure
  " usb-disk" usbmsc-set-alias
  " udisk"    usbmsc-set-alias
;

usbmsc-init

end0
