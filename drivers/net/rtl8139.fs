\ tag: Realtek RTL8139 Ethernet PCI driver
\
\ The chip writes received packets one after the other into a ring of 8 KiB,
\ and has four registers for packets to send.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload pci-nic.fs

h# 2000 constant /ring
\ A packet that begins in the ring may continue behind its end
/ring h# 800 + constant /rx

: tx-buf ( -- offset ) /rx ;

0 value rx-pos
0 value tx-slot

: nic-reset ( -- )
  0 h# 3c nic-w!                       \ no interrupts
  h# 10 h# 37 nic-b!
  d# 100 0 do
    h# 37 nic-b@ h# 10 and 0= if leave then
    1 ms
  loop
;

: chip-start ( -- )
  0 h# 52 nic-b!                       \ power up
  nic-reset
  0 to rx-pos 0 to tx-slot
  dma-dev h# 30 nic-l!
  h# c h# 37 nic-b!                    \ enable receiver and transmitter
  h# 3000700 h# 40 nic-l!
  -1 8 nic-l!  -1 h# c nic-l!          \ all multicasts
  h# e78e h# 44 nic-l!                 \ and our address, broadcasts
  h# fff0 h# 38 nic-w!
  h# ffff h# 3e nic-w!
;

: nic-start ( -- ok? )
  /rx h# 800 + nic-alloc 0= if false exit then
  chip-start
  \ Bit 2 of the media status is set while there is no link
  d# 30 0 do h# 58 nic-b@ 4 and 0= if leave then d# 100 ms loop
  true
;

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 37 nic-b@ 1 and if 2drop -2 exit then
  rx-pos 4 nic-sync
  rx-pos dma-base + dup desc-w@ swap 2+ desc-w@        ( addr len status size )
  \ size includes the CRC
  swap 1 and 0= over d# 18 < or over d# 1522 > or if
    3drop chip-start 0 exit
  then
  dup >r 4 - rx-pos 4 + swap nic-copy
  rx-pos r> + 7 + 3 invert and /ring mod to rx-pos
  rx-pos h# 10 - h# ffff and h# 38 nic-w!
;

: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  h# 5ea min
  tuck tx-buf dma-base + swap move     ( len )
  \ The chip does not pad short frames
  dup d# 60 < if
    tx-buf dma-base + over + d# 60 2 pick - 0 fill
  then
  dup d# 60 max                        ( len size )
  tx-buf over nic-sync
  tx-buf dma-dev + tx-slot 4 * h# 20 + nic-l!
  tx-slot 4 * h# 10 + nic-l!
  d# 1000 0 do
    tx-slot 4 * h# 10 + nic-l@ h# c000 and if
      tx-slot 1+ 3 and to tx-slot
      unloop exit
    then
    1 ms
  loop
  drop -1
;

headerless

fload pci-nic-methods.fs

: rtl8139-init ( -- )
  h# 14 h# 100 nic-map-bar dup to nic-regs if
    6 0 do i nic-b@ nic-mac i + c! loop
  then
  nic-setup
;

rtl8139-init

end0
