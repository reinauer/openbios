\ tag: network boot support package
\
\ Loads a file with TFTP or HTTP, for network devices that have the "read"
\ and "write" methods of IEEE 1275. The addresses come from the arguments or
\ from a DHCP or BOOTP server.
\
\ Arguments, all of them optional:
\   [dhcp,|bootp,][server-ip],[file],[client-ip],[router-ip],
\   [dhcp-retries],[tftp-retries],[netmask]
\ An argument without any comma that is not an address is the file. See
\ http.fs for files that are the address of a web page. The
\ TFTP Booting Extension puts the address of a BOOTP relay in place of the
\ router, which only a relay itself has a use for.
\
\ Copyright (C) 2003, 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

" /packages" find-device

new-device
" obp-tftp" device-name

d# 2048 constant /frame
h# ffffffff constant ip-broadcast

false instance value ip6?              \ what do we use to talk to the peer?

\ Offsets in an Ethernet frame that we send
d# 14 constant >l3
: >udp ( -- offset ) ip6? if d# 54 else d# 34 then ;
: >payload ( -- offset ) >udp 8 + ;

6 buffer: mac-broadcast  mac-broadcast 6 h# ff fill
6 buffer: mac-zero       mac-zero 6 erase

0 instance value tx
0 instance value rx
0 instance value rx-len
6 instance buffer: my-mac
6 instance buffer: peer-mac

0 instance value my-ip
0 instance value server-ip
0 instance value router-ip
0 instance value netmask
0 instance value dns-ip
d# 256 instance buffer: file-buf
0 instance value file-len
6 instance value dhcp-retries
8 instance value tftp-retries

0 instance value deadline

: set-timer ( ms -- ) get-msecs + to deadline ;
: expired? ( -- flag ) get-msecs deadline - 0>= ;

\ -------------------------------------------------------------------------
\ Numbers in network byte order, at any address
\ -------------------------------------------------------------------------

: net-w@ ( addr -- w ) dup c@ 8 lshift swap 1+ c@ or ;
: net-l@ ( addr -- l ) dup net-w@ d# 16 lshift swap 2+ net-w@ or ;
: net-w! ( w addr -- ) over 8 rshift h# ff and over c! 1+ swap h# ff and swap c! ;
: net-l! ( l addr -- ) over d# 16 rshift over net-w! 2+ net-w! ;

\ Ones' complement sum of 16-bit words
: sum16 ( sum addr len -- sum' )
  begin dup 1 > while
    over net-w@ 3 roll + -rot 2 /string
  repeat
  if c@ 8 lshift + else drop then
;

: fold ( sum -- sum16 )
  begin dup d# 16 rshift ?dup while swap h# ffff and + repeat
;

\ -------------------------------------------------------------------------
\ Addresses as text
\ -------------------------------------------------------------------------

: .ip ( ip -- )
  base @ >r decimal
  dup d# 24 rshift h# ff and (.) type ." ."
  dup d# 16 rshift h# ff and (.) type ." ."
  dup 8 rshift h# ff and (.) type ." ."
  h# ff and (.) type
  r> base !
;

: $same? ( str1 len1 str2 len2 -- flag )
  rot over <> if 3drop false else comp 0= then
;

: decimal-number ( str len -- n true | false )
  dup 0= if 2drop false exit then
  base @ >r decimal $number r> base !
  if false else true then
;

: parse-ip ( str len -- ip true | false )
  0 -rot                               ( ip str len )
  4 0 do
    ascii . left-parse-string          ( ip rest rest-len part part-len )
    decimal-number 0= if 3drop false unloop exit then
    dup d# 255 u> if 2drop 2drop false unloop exit then
    3 roll 8 lshift or -rot            ( ip' rest rest-len )
  loop
  nip if drop false else true then
;

\ -------------------------------------------------------------------------
\ Ethernet and ARP
\ -------------------------------------------------------------------------

: send-frame ( len -- )
  dup d# 60 < if
    tx over + d# 60 2 pick - erase
    drop d# 60
  then
  tx swap " write" $call-parent drop
;

: ethernet-header ( dst-mac type -- )
  tx d# 12 + net-w!
  tx 6 move
  my-mac tx 6 + 6 move
;

0 instance value arp-ip                \ the address peer-mac belongs to
false instance value arp-done?

: send-arp ( target-mac target-ip op dst-mac -- )
  h# 806 ethernet-header               ( target-mac target-ip op )
  tx >l3 + >r
  1 r@ net-w!  h# 800 r@ 2+ net-w!  h# 604 r@ 4 + net-w!
  r@ 6 + net-w!
  r@ d# 24 + net-l!
  r@ d# 18 + 6 move
  my-mac r@ 8 + 6 move
  my-ip r> d# 14 + net-l!
  d# 42 send-frame
;

: handle-arp ( -- )
  rx-len d# 42 < my-ip 0= or if exit then
  rx d# 38 + net-l@ my-ip <> if exit then
  rx d# 28 + net-l@ arp-ip = ip6? 0= and if
    rx d# 22 + peer-mac 6 move
    true to arp-done?
  then
  rx d# 20 + net-w@ 1 = if
    rx d# 22 + rx d# 28 + net-l@ 2 rx d# 22 + send-arp
  then
;

include ipv6.fs

\ -------------------------------------------------------------------------
\ IPv4 and UDP
\ -------------------------------------------------------------------------

0 instance value local-port
0 instance value ip-id
0 instance value ihl
0 instance value ip-len
0 instance value udp                   \ the header after that of IP
0 instance value udp-len

\ Is the received frame a whole packet for us?
: ip-in? ( protocol -- flag )
  ip6? if
    d# 40 to ihl  rx d# 18 + net-w@ d# 40 + to ip-len  rx d# 54 + to udp
    ip6-in? ip-len d# 48 >= and exit
  then
  rx d# 23 + c@ <> if false exit then
  rx-len >payload < if false exit then
  rx >l3 + c@ dup h# f and 4 * to ihl
  4 rshift 4 <> ihl d# 20 < or if false exit then
  rx d# 16 + net-w@ to ip-len
  ip-len ihl 8 + < ip-len >l3 + rx-len > or if false exit then
  rx d# 20 + net-w@ h# 3fff and if false exit then      \ a fragment
  0 rx >l3 + ihl sum16 fold h# ffff <> if false exit then
  my-ip if
    rx d# 30 + net-l@ dup my-ip <> swap ip-broadcast <> and
    if false exit then
  then
  rx >l3 + ihl + to udp
  true
;

\ The checksums of UDP and TCP cover the addresses
: addr-sum ( frame -- sum )
  0 swap ip6? if d# 22 + d# 32 else d# 26 + 8 then sum16
;

\ Is the received frame a UDP packet for local-port?
: udp-in? ( -- addr len true | false )
  d# 17 ip-in? 0= if false exit then
  udp 2+ net-w@ local-port <> if false exit then
  udp 4 + net-w@ to udp-len
  udp-len 8 < udp-len ip-len ihl - > or if false exit then
  udp 6 + net-w@ if
    rx addr-sum d# 17 + udp-len + udp udp-len sum16
    fold h# ffff <> if false exit then
  then
  udp 8 + udp-len 8 - true
;

: src-ip ( -- ip ) rx d# 26 + net-l@ ;
: src-port ( -- port ) udp net-w@ ;

: poll-udp ( -- addr len true | false )
  poll-frame if udp-in? else false then
;

: next-hop ( ip -- ip' )
  router-ip if
    dup my-ip xor netmask and if drop router-ip then
  then
;

\ Find the Ethernet address for an IP address. Uses tx.
: resolve ( ip -- ok? )
  next-hop
  dup arp-ip = arp-done? and if drop true exit then
  to arp-ip  false to arp-done?  false to nd-done?
  5 0 do
    mac-zero arp-ip 1 mac-broadcast send-arp
    d# 1000 set-timer
    begin
      poll-udp if 2drop then
      arp-done? expired? or
    until
    arp-done? if leave then
  loop
  arp-done?
;

\ Put the addresses into tx. With IPv6, the destination is peer-ip6.
: set-addresses ( dst-ip -- )
  ip6? if drop peer-ip6 ip6-addresses exit then
  tx d# 30 + net-l!  my-ip tx d# 26 + net-l!
;

\ Send the len bytes at tx >udp + to peer-mac
: send-ip ( len protocol -- )
  ip6? if peer-mac send-ip6 exit then
  h# 4000 or tx d# 22 + net-w!
  peer-mac h# 800 ethernet-header
  h# 4500 tx >l3 + net-w!
  dup d# 20 + tx d# 16 + net-w!
  ip-id 1+ h# ffff and dup to ip-id tx d# 18 + net-w!
  0 tx d# 20 + net-w!
  0 tx d# 24 + net-w!
  0 tx >l3 + d# 20 sum16 fold h# ffff xor tx d# 24 + net-w!
  >udp + send-frame
;

\ Send the len bytes at tx >payload + to peer-mac
: send-udp ( len dst-ip dst-port -- )
  tx >udp + 2+ net-w!
  local-port tx >udp + net-w!
  set-addresses
  8 +                                  ( udp-len )
  dup tx >udp + 4 + net-w!
  0 tx >udp + 6 + net-w!
  tx addr-sum d# 17 + over + tx >udp + 2 pick sum16
  fold h# ffff xor ?dup 0= if h# ffff then
  tx >udp + 6 + net-w!
  d# 17 send-ip
;

\ Who we talk to, with IPv4. With IPv6 it is peer-ip6.
0 instance value peer-ip

: resolve-peer ( -- ok? ) ip6? if resolve6 else peer-ip resolve then ;

\ Is the received packet from there?
: from-peer? ( -- flag )
  ip6? if rx d# 22 + peer-ip6 ip6= else src-ip peer-ip = then
;

: .peer ( -- ) ip6? if peer-ip6 .ip6 else peer-ip .ip then ;

\ -------------------------------------------------------------------------
\ DHCP and BOOTP
\ -------------------------------------------------------------------------

h# 63825363 constant dhcp-cookie

0 instance value xid
0 instance value opt                   \ where the next option goes
0 instance value offered-ip
0 instance value reply                 \ the accepted reply
0 instance value reply-len

\ What the options of a reply contain
0 instance value opt-type
0 instance value opt-server
0 instance value opt-mask
0 instance value opt-router
0 instance value opt-dns
0 instance value opt-overload
0 instance value opt-tftp
0 instance value opt-file
0 instance value opt-file-len

: opt-b, ( b -- ) opt c! opt 1+ to opt ;
: opt-l, ( l -- ) opt net-l! opt 4 + to opt ;

: send-dhcp ( type -- )
  tx >payload + >r
  r@ d# 1024 erase
  h# 01010600 r@ net-l!
  xid r@ 4 + net-l!
  h# 8000 r@ d# 10 + net-w!            \ we can not answer ARP requests yet
  server-ip r@ d# 20 + net-l!
  my-mac r@ d# 28 + 6 move
  file-len d# 128 < if file-buf r@ d# 108 + file-len move then
  dhcp-cookie r@ d# 236 + net-l!
  r@ d# 240 + to opt
  d# 53 opt-b, 1 opt-b, dup opt-b,
  3 = if
    d# 50 opt-b, 4 opt-b, offered-ip opt-l,
    d# 54 opt-b, 4 opt-b, opt-server opt-l,
  then
  d# 55 opt-b, 5 opt-b, 1 opt-b, 3 opt-b, 6 opt-b, d# 66 opt-b, d# 67 opt-b,
  h# ff opt-b,
  mac-broadcast peer-mac 6 move
  false to arp-done?
  opt r> - d# 300 max ip-broadcast d# 67 send-udp
;

: dhcp-option ( addr len code -- )
  over 0= if 3drop exit then
  dup d# 53 = if 2drop c@ to opt-type exit then
  dup d# 52 = if 2drop c@ to opt-overload exit then
  dup d# 67 = if drop to opt-file-len to opt-file exit then
  dup d# 66 = if drop parse-ip if to opt-tftp then exit then
  over 4 < if 3drop exit then
  nip swap net-l@ swap                 ( value code )
  dup 1 = if over to opt-mask then
  dup 3 = if over to opt-router then
  dup 6 = if over to opt-dns then
  dup d# 54 = if over to opt-server then
  2drop
;

: parse-options ( addr len -- )
  0 to opt-type 0 to opt-mask 0 to opt-router 0 to opt-dns 0 to opt-overload
  0 to opt-tftp 0 to opt-file 0 to opt-file-len
  begin dup 0> while
    over c@ dup 0= if
      drop 1 /string
    else
      h# ff = over 2 < or if 2drop exit then
      over 1+ c@ 2+                    ( addr len size )
      2dup < if 3drop exit then
      >r over 2+ r@ 2- 3 pick c@ dhcp-option
      r> /string
    then
  repeat
  2drop
;

: dhcp-reply? ( addr len -- flag )
  dup d# 240 < if 2drop false exit then
  over c@ 2 =
  2 pick 4 + net-l@ xid = and
  2 pick d# 28 + my-mac 6 comp 0= and
  2 pick d# 236 + net-l@ dhcp-cookie = and
  nip nip
;

\ Wait for a reply of the wanted type. A server that only knows BOOTP sends
\ type 0. The reply is in rx then.
: wait-dhcp ( want ms -- type true | false )
  set-timer
  begin
    poll-udp if                        ( want addr len )
      2dup dhcp-reply? if
        over d# 240 + over d# 240 - parse-options
        opt-type 3 pick = opt-type 6 = or opt-type 0= or if
          to reply-len reply reply-len move
          drop opt-type true exit
        then
      then
      2drop
    then
    expired?
  until
  drop false
;

: set-file ( str len -- )
  d# 255 min to file-len
  file-buf file-len move
  \ Paths on servers have slashes
  file-buf file-len bounds ?do
    i c@ ascii \ = if ascii / i c! then
  loop
;

: 0length ( addr max -- addr len )
  0 begin 2dup > while
    2 pick over + c@ 0= if nip exit then
    1+
  repeat
  nip
;

: publish ( name name-len -- )
  " /chosen" find-dev if
    >r 2>r reply reply-len encode-bytes 2r> r> (property)
  else
    2drop
  then
;

: accept-reply ( -- )
  reply d# 16 + net-l@ to my-ip
  opt-mask to netmask
  opt-dns to dns-ip
  router-ip 0= if opt-router to router-ip then
  server-ip 0= if
    reply d# 20 + net-l@
    ?dup 0= if opt-tftp then
    ?dup 0= if opt-server then
    to server-ip
  then
  file-len 0= if
    \ options point into rx, which still has the reply
    opt-file-len if
      opt-file opt-file-len 0length set-file
    else
      opt-overload 1 and 0= if reply d# 108 + d# 128 0length set-file then
    then
  then
  " bootp-response" publish
  opt-type if " dhcp-response" publish then
;

: get-lease ( -- ok? )
  0 to my-ip  false to ip6?
  d# 68 to local-port
  my-mac 2+ net-l@ get-msecs xor h# ffffffff and to xid
  dhcp-retries 0 ?do
    0 to opt-server
    1 send-dhcp
    2 1 i 2 min lshift d# 1000 * wait-dhcp if
      dup 0= if drop accept-reply true unloop exit then
      2 = if
        reply d# 16 + net-l@ to offered-ip
        3 0 do
          3 send-dhcp
          5 d# 2000 wait-dhcp if
            5 = if accept-reply true unloop unloop exit then
            leave
          then
        loop
      then
    then
  loop
  false
;

\ -------------------------------------------------------------------------
\ TFTP
\ -------------------------------------------------------------------------

0 instance value t-port                \ port of the server
0 instance value t-size                \ of a block
0 instance value t-block               \ the last block we have
0 instance value t-options?
0 instance value t-dest
0 instance value t-total
0 instance value t-done?
0 instance value t-error?

: opt-str, ( str len -- )
  tuck opt swap move
  opt + to opt
  0 opt-b,
;

: send-request ( -- )
  tx >payload + to opt
  1 opt net-w! opt 2+ to opt
  file-buf file-len opt-str,
  " octet" opt-str,
  t-options? if " blksize" opt-str, " 1428" opt-str, then
  opt tx >payload + - server-ip d# 69 send-udp
;

: send-ack ( -- )
  4 tx >payload + net-w!
  t-block h# ffff and tx >payload + 2+ net-w!
  4 server-ip t-port send-udp
;

: t-send ( -- ) t-port if send-ack else send-request then ;

: t-data ( addr len -- progress? )
  2 /string
  over net-w@ t-block 1+ h# ffff and <> if 2drop false exit then
  2 /string
  dup t-size > if 2drop false exit then
  tuck t-dest t-total + swap move      ( len )
  t-block 1+ to t-block
  dup t-total + to t-total
  t-size < to t-done?
  send-ack
  true
;

\ The server has accepted the block size, or wants a smaller one
: t-oack ( addr len -- progress? )
  t-block if 2drop false exit then
  2 /string
  begin dup while
    0 left-parse-string " blksize" $same? >r
    0 left-parse-string r> if          ( rest rest-len value value-len )
      decimal-number if to t-size then
    else
      2drop
    then
  repeat
  2drop
  send-ack
  true
;

: t-fail ( addr len -- )
  2 /string over net-w@ >r 2 /string   ( msg len  R: code )
  r> 8 = t-options? and if
    \ It does not like our options
    2drop false to t-options? 0 to t-port send-request exit
  then
  ." TFTP error: " 0length type cr
  true to t-error?
;

: t-packet ( addr len -- progress? )
  dup 4 < if 2drop false exit then
  src-ip server-ip <> if 2drop false exit then
  t-port 0= if src-port to t-port then
  src-port t-port <> if 2drop false exit then
  over net-w@ case
    3 of t-data endof
    6 of t-oack endof
    5 of t-fail true endof
    >r 2drop false r>
  endcase
;

: tftp-load ( addr -- size true | false )
  to t-dest
  0 to t-total 0 to t-block 0 to t-port
  d# 512 to t-size true to t-options?
  false to t-done? false to t-error?
  get-msecs h# 3fff and h# c000 or to local-port
  server-ip resolve 0= if
    ." No answer from " server-ip .ip cr false exit
  then
  tftp-retries                         ( retries )
  t-send d# 1000 set-timer
  begin
    poll-udp if
      t-packet if drop tftp-retries d# 1000 set-timer then
    then
    expired? if
      1- t-send d# 1000 set-timer
    then
    t-done? t-error? or over 0<= or
  until
  drop
  t-done? if t-total true exit then
  t-error? 0= if ." TFTP timeout" cr then
  false
;

\ -------------------------------------------------------------------------
\ Ping
\ -------------------------------------------------------------------------

0 instance value ping-id
d# 1000 instance value ping-timeout

: ping-reply? ( -- flag )
  ip6? if d# 58 else 1 then ip-in? 0= if false exit then
  udp c@ ip6? if d# 129 else 0 then =  udp 4 + net-l@ ping-id = and
  from-peer? and
;

: send-ping ( -- )
  tx >udp + dup d# 40 h# 55 fill
  0 over net-l!  ping-id over 4 + net-l!
  peer-ip set-addresses
  ip6? if
    d# 128 swap c!  d# 40 peer-mac send-icmp6
  else
    8 over c!  0 over d# 40 sum16 fold h# ffff xor swap 2+ net-w!
    d# 40 1 send-ip
  then
;

\ -------------------------------------------------------------------------
\ Arguments
\ -------------------------------------------------------------------------

: next-arg ( str len -- rest rest-len arg arg-len ) ascii , left-parse-string ;

false instance value bad-arg?

: ip-arg ( str len -- ip | 0 )
  dup 0= if nip exit then
  parse-ip 0= if 0 true to bad-arg? then
;

: number-arg ( default str len -- n )
  dup 0= if 2drop exit then
  decimal-number if nip else true to bad-arg? then
;

: first-arg ( str len -- str len arg arg-len ) 2dup next-arg 2swap 2drop ;

: parse-boot-args ( str len -- )
  first-arg
  2dup " dhcp" $same? -rot " bootp" $same? or if next-arg 2drop then
  dup 0= if 2drop exit then
  next-arg                             ( rest rest-len arg arg-len )
  2dup parse-ip if
    to server-ip 2drop
  else
    2 pick 0= if set-file else nip if true to bad-arg? then then
  then
  next-arg ?dup if set-file else drop then
  next-arg ip-arg to my-ip
  next-arg ip-arg to router-ip
  next-arg dhcp-retries -rot number-arg to dhcp-retries
  next-arg tftp-retries -rot number-arg to tftp-retries
  ip-arg to netmask
;

\ The peer from an address
: peer-arg ( str len -- ok? )
  2dup parse-ip if to peer-ip 2drop false to ip6? true exit then
  peer-ip6 parse-ip6 dup to ip6?
;

\ [device-args,]server-ip,[client-ip],[router-ip][,timeout]
: parse-ping-args ( str len -- )
  begin dup if first-arg peer-arg 0= else false then while
    next-arg 2drop
  repeat
  dup 0= if true to bad-arg? then
  next-arg 2drop
  next-arg ip-arg to my-ip
  next-arg ip-arg to router-ip
  ping-timeout -rot number-arg to ping-timeout
;

: parse-args ( str len -- ok? )
  first-arg " ping" $same? if
    next-arg 2drop parse-ping-args
  else
    parse-boot-args
  then
  bad-arg? 0=
;

include http.fs

: get-mac ( -- )
  " mac-address" my-parent ihandle>phandle find-method if
    my-parent call-package             ( addr len )
  else
    " local-mac-address" my-parent ihandle>phandle get-package-property
    if exit then
  then
  6 = if my-mac 6 move else drop then
;

external

: open ( -- okay? )
  /frame alloc-mem to tx
  /frame alloc-mem to rx
  /frame alloc-mem to reply
  tx 0= rx 0= or reply 0= or if false exit then
  get-mac init-ip6
  my-args parse-args
  dup 0= if ." Bad arguments for the network: " my-args type cr then
;

: close ( -- )
  tx ?dup if /frame free-mem then
  rx ?dup if /frame free-mem then
  reply ?dup if /frame free-mem then
  0 to tx 0 to rx 0 to reply
;

\ Programs that open a network device with arguments send and receive
\ packets through us
: read ( addr len -- actual ) " read" $call-parent ;
: write ( addr len -- actual ) " write" $call-parent ;

: dhcp ( -- ok? )
  get-lease dup if
    ." Address " my-ip .ip
    netmask if ."  netmask " netmask .ip then
    router-ip if ."  router " router-ip .ip then
    cr
  else
    ." No answer from a DHCP server" cr
  then
;

: load ( addr -- size )
  \ Without arguments, the user may have set what to load
  server-ip file-len or 0= if
    " netboot-file" $find if execute parse-boot-args else 2drop then
  then
  my-ip 0= http? 0= server-ip 0= and or file-len 0= or
  ip6-url? 0= and if
    dhcp 0= if
      \ There are networks that only have IPv6
      http? if get-ip6 else false then 0= throw
    then
  then
  file-len 0= if ." No boot file name. Set it with: setenv netboot-file server,file" cr true throw then
  http? if http-load 0= throw exit then
  ." Loading " file-buf file-len type ."  from " server-ip .ip cr
  tftp-load 0= throw
;

: ping ( -- ok? )
  ip6? if
    peer-ip6 link-local? 0= if get-ip6 0= if false exit then then
  else
    my-ip 0= if dhcp 0= if false exit then then
  then
  resolve-peer 0= if false exit then
  get-msecs h# ffffffff and to ping-id
  \ The first one can get lost while the other side looks for our address
  3 0 do
    send-ping
    ping-timeout set-timer
    begin
      poll-frame if ping-reply? if true unloop exit then then
      expired?
    until
  loop
  false
;

finish-device

\ clean up afterwards
device-end

\ -------------------------------------------------------------------------
\ Commands
\ -------------------------------------------------------------------------

200 constant /net-path
0 value net-path
0 value net-path-len

: net-path, ( str len -- )
  /net-path net-path-len - min
  tuck net-path net-path-len + swap move
  net-path-len + to net-path-len
;

\ The rest of the command line
: net-arg ( "text<cr>" -- str len )
  linefeed parse
  begin dup if over c@ bl = else false then while 1 /string repeat
  /net-path alloc-mem to net-path  0 to net-path-len
;

\ Call a method of the device in net-path
: net-call ( method method-len -- ?? true | false )
  net-path net-path-len open-dev
  net-path /net-path free-mem
  dup 0= if
    ." Cannot open the network device" cr 3drop false exit
  then
  dup >r $call-method r> close-dev true
;

\ Ask for an address and show it. Example: dhcp net
: dhcp ( "device<cr>" -- )
  net-arg dup 0= if 2drop " net" then
  net-path, " :dhcp," net-path,
  " dhcp" net-call if drop then
;

\ ping device:[device-args,]server-ip,[client-ip],[gateway-ip][,timeout-ms]
\ Example: ping net:10.0.2.2
: ping ( "device:arguments<cr>" -- )
  net-arg ascii : left-parse-string    ( args args-len device device-len )
  net-path, " :ping," net-path, net-path,
  " ping" net-call if
    if ." The system is alive" else ." No answer" then cr
  then
;
