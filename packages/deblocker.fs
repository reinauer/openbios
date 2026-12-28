\ tag: deblocker support package (IEEE 1275-1994 3.8.2)
\
\ The deblocker package makes it easy to implement byte-oriented device
\ methods, using the block-oriented or record-oriented methods defined by
\ devices such as disks or tapes. It provides a layer of buffering between
\ the high-level byte-oriented interface and the low-level block-oriented
\ interface. deblocker uses the max-transfer, block-size, read-blocks and
\ write-blocks methods of its parent.
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS implementation:
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" deblocker" device-name

\ Per-instance state (isolated per open via IEEE 1275 instance data)
0 instance value mark-lo
0 instance value mark-hi
0 instance value read-xt
0 instance value write-xt
0 instance value blksize
0 instance value max-xfer
0 instance value max-blks
0 instance value blk-buf
0 instance value dma-buf?       \ blk-buf comes from the dma-alloc of the parent

\ Scratch instance state for an active read/write transfer
0 instance value cur-addr
0 instance value cur-rem
0 instance value cur-actual
0 instance value cur-err?
0 instance value cur-xt
0 instance value cur-write?

: parent-method ( str len -- xt | 0 )
  my-parent ?dup 0= if 2drop 0 exit then
  ihandle>phandle find-method 0= if
    0
  then
;

: call-io ( addr blk# #blks xt -- #actual )
  my-parent call-package
;

: mark>blk&off ( -- off blk# )
  mark-lo mark-hi blksize um/mod
;

: advance-mark ( n -- )
  mark-lo mark-hi rot 0 d+ to mark-hi to mark-lo
;

\ Transfer `len` bytes within the single block at `mark`, starting at byte
\ offset `off` inside that block. Returns true if the partial transfer
\ completed, false on short transfer or I/O error.
: do-partial ( off len -- ok? )
  mark>blk&off nip                     ( off len blk# )
  cur-write? if
    \ Read-modify-write: load existing block before patching bytes
    blk-buf over 1 read-xt call-io     ( off len blk# #read )
    dup 0< if
      2drop 2drop true to cur-err? false exit
    then
    1 <> if
      2drop drop false exit
    then
    >r                                 ( off len  R: blk# )
    cur-addr blk-buf 3 pick + 2 pick move
    r>                                 ( off len blk# )
  then

  blk-buf swap 1 cur-xt call-io        ( off len #done )
  dup 0< if
    2drop drop true to cur-err? false exit
  then
  1 <> if
    2drop false exit
  then

  cur-write? 0= if
    blk-buf rot + cur-addr 2 pick move ( len )
  else
    nip                                ( len )
  then

  dup cur-addr + to cur-addr
  cur-rem over - to cur-rem
  dup cur-actual + to cur-actual
  advance-mark
  true
;

\ Transfer aligned full blocks directly between caller buffer and parent,
\ clamping each call to max-blks (IEEE 1275-1994 3.8.2.2 max-transfer).
: do-full-blocks ( -- ok? )
  begin
    cur-rem blksize >=
  while
    cur-rem blksize / max-blks min     ( nblks )
    mark>blk&off nip                   ( nblks blk# )
    cur-addr swap 2 pick               ( nblks cur-addr blk# nblks )
    cur-xt call-io                     ( nblks #done )
    dup 0< if
      2drop true to cur-err? false exit
    then
    over min                           ( nblks #done' )
    dup blksize *                      ( nblks #done' bytes )
    dup cur-addr + to cur-addr
    cur-rem over - to cur-rem
    dup cur-actual + to cur-actual
    advance-mark                       ( nblks #done' )
    <> if
      false exit
    then
  repeat
  true
;

: rw-result ( -- actual )
  cur-actual 0= cur-err? and if -1 else cur-actual then
;

: do-rw ( addr len xt write? -- actual )
  to cur-write?
  dup 0= if 2drop drop -1 exit then
  to cur-xt
  dup 0<= if 2drop 0 exit then
  to cur-rem
  to cur-addr
  0 to cur-actual
  false to cur-err?

  \ 1. Unaligned leading partial block
  mark>blk&off drop                    ( off )
  dup 0<> if
    blksize over - cur-rem min         ( off chunk )
    do-partial 0= if
      rw-result exit
    then
  else
    drop
  then

  \ 2. Aligned full blocks
  cur-rem blksize >= if
    do-full-blocks 0= if
      rw-result exit
    then
  then

  \ 3. Trailing partial block
  cur-rem 0> if
    0 cur-rem do-partial drop
  then

  rw-result
;

external

\ open ( -- flag )
\ Prepares the package for subsequent use, allocating the buffers used
\ by the deblocking process based upon the values returned by the parent
\ instance's max-transfer and block-size methods. Returns -1 if the
\ operation succeeds, 0 otherwise.
: open ( -- flag )
  my-parent 0= if false exit then
  " read-blocks" parent-method dup 0= if
    drop false exit
  then
  to read-xt

  " write-blocks" parent-method to write-xt

  " block-size" parent-method ?dup if
    my-parent call-package
  else
    h# 200
  then
  dup 0<= if drop h# 200 then
  to blksize

  " max-transfer" parent-method ?dup if
    my-parent call-package
  else
    blksize
  then
  dup blksize < if drop blksize then
  to max-xfer

  max-xfer blksize / 1 max to max-blks

  \ Parents that use DMA provide the memory for it. Some only pass the call on,
  \ and it fails if no device below them has the method: use normal memory then.
  false to dma-buf?
  " dma-alloc" parent-method ?dup if   ( xt )
    blksize swap my-parent ['] call-package catch if
      3drop
    else
      to blk-buf true to dma-buf?
    then
  then
  dma-buf? 0= if blksize alloc-mem to blk-buf then
  blk-buf 0= if
    false exit
  then

  0 to mark-lo
  0 to mark-hi
  true
;

\ close ( -- )
\ Frees all resources that were allocated by open.
: close ( -- )
  blk-buf ?dup if
    blksize " dma-free" parent-method
    dma-buf? over and if my-parent call-package else drop free-mem then
    0 to blk-buf
  then
;

\ seek ( pos.lo pos.hi -- status )
\ Sets the device position at which the next read or write will take
\ place. The position is specified by the 64-bit number pos.lo pos.hi.
\ Returns 0 if the operation succeeds, or -1 if it fails (including
\ -1 -1 which means seek to EOF in OpenBIOS).
: seek ( pos.lo pos.hi -- status )
  2dup -1 = swap -1 = and if
    2drop -1 exit
  then
  to mark-hi
  to mark-lo
  0
;

\ tell ( -- pos.lo pos.hi )
\ Returns the current 64-bit byte position (OpenBIOS extension used by
\ is-deblocker and disk-label).
: tell ( -- pos.lo pos.hi )
  mark-lo mark-hi
;

\ read ( addr len -- actual )
\ Reads at most len bytes from the device into the memory buffer
\ beginning at addr. Returns actual, the number of bytes actually
\ read, or -1 if the read operation failed before transferring any bytes.
\ Uses the parent's read-blocks method as necessary to satisfy the request.
: read ( addr len -- actual )
  read-xt false do-rw
;

\ write ( addr len -- actual )
\ Writes at most len bytes from the memory buffer beginning at addr to
\ the device. Returns actual, the number of bytes actually written, or -1
\ if the write operation failed before transferring any bytes. Uses the
\ parent's read-blocks and write-blocks methods as necessary.
: write ( addr len -- actual )
  write-xt true do-rw
;

end0
