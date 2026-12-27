\ tag: Intel 7265 wireless network PCI driver
\
\ The card runs a firmware that the host has to load: first an image that
\ calibrates the radio, then the one for normal use. It is read from the
\ boot flash (file "iwlwifi-7265D" in CBFS); it belongs to Intel and is not
\ part of OpenBIOS. Everything after that is done with commands to this
\ firmware, which go through a ring of descriptors like packets do.
\
\ This file is the radio; what is said over it is in wifi.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload pci-nic.fs

" cbfs-file" (find-xt) value cbfs-file-xt
" vpd-find"  (find-xt) value vpd-find-xt

false value joined?                    \ the card is set up for an access point

\ =========================================================================
\ Registers. Some are reached directly, those of the internal bus ("prph")
\ and the memory of the card through a window.
\ =========================================================================

: r-set ( bits reg -- ) dup nic-l@ rot or swap nic-l! ;
: r-clr ( bits reg -- ) dup nic-l@ rot invert and swap nic-l! ;

: r-wait ( mask value reg ms -- ok? )
  0 ?do                                ( mask value reg )
    dup nic-l@ 3 pick and 2 pick = if 3drop true unloop exit then
    1 ms
  loop
  3drop false
;

: prph-addr ( reg -- u32 ) h# fffff and h# 3000000 or ;
: p-l@ ( reg -- u32 ) prph-addr h# 448 nic-l! h# 450 nic-l@ ;
: p-l! ( u32 reg -- ) prph-addr h# 444 nic-l! h# 44c nic-l! ;
: p-set ( bits reg -- ) dup p-l@ rot or swap p-l! ;
: p-clr ( bits reg -- ) dup p-l@ rot invert and swap p-l! ;

: sram@ ( addr -- u32 ) h# 40c nic-l! h# 41c nic-l@ ;
: sram! ( u32 addr -- ) h# 410 nic-l! h# 418 nic-l! ;

\ =========================================================================
\ Memory that the card reads and writes. Offsets count from an address on a
\ 4 KiB boundary.
\ =========================================================================

d# 256 constant #ring                  \ entries of every ring
h# 1000 constant /rx-buf

: keep-warm ( -- offset ) 0 ;
: rx-ring   ( -- offset ) h# 1000 ;
: rx-status ( -- offset ) h# 1400 ;
: byte-counts ( queue -- offset ) h# 280 * h# 1800 + ;
: tx-ring   ( ring -- offset ) h# 8000 * h# 8000 + ;
: cmd-buf   ( -- offset ) h# 20000 ;
: tx-buf    ( slot -- offset ) h# 7 and h# 1000 * h# 21000 + ;
: fw-buf    ( -- offset ) 0 tx-buf ;   \ not in use at the same time
h# 8000 constant /fw-buf
: rx-buf    ( slot -- offset ) /rx-buf * h# 29000 + ;
h# 129000 constant /dma

: dma-align ( -- )
  dma-dev negate h# fff and
  dup dma-base + to dma-base  dma-dev + to dma-dev
;
: >mem ( offset -- addr ) dma-base + ;
: >dev ( offset -- devaddr ) dma-dev + ;

\ =========================================================================
\ Start and stop
\ =========================================================================

: card-ready? ( -- flag )
  h# 400000 0 r-set
  h# 400000 h# 400000 0 2 r-wait dup if h# 20 h# 88 r-set then
;

: card-prepare ( -- ok? )
  card-ready? if true exit then
  h# 80000000 h# 250 r-set  1 ms
  d# 10 0 do
    h# 8000000 0 r-set
    d# 50 0 do
      card-ready? if true unloop unloop exit then
    loop
    d# 25 ms
  loop
  false
;

: card-reset ( -- ) h# 80 h# 20 r-set d# 6 ms ;

\ Power up the parts we need, and keep them awake
: card-power ( -- ok? )
  h# 20000000 h# 100 r-set
  h# 800000 h# 100 r-set
  h# ffff0000 h# 240 r-set
  h# 80000 0 r-set
  2 h# 3c r-set
  4 h# 24 r-set
  1 1 h# 24 d# 30 r-wait 0= if false exit then
  8 h# 24 r-set
  h# 11 1 h# 24 d# 30 r-wait 0= if false exit then
  h# 200 h# 3004 p-l!  1 ms
  h# 800 h# 3010 p-set
  h# 10000000 h# 301c p-l!
  true
;

0 value phy-sku                        \ radio type, from the firmware file

: card-config ( -- )
  h# 3000000 h# 300c p-clr
  0 nic-l@ h# ff0f invert and
  h# 28 nic-l@ h# f and or             \ stepping
  phy-sku 3 and d# 10 lshift or
  phy-sku 2 rshift 3 and d# 14 lshift or
  phy-sku 4 rshift 3 and d# 12 lshift or
  h# 200 or 0 nic-l!
  h# 400000 h# 300c p-set
;

0 value rx-next

: rx-start ( -- )
  0 rx-status >mem d# 16 rot fill
  #ring 0 do i rx-buf >dev 8 rshift rx-ring i 4 * + >mem desc-l! loop
  rx-ring h# 410 nic-sync
  0 h# 1c00 nic-l!  0 h# 1c08 nic-l!  0 h# 1c10 nic-l!
  0 h# 1bcc nic-l!  0 h# 1bc8 nic-l!
  rx-ring >dev 8 rshift h# 1bc4 nic-l!
  rx-status >dev 4 rshift h# 1bc0 nic-l!
  h# 80801114 h# 1c00 nic-l!           \ 256 buffers of 4 KiB
  h# 40 4 nic-b!
  0 to rx-next
  #ring 8 - h# 1bc8 nic-l!
;

3 constant #tx-rings                   \ commands, scan, frames
5 constant data-queue
create ring-queues 0 c, 1 c, data-queue c,
: ring>queue ( ring -- queue ) ring-queues + c@ ;

create tx-slots #tx-rings cells allot
: tx-slot ( ring -- addr ) cells tx-slots + ;

: tx-prepare ( -- )
  0 h# a02c10 p-l!
  keep-warm >dev 4 rshift h# 197c nic-l!
  #tx-rings 0 do
    0 i tx-slot !
    i tx-ring >mem h# 8000 0 fill
    i tx-ring >dev 8 rshift  i ring>queue 4 * h# 19d0 + nic-l!
  loop
  0 byte-counts >mem h# 5000 0 fill
  h# 40001 h# a02da8 p-set
  h# 800fffff h# a8 r-set
;

: queue-status ( queue -- reg )
  dup d# 20 < if 4 * h# a02d0c + else d# 20 - 4 * h# a02f34 + then
;

0 value sched-base

\ After the firmware has started: the transmit scheduler and its first
\ queue, which carries the commands
: tx-start ( -- )
  h# a02c00 p-l@ to sched-base
  h# 81c h# 600 do 0 sched-base i + sram! 4 +loop
  0 byte-counts >dev d# 10 rshift h# a02c08 p-l!
  0 h# a02e44 p-l!
  0 h# a02e54 p-l!
  h# 80000 0 queue-status p-l!
  1 h# a02e48 p-clr
  0 h# 460 nic-l!
  0 h# a02c68 p-l!
  0 sched-base h# 600 + sram!
  h# 400040 sched-base h# 604 + sram!
  h# 17f001f 0 queue-status p-l!
  1 h# a02e54 p-l!
  h# ff h# a02c10 p-l!
  8 0 do h# 80000008 i h# 20 * h# 1d00 + nic-l! loop
  2 h# 1e98 r-set
  h# 800 h# 3010 p-clr
;

: nic-reset ( -- )
  0 h# c nic-l!
  0 h# a02c10 p-l!
  8 0 do 0 i h# 20 * h# 1d00 + nic-l! loop
  0 h# 1c00 nic-l!
  h# 200 h# 20 r-set                   \ stop reading and writing memory
  h# 100 h# 100 h# 20 d# 10 r-wait drop
  h# 200 h# 3008 p-l!
  8 h# 24 r-clr
  card-reset
  4 h# 24 r-clr
;

\ =========================================================================
\ The firmware file: a header, then parts with type and length
\ =========================================================================

0 value fw-adr
0 value fw-len
0 value fw-image                       \ type of the parts to load
0 value /power-cmd                     \ for the limits of the transmitter
create calib-triggers 4 cells allot    \ two for each image

: fw-find ( -- ok? )
  fw-adr if true exit then
  cbfs-file-xt 0= if false exit then
  " iwlwifi-7265D" cbfs-file-xt execute 0= if
    ." Wi-Fi: no firmware for the card in the boot flash" cr false exit
  then
  to fw-len to fw-adr
  fw-adr 4 + desc-l@ h# 0a4c5749 = dup 0= if
    0 to fw-adr ." Wi-Fi: this is not a firmware file" cr
  then
;

\ Call a word for every part: ( data len type -- )
0 value part-xt
: fw-parts ( xt -- )
  to part-xt
  fw-len d# 88                         ( end offset )
  begin 2dup 8 + u>= while
    dup fw-adr + dup 8 + swap dup 4 + desc-l@ swap desc-l@
                                       ( end offset data len type )
    over >r part-xt execute
    r> 3 + 3 invert and 8 + +
  repeat
  2drop
;

: fw-setting ( data len type -- )
  nip case
    d# 23 of desc-l@ to phy-sku endof
    \ What the firmware can do: words with flags, after the number of the word.
    \ Newer ones want more behind the limits, but take zeros for it.
    d# 29 of                           ( data )
      dup desc-l@ 1 = swap 4 + desc-l@ h# 2000 and 0<> and if
        d# 44 to /power-cmd
      then
    endof
    d# 30 of
      dup desc-l@ 2 = swap 4 + desc-l@ h# 100000 and 0<> and if
        /power-cmd d# 40 max to /power-cmd
      then
    endof
    d# 22 of                           ( data )
      dup desc-l@ 1 and 2* cells calib-triggers +
      over 4 + desc-l@ over !  over 8 + desc-l@ over cell+ ! 2drop
    endof
    nip
  endcase
;

\ Send a piece from fw-buf to an address in the card
: fw-chunk ( dest len -- ok? )
  fw-buf over nic-sync
  h# ffffffff h# 10 nic-l!
  0 h# 1e20 nic-l!
  swap h# 19c8 nic-l!
  fw-buf >dev h# 1948 nic-l!
  h# 194c nic-l!
  h# 101003 h# 1e28 nic-l!
  h# 80100000 h# 1e20 nic-l!
  d# 2000 0 do
    h# 10 nic-l@ 3 and if h# ffffffff h# 10 nic-l! true unloop exit then
    1 ms
  loop
  false
;

0 value sec-adr
0 value sec-dest
0 value sec-left
true value sec-ok?

: fw-section ( data len type -- )
  fw-image <> if 2drop exit then
  over desc-l@ h# ffff0000 u>= if 2drop exit then     \ a separator
  4 - to sec-left
  dup desc-l@ to sec-dest
  4 + to sec-adr
  begin sec-left sec-ok? and while
    sec-left /fw-buf min               ( n )
    sec-adr fw-buf >mem 2 pick move
    sec-dest h# 40000 h# 58000 within dup if 1 h# a01ff8 p-set then
    over sec-dest swap fw-chunk to sec-ok?
    if 1 h# a01ff8 p-clr then
    dup sec-dest + to sec-dest
    dup sec-adr + to sec-adr
    sec-left swap - to sec-left
  repeat
;

\ =========================================================================
\ Receive: replies to commands, notifications, and frames
\ =========================================================================

defer wifi-input ( frame len -- )
: ignore-frame ( frame len -- ) 2drop ;
' ignore-frame to wifi-input

0 value rx-channel
0 value rx-signal                      \ dBm, below zero
0 value rx-stamp                       \ when, by the clock of the card

0 value fw-dead?
0 value fw-errors                      \ address of its error report
0 value alive?
0 value init-done?
0 value scan-done?
0 value tx-status
0 value tx-done?
0 value on-channel?

0 value reply
0 value reply-len
false value replied?

\ Results of the calibration, kept for the second image: length and data
h# 4000 constant /calib
0 value calib-mem
0 value calib-len

: keep-calib ( adr len -- )
  \ type and length of the result, then its data
  over 2+ desc-w@ 4 + min
  calib-len over + 4 + /calib > if 2drop exit then
  dup calib-mem calib-len + desc-l!
  tuck calib-mem calib-len + 4 + swap move
  4 + calib-len + to calib-len
;

: got-alive ( adr len -- )
  drop
  dup desc-w@ h# cafe = to alive?
  d# 20 + desc-l@ to fw-errors
;

: got-mpdu ( adr len -- )
  over desc-w@ dup 4 + rot > if 2drop exit then  ( adr n )
  \ The status behind the frame: received without errors?
  2dup + 4 + desc-l@ 3 and 3 = if swap 4 + swap wifi-input else 2drop then
;

: got-phy ( adr len -- )
  drop
  dup 4 + desc-l@ to rx-stamp
  dup d# 22 + desc-w@ to rx-channel
  \ Signal at both antennas, as a positive number; zero is no signal
  dup d# 28 + c@ swap d# 29 + c@
  dup 0= if drop dup then over 0= if nip dup then
  min negate to rx-signal
;

: rx-notif ( adr len cmd -- )
  case
    h# 01 of got-alive endof
    h# 04 of 2drop true to init-done? endof
    h# 2a of                           \ time on a channel begins or ends
      drop dup d# 16 + desc-l@ 1 = swap d# 20 + desc-l@ 0<> and
      if true to on-channel? then
    endof
    h# 6b of keep-calib endof
    h# 6d of 2drop true to scan-done? endof
    h# c0 of got-phy endof
    h# c1 of got-mpdu endof
    >r 2drop r>
  endcase
;

\ A frame was sent: its status is behind the header of the reply
: got-tx-status ( adr len -- )
  d# 40 < if drop else d# 36 + desc-w@ to tx-status then
  true to tx-done?
;

: rx-packet ( packet len -- )
  4 - 0 max                            ( packet len )
  over 6 + desc-w@ h# 8000 and if
    over 4 + c@ >r swap 8 + swap r> rx-notif exit
  then
  over 7 + c@ h# 1f and if             \ from a queue for frames
    over 4 + c@ h# 1c = if swap 8 + swap got-tx-status else 2drop then
    exit
  then
  h# 800 min dup to reply-len
  swap 8 + reply rot move
  true to replied?
;

: rx-buffer ( addr -- )
  0                                    ( addr offset )
  begin dup /rx-buf 8 - < while
    2dup + desc-l@
    dup h# 55550000 = if 3drop exit then
    h# 3fff and dup 4 < if 3drop exit then
    2dup + /rx-buf 4 - > if 3drop exit then
    >r 2dup + r@ rx-packet
    r> 4 + h# 3f + h# 3f invert and +
  repeat
  2drop
;

create err-regs 0 c, 4 c, 8 c, d# 12 c, d# 16 c, d# 20 c, d# 24 c, d# 28 c,

: .fw-error ( interrupts -- )
  ." Wi-Fi: the firmware of the card has stopped, " u.
  fw-errors if
    ." :" 8 0 do space fw-errors err-regs i + c@ + sram@ u. loop
  then cr
;

: rx-poll ( -- )
  8 nic-l@ dup 8 nic-l!
  fw-dead? 0= over h# 22000000 and 0<> and if
    true to fw-dead? dup .fw-error
  then drop
  begin
    rx-status d# 16 nic-sync
    rx-status >mem desc-w@ h# ff and rx-next <>
  while
    rx-next rx-buf dup /rx-buf nic-sync
    rx-next 1+ h# ff and to rx-next
    >mem rx-buffer
    rx-next 1- 0 max h# f8 and h# 1bc8 nic-l!
  repeat
;

\ =========================================================================
\ Commands
\ =========================================================================

0 value cmd-len

: b> ( byte -- ) cmd-buf >mem cmd-len + c! cmd-len 1+ to cmd-len ;
: w> ( u16 -- ) wbsplit swap b> b> ;
: l> ( u32 -- ) lwsplit swap w> w> ;
: bytes> ( addr len -- ) 0 ?do dup c@ b> 1+ loop drop ;
: zeros> ( n -- ) 0 ?do 0 b> loop ;

: <cmd ( -- ) 8 to cmd-len ;

\ Describe up to three pieces of memory in the next slot of a ring
0 value tfd-offset
0 value tfd-count

: tfd-start ( ring -- )
  dup tx-slot @ d# 128 * swap tx-ring + to tfd-offset
  tfd-offset >mem d# 128 0 fill
  0 to tfd-count
;

: tfd+ ( offset len -- )
  dup 0= if 2drop exit then
  tfd-count 6 * tfd-offset + 4 + >mem >r
  4 lshift wbsplit r@ 5 + c! r@ 4 + c!
  >dev r> desc-l!
  tfd-count 1+ to tfd-count
;

: tfd-send ( ring -- )
  tfd-count tfd-offset >mem 3 + c!
  tfd-offset d# 128 nic-sync
  dup tx-slot dup @ 1+ h# ff and dup rot !
  swap ring>queue 8 lshift or h# 460 nic-l!
;

\ Send the command and wait for the reply
: cmd> ( command group -- ok? )
  fw-dead? if 2drop false exit then
  cmd-buf >mem >r
  r@ 1+ c! r@ c!
  0 tx-slot @ r@ 2+ c! 0 r@ 3 + c!     \ queue and slot, which come back
  cmd-len 8 - wbsplit r@ 5 + c! r@ 4 + c!
  0 r@ 6 + c! 0 r> 7 + c!
  cmd-buf cmd-len nic-sync
  0 tfd-start cmd-buf cmd-len tfd+
  0 to reply-len false to replied?
  0 tfd-send
  d# 2000 0 do
    rx-poll
    replied? if true unloop exit then
    fw-dead? if false unloop exit then
    1 ms
  loop
  ." Wi-Fi: no answer to command " cmd-buf >mem c@ u. cr
  false
;

: cmd1> ( command -- ok? ) 1 cmd> ;

\ For commands that answer with a status
: cmd-status> ( command -- ok? )
  cmd1> if reply desc-l@ h# ff and 1 = else false then
;

: sf-config ( state -- ok? )
  <cmd l> d# 4096 l> d# 8192 l>
  d# 10 0 do d# 1000000 l> loop
  5 0 do d# 400 l> d# 160 l> loop
  h# d1 cmd1>
;

: phy-config ( image -- ok? )
  <cmd phy-sku l> 2* cells calib-triggers + dup @ l> cell+ @ l>
  h# 6a cmd1>
;

: bt-config ( -- ok? ) <cmd 1 l> h# 10 l> h# 9b cmd1> ;
: antennas  ( -- ok? ) <cmd 3 l> h# 98 cmd1> ;

\ The address is in the first section of the card's memory
: read-mac ( -- ok? )
  <cmd 0 b> 0 b> 0 w> 0 w> h# 80 w> h# 88 cmd1> 0= if false exit then
  reply 6 + desc-w@ if false exit then
  reply-len d# 56 < if false exit then
  6 0 do reply 8 + h# 2a + i 1 xor + c@ nic-mac i + c! loop
  publish-address true
;

\ Give the results of the calibration to the second image. Those that come
\ in groups arrive with the last group first, and go back the other way.
: send-calib ( type -- ok? )
  0 calib-len                          ( type 0 end )
  begin dup while
    \ find the last record before end
    0 begin                            ( type 0 end pos )
      dup calib-mem + desc-l@ 4 + over + 2 pick <
    while
      dup calib-mem + desc-l@ 4 + +
    repeat
    nip                                ( type 0 pos )
    dup calib-mem + 4 + desc-w@ 3 pick = if
      <cmd dup calib-mem + dup 4 + swap desc-l@ bytes>
      h# 6c cmd1> 0= if 3drop false exit then
    then
  repeat
  3drop true
;

: calib> ( -- ok? )
  1 send-calib 0= if false exit then
  2 send-calib 0= if false exit then
  4 send-calib 0= if false exit then
  5 send-calib
;

: wait-for ( xt ms -- ok? )
  0 ?do
    rx-poll
    dup execute if drop true unloop exit then
    fw-dead? if drop false unloop exit then
    1 ms
  loop
  drop false
;

: is-alive? ( -- flag ) alive? ;
: is-init? ( -- flag ) init-done? ;
: is-scanned? ( -- flag ) scan-done? ;

: fw-start ( type -- ok? )
  to fw-image false to joined?
  reply 0= if h# 800 alloc-mem to reply then
  false to alive? false to fw-dead? 0 to fw-errors
  card-prepare 0= if ." Wi-Fi: the card is not ready" cr false exit then
  card-reset
  card-prepare drop
  card-power 0= if ." Wi-Fi: the card does not wake up" cr false exit then
  0 h# c nic-l!  h# ffffffff 8 nic-l!
  2 h# 5c nic-l!  4 h# 5c nic-l!
  card-config rx-start tx-prepare
  true to sec-ok?
  ['] fw-section fw-parts
  sec-ok? 0= if ." Wi-Fi: cannot load the firmware" cr false exit then
  0 h# 20 nic-l!
  ['] is-alive? d# 2000 wait-for 0= if
    ." Wi-Fi: the firmware does not start" cr false exit
  then
  tx-start true
;

: radio-calibrate ( -- ok? )
  0 to calib-len false to init-done?
  d# 20 fw-start 0= if false exit then
  bt-config 0= if false exit then
  read-mac 0= if ." Wi-Fi: cannot read the address" cr false exit then
  antennas 0= if false exit then
  1 phy-config 0= if false exit then
  ['] is-init? d# 3000 wait-for
  dup 0= if ." Wi-Fi: the calibration failed" cr then
;

\ How strong each antenna may send in five frequency ranges, in 1/8 dBm.
\ Chromebooks have this in their VPD, as hexadecimal digits: four sets of ten
\ bytes. The first one is for general use.
d# 10 constant #limits
create limits #limits allot

: hex-byte ( addr -- byte true | false )
  0 2 0 do                             ( addr n )
    over i + c@ h# 10 digit 0= if 3drop false unloop exit then
    swap 4 lshift or
  loop
  nip true
;

: find-limits ( -- flag )
  vpd-find-xt 0= if false exit then
  " wifi_sar" vpd-find-xt execute 0= if false exit then
  d# 80 < if drop false exit then
  #limits 0 do                         ( addr )
    dup i 2* + hex-byte 0= if drop false unloop exit then
    \ 0 would be no limit that makes sense
    dup 0= if 2drop false unloop exit then
    limits i + c!
  loop
  drop true
;

: limit-power ( -- ok? )
  find-limits 0= if true exit then
  <cmd 2 l> 0 l> 8 zeros>              \ for each antenna
  #limits 0 do limits i + c@ w> loop
  /power-cmd d# 36 max d# 36 - zeros>
  h# 9f cmd1>
;

\ Let a queue send for a station
: queue-start ( station tid fifo queue -- ok? )
  dup 8 lshift h# 460 nic-l!
  <cmd 0 b> 3 roll b> rot b> b> 1 b> 0 b> b> d# 64 b> 0 l> h# 1d cmd1>
;

\ A station of our own, for frames sent during a scan
: aux-station ( -- ok? )
  1 8 5 1 queue-start 0= if false exit then
  <cmd 0 w> h# ffff w> 4 l> 8 zeros> 1 b> 0 b> 0 w>
  d# 20 zeros> 2 l>
  h# 18 cmd-status>
;

: radio-config ( -- ok? )
  3 sf-config 0= if false exit then
  antennas 0= if false exit then
  calib> 0= if false exit then
  0 phy-config 0= if false exit then
  bt-config 0= if false exit then
  <cmd 0 l> 0 5 cmd> 0= if false exit then       \ queues are ours to assign
  aux-station 0= if false exit then
  0 0 1 data-queue queue-start 0= if false exit then
  <cmd 0 l> h# 77 cmd1> 0= if false exit then    \ do not save power
  \ Country unknown: the card finds out where it is
  <cmd " ZZ" bytes> h# 10 b> 0 b> d# 24 zeros> h# c8 cmd1> 0= if false exit then
  limit-power
;

: radio-start ( -- ok? )
  fw-find 0= if false exit then
  /dma h# 1000 + nic-alloc 0= if false exit then
  dma-align
  ['] fw-setting fw-parts
  calib-mem 0= if /calib alloc-mem to calib-mem then
  radio-calibrate 0= if nic-reset false exit then
  nic-reset
  d# 19 fw-start 0= if nic-reset false exit then
  radio-config dup 0= if nic-reset then
;

\ The first image is enough to read the address
: radio-address ( -- )
  cbfs-file-xt 0= if exit then
  " iwlwifi-7265D" cbfs-file-xt execute 0= if exit then 2drop
  fw-find 0= if exit then
  /dma h# 1000 + nic-alloc 0= if exit then
  dma-align
  ['] fw-setting fw-parts
  d# 20 fw-start if bt-config if read-mac drop then then
  nic-reset nic-free
;

\ =========================================================================
\ Looking for networks
\ =========================================================================

create channels
  1 c, 2 c, 3 c, 4 c, 5 c, 6 c, 7 c, 8 c, 9 c, d# 10 c, d# 11 c, d# 12 c,
  d# 13 c, d# 36 c, d# 40 c, d# 44 c, d# 48 c, d# 52 c, d# 56 c, d# 60 c,
  d# 64 c, d# 100 c, d# 104 c, d# 108 c, d# 112 c, d# 116 c, d# 120 c,
  d# 124 c, d# 128 c, d# 132 c, d# 136 c, d# 140 c, d# 144 c, d# 149 c,
  d# 153 c, d# 157 c, d# 161 c, d# 165 c,
d# 38 constant #channels

: probe-request ( -- )
  0 w> d# 26 w>                        \ header and empty name
  d# 26 w> d# 16 w>  d# 42 w> d# 10 w>  0 l>
  h# 40 w> 0 w>
  6 0 do h# ff b> loop  nic-mac 6 bytes>  6 0 do h# ff b> loop
  0 w> 0 w>
  " "(01 08 82 84 8b 96 0c 12 18 24 32 04 30 48 60 6c)" bytes>
  " "(01 08 8c 12 98 24 b0 48 60 6c)" bytes>
  d# 512 d# 52 - zeros>
;

\ Listen on every channel; what is heard goes to wifi-input
: radio-scan ( -- ok? )
  <cmd 0 l> #channels b> d# 10 b> d# 110 b> d# 44 b> d# 90 b> 0 b>
  h# 1b7 w>                            \ both antennas
  h# 83 l>                             \ report all, only listen, stay longer
  0 l> 0 l> 1 l> h# 44 l>
  h# 3000 l> h# 420a l> 1 l>
  h# 3000 l> h# 400d l> 1 l>
  d# 680 zeros>
  2 l> 1 l> 0 l>
  h# 1010000 l> 0 l>
  h# 10000 l> h# 10000 l>
  #channels 0 do h# 10000000 l> channels i + c@ w> 1 w> 0 l> loop
  d# 40 #channels - d# 12 * zeros>
  probe-request
  false to scan-done?
  h# 51 cmd1> 0= if false exit then
  ['] is-scanned? d# 15000 wait-for
;

\ =========================================================================
\ Joining a network. Everything has the number 0: the network interface
\ ("MAC"), the use of a channel ("PHY"), the binding of the two, and the
\ station that is the access point.
\ =========================================================================

\ What wifi.fs knows from the last beacon of the access point
create ap-bssid 6 allot
0 value ap-channel
0 value ap-interval                    \ in units of 1024 us
0 value ap-dtim-count
0 value ap-dtim-period
0 value ap-stamp                       \ rx-stamp of the beacon
0 value ap-time-lo                     \ clock of the access point
0 value ap-time-hi
0 value ap-aid                         \ our number there

: band-2? ( -- flag ) ap-channel d# 14 <= ;

: ac> ( cwmin cwmax aifs fifo -- )
  >r rot w> swap w> b> 1 r> lshift b> 0 w>
;

: dtim-offset ( -- us ) ap-dtim-count ap-interval * d# 1024 * ;

: mac-context ( action -- ok? )
  <cmd 0 l> dup l> 5 l> 0 l>
  nic-mac 6 bytes> 0 w>  ap-bssid 6 bytes> 0 w>
  h# f l> h# 15 l>                     \ rates for acknowledgements
  0 l> 0 l> band-2? if 0 else h# 10 then l>
  h# 5c l>                             \ groups and beacons, not decrypted
  0 l>
  d# 15 d# 1023 7 0 ac>  d# 15 d# 1023 3 1 ac>
  7 d# 15 2 2 ac>  3 7 2 3 ac>  8 zeros>
  2 = if                               ( )
    1 l>  ap-stamp dtim-offset + l>
    ap-time-lo dtim-offset + h# ffffffff and
    dup l> ap-time-lo u< if 1 else 0 then ap-time-hi + l>
    ap-interval l> 0 l>
    ap-interval ap-dtim-period * l>
    0 l> d# 10 l> ap-aid l> ap-stamp l> 4 zeros>
  else
    d# 48 zeros>
  then
  h# 28 cmd1>
;

: phy-context ( action -- ok? )
  <cmd 0 l> l> 0 l> 0 l>
  band-2? if 1 else 0 then b> ap-channel b> 0 w>
  3 l> h# 2806 l> 0 l> 0 l>
  8 cmd1>
;

: station ( modify? -- ok? )
  <cmd if 1 else 0 then dup b> 0 b> h# ffff w> 0 l>
  ap-bssid 6 bytes> 0 w>
  0 b> if h# 82 else 0 then b> 0 w>    \ queues and aggregation
  0 l> h# 3c020000 l> 8 zeros>
  ap-aid w> 0 w>
  1 data-queue lshift l>
  h# 18 cmd-status>
;

\ Stay on the channel while we talk to the access point
: is-on-channel? ( -- flag ) on-channel? ;
: hold-channel ( units -- ok? )
  false to on-channel?
  <cmd 0 l> 1 l> 0 l> 0 l> d# 100 l> 0 l> 1 l> l>
  1 b> 0 b> h# 803 w>
  h# 29 cmd1> 0= if false exit then
  ['] is-on-channel? d# 500 wait-for
;

: radio-join ( -- ok? )
  0 to ap-aid true to joined?
  1 phy-context 0= if false exit then
  1 mac-context 0= if false exit then
  <cmd 0 l> 1 l> 0 l> -1 l> -1 l> 0 l> h# 2b cmd1> 0= if false exit then
  reply desc-l@ if false exit then
  false station 0= if false exit then
  d# 3000 hold-channel                 \ WPA3 can take a while
;

create full-on-times
  d# 2016 w, d# 320 w, d# 2016 w, d# 320 w, d# 10016 w, d# 2016 w,
  d# 2016 w, d# 320 w, d# 2016 w, d# 320 w,

\ The access point has accepted us
: radio-associated ( -- ok? )
  true station 0= if false exit then
  2 mac-context 0= if false exit then
  <cmd 1 l> d# 4096 l> d# 4096 l>
  d# 10 0 do d# 1000000 l> loop
  d# 10 0 do full-on-times i 2* + w@ l> loop
  h# d1 cmd1> 0= if false exit then
  <cmd 1 b> 0 b> 0 b> 1 b> ap-bssid 6 bytes> 0 w> h# d0 cmd1> drop
  <cmd 0 l> 0 w> d# 25 w> d# 32 zeros> h# a9 cmd1> 0= if false exit then
  <cmd 0 l> d# 128 l> 0 l> 3 0 do -1 l> 0 l> 0 l> loop h# 2c cmd1>
;

\ Sending. The slowest rate that every access point has to support is good
\ enough for the little that we send.
: is-sent? ( -- flag ) tx-done? ;

\ The command starts with its own header and has room for the frame at 60
0 value tx-cmd
0 value tx-len
0 value tx-mgmt?

: txc! ( byte offset -- ) tx-cmd + c! ;
: txl! ( u32 offset -- ) tx-cmd + desc-l! ;

: tx-count! ( n slot -- )              \ length, for the scheduler
  2* data-queue byte-counts + >mem swap wbsplit 2 pick 1+ c! swap c!
;

: radio-tx ( frame len -- ok? )
  fw-dead? if 2drop false exit then
  to tx-len                            ( frame )
  dup c@ h# c and 0= to tx-mgmt?
  2 tx-slot @ tx-buf dup >mem to tx-cmd          ( frame offset )
  tx-cmd d# 60 0 fill
  h# 1c 0 txc!  2 tx-slot @ 2 txc!  data-queue 3 txc!
  tx-len wbsplit 5 txc! 4 txc!
  over 4 + c@ 1 and if h# 3000 else h# 3008 then 8 txl!      \ acknowledged?
  h# 400d d# 16 txl!                   \ 6 Mbit/s
  h# ffffffff d# 44 txl!
  dup d# 12 + >dev d# 48 txl!
  3 d# 53 txc!  d# 15 d# 54 txc!
  tx-mgmt? if 8 d# 55 txc! 3 d# 56 txc! then
  swap tx-cmd d# 60 + tx-len move      ( offset )
  dup tx-len d# 60 + nic-sync
  \ With the checksum and a delimiter, in units of 32 bits
  tx-len d# 11 + 2 rshift 2 tx-slot @ 2dup tx-count!
  dup d# 64 < if d# 256 + tx-count! else 2drop then
  data-queue byte-counts h# 280 nic-sync
  2 tfd-start
  dup d# 20 tfd+
  dup d# 20 + d# 64 tfd+
  d# 84 + tx-len d# 24 - tfd+
  false to tx-done? 0 to tx-status
  2 tfd-send
  ['] is-sent? d# 300 wait-for if tx-status h# ff and 1- 2 u< else false then
;

headerless

fload wifi.fs

fload pci-nic-methods.fs

fload wifi-methods.fs

: iwm-init ( -- )
  h# 10 h# 2000 nic-map-bar to nic-regs
  wifi-setup
;

iwm-init

end0
