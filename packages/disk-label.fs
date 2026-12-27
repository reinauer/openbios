\ tag: disk-label support package (IEEE 1275-1994 3.8.3 + Interposition RP)
\
\ Partition-map and whole-disk filesystem dispatch package.
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS implementation:
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" disk-label" device-name

\ Global handler lists (FIFO singly linked lists of 3-cell nodes:
\   [+0] next, [+1 cell] probe-xt, [+2 cells] phandle)
variable part-handlers
variable fs-handlers

\ Per-instance state (isolated per open via IEEE 1275 instance data)
0 instance value parent-seek-xt
0 instance value parent-tell-xt
0 instance value parent-read-xt
0 instance value parent-write-xt
0 instance value filesystem-ph

: parent-method ( str len -- xt | 0 )
  my-parent ?dup 0= if 2drop 0 exit then
  ihandle>phandle find-method 0= if
    0
  then
;

: $= ( a1 l1 a2 l2 -- equal? )
  rot over <> if
    2drop drop false exit
  then
  comp 0=
;

: add-handler ( handler-ph list-var -- )
  over " probe" rot find-method 0= if
    2drop ." disk-label: Missing probe method!" cr exit
  then
  \ ( handler-ph list-var probe-xt )
  3 cells alloc-mem >r
  0 r@ !
  r@ cell+ !
  begin dup @ while @ repeat
  r@ swap !
  r> 2 cells + !
;

\ On media without a partition table, partition 0 is the whole disk:
\ "0" and "0,<path>" mean the same as "" and ",<path>".
: disk-args ( -- str len )
  my-args
  dup 0= if exit then
  over c@ h# 30 <> if exit then
  dup 1 > if over 1+ c@ h# 2c <> if exit then then
  1- swap 1+ swap
;

external

: register-part-handler ( handler-ph -- )
  part-handlers add-handler
;

: register-fs-handler ( handler-ph -- )
  fs-handlers add-handler
;

: find-part-handler ( block0 -- phandle | 0 )
  >r 0 part-handlers @
  begin ?dup while                     ( res node  R: block0 )
    r@ over cell+ @ execute if
      2 cells + @ nip 0
    else
      @
    then
  repeat
  r> drop
;

: find-filesystem ( offs.lo offs.hi ih -- ph | 0 )
  >r 0 fs-handlers @                   ( offs.lo offs.hi res node  R: ih )
  begin ?dup while
    3 pick 3 pick r@                   ( offs.lo offs.hi res node offs.lo offs.hi ih )
    3 pick cell+ @ execute if          ( offs.lo offs.hi res node )
      2 cells + @ nip 0
    else
      @
    then
  repeat
  nip nip r> drop
;

: open ( -- flag )
  my-parent 0= if false exit then
  0 to filesystem-ph
  " seek" parent-method to parent-seek-xt
  " tell" parent-method to parent-tell-xt
  " read" parent-method to parent-read-xt
  " write" parent-method to parent-write-xt

  \ If no arguments were passed, access the raw parent device directly
  my-args nip 0= if
    true exit
  then

  parent-seek-xt 0= parent-read-xt 0= or if
    false exit
  then

  \ Read block 0 from parent device
  0 0 parent-seek-xt my-parent call-package drop

  h# 200 alloc-mem dup 0= if
    exit
  then                                 ( block0 )
  dup h# 200 parent-read-xt my-parent call-package
  h# 200 <> if
    h# 200 free-mem false exit
  then

  dup find-part-handler                ( block0 ph | 0 )
  swap h# 200 free-mem                 ( ph | 0 )
  ?dup if
    \ Interpose matching partition handler with our arguments
    my-args rot interpose
    true exit
  then

  \ No partition table found: partition 0 without a path is the raw disk
  disk-args nip 0= if
    0 0 parent-seek-xt my-parent call-package drop
    true exit
  then

  \ Probe whole disk for a filesystem
  0 0 my-self find-filesystem          ( ph | 0 )
  ?dup if
    dup to filesystem-ph
    \ Strip optional leading ',' (e.g. from "dir cd:,\"); interpose only if a path remains
    disk-args dup 0> if
      over c@ h# 2c = if 1- swap 1+ swap then
    then
    dup 0> if
      rot interpose
    else
      2drop drop
    then
    true exit
  then

  \ Allow raw "%BOOT" bootcode payload on unpartitioned media
  my-args " %BOOT" $=
;

: close ( -- )
;

: read ( addr len -- actual )
  parent-read-xt ?dup if
    my-parent call-package
  else
    2drop -1
  then
;

: write ( addr len -- actual )
  parent-write-xt ?dup if
    my-parent call-package
  else
    2drop -1
  then
;

: seek ( pos.lo pos.hi -- status )
  parent-seek-xt ?dup if
    my-parent call-package
  else
    2drop -1
  then
;

: tell ( -- pos.lo pos.hi )
  parent-tell-xt ?dup if
    my-parent call-package
  else
    0 0
  then
;

: block-size ( -- n )
  " block-size" parent-method ?dup if
    my-parent call-package
  else
    h# 200
  then
;

: #blocks ( -- n )
  " #blocks" parent-method ?dup if
    my-parent call-package
  else
    0
  then
;

: selftest ( -- status )
  " selftest" parent-method ?dup if
    my-parent call-package
  else
    0
  then
;

: eject ( -- )
  " eject" parent-method ?dup if
    my-parent call-package
  else
    ." Eject not supported on this device." cr
  then
;

: max-transfer ( -- n )
  " max-transfer" parent-method ?dup if
    my-parent call-package
  else
    block-size
  then
;

: read-blocks ( addr blk# #blks -- #actual )
  " read-blocks" parent-method ?dup if
    my-parent call-package
  else
    3drop 0
  then
;

: write-blocks ( addr blk# #blks -- #actual )
  " write-blocks" parent-method ?dup if
    my-parent call-package
  else
    3drop 0
  then
;

: offset ( d.rel -- d.abs )
;

: load ( addr -- size )
  " (load-dev)" $find if
    my-self swap execute
  else
    2drop drop 0
  then
;

: dir ( path-str path-len -- )
  filesystem-ph ?dup if
    " dir" rot find-method if
      my-self swap execute
      exit
    then
  then
  2drop ." disk-label: Unable to determine filesystem" cr
;

: dma-alloc
  " dma-alloc" $call-parent
;

: dma-free
  " dma-free" $call-parent
;

: dma-map-in
  " dma-map-in" $call-parent
;

: dma-map-out
  " dma-map-out" $call-parent
;

: dma-sync
  " dma-sync" $call-parent
;

end0
