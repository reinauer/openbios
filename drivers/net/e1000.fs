\ tag: Intel PRO/1000 Ethernet PCI driver
\
\ For the 8254x family and the 82574L, with legacy descriptors. The
\ controller configures its PHY from the EEPROM.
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

: rx-ring ( -- offset ) 0 ;
: tx-ring ( -- offset ) h# 400 ;
: tx-buf ( -- offset ) h# 800 ;
: rx-buf ( slot -- offset ) /buf * h# 1000 + ;

0 value rx-slot
0 value tx-slot

: rx-desc ( slot -- offset ) d# 16 * rx-ring + ;
: tx-desc ( slot -- offset ) d# 16 * tx-ring + ;

: nic-reset ( -- )
  -1 h# d8 nic-l!                      \ no interrupts
  0 h# 100 nic-l!  0 h# 400 nic-l!     \ stop receiver and transmitter
  d# 10 ms
  0 nic-l@ h# 4000000 or 0 nic-l!
  d# 20 ms
  -1 h# d8 nic-l!
  h# c0 nic-l@ drop
;

: rx-post ( slot -- )
  dup rx-buf dma-dev + over rx-desc dma-base + desc-l!
  rx-desc                              ( offset )
  0 over dma-base + 4 + desc-l!
  0 over dma-base + 8 + desc-l!
  0 over dma-base + h# c + desc-l!
  d# 16 nic-sync
;

: link? ( -- flag ) 8 nic-l@ 2 and 0<> ;

: nic-start ( -- ok? )
  #descs rx-buf nic-alloc 0= if false exit then
  nic-reset
  \ Link up, detect the speed; no reset, no inverted loss of signal
  0 nic-l@ h# 60 or h# 80000088 invert and 0 nic-l!
  nic-mac desc-l@ h# 5400 nic-l!
  nic-mac 4 + desc-w@ h# 80000000 or h# 5404 nic-l!
  h# 5400 h# 5200 do 0 i nic-l! 4 +loop       \ filter of multicasts
  0 to rx-slot 0 to tx-slot
  #descs 0 do i rx-post loop
  dma-dev rx-ring + h# 2800 nic-l!  0 h# 2804 nic-l!
  #descs d# 16 * h# 2808 nic-l!
  0 h# 2810 nic-l!
  dma-dev tx-ring + h# 3800 nic-l!  0 h# 3804 nic-l!
  #descs d# 16 * h# 3808 nic-l!
  0 h# 3810 nic-l!  0 h# 3818 nic-l!
  h# 602008 h# 410 nic-l!              \ gaps between frames
  h# 4010a h# 400 nic-l!               \ transmit, pad short frames
  h# 4008012 h# 100 nic-l!             \ receive, all broad- and multicasts, strip the CRC
  #descs 1- h# 2818 nic-l!
  d# 50 0 do link? if leave then d# 100 ms loop
  true
;

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  rx-slot rx-desc dup d# 16 nic-sync
  dma-base +                           ( addr len desc )
  dup h# c + desc-w@                   ( addr len desc status )
  dup 1 and 0= if 2drop 2drop -2 exit then
  \ damaged, or a part of a larger one
  dup h# ff00 and swap 2 and 0= or if
    3drop 0
  else
    8 + desc-w@ rx-slot rx-buf swap nic-copy
  then
  rx-slot rx-post
  rx-slot h# 2818 nic-l!
  rx-slot 1+ #descs mod to rx-slot
;

: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 5ea min
  tuck tx-buf dma-base + swap move     ( len )
  tx-buf over nic-sync
  tx-slot tx-desc                      ( len offset )
  tx-buf dma-dev + over dma-base + desc-l!
  0 over dma-base + 4 + desc-l!
  2dup dma-base + 8 + swap h# b000000 or swap desc-l!  \ whole frame, CRC, report
  0 over dma-base + h# c + desc-l!
  dup d# 16 nic-sync
  tx-slot 1+ #descs mod dup to tx-slot h# 3818 nic-l!
  d# 1000 0 do                         ( len offset )
    dup d# 16 nic-sync
    dup dma-base + h# c + c@ 1 and if drop unloop exit then
    1 ms
  loop
  2drop -1
;

headerless

fload pci-nic-methods.fs

: e1000-init ( -- )
  h# 10 h# 20000 nic-map-bar dup to nic-regs if
    \ The controller has read its address from the EEPROM
    h# 5400 nic-l@ nic-mac desc-l!
    h# 5404 nic-l@ wbsplit nic-mac 5 + c! nic-mac 4 + c!
  then
  nic-setup
;

e1000-init

end0
