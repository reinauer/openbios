\ tag: Apple UniNorth GMAC (SunGEM) Ethernet PCI driver
\
\ The built-in Ethernet of New World Macs (pci106b,21). The first one gets
\ the alias enet. Packets go through two rings of 32 descriptors, of which
\ only one is used at a time for sending.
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
\ PHY
\ -------------------------------------------------------------------------

0 value phy
true value full-duplex?
false value gigabit?

: mif-frame ( frame -- data )
  h# 620c nic-l!
  0 d# 100 0 do
    drop h# 620c nic-l@
    dup h# 10000 and if leave then
    1 ms
  loop
  h# ffff and
;

: phy@ ( reg -- data )
  d# 18 lshift phy d# 23 lshift or h# 60020000 or mif-frame
;

: phy! ( data reg -- )
  d# 18 lshift phy d# 23 lshift or h# 50020000 or or mif-frame drop
;

: find-phy ( -- found? )
  h# 6210 nic-l@ 7 invert and h# 6210 nic-l!   \ frames, not bit banging
  d# 32 0 do
    i to phy
    2 phy@ dup 0<> swap h# ffff <> and if true unloop exit then
  loop
  false
;

: link? ( -- flag ) 1 phy@ drop 1 phy@ 4 and 0<> ;

: gem-link ( -- )
  true to full-duplex? false to gigabit?
  find-phy 0= if exit then
  link? 0= if
    h# 1200 0 phy!                     \ restart the negotiation
    d# 30 0 do d# 100 ms link? if leave then loop
  then
  9 phy@ d# 10 phy@ 2 rshift and h# 200 and if
    1 phy@ h# 100 and if true to gigabit? exit then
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

: gem-reset ( -- )
  3 h# 1010 nic-l!
  d# 100 0 do
    h# 1010 nic-l@ 3 and 0= if leave then
    1 ms
  loop
;

: mac-w@ ( offset -- w ) nic-mac + dup 1+ c@ swap c@ bwjoin ;

: gem-init-mac ( -- )
  h# 1bf0 h# 6008 nic-l!                 \ pause time
  0 h# 6040 nic-l!  8 h# 6044 nic-l!  4 h# 6048 nic-l!       \ gaps
  h# 40 h# 604c nic-l!                   \ slot time
  h# 40 h# 6050 nic-l!                   \ smallest frame
  h# 5ee h# 6054 nic-l!                  \ largest frame
  7 h# 6058 nic-l!  4 h# 605c nic-l!       \ preamble, jam
  h# 10 h# 6060 nic-l!                   \ attempts
  h# 8808 h# 6064 nic-l!                 \ type of control frames
  4 mac-w@ h# 6080 nic-l!
  2 mac-w@ h# 6084 nic-l!
  0 mac-w@ h# 6088 nic-l!
  h# 60b0 h# 608c do 0 i nic-l! 4 +loop
  1 h# 6098 nic-l!  h# c200 h# 609c nic-l!  h# 180 h# 60a0 nic-l!
  h# 6100 h# 60b0 do 0 i nic-l! 4 +loop  \ filters and hash table
  4 mac-w@ h# 3ff and h# 6130 nic-l!     \ random seed
  -1 h# 6020 nic-l!  -1 h# 6024 nic-l!  -1 h# 6028 nic-l!    \ no interrupts
  0 h# 6038 nic-l!                       \ no flow control
  1 gigabit? if 8 or then
  full-duplex? if h# 40 else 4 then or h# 603c nic-l!
  full-duplex? if 6 else 0 then h# 6030 nic-l!
  h# 14 h# 6034 nic-l!                   \ strip the checksum, all multicasts
;

: rx-post ( slot -- )
  dup d# 16 * rx-ring + >r
  rx-buf dma-dev + r@ dma-base + 8 + desc-l!
  0 r@ dma-base + d# 12 + desc-l!
  0 r@ dma-base + 4 + desc-l!
  /buf d# 16 lshift h# 80000000 or r@ dma-base + desc-l!
  r> d# 16 nic-sync
;

: nic-start ( -- ok? )
  /dma nic-alloc 0= if false exit then
  gem-reset
  -1 h# 10 nic-l!                        \ no interrupts
  h# 7ff h# 4 nic-l!                     \ DMA bursts
  4 h# 9050 nic-l!                       \ MII or GMII, not the serial link
  gem-link
  gem-init-mac
  0 to tx-slot 0 to rx-slot
  #descs 0 do i rx-post loop
  dma-dev tx-ring + h# 2008 nic-l!  0 h# 200c nic-l!
  0 h# 2000 nic-l!
  h# 1ffc01 h# 2004 nic-l!
  dma-dev rx-ring + h# 4004 nic-l!  0 h# 4008 nic-l!
  h# 1000001 h# 4000 nic-l!
  h# 6030 nic-l@ 1 or h# 6030 nic-l!
  h# 6034 nic-l@ 1 or h# 6034 nic-l!
  d# 20 ms
  #descs 4 - h# 4100 nic-l!              \ a multiple of 4
  true
;

: nic-reset ( -- )
  0 h# 6030 nic-l!  0 h# 6034 nic-l!
  d# 20 ms
  gem-reset
;

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  rx-slot d# 16 * rx-ring +            ( addr len desc )
  dup d# 16 nic-sync
  dma-base + dup desc-l@                 ( addr len desc status )
  dup h# 80000000 and if 2drop 2drop -2 exit then
  d# 16 rshift h# 7fff and             ( addr len desc size )
  swap 4 + desc-l@ h# 40000000 and if    \ damaged
    3drop 0
  else                                 ( addr len size )
    rx-slot rx-buf swap nic-copy
  then
  rx-slot rx-post
  rx-slot 1+ #descs mod to rx-slot
  \ Give descriptors back in groups of 4, and leave one group between
  rx-slot 3 and 0= if
    rx-slot #descs 4 - + #descs mod h# 4100 nic-l!
    \ QEMU does not go on by itself when the ring was full. For the chip this
    \ changes nothing.
    h# 4104 nic-l@ 9 + rx-slot - #descs mod 0= if
      h# 1000001 h# 4000 nic-l!
    then
  then
;

: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 5ea min
  tuck tx-buf dma-base + swap move     ( len )
  tx-buf over nic-sync
  tx-slot d# 16 * tx-ring + >r
  tx-buf dma-dev + r@ dma-base + 8 + desc-l!
  0 r@ dma-base + d# 12 + desc-l!
  0 r@ dma-base + 4 + desc-l!
  dup h# c0000000 or r@ dma-base + desc-l!
  r> d# 16 nic-sync
  tx-slot 1+ #descs mod dup to tx-slot h# 2000 nic-l!
  d# 1000 0 do
    h# 2100 nic-l@ tx-slot = if unloop exit then
    1 ms
  loop
  drop -1
;

headerless

fload pci-nic-methods.fs

: sungem-init ( -- )
  " gmac" encode-string " compatible" property
  h# 10 h# a000 nic-map-bar dup to nic-regs if
    h# 6080 nic-l@ wbsplit nic-mac 4 + c! nic-mac 5 + c!
    h# 6084 nic-l@ wbsplit nic-mac 2+ c! nic-mac 3 + c!
    h# 6088 nic-l@ wbsplit nic-mac c! nic-mac 1+ c!
  then
  nic-setup
  " enet" nic-alias
;

sungem-init

end0
