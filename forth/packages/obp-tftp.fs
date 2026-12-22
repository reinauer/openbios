\ tag: tftp support package
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

" /packages" find-device

\ 
\ IEEE 1275 obp-tftp package
\ Note: OpenBIOS currently has no network/MAC packet RX/TX driver
\ (xmit-packet / poll-packet and network device read/write are unimplemented),
\ so load reports failure until a NIC driver provides packet I/O.
\ 

new-device
  " obp-tftp" device-name
  external
  : open ( -- okay? )
    true
  ;
  : close ( -- )
  ;
  : load ( addr -- len )
    drop
    ." obp-tftp: no network packet driver available" cr
    -1 throw
  ;

finish-device

\ clean up afterwards
device-end
