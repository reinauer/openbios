\ tag: USB Ethernet driver, for adapters that follow the ECM standard
\
\ "Ethernet Networking Control Model", a subclass of the USB Communications
\ Device Class (CDC). Adapters often have another configuration with a
\ protocol of their own, so all configurations are searched.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload ../net/pci-nic.fs

h# 200 constant /descs                 \ for the longest configuration
h# 800 constant /packet
d# 16 constant #packets

0 value descs
0 value descs-len
0 value conf                           \ value for SET_CONFIGURATION
0 value control-if
0 value data-if
0 value data-alt                       \ setting with the endpoints
0 value mac-string
0 value ep-notify
0 value notify-mps
0 value ep-in
0 value in-mps
0 value ep-out
0 value out-mps

0 value dev-id
0 value dev-speed
0 value dev-mps

create request 8 allot
create out-toggle 0 ,
0 value rx-queue
0 value notify-queue
0 value tx-len
false value link?

: my-int ( name-str name-len -- n )
  get-my-property if 0 else decode-int nip nip then
;

: ask ( type request value index buf len dir -- ok? )
  >r
  dup wbsplit request 7 + c! request 6 + c!
  rot wbsplit request 5 + c! request 4 + c!
  rot wbsplit request 3 + c! request 2+ c!
  rot request 1+ c!  rot request c!   ( buf len  R: dir )
  dev-id dev-speed dev-mps r> request 8     ( buf len id speed mps dir req 8 )
  7 roll 7 roll " control-transfer" $call-parent 0=
;

: get-descriptor ( value language len -- ok? )
  >r h# 80 6 2swap descs r> 1 ask
;

\ -------------------------------------------------------------------------
\ Search the configurations
\ -------------------------------------------------------------------------

0 value ptr
0 value this-if
0 value this-alt
0 value this-class

: byte@ ( offset -- n ) ptr + c@ ;

: parse-interface ( -- )
  2 byte@ to this-if  3 byte@ to this-alt  5 byte@ to this-class
  this-class 2 = 6 byte@ 6 = and if this-if to control-if then
;

: parse-functional ( -- )              \ of the control interface
  control-if this-if <> if exit then
  2 byte@ case
    h# 6 of 4 byte@ to data-if endof
    h# f of 3 byte@ to mac-string endof
  endcase
;

: parse-endpoint ( -- )
  4 byte@ 5 byte@ bwjoin h# 7ff and    ( mps )
  2 byte@ dup h# f and swap h# 80 and 0<>  ( mps ep in? )
  this-if control-if = if
    if to ep-notify to notify-mps else 2drop then exit
  then
  this-if data-if = 3 byte@ 3 and 2 = and 0= if 3drop exit then
  this-alt to data-alt
  if to ep-in to in-mps else to ep-out to out-mps then
;

: parse ( -- found? )
  -1 to control-if -1 to data-if
  0 to mac-string 0 to ep-in 0 to ep-out 0 to ep-notify
  descs to ptr
  begin
    ptr descs - descs-len < if 0 byte@ 2 >= else false then
  while
    1 byte@ case
      4 of parse-interface endof
      h# 24 of parse-functional endof
      5 of parse-endpoint endof
    endcase
    0 byte@ ptr + to ptr
  repeat
  mac-string 0<> ep-in 0<> and ep-out 0<> and
;

: read-config ( index -- ok? )
  h# 200 + dup 0 9 get-descriptor 0= if drop false exit then
  descs 2+ desc-w@ /descs min to descs-len
  descs 5 + c@ to conf
  0 descs-len get-descriptor
;

: find-config ( -- found? )
  h# 100 0 d# 18 get-descriptor 0= if false exit then
  descs d# 17 + c@ 0 ?do
    i read-config if parse if true unloop exit then then
  loop
  false
;

\ The address is a string with twelve digits
: hex-digit ( char -- n )
  dup [char] A >= if h# df and [char] A - d# 10 + else [char] 0 - then h# f and
;

: read-mac ( -- ok? )
  h# 300 0 4 get-descriptor if descs 2+ desc-w@ else h# 409 then
  h# 300 mac-string + swap d# 26 get-descriptor 0= if false exit then
  6 0 do
    descs 2+ i 4 * + dup c@ hex-digit 4 lshift swap 2+ c@ hex-digit or
    nic-mac i + c!
  loop
  true
;

\ -------------------------------------------------------------------------
\ Start and stop
\ -------------------------------------------------------------------------

: set-interface ( setting interface -- ok? )
  >r >r 1 h# b r> r> 0 0 0 ask
;

\ Packets for our address, broadcasts and all multicasts
: set-filter ( -- )
  h# 21 h# 43 h# e control-if 0 0 0 ask drop
;

\ The adapter tells when a cable is plugged in or removed
: check-link ( -- )
  begin
    notify-queue " poll-intr-queue" $call-parent ?dup
  while                                ( buf len )
    drop
    dup c@ h# a1 = over 1+ c@ 0= and if 2+ c@ 0<> to link? else drop then
  repeat
;

: wait-link ( -- )
  ep-notify 0= if true to link? exit then
  dev-id ep-notify dev-speed notify-mps d# 16 2 d# 8
  " create-intr-queue" $call-parent dup to notify-queue
  0= if true to link? exit then
  d# 500 0 do check-link link? if leave then d# 10 ms loop
;

: nic-reset ( -- )
  notify-queue ?dup if
    " destroy-intr-queue" $call-parent 0 to notify-queue
  then
  rx-queue ?dup if
    " destroy-intr-queue" $call-parent 0 to rx-queue
    0 data-if set-interface drop
  then
;

: nic-start ( -- ok? )
  0 9 conf 0 0 0 0 ask 0= if false exit then
  \ The endpoints start again if the setting changes
  0 data-if set-interface drop
  data-alt data-if set-interface 0= if false exit then
  0 out-toggle !  false to link?
  dev-id ep-in dev-speed in-mps /packet #packets
  " create-bulk-queue" $call-parent dup to rx-queue 0= if false exit then
  set-filter
  wait-link
  true
;

overload : nic-bus-master ( -- ) ;              \ there is no DMA of our own
overload : nic-free ( -- ) ;

external

\ The next packet, or -2 when there is none
: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  notify-queue if check-link then
  rx-queue " poll-bulk-queue" $call-parent
;

: write ( addr len -- actual )
  nic-open? 0= link? 0= or if 2drop -1 exit then
  h# 5ea min dup to tx-len
  dev-id ep-out dev-speed out-mps 0 out-toggle  ( addr len id ep speed mps dir toggle )
  7 roll 7 roll true " bulk-transfer" $call-parent
  if -1 else tx-len then
;

headerless

fload ../net/pci-nic-methods.fs

: usbecm-init ( -- )
  " assigned-address" my-int to dev-id
  " usb-speed" my-int to dev-speed
  " max-packet-size" my-int to dev-mps
  /descs alloc-mem to descs
  find-config if
    read-mac if
      true to nic-regs                 \ it works
      nic-setup
    then
  then
  descs /descs free-mem
;

usbecm-init

end0
