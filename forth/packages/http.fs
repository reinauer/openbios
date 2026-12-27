\ tag: load files with HTTP
\
\ The file in the arguments of a network device can be the address of a web
\ page. As a slash ends the arguments in a device path, it has backslashes:
\
\   boot net:http:\\server\directory\file
\   boot net:http:\\server:8080\file#sha256=<64 digits>
\   boot net:http:\\[2001:db8::1]\file
\
\ IPv6 is for servers and networks that do not have IPv4.
\
\ HTTP does not protect the file on its way. With the second form, only a file
\ with that SHA-256 hash is accepted. There is no HTTPS.
\
\ This is part of obp-tftp.fs. TCP is reduced to what a download needs: one
\ connection, one request that fits into a packet, and data that goes to its
\ place in memory at once. Packets that arrive too early are dropped, and the
\ server sends them again.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: random-port ( -- port ) get-msecs h# 3fff and h# c000 or ;

\ -------------------------------------------------------------------------
\ DNS
\ -------------------------------------------------------------------------

1 constant dns-a                       \ kinds of addresses
d# 28 constant dns-aaaa

0 instance value dns-type              \ the kind that we want
0 instance value host-ip               \ the answer
/ip6 instance buffer: host-ip6
0 instance value dns-id
0 instance value dns-p                 \ what comes next in an answer
0 instance value dns-end

: dns-name, ( str len -- )
  begin dup while
    ascii . left-parse-string d# 63 min
    dup opt-b,  tuck opt swap move  opt + to opt
  repeat
  2drop 0 opt-b,
;

: opt-w, ( w -- ) opt net-w! opt 2+ to opt ;

: send-query ( str len -- )
  tx >payload + to opt
  dns-id opt-w,  h# 100 opt-w,  1 opt-w,  0 opt-w,  0 opt-l,
  dns-name,  dns-type opt-w,  1 opt-w,
  opt tx >payload + - peer-ip d# 53 send-udp
;

: dns-skip ( n -- ) dns-p + to dns-p ;

: dns-skip-name ( -- )
  begin dns-p dns-end u< while
    dns-p c@
    dup 0= if drop 1 dns-skip exit then
    dup h# c0 >= if drop 2 dns-skip exit then
    1+ dns-skip
  repeat
;

\ Take the first address in an answer. False if the packet is no answer.
: dns-answer ( addr len -- found? true | false )
  dup d# 12 < if 2drop false exit then
  over net-w@ dns-id <>  2 pick 2+ net-w@ h# 8000 and 0=  or if
    2drop false exit
  then
  over + to dns-end                    ( addr )
  dup d# 12 + to dns-p
  dup 4 + net-w@ 0 ?do dns-skip-name 4 dns-skip loop
  6 + net-w@ 0 ?do
    dns-skip-name
    dns-p d# 14 + dns-end u> if leave then
    dns-p net-w@ dns-type = if
      dns-p 8 + net-w@
      dup 4 = dns-type dns-a = and if
        drop dns-p d# 10 + net-l@ to host-ip true true unloop exit
      then
      /ip6 =  dns-type dns-aaaa = and  dns-p d# 26 + dns-end u<= and if
        dns-p d# 10 + host-ip6 ip6! true true unloop exit
      then
    then
    dns-p 8 + net-w@ d# 10 + dns-skip
  loop
  false true
;

\ Make the name server the peer
: dns-server ( -- ok? )
  my-ip if
    dns-ip 0= if router-ip to dns-ip then
    dns-ip to peer-ip  false to ip6?
    dns-ip if resolve-peer exit then
  then
  get-ip6 have-dns6? and 0= if false exit then
  dns-ip6 peer-ip6 ip6!  true to ip6?
  resolve-peer
;

: lookup ( str len type -- found? )
  to dns-type
  dns-server 0= if 2drop false exit then
  random-port to local-port
  my-mac 2+ net-l@ get-msecs xor h# ffff and to dns-id
  5 0 do
    2dup send-query
    d# 1000 set-timer
    begin
      poll-udp if
        from-peer? src-port d# 53 = and if
          dns-answer if nip nip unloop exit then
        else
          2drop
        then
      then
      expired?
    until
  loop
  2drop false
;

\ Take the brackets off, which an IPv6 address has in the address of a page
: bare-host ( str len -- str' len' )
  dup 2 > if
    over c@ ascii [ = if 2dup 1- + c@ ascii ] = if 2- swap 1+ swap then then
  then
;

: use-ip6 ( -- ok? )
  host-ip6 link-local? 0= if get-ip6 0= if false exit then then
  host-ip6 peer-ip6 ip6!  true to ip6?  true
;

\ Make the host the peer
: find-host ( str len -- ok? )
  2dup parse-ip if to peer-ip false to ip6? 2drop true exit then
  2dup bare-host host-ip6 parse-ip6 if 2drop use-ip6 exit then
  my-ip if
    2dup dns-a lookup if
      host-ip to peer-ip false to ip6? 2drop true exit
    then
  then
  get-ip6 0= if 2drop false exit then
  dns-aaaa lookup if use-ip6 else false then
;

\ -------------------------------------------------------------------------
\ TCP
\ -------------------------------------------------------------------------

d# 23360 constant tcp-window           \ 16 packets, as many as cards can hold
d# 20 constant /tcp

1 constant tcp-fin
2 constant tcp-syn
4 constant tcp-rst
8 constant tcp-push
d# 16 constant tcp-ack

0 constant tcp-opening                 \ states
1 constant tcp-open
2 constant tcp-closed                  \ by the server
3 constant tcp-broken

0 instance value tcp-state
0 instance value peer-port
0 instance value snd-seq               \ of the next packet
0 instance value rcv-seq               \ what we expect
0 instance value get-len               \ of the request
false instance value asked?            \ has the server got it?

\ The received segment
0 instance value seg-seq
0 instance value seg-ack
0 instance value seg-flags
0 instance value seg-data
0 instance value seg-len

0 instance value t-room                \ for the file

: seq+ ( seq n -- seq' ) + h# ffffffff and ;

: >tcp ( -- addr ) tx >udp + ;

\ Send the len bytes behind the header
: send-tcp ( len flags -- )
  local-port >tcp net-w!  peer-port >tcp 2+ net-w!
  snd-seq >tcp 4 + net-l!  rcv-seq >tcp 8 + net-l!
  dup h# 5000 or >tcp d# 12 + net-w!
  tcp-window >tcp d# 14 + net-w!  0 >tcp d# 16 + net-l!
  tcp-syn and if
    \ One option: the largest segment that we take
    h# 6002 >tcp d# 12 + net-w!
    ip6? if ip6-mtu d# 60 - else d# 1460 then
    h# 02040000 or >tcp /tcp + net-l!
    4 +
  then
  /tcp +                               ( tcp-len )
  peer-ip set-addresses
  tx addr-sum 6 + over + >tcp 2 pick sum16
  fold h# ffff xor >tcp d# 16 + net-w!
  6 send-ip
;

: send-tcp-ack ( -- ) 0 tcp-ack send-tcp ;

\ Is the received frame a segment of our connection?
: tcp-in? ( -- flag )
  6 ip-in? 0= if false exit then
  ip-len ihl - to udp-len
  udp-len /tcp < if false exit then
  from-peer? 0=  src-port peer-port <> or
  udp 2+ net-w@ local-port <> or if false exit then
  rx addr-sum 6 + udp-len + udp udp-len sum16
  fold h# ffff <> if false exit then
  udp d# 12 + c@ 4 rshift 4 *          ( header-len )
  dup /tcp < over udp-len > or if drop false exit then
  udp over + to seg-data
  udp-len swap - to seg-len
  udp 4 + net-l@ to seg-seq
  udp 8 + net-l@ to seg-ack
  udp d# 13 + c@ to seg-flags
  true
;

\ Take what is new in the segment
: tcp-data ( -- progress? )
  rcv-seq seg-seq - h# ffffffff and    ( old )
  \ This includes what comes too early: then the difference wraps around
  dup seg-len u> if drop send-tcp-ack false exit then
  seg-data over + seg-len rot -        ( addr len )
  dup t-total + t-room u> if
    ." The file is too large" cr
    2drop tcp-broken to tcp-state true exit
  then
  tuck t-dest t-total + swap move      ( len )
  dup t-total + to t-total
  rcv-seq over seq+ to rcv-seq
  seg-flags tcp-fin and if
    rcv-seq 1 seq+ to rcv-seq  tcp-closed to tcp-state  drop 1
  then
  \ The server sends old data again if it did not get our answer
  dup seg-len or if send-tcp-ack then 0<>
;

: tcp-segment ( -- progress? )
  tcp-state tcp-opening = if
    seg-ack snd-seq 1 seq+ <> if false exit then
    seg-flags tcp-rst and if
      ." The server refuses the connection" cr
      tcp-broken to tcp-state true exit
    then
    seg-flags tcp-syn and 0= if false exit then
    seg-ack to snd-seq  seg-seq 1 seq+ to rcv-seq
    tcp-open to tcp-state true exit
  then
  seg-flags tcp-rst and if
    seg-seq rcv-seq <> if false exit then
    ." The server has closed the connection" cr
    tcp-broken to tcp-state true exit
  then
  seg-flags tcp-syn and if send-tcp-ack false exit then
  asked? 0= seg-ack snd-seq get-len seq+ = and if
    true to asked?  seg-ack to snd-seq
  then
  tcp-data
;

\ -------------------------------------------------------------------------
\ HTTP
\ -------------------------------------------------------------------------

0 instance value url-host  0 instance value url-host-len
0 instance value url-path  0 instance value url-path-len
0 instance value url-hash  0 instance value url-hash-len
0 instance value header-len            \ 0 as long as it is not complete
0 instance value body-len              \ -1 if the server did not tell
d# 256 instance buffer: url-buf        \ url-host and the others point here

: starts? ( str len prefix prefix-len -- flag )
  rot over < if 3drop false exit then
  comp-nocase 0=
;

: http? ( -- flag ) file-buf file-len " http://" starts? ;

\ Is it on a server whose IPv6 address we know?
: ip6-url? ( -- flag ) http? if file-buf 7 + c@ ascii [ = else false then ;

\ The colons in the brackets are not for the port
: split-port ( str len -- port port-len host host-len )
  dup if over c@ ascii [ = else false then 0= if
    ascii : left-parse-string exit
  then
  2dup ascii ] left-parse-string nip   ( str len rest rest-len n )
  1+ 3 pick min >r                     ( str len rest rest-len )
  2swap drop r> 2swap                  ( host host-len rest rest-len )
  dup if over c@ ascii : = if 1 /string then then
  2swap
;

\ Take the file apart
: parse-url ( -- ok? )
  file-buf url-buf file-len move
  url-buf file-len 7 /string
  2dup ascii # left-parse-string nip   ( rest rest-len hash hash-len name-len )
  >r to url-hash-len to url-hash
  drop r>                              ( rest name-len )
  2dup ascii / left-parse-string       ( rest name-len path path-len host host-len )
  2swap 2drop
  dup >r split-port                    ( rest name-len port port-len host host-len )
  to url-host-len to url-host
  d# 80 -rot number-arg to peer-port   ( rest name-len )
  r> /string to url-path-len to url-path
  url-host-len 0<> bad-arg? 0= and
;

: tcp-str, ( str len -- ) tuck opt swap move opt + to opt ;
: tcp-line ( -- ) h# d opt-b, h# a opt-b, ;

: send-get ( -- )
  >tcp /tcp + to opt
  " GET " tcp-str,
  url-path-len if url-path url-path-len else " /" then tcp-str,
  "  HTTP/1.0" tcp-str, tcp-line
  " Host: " tcp-str, url-host url-host-len tcp-str, tcp-line
  " User-Agent: OpenBIOS" tcp-str, tcp-line
  " Accept: */*" tcp-str, tcp-line tcp-line
  opt >tcp - /tcp - dup to get-len
  tcp-ack tcp-push or send-tcp
;

: $same-nocase? ( str1 len1 str2 len2 -- flag )
  rot over <> if 3drop false else comp-nocase 0= then
;

: next-line ( str len -- rest rest-len line line-len )
  h# a left-parse-string
  dup if 2dup 1- + c@ h# d = if 1- then then
;

: header$ ( name name-len -- value value-len true | false )
  t-dest header-len next-line 2drop
  begin dup while
    next-line                          ( name name-len rest rest-len line line-len )
    ascii : left-parse-string          ( .. value value-len this this-len )
    7 pick 7 pick $same-nocase? if
      begin dup if over c@ bl = else false then while 1 /string repeat
      2swap 2drop 2swap 2drop true exit
    then
    2drop
  repeat
  2drop 2drop false
;

: find-header-end ( -- )
  t-total 3 - 0 max 0 ?do
    t-dest i + net-l@ h# 0d0a0d0a = if i 4 + to header-len leave then
  loop
;

d# 16384 constant max-header

: check-header ( -- )
  header-len if exit then
  find-header-end header-len 0= if
    t-total max-header > if
      ." This is not a web server" cr tcp-broken to tcp-state
    then
    exit
  then
  " Content-Length" header$ if
    decimal-number if to body-len then
  then
;

: complete? ( -- flag )
  header-len 0= if false exit then
  body-len 0< if tcp-state tcp-closed = exit then
  t-total header-len - body-len >=
;

\ What follows the version in "HTTP/1.1 200 OK"
: status$ ( -- str len )
  t-dest header-len next-line 2swap 2drop bl left-parse-string 2drop
;
: status ( -- n ) status$ 3 min decimal-number 0= if 0 then ;

: send-again ( -- )
  tcp-state tcp-opening = if 0 tcp-syn send-tcp exit then
  asked? if send-tcp-ack else send-get then
;

8 constant http-tries

\ Get the answer of the server, with its header, to t-dest
: exchange ( -- ok? )
  0 to t-total 0 to header-len -1 to body-len
  url-host url-host-len find-host 0= if ." No address for " url-host url-host-len type cr false exit then
  resolve-peer 0= if ." No answer from " .peer cr false exit then
  random-port to local-port
  my-mac 2+ net-l@ get-msecs d# 8 lshift xor h# ffffffff and to snd-seq
  0 to rcv-seq  0 to get-len  false to asked?  tcp-opening to tcp-state
  http-tries
  send-again d# 1000 set-timer
  begin
    poll-frame if tcp-in? if
      tcp-state tcp-opening =          ( tries opening? )
      tcp-segment if nip http-tries swap d# 1000 set-timer then
      tcp-state tcp-open = and if send-get then
      check-header
    then then
    expired? if 1- send-again d# 1000 set-timer then
    complete? tcp-state tcp-closed >= or over 0<= or
  until
  drop
  tcp-state tcp-broken = if
    \ Or else it goes on with sending
    0 tcp-rst tcp-ack or send-tcp false exit
  then
  tcp-state tcp-opening <> if 0 tcp-fin tcp-ack or send-tcp then
  complete? dup 0= if ." The download has stopped" cr then
;

\ Free memory from the address on
: load-room ( addr -- n )
  " memmap@" $find 0= if 3drop h# 7fffffff exit then
  swap 0                               ( xt addr index )
  begin dup 3 pick execute while       ( xt addr index base. size. type )
    1 = >r
    /n 8 = if d# 32 lshift or else drop then >r
    /n 8 = if d# 32 lshift or else drop then r> r>
    if                                 ( xt addr index base size )
      over 4 pick swap -               ( xt addr index base size offset )
      2dup u> if - >r 2drop 2drop r> exit then
      drop
    then
    2drop 1+
  repeat
  3drop h# 7fffffff
;

d# 32 instance buffer: want-hash
d# 32 instance buffer: got-hash
false instance value hash?

\ What the user wrote behind the address. It stays when the server sends us to
\ another address.
: parse-hash ( -- ok? )
  url-hash-len 0= if false to hash? true exit then
  url-hash-len d# 71 <> if false exit then
  url-hash 7 " sha256=" $same-nocase? 0= if false exit then
  base @ >r hex
  true d# 32 0 do
    url-hash 7 + i 2* + 2 $number if drop false leave then
    want-hash i + c!
  loop
  r> base !
  dup to hash?
;

: .hash ( addr -- )
  base @ >r hex d# 32 bounds do i c@ 0 <# # # #> type loop r> base !
;

: hash-ok? ( addr len -- flag )
  hash? 0= if 2drop true exit then
  " (sha256)" $find 0= if
    ." This firmware can not check the hash" cr 2drop 2drop false exit
  then
  got-hash swap execute
  got-hash want-hash d# 32 comp 0= dup 0= if
    ." The file has the wrong SHA-256 hash: " got-hash .hash cr
  then
;

\ Drop the header
: take-body ( -- size true | false )
  t-total header-len -  body-len 0< 0= if body-len min then
  t-dest header-len + t-dest 2 pick move
  t-dest over hash-ok? if true exit then
  t-dest swap erase false
;

: http-load ( addr -- size true | false )
  dup to t-dest load-room to t-room
  parse-url parse-hash and 0= if
    ." Bad address: " file-buf file-len type cr false exit
  then
  5 0 do
    ." Loading " file-buf file-len type cr
    exchange 0= if false unloop exit then
    status d# 200 = if
      " Transfer-Encoding" header$ if
        ." The server sends the file in pieces: " type cr false
      else
        take-body
      then
      unloop exit
    then
    status d# 300 d# 400 within if " Location" header$ else false then
    0= if
      ." The server answers: " status$ type cr false unloop exit
    then
    set-file
    http? if parse-url else false then 0= if
      ." The server wants another kind of connection: "
      file-buf file-len type cr false unloop exit
    then
  loop
  ." The server sends us in circles" cr false
;
