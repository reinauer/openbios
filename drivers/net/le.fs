\ tag: AMD Am7990 (LANCE) Ethernet driver for SBus
\
\ The Ethernet of the sun4c and sun4m machines. The chip has 24 address bits.
\ On sun4m, its DMA controller (ledma) adds the upper 8 bits, and chooses the
\ connector. On sun4c, the upper 8 bits are always set.
\
\ The chip reads its settings from a block in memory. Packets go through two
\ rings of descriptors, of which only one is used for sending. All of that is
\ made of big endian words with 16 bits.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload pci-nic.fs

\ -------------------------------------------------------------------------
\ Memory
\ -------------------------------------------------------------------------

4 constant log-#descs
1 log-#descs lshift constant #descs
h# 600 constant /buf

: init-block ( -- offset ) 0 ;
: tx-ring ( -- offset ) h# 20 ;
: rx-ring ( -- offset ) h# 40 ;
: tx-buf ( -- offset ) h# 200 ;
: rx-buf ( slot -- offset ) 1+ /buf * tx-buf + ;

#descs rx-buf constant /dma

: mem-w@ ( offset -- w ) dma-base + dup c@ swap 1+ c@ swap bwjoin ;
: mem-w! ( w offset -- ) dma-base + >r wbsplit r@ c! r> 1+ c! ;

\ Address of a part of the memory, as two words
: dma-words ( offset -- lo hi )
  dma-dev + lwsplit h# ff and
;

\ The chip keeps the memory until the next reset, so do not give it back
: le-alloc ( -- ok? )
  dma-mem if
    dma-base dma-size 0 fill true
  else
    /dma nic-alloc
  then
;

: nic-free ( -- ) ;

\ -------------------------------------------------------------------------
\ Registers. The second one chooses what the first one is.
\ -------------------------------------------------------------------------

: csr0@ ( -- w ) nic-regs rw@ h# ffff and ;
: csr0! ( w -- ) nic-regs rw! ;
: csr! ( w reg -- ) nic-regs 2+ rw! csr0! ;

\ DMA controller, 0 on sun4c
0 value le-dma
0 value le-dma-base                 \ what the firmware has set up

h# 00000080 constant dma-reset
h# 00000400 constant dma-pending
h# 00400000 constant dma-tp            \ twisted pair instead of AUI

true value tp?
false value tp-fixed?                  \ the user has chosen the connector
2 value tp-told                        \ cable-selection, 2 if there is none

: map-reg ( prop-addr prop-len -- virt )
  decode-phys 2swap decode-int nip nip " map-in" $call-parent
;

\ Only the first open maps the registers
: nic-bus-master ( -- )
  nic-regs if exit then
  my-parent ihandle>phandle >r
  " name" r@ get-package-property 0= if
    drop " ledma" 1+ comp 0= if           \ with the 0 at the end
      " reg" r@ get-package-property 0= if map-reg to le-dma then
      le-dma if le-dma h# c + rl@ h# ff000000 and to le-dma-base then
    then
  then
  r> drop
  " reg" get-my-property 0= if map-reg to nic-regs then
;

\ A request that is still pending must not be cut off
: dma-wait ( -- )
  d# 100 0 do
    le-dma rl@ dma-pending and 0= if leave then
    1 ms
  loop
;

\ The argument of ledma is the connector, as in /iommu/sbus/ledma:aui/le
: choose-connector ( -- )
  le-dma 0= if exit then
  my-self my-parent to my-self my-args rot to my-self
  false to tp-fixed?
  2dup " tpe" rot over = if comp 0= else 2drop drop false then if
    true to tp? true to tp-fixed?
  then
  " aui" rot over = if comp 0= else 2drop drop false then if
    false to tp? true to tp-fixed?
  then
;

: publish-connector ( -- )
  le-dma 0= tp? tp-told = or if exit then
  tp? to tp-told
  tp? if " tpe" else " aui" then encode-string " cable-selection"
  my-parent ihandle>phandle (property)-xt ?dup if execute else 3drop 2drop then
;

: le-dma-setup ( -- )
  le-dma 0= if exit then
  dma-wait
  le-dma rl@ dma-reset or le-dma rl!
  1 ms
  le-dma rl@ dma-reset invert and
  dma-tp tp? if or else invert and then
  le-dma rl!
  dma-dev h# ff000000 and le-dma h# c + rl!
  d# 200 ms                            \ until the connector works
;

\ -------------------------------------------------------------------------
\ Controller
\ -------------------------------------------------------------------------

0 value rx-slot

: chip-reset ( -- )
  4 0 csr!
;

\ Solaris relies on the address in the DMA controller
: nic-reset ( -- )
  chip-reset
  le-dma if dma-wait le-dma-base le-dma h# c + rl! then
;

: desc-addr! ( flags buf desc -- )
  >r dma-words                         ( flags lo hi )
  swap r@ mem-w!
  swap 8 lshift or r> 2+ mem-w!
;

: rx-post ( slot -- )
  dup 8 * rx-ring + >r
  0 r@ 6 + mem-w!
  /buf negate h# ffff and r@ 4 + mem-w!
  h# 80 swap rx-buf r@ desc-addr!
  r> 8 nic-sync
;

: init-block! ( -- )
  0 init-block mem-w!                  \ mode
  6 0 do                               \ the low byte of a word is first
    nic-mac i + c@ dma-base init-block + 2+ i 1 xor + c!
  loop
  h# 10 8 do h# ffff init-block i + mem-w! 2 +loop    \ all multicasts
  rx-ring dma-words log-#descs d# 13 lshift or
  init-block h# 12 + mem-w!  init-block h# 10 + mem-w!
  tx-ring dma-words
  init-block h# 16 + mem-w!  init-block h# 14 + mem-w!
  init-block h# 18 nic-sync
;

: wait-init ( -- ok? )
  d# 100 0 do
    csr0@ h# 100 and if true unloop exit then
    1 ms
  loop
  false
;

: le-run ( -- ok? )
  le-dma-setup
  chip-reset
  0 to rx-slot
  #descs 0 do i rx-post loop
  init-block!
  " busmaster-regval" get-my-property if 7 else decode-int nip nip then 3 csr!
  init-block dma-words 2 csr! 1 csr!
  1 0 csr!
  wait-init dup if
    h# 102 csr0!
  else
    ." The Ethernet chip does not start" cr
  then
;

: nic-start ( -- ok? )
  le-alloc 0= if false exit then
  le-dma 0= dma-dev h# ff000000 and h# ff000000 <> and if false exit then
  mac-address nic-mac swap move
  nic-mac 6 encode-bytes " mac-address" property
  choose-connector
  le-run
;

\ -------------------------------------------------------------------------
\ Methods
\ -------------------------------------------------------------------------

h# 80 constant desc-own
h# 40 constant desc-err

: desc-flags ( desc -- flags )
  dup 8 nic-sync 2+ mem-w@ 8 rshift
;

: wait-sent ( -- sent? )
  d# 1000 0 do
    tx-ring desc-flags desc-own and 0= if true unloop exit then
    1 ms
  loop
  false
;

\ The chip stops when it runs out of buffers or cannot access the memory
: running? ( -- flag )
  csr0@ h# 30 and h# 30 =
;

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  rx-slot 8 * rx-ring +                ( addr len desc )
  dup desc-flags                       ( addr len desc flags )
  dup desc-own and if
    2drop 2drop
    running? 0= if le-run drop then
    -2 exit
  then
  h# 43 and 3 = if                     \ all of a good packet
    6 + mem-w@ h# fff and 4 - 0 max    ( addr len size )
    rx-slot rx-buf swap nic-copy
  else
    3drop 0
  then
  rx-slot rx-post
  rx-slot 1+ #descs mod to rx-slot
  h# 7f00 csr0@ and 2 or csr0!
;

: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 5ea min
  tx-buf dma-base + d# 60 0 fill
  tuck tx-buf dma-base + swap move     ( len )
  tx-buf over d# 60 max nic-sync
  0 tx-ring 6 + mem-w!
  dup d# 60 max negate h# ffff and tx-ring 4 + mem-w!
  h# 83 tx-buf tx-ring desc-addr!      \ a whole packet
  tx-ring 8 nic-sync
  8 csr0!
  wait-sent 0= if drop -1 exit then
  tx-ring desc-flags desc-err and if
    \ No carrier: perhaps the other connector has the cable
    tx-ring 6 + mem-w@ h# 800 and le-dma 0<> and tp-fixed? 0= and if
      tp? 0= to tp? le-run drop
    then
    drop -1
  else
    publish-connector
  then
;

\ For the user to see if there is anything on the cable
: watch-net ( -- )
  nic-open? 0= if exit then
  ." A dot is a good packet, an X a bad one. Any key ends this." cr
  /buf alloc-mem
  begin key? 0= while
    dup /buf read dup -2 = if
      drop 1 ms
    else
      0> if ascii . else ascii X then emit
    then
  repeat
  key drop cr
  /buf free-mem
;

headerless

fload pci-nic-methods.fs

: le-init ( -- )
  device-alias-xt if cur-phandle " net" device-alias-xt execute then
  quiesce-add-xt ?dup if cur-phandle swap execute then
;

le-init

end0
