\ tag: Sun Happy Meal (hme) Ethernet PCI driver
\
\ The Ethernet of PCI machines from Sun, and of their cards. Packets go
\ through two rings of 32 descriptors, of which only one is used at a time for
\ sending. The chip does not know its address: it is the one of the machine.
\
\ Only tested with the model in QEMU, which has no reset and no FIFOs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload pci-nic.fs

\ -------------------------------------------------------------------------
\ Memory for the rings and buffers. The rings must be aligned to 2 KiB.
\ -------------------------------------------------------------------------

d# 32 constant #descs
h# 800 constant /buf
h# 1800 #descs /buf * + constant /dma

: tx-ring ( -- offset ) 0 ;
: rx-ring ( -- offset ) h# 800 ;
: tx-buf ( -- offset ) h# 1000 ;
: rx-buf ( slot -- offset ) /buf * h# 1800 + ;

\ -------------------------------------------------------------------------
\ PHY: 1 is on the board, 0 at the MII connector
\ -------------------------------------------------------------------------

0 value phy
true value full-duplex?

: mif-frame ( frame -- data | -1 )
  h# 700c nic-l!
  d# 100 0 do
    h# 700c nic-l@ dup h# 10000 and if h# ffff and unloop exit then
    drop 1 ms
  loop
  -1
;

: phy@ ( reg -- data | -1 )
  d# 18 lshift phy d# 23 lshift or h# 60020000 or mif-frame
;

: phy! ( data reg -- )
  d# 18 lshift phy d# 23 lshift or h# 50020000 or or mif-frame drop
;

\ Send management frames, and to the connector if something is there
: find-phy ( -- found? )
  h# 7010 nic-l@ dup
  dup h# 200 and if 0 to phy 1 or else 1 to phy 1 invert and then
  6 invert and h# 7010 nic-l!
  h# 300 and 0<>
;

: link? ( -- flag )
  1 phy@ drop 1 phy@ dup -1 <> swap 4 and 0<> and
;

: hme-link ( -- )
  true to full-duplex?
  find-phy 0= if exit then
  link? 0= if
    h# 8000 0 phy!
    d# 100 0 do 0 phy@ h# 8000 and 0= if leave then 1 ms loop
    h# 1e1 4 phy!                      \ all that the chip can do
    h# 1200 0 phy!
    d# 30 0 do d# 100 ms link? if leave then loop
  then
  4 phy@ 5 phy@ and                    ( common modes )
  dup h# 100 and if drop exit then
  dup h# 80 and 0= swap h# 40 and 0<> and to full-duplex?
;

\ -------------------------------------------------------------------------
\ Controller
\ -------------------------------------------------------------------------

0 value tx-slot
0 value rx-slot

\ Wait until the bits in a register are clear
: wait-clear ( mask reg -- )
  d# 100 0 do
    2dup nic-l@ and 0= if leave then
    1 ms
  loop
  2drop
;

: nic-reset ( -- )
  3 0 nic-l!  3 0 wait-clear
;

: mac-w@ ( offset -- w ) nic-mac + dup 1+ c@ swap c@ bwjoin ;

\ Some chips lose bits of what is written to the receiver
: erx! ( value reg -- )
  2dup nic-l!
  2dup nic-l@ = if 2drop else nic-l! then
;

: init-mac ( -- )
  phy if 0 else 8 then h# 6000 nic-l!
  0 h# 6208 nic-l!  1 h# 6208 wait-clear
  0 h# 6308 nic-l!  1 h# 6308 wait-clear
  4 h# 622c nic-l!                       \ jam
  8 h# 6210 nic-l!  4 h# 6214 nic-l!     \ gaps
  4 mac-w@ h# 3ff and h# 6250 nic-l!     \ random seed
  4 mac-w@ h# 6318 nic-l!
  2 mac-w@ h# 631c nic-l!
  0 mac-w@ h# 6320 nic-l!
  h# 6350 h# 6340 do h# ffff i nic-l! 4 +loop     \ all multicasts
;

: rx-post ( slot -- )
  dup 8 * rx-ring + >r
  rx-buf dma-dev + r@ dma-base + 4 + desc-l!
  /buf d# 16 lshift h# 80000000 or r@ dma-base + desc-l!
  r> 8 nic-sync
;

: nic-start ( -- ok? )
  /dma nic-alloc 0= if false exit then
  mac-address nic-mac swap move
  nic-reset
  hme-link
  init-mac
  0 to tx-slot 0 to rx-slot
  #descs 0 do i rx-post loop
  dma-dev rx-ring + h# 4004 nic-l!
  \ A lost write can depend on the parity. The chip ignores the low bits.
  h# 4004 nic-l@ dma-dev rx-ring + <> if
    dma-dev rx-ring + 4 or h# 4004 nic-l!
  then
  dma-dev tx-ring + h# 2008 nic-l!
  2 4 nic-l!                             \ bursts of 64 bytes
  -1 h# 104 nic-l!                       \ no interrupts
  h# ffff h# 7014 nic-l!
  #descs 4 rshift 1- h# 202c nic-l!
  h# 2004 nic-l@ 1 or h# 2004 nic-l!
  1 h# 4000 erx!
  d# 16 h# 6218 nic-l!                   \ attempts
  1 phy 0= if 8 or then h# 6000 nic-l!   \ drive the pins
  h# 5f2 h# 6230 nic-l!  h# 5f2 h# 6310 nic-l!    \ largest frames
  full-duplex? if h# 200 else 0 then
  dup h# 620c nic-l!  1 or h# 620c nic-l!
  h# a00 h# 630c nic-l!                  \ hash filter, not our own packets
  1 ms
  h# a01 h# 630c nic-l!
  true
;

\ -------------------------------------------------------------------------
\ Methods
\ -------------------------------------------------------------------------

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  rx-slot 8 * rx-ring +                ( addr len desc )
  dup 8 nic-sync
  dma-base + desc-l@                   ( addr len status )
  dup h# 80000000 and if 3drop -2 exit then
  dup d# 16 rshift h# 3fff and         ( addr len status size )
  swap h# 40000000 and if              \ too long
    3drop 0
  else
    rx-slot rx-buf swap nic-copy
  then
  rx-slot rx-post
  rx-slot 1+ #descs mod to rx-slot
;

: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 5ea min
  tuck tx-buf dma-base + swap move     ( len )
  tx-buf over nic-sync
  tx-slot 8 * tx-ring + >r             ( len  R: desc )
  tx-buf dma-dev + r@ dma-base + 4 + desc-l!
  dup h# e0000000 or r@ dma-base + desc-l!
  r@ 8 nic-sync
  tx-slot 1+ #descs mod to tx-slot
  1 h# 2000 nic-l!
  d# 1000 0 do
    r@ 8 nic-sync
    r@ dma-base + desc-l@ h# 80000000 and 0= if
      r> drop unloop exit
    then
    1 ms
  loop
  r> 2drop -1
;

headerless

fload pci-nic-methods.fs

: hme-init ( -- )
  h# 10 h# 7020 nic-map-bar to nic-regs
  device-alias-xt if cur-phandle " net" device-alias-xt execute then
  quiesce-add-xt ?dup if cur-phandle swap execute then
;

hme-init

end0
