\ tag: joining a wireless network (802.11), common part of the drivers
\
\ A driver for a wireless card loads pci-nic.fs, defines the radio, and then
\ loads this file, pci-nic-methods.fs, and wifi-methods.fs. The radio is
\   radio-start ( -- ok? )   radio-scan ( -- ok? )
\   rx-poll ( -- )           passes what it receives to wifi-input
\   radio-join ( -- ok? )    go to the access point ap-bssid on ap-channel
\   radio-associated ( -- ok? )   it has given us the number ap-aid
\   radio-tx ( frame len -- ok? )
\   rx-channel rx-signal rx-stamp    about the frame in wifi-input
\ and ap-interval and the like, which are set here from its beacons.
\
\ To the rest of the system this is an Ethernet card. We join as a plain
\ station: one frame at a time, 54 Mbit/s at most, no saving of power. Data
\ is encrypted with AES (CCMP) here and not by the card; the older ciphers
\ are not supported.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

" (wifi-prf)"     (find-xt) value prf-xt
" (hmac)"         (find-xt) value hmac-xt
" (aes-cmac)"     (find-xt) value cmac-xt
" (aes-unwrap)"   (find-xt) value unwrap-xt
" (ccm-encrypt)"  (find-xt) value ccm-encrypt-xt
" (ccm-decrypt)"  (find-xt) value ccm-decrypt-xt
" (same-secret?)" (find-xt) value same-secret-xt
" (cpu-random)"   (find-xt) value cpu-random-xt
" (wifi-stored)"  (find-xt) value stored-xt
" (wifi-ask)"     (find-xt) value ask-xt
" .wifi-error"    (find-xt) value error-xt

: be-w@ ( addr -- u16 ) dup 1+ c@ swap c@ bwjoin ;
: same? ( a b len -- flag ) comp 0= ;
: skip ( addr len n -- addr' len' ) tuck - >r + r> ;
: same-mac? ( a b -- flag ) 6 same? ;

\ =========================================================================
\ Building frames
\ =========================================================================

0 value txf
0 value txf-len

: f-b, ( byte -- ) txf txf-len + c! txf-len 1+ to txf-len ;
: f-w, ( u16 -- ) wbsplit swap f-b, f-b, ;
: f-be, ( u16 -- ) wbsplit f-b, f-b, ;
: f-bytes, ( addr len -- ) tuck txf txf-len + swap move txf-len + to txf-len ;

\ Header of a frame to the access point; the card puts in the number
: f-header ( type addr3 -- )
  0 to txf-len
  swap f-w, 0 f-w,
  ap-bssid 6 f-bytes, nic-mac 6 f-bytes, 6 f-bytes, 0 f-w,
;

: f-send ( -- ok? ) txf txf-len radio-tx ;

\ =========================================================================
\ The networks around us
\ =========================================================================

\ What a network uses, from the information element for security (RSN)
h# 01 constant sec-locked              \ encrypts, in whatever way
h# 02 constant sec-psk
h# 04 constant sec-psk256
h# 08 constant sec-sae
h# 10 constant sec-ccmp                \ and nothing older for groups
h# 20 constant sec-mfp                 \ must protect management frames

\ Records: address, channel, signal below 0 dBm, security, name
d# 42 constant /net
d# 64 constant #nets
0 value nets
0 value nets#
: >net ( n -- addr ) /net * nets + ;
: net-channel@ ( net -- channel ) 6 + c@ ;
: net-signal@ ( net -- n ) 7 + c@ ;
: net-sec@ ( net -- flags ) 8 + c@ ;
: net-name ( net -- addr len ) 9 + dup 1+ swap c@ ;

0 value ie-end
: find-ie ( addr len id -- data len true | false )
  -rot over + to ie-end                ( id addr )
  begin dup 2+ ie-end u<= while
    dup 1+ c@ over + 2+ ie-end u> if 2drop false exit then
    2dup c@ = if nip dup 2+ swap 1+ c@ true exit then
    dup 1+ c@ + 2+
  repeat
  2drop false
;

\ Four bytes name a method: 00 0f ac and a number, or another company's
: suite ( addr -- n | -1 )
  dup " "(00 0f ac)" same? if 3 + c@ else drop -1 then
;

: akm>flag ( n -- flags )
  case 2 of sec-psk endof 6 of sec-psk256 endof 8 of sec-sae endof
    0 swap endcase
;

0 value rsn-end
0 value rsn-flags
: rsn-room? ( addr n -- addr flag ) over + rsn-end u<= ;

: suites ( addr xt -- addr' ok? )      \ a count, then that many
  swap 2 rsn-room? 0= if nip false exit then
  dup 2+ swap desc-w@                  ( xt addr n )
  2dup 4 * + rsn-end u> if drop nip false exit then
  0 ?do 2dup suite swap execute 4 + loop
  nip true
;

: pairwise-suite ( n -- )
  4 = if rsn-flags sec-ccmp or to rsn-flags then
;
: akm-suite ( n -- ) akm>flag rsn-flags or to rsn-flags ;

0 value group-ok?
: parse-rsn ( data len -- flags )
  over + to rsn-end sec-locked to rsn-flags
  2+ 4 rsn-room? 0= if drop rsn-flags exit then
  dup suite 4 = to group-ok?
  4 +
  ['] pairwise-suite suites if
    ['] akm-suite suites if
      2 rsn-room? if dup c@ h# 40 and if rsn-flags sec-mfp or to rsn-flags then then
    then
  then
  drop
  rsn-flags group-ok? 0= if sec-ccmp invert and then
;

: usable? ( security -- flag )
  dup 0= if drop true exit then
  dup sec-ccmp and 0<> swap sec-psk sec-sae or and 0<> and
;

: beacon-security ( frame len -- flags )
  over d# 34 + c@ h# 10 and 0= if 2drop 0 exit then
  d# 36 skip h# 30 find-ie if parse-rsn else sec-locked then
;

: net-for ( bssid -- net | 0 )         \ its record, or a new one
  nets# 0 ?do dup i >net same-mac? if drop i >net unloop exit then loop
  nets# #nets = if drop 0 exit then
  nets# >net nets# 1+ to nets#         ( bssid net )
  dup /net 0 fill
  tuck 6 move
  h# ff over 7 + c!
;

: note-network ( frame len -- )
  2dup beacon-security >r
  over d# 16 + net-for dup 0= if r> 2drop 2drop exit then
  r> over 8 + c!                       ( frame len net )
  >r d# 36 skip                     ( ies len  R: net )
  2dup 3 find-ie if drop c@ else rx-channel then r@ 6 + c!
  rx-signal negate 1 max h# ff min
  r@ net-signal@ min r@ 7 + c!
  0 find-ie if                         ( name len )
    \ Hidden networks send no name or zeros
    d# 32 min 2dup 0 -rot bounds ?do i c@ or loop if
      dup r@ 9 + c! r@ d# 10 + swap move
    else 2drop then
  then
  r> drop
;

\ =========================================================================
\ Keys
\ =========================================================================

create wl-name d# 32 allot
0 value wl-name-len
create pmk d# 32 allot                 \ from the password, or from WPA3
0 value wl-akm                         \ 0 for none; 2, 6 or 8
create my-rsn d# 40 allot              \ what we chose, as we told them
create ap-rsn h# 102 allot             \ what the access point offers

create anonce d# 32 allot
create snonce d# 32 allot
create ptk d# 48 allot                 \ KCK, KEK, TK
create tk d# 16 allot
create gtk d# 64 allot                 \ by number
create mic d# 32 allot
create tx-pn 6 allot
create replay-counter 8 allot
false value keyed?                     \ there is a key for us
false value tk-used?                   \ and the access point uses it

\ Highest numbers received, for our key and the four for groups
create last-pn 5 2* cells allot
: >last ( key -- addr ) 2* cells last-pn + ;

create aad d# 32 allot
create nonce d# 16 allot

: make-nonce ( -- )                    \ a random number that is used once
  cpu-random-xt if snonce d# 32 cpu-random-xt execute if exit then then
  \ Not random, but never the same again: the clock and our own secrets
  get-msecs snonce !
  pmk d# 32 snonce d# 32 snonce true hmac-xt execute
;

: min-max ( a b len -- )               \ add both to txf, the smaller first
  >r 2dup r@ comp 0< if swap then      ( larger smaller )
  r@ f-bytes, r> f-bytes,
;

: derive-keys ( -- )
  0 to txf-len
  ap-bssid nic-mac 6 min-max
  anonce snonce d# 32 min-max
  pmk d# 32 " Pairwise key expansion" txf d# 76 ptk d# 48
  wl-akm 2 = 0= prf-xt execute
;

0 value key-adr
0 value key-len
: key-mic ( adr len -- )               \ into mic
  to key-len to key-adr
  wl-akm 2 = if
    ptk d# 16 key-adr key-len mic false hmac-xt execute
  else
    ptk key-adr key-len mic cmac-xt execute
  then
;

\ =========================================================================
\ Encryption of data (CCMP)
\ =========================================================================

: header-size ( frame -- n )
  dup c@ h# 8c and h# 88 = if
    1+ c@ h# 80 and if d# 30 else d# 26 then
  else drop d# 24 then
;

: frame-tid ( frame -- n )
  dup c@ h# 8c and h# 88 = if d# 24 + c@ h# f and else drop 0 then
;

\ What the receiver checks although it is not encrypted, and the number
: ccmp-prepare ( frame -- aad len )
  dup c@ dup h# c and 8 = if h# 8f and then aad c!
  dup 1+ c@ h# c7 and h# 40 or
  over c@ h# 80 and if h# 7f and then aad 1+ c!
  dup 4 + aad 2+ d# 18 move
  dup d# 22 + c@ h# f and aad d# 20 + c!  0 aad d# 21 + c!
  dup frame-tid aad d# 22 + c!  0 aad d# 23 + c!
  \ the nonce: kind of frame, sender, number with the high byte first
  dup frame-tid over c@ h# c and 0= if h# 10 or then nonce c!
  dup d# 10 + nonce 1+ 6 move
  dup dup header-size +                ( frame ccmp-header )
  dup 7 + c@ nonce 7 + c!  dup 6 + c@ nonce 8 + c!
  dup 5 + c@ nonce 9 + c!  dup 4 + c@ nonce d# 10 + c!
  dup 1+ c@ nonce d# 11 + c!  c@ nonce d# 12 + c!
  aad swap c@ h# 8c and h# 88 = if d# 24 else d# 22 then
;

: next-pn ( -- )
  6 0 do
    tx-pn i + c@ 1+ h# ff and dup tx-pn i + c! if leave then
  loop
;

\ Header of the encryption, in a frame that is being built
: f-ccmp ( -- )
  next-pn
  txf 1+ dup c@ h# 40 or swap c!
  tx-pn c@ f-b, tx-pn 1+ c@ f-b, 0 f-b, h# 20 f-b,
  tx-pn 2+ 4 f-bytes,
;

: f-encrypt ( -- )
  tk nonce txf ccmp-prepare
  txf txf header-size 8 + + txf-len txf header-size 8 + -
  ccm-encrypt-xt execute
  txf-len 8 + to txf-len
;

\ Decrypt in place. The result is what follows the headers.
0 value in-frame
0 value in-head                        \ size of the header
0 value in-key
0 value in-hi
0 value in-lo

: in-secret ( -- key ) in-key if in-key 1- d# 16 * gtk + else tk then ;

\ A number that we have seen before: somebody plays back old frames
: in-new? ( -- flag )
  in-hi in-key >last cell+ @
  2dup = if 2drop in-lo in-key >last @ u> else u> then
;

: decrypt ( frame len -- addr len true | false )
  over to in-frame
  over header-size to in-head          ( frame len )
  in-head d# 16 + - dup 0< if 2drop false exit then
  swap in-head +                       ( n header )
  in-frame 4 + c@ 1 and if dup 3 + c@ 6 rshift 1+ else 0 then to in-key
  dup desc-w@ to in-lo  4 + desc-l@ to in-hi     ( n )
  in-new? 0= if drop false exit then
  in-secret nonce in-frame ccmp-prepare          ( n key nonce aad len )
  in-frame in-head + 8 +  5 pick 8 +
  ccm-decrypt-xt execute 0= if drop false exit then
  in-lo in-key >last !  in-hi in-key >last cell+ !
  in-key 0= if true to tk-used? then
  in-frame in-head + 8 + swap true
;

\ =========================================================================
\ Received data
\ =========================================================================

d# 16 constant #packets
h# 640 constant /packet
0 value packets
0 value packet-in
0 value packet-out
: >packet ( n -- addr ) #packets mod /packet * packets + ;

0 value packet

: keep-packet ( addr len -- )          \ as an Ethernet frame
  packet-in packet-out - #packets = if 2drop exit then
  6 - dup /packet h# 20 - > if 2drop exit then
  packet-in >packet to packet          ( addr n )
  dup d# 12 + packet !                 \ the type replaces the LLC header
  swap 6 + packet cell+ d# 12 + rot move
  in-frame 4 + packet cell+ 6 move
  in-frame d# 16 + packet cell+ 6 + 6 move
  packet-in 1+ to packet-in
;

defer got-eapol ( addr len -- )

: snap? ( addr len -- flag )
  8 < if drop false exit then
  dup " "(aa aa 03 00 00 00)" same? swap " "(aa aa 03 00 00 f8)" same? or
;

false value wl-up?                     \ ready for data

: from-ap? ( frame -- flag )
  dup 1+ c@ 3 and 2 = swap d# 10 + ap-bssid same-mac? and
;

: for-us? ( frame -- flag )
  4 + dup c@ 1 and 0<> swap nic-mac same-mac? or
;

false value in-secure?
: got-data ( frame len -- )
  over from-ap? 0= if 2drop exit then
  over for-us? 0= if 2drop exit then
  over c@ h# 40 and if 2drop exit then           \ no data in it
  over d# 22 + c@ h# f and 2 pick 1+ c@ 4 and or if 2drop exit then   \ a part
  over to in-frame
  over 1+ c@ h# 40 and 0<> dup to in-secure? if
    keyed? 0= if 2drop exit then
    decrypt 0= if exit then
  else
    over header-size skip
  then                                 ( addr len )
  2dup snap? 0= if 2drop exit then
  over 6 + be-w@ h# 888e = if
    \ In the open only as long as the access point has no key
    in-secure? tk-used? 0= or if 8 skip got-eapol else 2drop then
    exit
  then
  wl-up? 0= if 2drop exit then
  wl-akm 0<> in-secure? 0= and if 2drop exit then
  keep-packet
;

\ =========================================================================
\ The exchange that proves that both sides know the key, and makes the keys
\ for this connection. The access point begins and repeats what gets lost.
\ =========================================================================

d# 99 constant /key-frame

: send-llc ( type -- )                 \ start of a data frame
  h# 108 ap-bssid f-header
  tk-used? if f-ccmp then
  " "(aa aa 03 00 00 00)" f-bytes, f-be,
;

: f-zeros, ( n -- ) 0 ?do 0 f-b, loop ;

0 value key-at                         \ where the message starts in txf
: send-key ( info data len -- )
  h# 888e send-llc
  txf-len to key-at
  1 f-b, 3 f-b, dup d# 95 + f-be,
  2 f-b, rot f-be, 0 f-be,
  replay-counter 8 f-bytes,
  dup if snonce d# 32 f-bytes, else d# 32 f-zeros, then
  d# 48 f-zeros,
  dup f-be, f-bytes,
  txf key-at + txf-len key-at - key-mic
  mic txf key-at + d# 81 + d# 16 move
  tk-used? if f-encrypt then
  f-send drop
;

: key-info ( -- n ) key-adr 5 + be-w@ ;
: key-version ( -- n ) key-info 7 and ;

create their-mic d# 16 allot
: mic-ok? ( -- flag )
  key-adr d# 81 + their-mic d# 16 move
  key-adr d# 81 + d# 16 0 fill
  key-adr key-len key-mic
  mic their-mic d# 16 same-secret-xt execute
;

: newer? ( -- flag )                   \ and not a repetition
  key-adr 9 + replay-counter 8 comp 0>
;
: note-counter ( -- ) key-adr 9 + replay-counter 8 move ;

0 value key-data
0 value key-data-len

: key-unwrap ( -- ok? )
  key-adr d# 97 + be-w@ 8 -            ( len )       \ 8 are for checking
  dup 8 < over h# 200 > or over 7 and or if drop false exit then
  dup to key-data-len
  ptk d# 16 + key-adr d# 99 + rot 8 + key-data unwrap-xt execute
;

\ Entries of the form dd, length, 00 0f ac, number
0 value kde#
: find-kde ( n -- data len true | false )
  to kde#
  key-data key-data-len + to ie-end key-data
  begin dup 2+ ie-end u<= while
    dup 1+ c@ over + 2+ ie-end u> if drop false exit then
    dup c@ h# dd = over 1+ c@ 4 >= and if
      dup 2+ suite kde# = if dup 6 + swap 1+ c@ 4 - true exit then
    then
    dup 1+ c@ + 2+
  repeat
  drop false
;

: install-gtk ( -- ok? )
  1 find-kde 0= if false exit then     ( data len )
  d# 18 <> if drop false exit then
  dup c@ 3 and                         ( data n )
  over 2+ over d# 16 * gtk + d# 16 same? if 2drop true exit then
  over 2+ over d# 16 * gtk + d# 16 move
  nip 1+ >last                         ( last )
  key-adr d# 65 + desc-w@ over !
  key-adr d# 67 + desc-l@ swap cell+ !
  true
;

: install-tk ( -- )
  \ The same key again must not start the numbers again
  keyed? if ptk d# 32 + tk d# 16 same? if exit then then
  ptk d# 32 + tk d# 16 move
  tx-pn 6 0 fill  0 0 >last ! 0 0 >last cell+ !
  true to keyed?
;

\ The offer of the access point must be the one from its beacon; otherwise
\ somebody has changed that one to make us use something weaker
: same-offer? ( -- flag )
  key-data key-data-len h# 30 find-ie 0= if false exit then
  dup ap-rsn 1+ c@ = if ap-rsn 2+ swap same? else 2drop false then
;

: key-message1 ( -- )
  key-adr d# 17 + anonce d# 32 move
  note-counter
  derive-keys
  h# 108 wl-akm case 2 of 2 endof 6 of 3 endof 0 swap endcase or
  my-rsn dup 1+ c@ 2+ send-key
;

: reply-info ( -- info ) h# 300 key-version or ;

false value key-done?
: key-message3 ( -- )
  mic-ok? 0= if exit then
  newer? 0= if exit then
  key-adr d# 17 + anonce d# 32 same? 0= if exit then
  key-unwrap 0= if exit then
  same-offer? 0= if ." Wi-Fi: the access point contradicts itself" cr exit then
  install-gtk 0= if exit then
  note-counter
  reply-info 8 or 0 0 send-key
  install-tk
  true to key-done?
;

: key-group ( -- )
  keyed? 0= if exit then
  mic-ok? 0= if exit then
  newer? 0= if exit then
  key-unwrap 0= if exit then
  install-gtk 0= if exit then
  note-counter
  reply-info 0 0 send-key
;

: eapol-key ( addr len -- )
  dup /key-frame < if 2drop exit then
  over 1+ c@ 3 <> if 2drop exit then
  over 2+ be-w@ 4 + min                ( addr n )
  2dup to key-len to key-adr
  /key-frame < if drop exit then
  dup 4 + c@ 2 <> if drop exit then
  d# 97 + be-w@ /key-frame + key-len > if exit then
  wl-akm 0= if exit then
  key-info h# 1c8 and case
    h# 088 of key-message1 endof
    h# 1c8 of key-message3 endof
    h# 180 of key-group endof
  endcase
;

\ Answers are not sent while we are still taking frames from the card
4 constant #key-frames
h# 300 constant /key-slot
0 value key-frames
0 value key-in
0 value key-out
: >key-slot ( n -- addr ) #key-frames mod /key-slot * key-frames + ;

: keep-eapol ( addr len -- )
  key-in key-out - #key-frames = over /key-slot /n - > or if 2drop exit then
  key-in >key-slot 2dup ! cell+ swap move
  key-in 1+ to key-in
;
' keep-eapol to got-eapol

: key-work ( -- )
  begin key-in key-out <> while
    key-out >key-slot key-out 1+ to key-out
    dup cell+ swap @ eapol-key
  repeat
;

\ =========================================================================
\ Management frames
\ =========================================================================

false value ap-heard?                  \ a beacon from the one we want
false value auth-seen?
false value assoc-seen?
0 value auth-body
0 value auth-len
0 value assoc-status
false value wl-lost?
0 value lost-reason

: ap-beacon ( frame len -- )
  rx-stamp to ap-stamp
  over d# 24 + dup desc-l@ to ap-time-lo 4 + desc-l@ to ap-time-hi
  over d# 32 + desc-w@ to ap-interval
  d# 36 skip                        ( ies len )
  2dup 5 find-ie if
    2 >= if dup c@ to ap-dtim-count 1+ c@ to ap-dtim-period else drop then
  then
  ap-heard? 0= if
    ap-rsn 2 0 fill
    2dup h# 30 find-ie if
      dup ap-rsn 1+ c! ap-rsn 2+ swap move
    then
  then
  2drop true to ap-heard?
;

: got-beacon ( frame len -- )
  dup d# 38 < if 2drop exit then
  over c@ h# 80 = if
    over d# 16 + ap-bssid same-mac? if 2dup ap-beacon then
  then
  note-network
;

: from-peer? ( frame -- flag )
  dup d# 10 + ap-bssid same-mac? swap 4 + dup c@ 1 and 0<>
  swap nic-mac same-mac? or and
;

: got-frame ( frame len -- )
  dup d# 24 < if 2drop exit then
  over c@ h# fc and case               ( frame len )
    h# 80 of got-beacon endof
    h# 50 of got-beacon endof
    h# b0 of
      over from-peer? if
        d# 24 skip h# 200 min dup to auth-len auth-body swap move
        true to auth-seen?
      else 2drop then
    endof
    h# 10 of
      over from-peer? over d# 30 >= and if
        drop dup d# 26 + desc-w@ to assoc-status
        d# 28 + desc-w@ h# 3fff and to ap-aid
        true to assoc-seen?
      else 2drop then
    endof
    dup h# c0 = over h# a0 = or if     ( frame len type )
      drop over from-peer? if
        drop d# 24 + desc-w@ to lost-reason true to wl-lost?
      else 2drop then
      0
    else
      h# c and 8 = if got-data else 2drop then 0
    then
  endcase
;
' got-frame to wifi-input

\ =========================================================================
\ Joining
\ =========================================================================

1 constant err-not-found
2 constant err-refused
3 constant err-password
4 constant err-card
5 constant err-security

: heard? ( -- flag ) ap-heard? ;
: authenticated? ( -- flag ) auth-seen? ;
: associated? ( -- flag ) assoc-seen? wl-lost? or ;
: have-keys? ( -- flag ) key-work key-done? wl-lost? or ;

\ The best access point for the name
0 value best
: choose-net ( -- net | 0 )
  0 to best
  nets# 0 ?do
    i >net dup net-name                ( net name len )
    wl-name-len = if wl-name wl-name-len same? else drop false then if
      i >net best if best net-signal@ over net-signal@ > else true then
      if to best else drop then
    then
    drop
  loop
  best
;

: auth-open ( -- error )
  3 0 do
    false to auth-seen?
    h# b0 ap-bssid f-header 0 f-w, 1 f-w, 0 f-w,
    f-send if
      ['] authenticated? d# 300 wait-for if
        auth-len 6 >= if
          auth-body 4 + desc-w@ if err-refused else 0 then
          unloop exit
        then
      then
    then
  loop
  err-refused
;

: my-rates ( -- addr len )
  band-2? if " "(82 84 8b 96 0c 12 18 24)" else " "(8c 12 98 24 b0 48 60 6c)" then
;

\ Information for the access point: AES, and how we got the key
: make-rsn ( -- )
  0 to txf-len
  h# 30 f-b, d# 20 f-b, 1 f-w,
  " "(00 0f ac 04)" f-bytes,
  1 f-w, " "(00 0f ac 04)" f-bytes,
  1 f-w, " "(00 0f ac)" f-bytes, wl-akm f-b,
  0 f-w,
  txf my-rsn txf-len move
;

: associate ( -- error )
  wl-akm if make-rsn then
  3 0 do
    false to assoc-seen?
    0 ap-bssid f-header
    wl-akm if h# 431 else h# 421 then f-w, d# 10 f-w,
    0 f-b, wl-name-len f-b, wl-name wl-name-len f-bytes,
    1 f-b, my-rates dup f-b, f-bytes,
    band-2? if h# 32 f-b, 4 f-b, " "(30 48 60 6c)" f-bytes, then
    wl-akm if my-rsn dup 1+ c@ 2+ f-bytes, then
    f-send if
      ['] associated? d# 300 wait-for if
        wl-lost? if err-refused else
          assoc-status if err-refused else 0 then
        then
        unloop exit
      then
    then
  loop
  err-refused
;

: forget-keys ( -- )
  false to keyed? false to tk-used? false to key-done? false to wl-up?
  false to wl-lost? false to ap-heard?
  gtk d# 64 0 fill last-pn 5 2* cells 0 fill
  replay-counter 8 h# 00 fill
  0 to packet-in 0 to packet-out 0 to key-in 0 to key-out
;

: choose-akm ( security -- ok? )
  dup usable? 0= if drop false exit then
  dup 0= if drop 0 else
    sec-psk and if 2 else drop false exit then
  then
  to wl-akm true
;

\ Connect to wl-name with the key in pmk
: wl-connect ( -- error )
  forget-keys
  joined? if nic-reset radio-start 0= if err-card exit then then
  choose-net dup 0= if
    drop 0 to nets# radio-scan 0= if err-card exit then
    choose-net dup 0= if drop err-not-found exit then
  then                                 ( net )
  dup net-sec@ choose-akm 0= if drop err-security exit then
  dup ap-bssid 6 move net-channel@ to ap-channel
  make-nonce
  radio-join 0= if err-card exit then
  ['] heard? d# 600 wait-for 0= if err-not-found exit then
  auth-open ?dup if exit then
  associate ?dup if exit then
  radio-associated 0= if err-card exit then
  wl-akm if
    ['] have-keys? d# 5000 wait-for 0= wl-lost? or if err-password exit then
  then
  true to wl-up? 0
;

\ =========================================================================
\ Methods
\ =========================================================================

\ Connection lost: start over, but not all the time
0 value last-try
: wl-again ( -- )
  get-msecs last-try - d# 3000 u< if exit then
  nic-reset false to wl-up?
  radio-start if wl-connect drop then
  get-msecs to last-try
  wl-up? 0= to wl-lost?
;

\ The dictionary is too small for these. They stay when the card is closed.
: wl-buffers ( -- )
  txf if exit then
  h# 700 alloc-mem to txf
  #nets /net * alloc-mem to nets
  #packets /packet * alloc-mem to packets
  h# 200 alloc-mem to key-data
  #key-frames /key-slot * alloc-mem to key-frames
  h# 200 alloc-mem to auth-body
;

: radio-open ( -- ok? ) wl-buffers radio-start ;

: find-nets ( -- n )
  0 to nets#
  joined? if nic-reset radio-start 0= if 0 exit then then
  radio-scan drop nets#
;

\ The key has 32 bytes
: wl-join ( name len key -- error )
  pmk d# 32 move
  d# 32 min dup to wl-name-len wl-name swap move
  wl-connect
;

\ Connect to the stored network
: join-stored ( -- error )
  stored-xt dup if execute then
  if wl-join else err-not-found then
;

\ ... or let the user choose one
: join-net ( -- ok? )
  stored-xt 0= ask-xt 0= or if false exit then
  stored-xt execute if
    wl-join ?dup 0= if true exit then
    error-xt ?dup if execute else drop then
  then
  my-self ask-xt execute
;

: nic-start ( -- ok? ) radio-open dup if drop join-net then ;

external

: read ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  rx-poll key-work
  wl-lost? fw-dead? or if wl-again then
  packet-in packet-out = if 2drop -2 exit then
  packet-out >packet dup cell+ swap @  ( addr len packet n )
  rot min >r swap r@ move r>
  packet-out 1+ to packet-out
;

: write ( addr len -- actual )
  nic-open? wl-up? and 0= if 2drop -1 exit then
  dup d# 14 < over h# 5ea > or if 2drop -1 exit then
  tuck                                 ( len addr len )
  h# 108 2 pick f-header
  wl-akm if f-ccmp then
  " "(aa aa 03 00 00 00)" f-bytes,
  d# 12 skip f-bytes,
  wl-akm if f-encrypt then
  f-send 0= if drop -1 then
;

headerless
