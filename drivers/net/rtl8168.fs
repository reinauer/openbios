\ tag: Realtek RTL8111/8168 Gigabit Ethernet PCI driver
\
\ Rings of descriptors for received packets and packets to send.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload pci-nic.fs

d# 32 constant #descs
h# 800 constant /buf

h# 80000000 constant own               \ descriptor belongs to the chip
h# 40000000 constant ring-end
h# 30000000 constant whole-frame       \ first and last part

: rx-ring ( -- offset ) 0 ;
: tx-ring ( -- offset ) h# 400 ;
: tx-buf ( -- offset ) h# 800 ;
: rx-buf ( slot -- offset ) /buf * h# 1000 + ;

0 value rx-slot
0 value tx-slot
0 value chip                           \ version

: rx-desc ( slot -- offset ) d# 16 * rx-ring + ;
: tx-desc ( slot -- offset ) d# 16 * tx-ring + ;

\ The first word of a descriptor has its owner. The chip must never see a
\ part of it.
: status@ ( offset -- u32 )
  dup d# 16 nic-sync
  dma-base + l@ cpu-be? if lbflip then h# ffffffff and
;

: status! ( u32 offset -- )
  dup d# 16 nic-sync                   \ the rest of the descriptor first
  tuck dma-base + swap cpu-be? if lbflip then swap l!
  d# 16 nic-sync
;

: last-slot ( slot -- flags ) 1+ #descs = if ring-end else 0 then ;

\ The 8168G and later chips keep packets away from the receiver while bit 19
\ of the register f0 is set
: gated? ( -- flag ) chip h# 4c0 >= ;

: rx-gate ( close? -- )
  gated? 0= if drop exit then
  h# f0 nic-l@ h# 80000 invert and swap if h# 80000 or then h# f0 nic-l!
;

: nic-reset ( -- )
  0 h# 3c nic-w!                       \ no interrupts
  h# 44 nic-l@ h# 3f invert and h# 44 nic-l!
  true rx-gate
  2 ms
  h# 10 h# 37 nic-b!
  d# 100 0 do
    h# 37 nic-b@ h# 10 and 0= if leave then
    1 ms
  loop
  h# ffff h# 3e nic-w!
;

\ Registers of the controller behind the window at b0
: mac@ ( reg -- u16 )  d# 15 lshift h# b0 nic-l! h# b0 nic-l@ h# ffff and ;
: mac! ( u16 reg -- )  d# 15 lshift or h# 80000000 or h# b0 nic-l! ;

: wait-lists ( -- )
  d# 100 0 do h# d3 nic-b@ 2 and if leave then 1 ms loop
;

\ The later chips start in a state where they handle packets for remote
\ management by themselves
: leave-oob ( -- )
  gated? 0= if exit then
  h# d3 nic-b@ h# 7f and h# d3 nic-b!
  h# e8de mac@ h# 4000 invert and h# e8de mac!  wait-lists
  h# e8de mac@ h# 8000 or h# e8de mac!  wait-lists
;

: phy! ( data reg -- )
  gated? if
    2* h# a400 + d# 15 lshift or h# 80000000 or h# b8 nic-l!
    d# 25 0 do h# b8 nic-l@ h# 80000000 and 0= if leave then 1 ms loop
  else
    d# 16 lshift or h# 80000000 or h# 60 nic-l!
    d# 25 0 do h# 60 nic-l@ h# 80000000 and 0= if leave then 1 ms loop
  then
;

: link? ( -- flag ) h# 6c nic-b@ 2 and 0<> ;

: rx-post ( slot -- )
  >r
  0 r@ rx-desc dma-base + 4 + desc-l!
  r@ rx-buf dma-dev + r@ rx-desc dma-base + 8 + desc-l!
  0 r@ rx-desc dma-base + h# c + desc-l!
  /buf 8 - own or r@ last-slot or
  r> rx-desc status!
;

: nic-start ( -- ok? )
  h# 40 nic-l@ d# 20 rshift h# fcf and to chip
  #descs rx-buf nic-alloc 0= if false exit then
  nic-reset
  leave-oob
  0 to rx-slot 0 to tx-slot
  #descs 0 do i rx-post loop

  h# c0 h# 50 nic-b!                   \ unlock the configuration
  h# 6f nic-b@ h# c0 or h# 6f nic-b!   \ clock on
  h# e0 nic-w@ h# 2003 and h# e0 nic-w!  \ no offloading
  h# 600 h# da nic-w!                  \ largest packet to receive
  h# 27 h# ec nic-b!                   \ ... and to send
  dma-dev tx-ring + h# 20 nic-l!  0 h# 24 nic-l!
  dma-dev rx-ring + h# e4 nic-l!  0 h# e8 nic-l!
  0 h# 50 nic-b!

  false rx-gate
  h# c h# 37 nic-b!                    \ enable receiver and transmitter
  gated? if h# 3000780 else h# 3000700 then h# 40 nic-l!
  -1 h# c nic-l!  -1 8 nic-l!          \ all multicasts
  gated? if h# cf0e else h# c70e then h# 44 nic-l!  \ and our address, broadcasts

  link? 0= if h# 1200 0 phy! then      \ power up, negotiate the speed
  d# 50 0 do link? if leave then d# 100 ms loop
  true
;

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  rx-slot rx-desc status@              ( addr len status )
  dup own and if 3drop -2 exit then
  \ damaged, or a part of a larger one
  dup h# 200000 and over whole-frame and whole-frame <> or
  over h# 3fff and d# 18 < or if
    3drop 0
  else
    h# 3fff and 4 -                    \ without the CRC
    rx-slot rx-buf swap nic-copy
  then
  rx-slot rx-post
  rx-slot 1+ #descs mod to rx-slot
;

: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 5ea min
  tuck tx-buf dma-base + swap move     ( len )
  \ Some chips damage short frames when they pad them
  dup d# 60 < if
    tx-buf dma-base + over + d# 60 2 pick - 0 fill
  then
  dup d# 60 max                        ( len size )
  tx-buf over nic-sync
  tx-slot tx-desc dma-base +           ( len size desc )
  0 over 4 + desc-l!
  tx-buf dma-dev + over 8 + desc-l!
  0 swap h# c + desc-l!
  own or whole-frame or tx-slot last-slot or
  tx-slot tx-desc status!              ( len )
  h# 40 h# 38 nic-b!                   \ look at the ring
  d# 1000 0 do
    tx-slot tx-desc status@ own and 0= if
      tx-slot 1+ #descs mod to tx-slot
      unloop exit
    then
    1 ms
  loop
  drop -1
;

headerless

fload pci-nic-methods.fs

: rtl8168-init ( -- )
  h# 18 h# 100 nic-map-bar dup to nic-regs if
    6 0 do i nic-b@ nic-mac i + c! loop
  then
  nic-setup
;

rtl8168-init

end0
