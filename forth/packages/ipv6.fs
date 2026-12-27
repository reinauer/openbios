\ tag: IPv6 for downloads
\
\ This is part of obp-tftp.fs. It is as much of IPv6 as a download needs: the
\ address comes from what routers advertise, and neighbours are found and
\ answered. There is no DHCPv6, and packets with extension headers are ignored.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

d# 16 constant /ip6

/ip6 instance buffer: my-ll            \ for the local network only
/ip6 instance buffer: my-ip6
/ip6 instance buffer: router-ip6
/ip6 instance buffer: dns-ip6
/ip6 instance buffer: peer-ip6
false instance value have-ip6?
false instance value on-link?          \ are those with our prefix neighbours?
false instance value have-router6?
false instance value have-dns6?
false instance value asked-ip6?
d# 1500 instance value ip6-mtu

/ip6 instance buffer: nd-ip            \ the address peer-mac belongs to
false instance value nd-done?

: ip6= ( ip6 ip6 -- flag ) /ip6 comp 0= ;
: ip6! ( from to -- ) /ip6 move ;

\ -------------------------------------------------------------------------
\ Addresses as text
\ -------------------------------------------------------------------------

0 value zeros-at
0 value #zeros

: zeros ( ip6 group -- n )             \ how many are zero from this one on
  0 -rot 8 swap ?do
    dup i 2* + net-w@ if leave then
    swap 1+ swap
  loop
  drop
;

: .ip6 ( ip6 -- )
  8 to zeros-at 1 to #zeros
  8 0 do
    dup i zeros dup #zeros > if to #zeros i to zeros-at else drop then
  loop
  base @ >r hex
  8 0 do
    i zeros-at = if ." :" i 0= if ." :" then then
    i zeros-at dup #zeros + within 0= if
      dup i 2* + net-w@ (.) type
      i 7 < if ." :" then
    then
  loop
  r> base !
  drop
;

0 value groups
0 value gap                            \ where the "::" is, or -1

: hex-group ( str len -- n ok? )
  dup 1 5 within 0= if 2drop 0 false exit then
  base @ >r hex $number r> base !
  if 0 false exit then
  dup h# ffff u<=
;

: parse-ip6 ( str len ip6 -- ok? )
  dup /ip6 erase -rot                  ( ip6 str len )
  0 to groups -1 to gap
  dup 2 < if 3drop false exit then
  over c@ ascii : = if
    over 1+ c@ ascii : <> if 3drop false exit then
    1 /string
  then
  begin dup while
    ascii : left-parse-string          ( ip6 rest rest-len part part-len )
    dup if
      hex-group groups 8 < and 0= if   ( ip6 rest rest-len n )
        2drop 2drop false exit
      then
      3 pick groups 2* + net-w!
      groups 1+ to groups
    else
      2drop
      gap 0>= if 3drop false exit then
      groups to gap
    then
  repeat
  2drop                                ( ip6 )
  gap 0< if drop groups 8 = exit then
  groups 8 = if drop false exit then
  \ Move what is behind the gap to the end
  gap 2* +                             ( from )
  dup d# 16 groups 2* - +              ( from to )
  groups gap - 2* >r
  2dup r> move
  over - erase
  true
;

\ -------------------------------------------------------------------------
\ Sending
\ -------------------------------------------------------------------------

: link-local? ( ip6 -- flag ) net-w@ h# ffc0 and h# fe80 = ;

: ip6-addresses ( dst-ip6 -- )
  dup link-local? over c@ h# ff = or if my-ll else my-ip6 then
  tx d# 22 + ip6!  tx d# 38 + ip6!
;

h# ff value hop-limit

: send-ip6 ( len protocol dst-mac -- )
  h# 86dd ethernet-header              ( len protocol )
  h# 60000000 tx >l3 + net-l!
  tx d# 20 + c!  hop-limit tx d# 21 + c!
  dup tx d# 18 + net-w!
  d# 54 + send-frame
;

: icmp6 ( -- addr ) tx d# 54 + ;

: send-icmp6 ( len dst-mac -- )
  >r
  0 icmp6 2+ net-w!
  0 tx d# 22 + d# 32 sum16 d# 58 + over + icmp6 2 pick sum16
  fold h# ffff xor icmp6 2+ net-w!
  d# 58 r> send-ip6
;

/ip6 instance buffer: group-ip
6 instance buffer: group-mac

: multicast-mac ( ip6 -- mac )
  h# 3333 group-mac net-w!  d# 12 + group-mac 2+ 4 move  group-mac
;

\ ff02::<n>
: all-nodes ( n -- group )
  group-ip /ip6 erase  h# ff02 group-ip net-w!  group-ip d# 15 + c!  group-ip
;

\ Who listens to an address also listens to this group
: solicited ( ip6 -- group )
  1 all-nodes drop  h# 1ff group-ip d# 11 + net-w!
  d# 13 + group-ip d# 13 + 3 move  group-ip
;

\ Tell the network that we listen to the group for our addresses (MLD version
\ 2). There are access points and switches that do not pass on questions for
\ us before that.
: send-report ( -- )
  icmp6 d# 36 erase
  \ A header with the option "router alert", then the report
  h# 3a000502 icmp6 net-l!  h# 100 icmp6 6 + net-w!
  d# 143 icmp6 8 + c!  1 icmp6 d# 14 + net-w!
  4 icmp6 d# 16 + c!  my-ll solicited icmp6 d# 20 + ip6!
  h# 16 all-nodes ip6-addresses
  0 tx d# 22 + d# 32 sum16 d# 58 + d# 28 + icmp6 8 + d# 28 sum16
  fold h# ffff xor icmp6 d# 10 + net-w!
  1 to hop-limit  d# 36 0 group-ip multicast-mac send-ip6  h# ff to hop-limit
;

: mac-option ( type addr -- ) tuck c!  1 over 1+ c!  2+ my-mac swap 6 move ;

: send-ns ( -- )
  send-report
  nd-ip solicited ip6-addresses
  icmp6 d# 32 erase  d# 135 icmp6 c!
  nd-ip icmp6 8 + ip6!  1 icmp6 d# 24 + mac-option
  d# 32 group-ip multicast-mac send-icmp6
;

: send-rs ( -- )
  send-report
  2 all-nodes ip6-addresses
  icmp6 d# 16 erase  d# 133 icmp6 c!  1 icmp6 8 + mac-option
  d# 16 group-ip multicast-mac send-icmp6
;

\ -------------------------------------------------------------------------
\ Neighbours and routers
\ -------------------------------------------------------------------------

0 value nd-len
: nd ( -- addr ) rx d# 54 + ;
: nd-end ( -- addr ) nd nd-len + ;

\ Call xt ( option type -- ) for each
: nd-options ( offset xt -- )
  swap nd +                            ( xt option )
  begin dup 8 + nd-end u<= while
    dup 1+ c@ 3 lshift                 ( xt option len )
    dup 0= if 3drop exit then
    2dup + nd-end u> if 3drop exit then
    over dup c@ 4 pick execute +
  repeat
  2drop
;

: na-option ( option type -- ) 2 = if 2+ peer-mac 6 move else drop then ;

: handle-na ( -- )
  nd-len d# 24 < ip6? 0= or if exit then
  nd 8 + nd-ip ip6= 0= if exit then
  rx 6 + peer-mac 6 move
  d# 24 ['] na-option nd-options
  true to nd-done?
;

: handle-ns ( -- )
  nd-len d# 24 < if exit then
  nd 8 + my-ll ip6=  nd 8 + my-ip6 ip6= have-ip6? and  or 0= if exit then
  \ Somebody who wants to have our address does not have one yet
  rx d# 22 + net-w@ 0= if exit then
  nd 8 + tx d# 22 + ip6!  rx d# 22 + tx d# 38 + ip6!
  icmp6 d# 32 erase  d# 136 icmp6 c!  h# 60 icmp6 4 + c!
  nd 8 + icmp6 8 + ip6!  2 icmp6 d# 24 + mac-option
  d# 32 rx 6 + send-icmp6
;

\ The second half of an address that is made from that of the card
: interface-id ( addr -- )
  my-mac over 3 move  my-mac 3 + over 5 + 3 move
  h# fffe over 3 + net-w!
  dup c@ 2 xor swap c!
;

: prefix-option ( option -- )
  dup 1+ c@ 4 <  over 2+ c@ d# 64 <> or  over 3 + c@ h# 40 and 0= or
  over 4 + net-l@ 0= or  over d# 16 + link-local? or if drop exit then
  \ Better one that is known outside than one that is not
  have-ip6? if my-ip6 c@ h# fe and h# fc <> if drop exit then then
  dup d# 16 + my-ip6 8 move  my-ip6 8 + interface-id
  3 + c@ h# 80 and 0<> to on-link?
  true to have-ip6?
;

: ra-option ( option type -- )
  dup 3 = if drop prefix-option exit then
  dup 5 = if drop 4 + net-l@ d# 1280 max d# 1500 min to ip6-mtu exit then
  d# 25 = over 1+ c@ 3 >= and if
    8 + dns-ip6 ip6! true to have-dns6?
  else
    drop
  then
;

: handle-ra ( -- )
  nd-len d# 16 <  rx d# 22 + link-local? 0= or if exit then
  nd 6 + net-w@ if
    rx d# 22 + router-ip6 ip6! true to have-router6?
  then
  d# 16 ['] ra-option nd-options
;

: handle-icmp6 ( -- )
  \ A router lowers the hop limit, so these are from this network
  nd-len 8 <  rx d# 21 + c@ h# ff <> or  nd 1+ c@ or if exit then
  0 rx d# 22 + d# 32 sum16 d# 58 + nd-len + nd nd-len sum16
  fold h# ffff <> if exit then
  nd c@ case
    d# 134 of handle-ra endof
    d# 135 of handle-ns endof
    d# 136 of handle-na endof
  endcase
;

: handle-ip6 ( -- wanted? )
  rx-len d# 54 < if false exit then
  rx d# 14 + c@ 4 rshift 6 <> if false exit then
  rx d# 18 + net-w@ dup to nd-len  d# 54 + rx-len > if false exit then
  rx d# 20 + c@ case
    d# 58 of handle-icmp6 endof
    \ Behind the option "router alert": who listens to groups?
    0 of nd net-w@ h# 3a00 = nd 8 + c@ d# 130 = and if send-report then endof
  endcase
  ip6?
;

\ Is the next header of the received packet this protocol, and is it for us?
: ip6-in? ( protocol -- flag )
  rx d# 20 + c@ =
  rx d# 38 + dup my-ip6 ip6= have-ip6? and swap my-ll ip6= or and
;

\ Get a packet, and answer what is not for a program. True if it is of the kind
\ that we use at the moment.
: poll-frame ( -- wanted? )
  rx /frame " read" $call-parent to rx-len
  rx-len >l3 < if false exit then
  rx d# 12 + net-w@
  dup h# 806 = if drop handle-arp false exit then
  dup h# 86dd = if drop handle-ip6 exit then
  h# 800 = ip6? 0= and
;

: next-hop6 ( -- ip6 )
  peer-ip6 link-local? have-router6? 0= or if peer-ip6 exit then
  on-link? if peer-ip6 my-ip6 8 comp 0= if peer-ip6 exit then then
  router-ip6
;

\ Find the Ethernet address for peer-ip6. Uses tx.
: resolve6 ( -- ok? )
  next-hop6 dup nd-ip ip6= nd-done? and if drop true exit then
  nd-ip ip6!  false to nd-done?  false to arp-done?
  5 0 do
    send-ns d# 1000 set-timer
    begin poll-frame drop nd-done? expired? or until
    nd-done? if leave then
  loop
  nd-done?
;

: init-ip6 ( -- )
  my-ll /ip6 erase  h# fe80 my-ll net-w!  my-ll 8 + interface-id
;

\ Ask the routers for an address
: get-ip6 ( -- ok? )
  have-ip6? asked-ip6? or if have-ip6? exit then
  true to asked-ip6?
  5 0 do
    send-rs d# 1000 set-timer
    begin poll-frame drop have-ip6? expired? or until
    have-ip6? if leave then
  loop
  have-ip6? dup if ." Address " my-ip6 .ip6 cr then
;
