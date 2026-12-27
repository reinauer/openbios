\ A wireless card for the tests: the frames go to tests/wifiap.py over an
\ Ethernet card. The rest is what the drivers of real cards use.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version2

fload ../../drivers/net/pci-nic.fs

0 value ether                          \ the Ethernet card
0 value fw-dead?
false value joined?
defer wifi-input ( frame len -- )
0 value rx-channel
0 value rx-signal
0 value rx-stamp

create ap-bssid 6 allot
0 value ap-channel
0 value ap-interval
0 value ap-dtim-count
0 value ap-dtim-period
0 value ap-stamp
0 value ap-time-lo
0 value ap-time-hi
0 value ap-aid
: band-2? ( -- flag ) ap-channel d# 14 <= ;

h# 600 constant /air
0 value air-in
0 value air-out

\ 14 bytes for Ethernet, channel, signal, length, frame
: rx-poll ( -- )
  begin
    air-in /air " read" ether $call-method dup d# 18 >
  while
    drop
    air-in d# 12 + c@ h# 88 = air-in d# 13 + c@ h# b5 = and if
      air-in d# 14 + c@ to rx-channel
      air-in d# 15 + c@ negate to rx-signal
      air-in d# 18 + air-in d# 17 + c@ air-in d# 16 + c@ bwjoin wifi-input
    then
  repeat
  drop
;

: wait-for ( xt ms -- ok? )
  get-msecs +
  begin
    rx-poll
    over execute if 2drop true exit then
    get-msecs over - 0>=
  until
  2drop false
;

" open-dev"  (find-xt) value open-dev-xt
" close-dev" (find-xt) value close-dev-xt

: nic-reset ( -- )
  ether if ether close-dev-xt execute 0 to ether then false to joined?
;

: radio-start ( -- ok? )
  air-in 0= if /air alloc-mem to air-in /air alloc-mem to air-out then
  nic-mac 6 h# 02 fill
  " air" open-dev-xt execute dup to ether 0<>
;

: radio-address ( -- ) nic-mac 6 h# 02 fill publish-address ;

: never ( -- flag ) false ;
: radio-scan ( -- ok? ) ['] never d# 400 wait-for drop true ;
: radio-join ( -- ok? ) true to joined? true ;
: radio-associated ( -- ok? ) true ;

: radio-tx ( frame len -- ok? )
  my-parent drop                       \ real cards need their instance
  air-out h# 40 0 fill
  air-out 6 h# ff fill  air-out 6 + 6 h# 02 fill
  h# 88 air-out d# 12 + c!  h# b5 air-out d# 13 + c!
  ap-channel air-out d# 14 + c!
  dup wbsplit air-out d# 16 + c! air-out d# 17 + c!
  tuck air-out d# 18 + swap move
  d# 18 + h# 40 max air-out swap " write" ether $call-method 0>
;

\ There is no PCI card
: nic-bus-master ( -- ) ;
1 to nic-regs

fload ../../drivers/net/wifi.fs
fload ../../drivers/net/pci-nic-methods.fs
fload ../../drivers/net/wifi-methods.fs

wifi-setup

fcode-end
