\ tag: methods wireless network drivers have besides those of Ethernet
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

external

\ Look for networks. Get the results with network.
: scan ( -- n ) find-nets ;

\ Signal in dBm below zero; security as in wifi.fs
: network ( n -- name len channel signal security )
  >net dup >r net-name r@ net-channel@ r@ net-signal@ r> net-sec@
;

: connect ( name len key -- error ) wl-join ;
: connect-stored ( -- error ) join-stored ;

\ With the argument "scan" the card only looks for networks. With "address"
\ it only makes the property local-mac-address, and does not stay open.
overload
: open ( -- flag )
  my-args " address" rot over = if comp 0= else 3drop false then if
    nic-open? 0= nic-regs 0<> and if nic-bus-master radio-address then
    false exit
  then
  my-args " scan" rot over = if comp 0= else 3drop false then
  0= if
    \ Somebody else may have opened it to look for networks
    nic-open? wl-up? 0= and if join-net 0= if false exit then then
    open exit
  then
  nic-open? if true exit then
  nic-regs 0= if false exit then
  nic-bus-master
  my-self to nic-self
  radio-open dup to nic-open?
  dup 0= if nic-free then
;

headerless

: wifi-setup ( -- )
  " wireless" device-name
  " network" device-type
  " wifi" nic-alias
  0 0 " address-from-card" property
  quiesce-add-xt ?dup if cur-phandle swap execute then
;
