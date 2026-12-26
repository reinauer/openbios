\ tag: Serial ATA disk and CD-ROM driver
\
\ FCode driver for ATA and ATAPI devices on a Serial ATA controller. The
\ parent node transports the commands, with the methods port-signature,
\ ata-command and atapi-command.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

h# c8 constant ata-read
h# ca constant ata-write
h# 25 constant ata-read-ext
h# 35 constant ata-write-ext
h# e7 constant ata-flush
h# ea constant ata-flush-ext
h# ec constant ata-identify

h# 00 constant scsi-test-unit-ready
h# 03 constant scsi-request-sense
h# 1b constant scsi-start-stop
h# 25 constant scsi-read-capacity
h# 28 constant scsi-read-10

h# eb14 constant atapi-signature       \ upper half
h# 0000 constant ata-signature

d# 20000 constant media-timeout

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" find-dev"         (find-xt) value find-dev-xt
" active-package"   (find-xt) value active-pkg-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" (load-dev)"       (find-xt) value (load-dev)-xt

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-l@ ( addr -- u32 )
  dup buf-le-w@ swap 2 + buf-le-w@ wljoin
;

: buf-be-l@ ( addr -- u32 )
  0 swap 4 bounds do 8 lshift i c@ or loop
;

: buf-be-l! ( u32 addr -- )
  3 + 4 0 do
    over h# ff and over i - c!
    swap 8 rshift swap
  loop
  2drop
;

\ -------------------------------------------------------------------------
\ Device state
\ -------------------------------------------------------------------------

0 value port
false value atapi?
false value lba48?
d# 512 value /block
0 value blocks                         \ all ones if it does not fit in a cell
h# 100000 value /transfer
false value dirty?

d# 512 constant /buf
/buf alloc-mem value buf
create cdb d# 12 allot

0 instance value deblk-ih

: ata ( addr len write? lba count command -- error? )
  port " ata-command" $call-parent
;

: packet ( addr len -- error? )
  cdb port " atapi-command" $call-parent
;

: new-cdb ( command -- )
  cdb d# 12 0 fill
  cdb c!
;

\ -------------------------------------------------------------------------
\ ATA disks
\ -------------------------------------------------------------------------

: id-w@ ( word -- u16 )  2* buf + buf-le-w@ ;
: id-l@ ( word -- u32 )  2* buf + buf-le-l@ ;

: identify ( -- ok? )
  buf /buf false 0 0 ata-identify ata if false exit then

  d# 83 id-w@ h# c400 and h# 4400 = to lba48?
  lba48? if
    d# 100 id-l@
    d# 102 id-l@ d# 16 lshift d# 16 lshift ( lo hi )
    d# 102 id-l@ over 0= and if 2drop -1 else or then
  else
    d# 60 id-l@
    h# 10000 to /transfer
  then
  to blocks

  \ Sectors can be longer than 512 bytes
  d# 106 id-w@ h# d000 and h# 5000 = if
    d# 117 id-l@ 2* to /block
  then
  true
;

: flush ( -- )
  dirty? if
    0 0 false 0 0 lba48? if ata-flush-ext else ata-flush then ata drop
    false to dirty?
  then
;

\ -------------------------------------------------------------------------
\ ATAPI CD-ROM drives
\ -------------------------------------------------------------------------

: sense ( -- key asc )
  scsi-request-sense new-cdb
  d# 18 cdb 4 + c!
  buf d# 18 0 fill
  buf d# 18 packet if 0 0 exit then
  buf 2 + c@ h# f and buf d# 12 + c@
;

\ Drives report a changed medium once, and need time to spin up
: wait-media ( -- ok? )
  get-msecs media-timeout +
  begin
    scsi-test-unit-ready new-cdb
    0 0 packet 0= if drop true exit then
    sense                              ( deadline key asc )
    h# 3a = if 2drop false exit then   \ no medium
    2 = if d# 100 ms then              \ not ready
    get-msecs over - 0>
  until
  drop false
;

: read-capacity ( -- ok? )
  wait-media 0= if false exit then
  scsi-read-capacity new-cdb
  buf 8 packet if false exit then
  buf buf-be-l@ 1+ to blocks
  buf 4 + buf-be-l@ dup 0= if drop d# 2048 then to /block
  true
;

\ -------------------------------------------------------------------------
\ Transfers
\ -------------------------------------------------------------------------

0 value rw-write?
0 value rw-addr
0 value rw-block
0 value rw-left

: atapi-read ( addr block count -- error? )
  scsi-read-10 new-cdb
  dup 8 rshift cdb 7 + c!
  dup cdb 8 + c!
  swap cdb 2 + buf-be-l!
  /block * packet
;

: transfer ( addr block count -- error? )
  atapi? if atapi-read exit then
  >r >r                                ( addr  R: count block )
  r> r@ /block * swap                  ( addr len block  R: count )
  rw-write? swap r>                    ( addr len write? block count )
  rw-write? if
    lba48? if ata-write-ext else ata-write then
  else
    lba48? if ata-read-ext else ata-read then
  then
  ata
;

: rw-blocks ( addr block count write? -- actual )
  to rw-write?
  over blocks u< 0= if 3drop 0 exit then
  blocks 2 pick - over u< if drop blocks over - then
  dup to rw-left
  swap to rw-block swap to rw-addr     ( count )
  begin rw-left while
    rw-left /transfer /block / min
    rw-addr rw-block 2 pick transfer if
      drop rw-left - exit
    then
    rw-left over - to rw-left
    rw-block over + to rw-block
    /block * rw-addr + to rw-addr
  repeat
;

external

: block-size ( -- n )
  /block
;

: #blocks ( -- u )
  blocks
;

: max-transfer ( -- n )
  /transfer
;

: read-blocks ( addr block# #blocks -- #read )
  false rw-blocks
;

: write-blocks ( addr block# #blocks -- #written )
  atapi? if 3drop 0 exit then
  true to dirty?
  true rw-blocks
;

: open ( -- ok? )
  atapi? if
    read-capacity 0= if false exit then
  then
  0 0 " deblocker" $open-package dup 0= if exit then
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
  flush
;

: read ( addr len -- actual )
  " read" deblk-ih $call-method
;

: write ( addr len -- actual )
  " write" deblk-ih $call-method
;

: seek ( pos.lo pos.hi -- status )
  " seek" deblk-ih $call-method
;

: tell ( -- pos.lo pos.hi )
  " tell" deblk-ih $call-method
;

: load ( addr -- size )
  (load-dev)-xt ?dup if my-self swap execute else drop 0 then
;

: eject ( -- )
  atapi? if
    scsi-start-stop new-cdb
    2 cdb 4 + c!
    0 0 packet drop
  then
;

: selftest ( -- error? )
  atapi? if read-capacity else identify then 0=
;

headerless

\ -------------------------------------------------------------------------
\ Device node
\ -------------------------------------------------------------------------

0 value aliases-ph

: alias? ( name len -- flag )
  aliases-ph get-package-property if false else 2drop true then
;

: add-alias ( path len name len -- )
  2dup alias? if 2drop 2drop exit then
  2swap encode-string 2swap aliases-ph (property)-xt execute
;

create name-buf d# 8 allot

: sata-name ( n -- str len )
  " sata" name-buf swap move
  base @ >r decimal
  <# u#s u#>
  r> base !
  4 min dup >r name-buf 4 + swap move
  name-buf r> 4 +
;

: add-aliases ( -- )
  find-dev-xt 0= get-pkg-path-xt 0= or (property)-xt 0= or if exit then
  " /aliases" find-dev-xt execute 0= if exit then
  to aliases-ph
  0 begin dup sata-name alias? while 1+ repeat
  cur-phandle get-pkg-path-xt execute  ( n path len )
  2dup 4 roll sata-name add-alias
  atapi? if
    2dup " cd" add-alias " cdrom" add-alias
  else
    2dup " hd" add-alias " disk" add-alias
  then
;

: sata-disk-init ( -- )
  " reg" cur-phandle get-package-property if exit then
  decode-int to port 2drop
  port " port-signature" $call-parent d# 16 rshift
  dup atapi-signature = to atapi?
  atapi? if
    drop
    d# 2048 to /block
    h# 20000 to /transfer
    " cdrom" device-name
  else
    " disk" device-name
    ata-signature <> if exit then
    identify 0= if exit then
  then
  " block" device-type
  add-aliases
;

sata-disk-init

end0
