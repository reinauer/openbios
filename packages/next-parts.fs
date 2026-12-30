\ tag: NeXT disklabel partition support package
\
\ Finds the partitions a..h of NEXTSTEP and OPENSTEP disks. On SPARC such a
\ disk also has a label of Sun, for the boot block; that one stays in charge
\ as long as neither a file nor its "," follows the partition.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" next-parts" device-name

h# 400 constant /label

\ Offsets in the label. All numbers are big endian.
d#  92 constant >secsize
d# 112 constant >front                 \ sectors before the first partition
d# 190 constant >parts
d#  46 constant /part                  \ start and size come first

\ Per-instance state
0 instance value offs-lo
0 instance value offs-hi
0 instance value size-lo
0 instance value size-hi
0 instance value filesystem-ph

: be-w@ ( addr -- u16 )
  dup c@ 8 lshift swap 1+ c@ or
;

: be-l@ ( addr -- u32 )
  dup be-w@ h# 10 lshift swap 2+ be-w@ or
;

: label? ( buf -- flag )
  dup be-l@
  dup h# 646c5633 =                    \ dlV3
  over h# 646c5632 = or                \ dlV2
  swap h# 4e655854 = or                \ NeXT
  swap >secsize + be-l@
  dup h# 200 = over h# 400 = or swap h# 800 = or and
;

\ There are copies of the label. The first one makes way for a boot block or
\ the label of Sun.
: find-label ( buf -- flag )
  d# 45 0 do                           ( buf )
    i h# 200 * 0 " seek" $call-parent drop
    dup /label " read" $call-parent /label = if
      dup label? if drop true unloop exit then
    then
  d# 15 +loop
  drop false
;

: skip ( str len -- str' len' ) 1- swap 1+ swap ;

\ [partition][,][file], where partition is a..h or 0..7
: parse-args ( str len -- file-str file-len part# | -1 )
  dup 0= if 0 exit then
  over c@ lcc
  dup  h# 61 h# 69 within if h# 61 - else
  dup  h# 30 h# 38 within if h# 30 - else
    h# 2c = if skip then 0 exit
  then then                            ( str len part# )
  >r skip r>
  over 0= if exit then
  2 pick c@ h# 2c = if >r skip r> else drop -1 then
;

\ Only a partition or nothing at all, without the "," before a file
: boot-block? ( -- flag )
  my-args dup 2 < if
    if c@ h# 2c <> else drop true then
  else
    2drop false
  then
;

external

: probe ( block0 -- flag )
  h# 1fc + be-w@ h# dabe = if
    boot-block? if false exit then
  then
  /label alloc-mem                     ( buf )
  dup find-label
  swap /label free-mem
;

: open ( -- flag )
  my-args parse-args                   ( file-str file-len part# )
  dup 0< if 3drop false exit then
  /label alloc-mem >r                  ( file-str file-len part#  R: buf )
  r@ find-label 0= if r> /label free-mem 3drop false exit then
  /part * >parts + r@ +                ( file-str file-len entry )
  dup be-l@ swap 4 + be-l@             ( file-str file-len start #sectors )
  r@ >front + be-w@ r@ >secsize + be-l@
  r> /label free-mem                   ( file-str file-len start # front size )
  2 pick dup 0= swap h# 80000000 and or if
    3drop 3drop false exit             \ not in use
  then
  >r rot + r@ um* to offs-hi to offs-lo
  r> um* to size-hi to size-lo         ( file-str file-len )

  offs-lo offs-hi my-parent " find-filesystem" $call-parent to filesystem-ph
  dup 0> filesystem-ph 0<> and if
    filesystem-ph interpose
  else
    2drop
  then
  offs-lo offs-hi " seek" $call-parent drop
  true
;

: close ( -- ) ;

: get-info ( -- type offs.lo offs.hi size.lo size.hi )
  0 offs-lo offs-hi size-lo size-hi
;

: block-size ( -- size ) h# 200 ;

: offset ( d.rel -- d.abs ) offs-lo offs-hi d+ ;

: seek ( pos.lo pos.hi -- status )
  2dup size-lo size-hi 2swap d- nip 0< if 2drop -1 exit then
  offset " seek" $call-parent
;

: tell ( -- pos.lo pos.hi )
  " tell" $call-parent offs-lo offs-hi d-
;

: read ( buf len -- actual ) " read" $call-parent ;
: write ( buf len -- actual ) " write" $call-parent ;

: load ( addr -- size )
  " (load-dev)" $find if
    my-self swap execute
  else
    3drop 0
  then
;

: dir ( path-str path-len -- )
  filesystem-ph ?dup if
    " dir" rot find-method if my-self swap execute exit then
  then
  2drop ." next-parts: Unable to determine filesystem" cr
;

headerless

" register-partition-package" $find if execute else 2drop then

end0
