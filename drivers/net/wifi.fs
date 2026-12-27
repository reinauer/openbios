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
" (sae-start-element)"  (find-xt) value sae-element-xt
" (sae-start-password)" (find-xt) value sae-password-xt
" (sae-commit)"   (find-xt) value sae-commit-xt
" (sae-shared)"   (find-xt) value sae-shared-xt
" (sae-confirm)"  (find-xt) value sae-confirm-xt
" (sae-check)"    (find-xt) value sae-check-xt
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
h# 40 constant sec-h2e                 \ SAE with hash to element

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
  dup sec-ccmp and 0<> swap sec-psk sec-psk256 or sec-sae or and 0<> and
;

: beacon-security ( frame len -- flags )
  over d# 34 + c@ h# 10 and 0= if 2drop 0 exit then
  d# 36 skip 2dup h# 30 find-ie if parse-rsn else sec-locked then
  -rot h# f4 find-ie if
    if c@ h# 20 and if sec-h2e or then else drop then
  then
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
0 value my-rsn-len
0 value ap-rsnx                        \ its extension, 0 if there is none
false value wl-mfp?                    \ management frames are protected
false value wl-h2e?

\ What we know, prepared by forth/admin/wifi.fs: flags (1 = key of WPA2,
\ 2 = element of WPA3, 4 = password), length of the password, and these
d# 168 constant /wl-key
create wl-key /wl-key allot
: wl-key? ( bit -- flag ) wl-key c@ and 0<> ;
: key-psk ( -- addr ) wl-key 8 + ;
: key-element ( -- addr ) wl-key d# 40 + ;
: key-password ( -- addr len ) wl-key d# 104 + wl-key 1+ c@ ;
create ap-rsn h# 102 allot             \ what the access point offers

create sae-own d# 96 allot
create sae-proof d# 34 allot
create anonce d# 32 allot
create snonce d# 32 allot
create ptk d# 48 allot                 \ KCK, KEK, TK
create tk d# 16 allot
create gtk d# 64 allot                 \ by number
create mic d# 32 allot
create igtk d# 16 allot                \ checks broadcasts of management
0 value igtk-id
0 value igtk-hi                        \ highest number received
0 value igtk-lo
create tx-pn 6 allot
create replay-counter 8 allot
false value keyed?                     \ there is a key for us
false value tk-used?                   \ and the access point uses it

\ Highest numbers received, for our key, the four for groups, and our key
\ with management frames
create last-pn 6 2* cells allot
5 constant key-management
: >last ( key -- addr ) 2* cells last-pn + ;

create aad d# 32 allot
create nonce d# 16 allot

: random? ( addr len -- ok? )
  cpu-random-xt if cpu-random-xt execute else 2drop false then
;

: make-nonce ( -- )                    \ a random number that is used once
  snonce d# 32 random? if exit then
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

: in-secret ( -- key )
  in-key dup 0= swap key-management = or if tk else in-key 1- d# 16 * gtk + then
;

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
  in-frame 4 + c@ 1 and if dup 3 + c@ 6 rshift 1+ else 0 then
  in-frame c@ h# c and 0= if drop key-management then to in-key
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
0 value bip-buf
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

: install-igtk ( -- )
  wl-mfp? 0= if exit then
  9 find-kde 0= if exit then           ( data len )
  d# 24 <> if drop exit then
  dup 8 + igtk d# 16 same? if drop exit then
  dup 8 + igtk d# 16 move
  dup desc-w@ to igtk-id
  dup 2+ desc-w@ to igtk-lo 4 + desc-l@ to igtk-hi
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
  key-data key-data-len h# f4 find-ie if if c@ else drop 0 then else 0 then
  ap-rsnx = and
;

: key-message1 ( -- )
  key-adr d# 17 + anonce d# 32 move
  note-counter
  derive-keys
  h# 108 wl-akm case 2 of 2 endof 6 of 3 endof 0 swap endcase or
  my-rsn my-rsn-len send-key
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
  install-igtk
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
  install-igtk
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

-1 value query-id
: send-query-answer ( -- )
  h# d0 ap-bssid f-header f-ccmp
  8 f-b, 1 f-b, query-id f-w,
  -1 to query-id
  f-encrypt f-send drop
;

: key-work ( -- )
  begin key-in key-out <> while
    key-out >key-slot key-out 1+ to key-out
    dup cell+ swap @ eapol-key
  repeat
  query-id 0>= if send-query-answer then
;

\ =========================================================================
\ Management frames
\ =========================================================================

false value ap-heard?                  \ a beacon from the one we want
false value assoc-seen?
\ The two messages of an authentication
h# 200 constant /auth
0 value auth-body
create auth-lens 2 cells allot
: auth-len ( n -- addr ) 1- cells auth-lens + ;
: auth-msg ( n -- addr len ) dup 1- /auth * auth-body + swap auth-len @ ;
0 value assoc-status
0 value assoc-wait                     \ in ms, when it wants us to come back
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
    2dup h# f4 find-ie if if c@ else drop 0 then else 0 then to ap-rsnx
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

: got-auth ( frame len -- )
  d# 24 skip /auth min                 ( body len )
  dup 6 < if 2drop exit then
  over 2+ desc-w@ dup 1 2 between 0= if 3drop exit then
  2dup auth-len !                      ( body len n )
  1- /auth * auth-body + swap move
;

\ Broadcasts of management frames end with a number and a checksum, which
\ only the access point can make
0 value bip-len
0 value bip-hi
0 value bip-lo
: bip-ok? ( frame len -- flag )
  dup d# 44 < over h# 180 > or if 2drop false exit then
  2dup + d# 18 -                       ( frame len mmie )
  dup desc-w@ h# 104c <> if 3drop false exit then
  dup 2+ desc-w@ igtk-id <> if 3drop false exit then
  dup 6 + desc-l@ to bip-hi 4 + desc-w@ to bip-lo          ( frame len )
  bip-hi igtk-hi = if bip-lo igtk-lo u> else bip-hi igtk-hi u> then 0= if
    2drop false exit
  then
  d# 24 - to bip-len
  dup c@ bip-buf c!  dup 1+ c@ h# c7 and bip-buf 1+ c!
  dup 4 + bip-buf 2+ d# 18 move
  d# 24 + bip-buf d# 20 + bip-len move
  bip-buf d# 20 + bip-len + 8 - dup their-mic 8 move 8 0 fill
  igtk bip-buf bip-len d# 20 + mic cmac-xt execute
  mic their-mic 8 same-secret-xt execute dup if
    bip-lo to igtk-lo bip-hi to igtk-hi
  then
;

\ With protection, a goodbye that is not from the access point is ignored
: got-leave ( frame len -- )
  wl-mfp? keyed? and if
    over 4 + c@ 1 and if
      2dup bip-ok? 0= if 2drop exit then
      d# 24 skip
    else
      over 1+ c@ h# 40 and 0= if 2drop exit then
      decrypt 0= if exit then
    then
  else d# 24 skip then
  2 < if drop exit then
  desc-w@ to lost-reason true to wl-lost?
;

\ The access point asks whether we are still there; answer it later
: got-action ( frame len -- )
  over 1+ c@ h# 40 and 0<> keyed? and 0= if 2drop exit then
  decrypt 0= if exit then
  4 < if drop exit then
  dup c@ 8 = over 1+ c@ 0= and if 2+ desc-w@ to query-id else drop then
;

\ An access point that refuses for now tells how long, in units of 1024 us
: come-back ( ies len -- ms )
  h# 38 find-ie 0= if d# 200 exit then
  5 = if dup c@ 3 = else false then 0= if drop d# 200 exit then
  1+ desc-l@ dup d# 3000 u> if drop d# 3000 then
  dup d# 40 / + d# 50 +
;

: got-frame ( frame len -- )
  dup d# 24 < if 2drop exit then
  over c@ h# fc and case               ( frame len )
    h# 80 of got-beacon endof
    h# 50 of got-beacon endof
    h# b0 of
      over from-peer? if
        got-auth
      else 2drop then
    endof
    h# 10 of
      over from-peer? over d# 30 >= and if
        2dup d# 30 skip come-back to assoc-wait
        drop dup d# 26 + desc-w@ to assoc-status
        d# 28 + desc-w@ h# 3fff and to ap-aid
        true to assoc-seen?
      else 2drop then
    endof
    dup h# c0 = over h# a0 = or if     ( frame len type )
      drop over from-peer? if got-leave else 2drop then
      0
    else dup h# d0 = if
      drop over from-peer? if got-action else 2drop then
      0
    else
      h# c and 8 = if got-data else 2drop then 0
    then then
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
-1 constant err-later                  \ only used here

: heard? ( -- flag ) ap-heard? ;
: authenticated? ( -- flag ) 2 auth-len @ 0<> ;
: committed? ( -- flag ) 1 auth-len @ 0<> ;
: associated? ( -- flag ) assoc-seen? wl-lost? or ;
: have-keys? ( -- flag ) key-work key-done? wl-lost? or ;

\ The best access point for the name that we have not tried yet
create tried #nets allot
0 value best
: choose-net ( -- net | 0 )
  0 to best
  nets# 0 ?do
    i >net dup net-name                ( net name len )
    wl-name-len = if wl-name wl-name-len same? else drop false then
    i tried + c@ 0= and if
      i >net best if best net-signal@ over net-signal@ > else true then
      if to best else drop then
    then
    drop
  loop
  best
;

: auth-open ( -- error )
  3 0 do
    0 2 auth-len !
    h# b0 ap-bssid f-header 0 f-w, 1 f-w, 0 f-w,
    f-send if
      ['] authenticated? d# 300 wait-for if
        2 auth-msg drop 4 + desc-w@ if err-refused else 0 then
        unloop exit
      then
    then
  loop
  err-refused
;

\ WPA3: both sides show that they know the password, without giving somebody
\ who listens something to try passwords on
create sae-random d# 64 allot
create sae-token h# 100 allot
0 value sae-token-len

: sae-begin ( -- ok? )
  wl-h2e? if
    key-element nic-mac ap-bssid sae-element-xt execute
  else
    key-password nic-mac ap-bssid sae-password-xt execute
  then
  0= if false exit then
  d# 16 0 do
    sae-random d# 64 random? 0= if leave then
    sae-random sae-own sae-commit-xt execute if
      sae-random d# 64 0 fill true unloop exit
    then
  loop
  false
;

: f-auth ( status n -- )               \ start of a message for SAE
  h# b0 ap-bssid f-header 3 f-w, f-w, f-w,
;

: send-commit ( -- ok? )
  0 1 auth-len ! 0 2 auth-len !
  wl-h2e? if d# 126 else 0 then 1 f-auth
  d# 19 f-w,
  wl-h2e? 0= if sae-token sae-token-len f-bytes, then
  sae-own d# 96 f-bytes,
  wl-h2e? sae-token-len 0<> and if
    h# ff f-b, sae-token-len 1+ f-b, d# 93 f-b, sae-token sae-token-len f-bytes,
  then
  f-send
;

\ A busy access point first wants to see that we receive its answers
: note-token ( addr len -- )
  d# 8 skip
  wl-h2e? if d# 3 skip then
  0 max h# 100 min dup to sae-token-len sae-token swap move
;

: sae-exchange ( -- error )
  0 to sae-token-len
  5 0 do
    send-commit if
      ['] committed? d# 400 wait-for if
        1 auth-msg over 4 + desc-w@    ( msg len status )
        dup d# 76 = if drop note-token else
          wl-h2e? if d# 126 else 0 then <> if 2drop err-refused unloop exit then
          d# 104 < if drop err-refused unloop exit then
          dup 6 + desc-w@ d# 19 <> if drop err-refused unloop exit then
          8 + pmk sae-shared-xt execute 0= if err-password unloop exit then
          0 unloop exit
        then
      then
    then
  loop
  err-refused
;

: auth-sae ( -- error )
  sae-begin 0= if err-security exit then
  sae-exchange ?dup if exit then
  3 0 do
    0 2 f-auth
    i 1+ sae-proof sae-confirm-xt execute sae-proof d# 34 f-bytes,
    f-send if
      ['] authenticated? d# 400 wait-for if
        2 auth-msg over 4 + desc-w@ 0= swap d# 40 >= and if
          6 + sae-check-xt execute if 0 else err-password then
        else drop err-password then
        unloop exit
      then
    then
  loop
  err-password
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
  wl-mfp? if
    h# 80 f-w, 0 f-w, " "(00 0f ac 06)" f-bytes,
  else 0 f-w, then
  txf-len 2- txf 1+ c!
  wl-h2e? if h# f4 f-b, 1 f-b, h# 20 f-b, then
  txf my-rsn txf-len move  txf-len to my-rsn-len
;

: associate ( -- error )
  wl-akm if make-rsn then
  8 0 do
    false to assoc-seen?
    0 ap-bssid f-header
    wl-akm if h# 431 else h# 421 then f-w, d# 10 f-w,
    0 f-b, wl-name-len f-b, wl-name wl-name-len f-bytes,
    1 f-b, my-rates dup f-b, f-bytes,
    band-2? if h# 32 f-b, 4 f-b, " "(30 48 60 6c)" f-bytes, then
    wl-akm if my-rsn my-rsn-len f-bytes, then
    f-send if
      ['] associated? d# 300 wait-for if
        wl-lost? if d# 200 to assoc-wait err-later unloop exit then
        assoc-status case
          0 of 0 endof
          d# 30 of err-later endof
          err-refused swap
        endcase
        unloop exit
      then
    then
  loop
  err-refused
;

: forget-keys ( -- )
  false to keyed? false to tk-used? false to key-done? false to wl-up?
  false to wl-lost? false to ap-heard?
  gtk d# 64 0 fill igtk d# 16 0 fill last-pn 6 2* cells 0 fill
  -1 to query-id
  replay-counter 8 h# 00 fill
  0 to packet-in 0 to packet-out 0 to key-in 0 to key-out
;

: choose-akm ( security -- ok? )
  dup usable? 0= if drop false exit then
  false to wl-mfp? false to wl-h2e?
  dup 0= if to wl-akm true exit then
  \ WPA3 if we can: it needs the element, or the password for older ones
  dup sec-sae and if
    dup sec-h2e and 0<> 2 wl-key? and to wl-h2e?
    wl-h2e? 4 wl-key? or sae-commit-xt 0<> and if
      drop 8 to wl-akm true to wl-mfp? true exit
    then
    false to wl-h2e?
  then
  1 wl-key? 0= if drop false exit then
  key-psk pmk d# 32 move
  dup sec-mfp and 0<> to wl-mfp?
  dup sec-psk and if 2 else dup sec-psk256 and if 6 else 0 then then
  nip dup to wl-akm 0<>
;

\ Say goodbye, so that the access point does not keep the old connection
: wl-leave ( -- )
  wl-up? wl-lost? 0= and fw-dead? 0= and if
    h# c0 ap-bssid f-header
    wl-mfp? if f-ccmp then
    3 f-w,
    wl-mfp? if f-encrypt then
    f-send drop
  then
  false to wl-up?
;

overload
: nic-reset ( -- ) wl-leave nic-reset ;

: never? ( -- flag ) false ;

\ When we were here before and did not say goodbye, the access point refuses
\ until it has found out that the earlier connection is dead. By then it has
\ forgotten that we have authenticated, too.
: join-ap ( -- error )
  4 0 do
    false to wl-lost?
    wl-akm 8 = if auth-sae else auth-open then ?dup 0= if associate then
    dup err-later <> if unloop exit then
    drop ['] never? assoc-wait wait-for drop
  loop
  err-refused
;

: radio-ready? ( -- ok? )
  joined? dup if nic-reset then        \ says goodbye, that needs the keys
  forget-keys
  if radio-start else true then
;

: join-one ( net -- error )
  dup nets - /net / tried + 1 swap c!
  radio-ready? 0= if drop err-card exit then
  dup net-sec@ choose-akm 0= if drop err-security exit then
  dup ap-bssid 6 move net-channel@ to ap-channel
  make-nonce
  radio-join 0= if err-card exit then
  ['] heard? d# 600 wait-for 0= if err-not-found exit then
  join-ap ?dup if exit then
  radio-associated 0= if err-card exit then
  wl-akm if
    ['] have-keys? d# 5000 wait-for 0= wl-lost? or if err-password exit then
  then
  true to wl-up? 0
;

\ Connect to wl-name with what we know. Networks with several access points
\ or bands turn us away from one when they want us to use another.
: wl-connect ( -- error )
  radio-ready? 0= if err-card exit then
  tried #nets 0 fill
  choose-net 0= if
    0 to nets# radio-scan 0= if err-card exit then
  then
  err-not-found                        ( error )
  begin choose-net ?dup while          ( error net )
    nip join-one
    dup err-refused = over err-not-found = or over err-security = or 0= if
      exit
    then
  repeat
;

\ =========================================================================
\ Methods
\ =========================================================================

\ Connection lost: start over, but not all the time
0 value last-try
: wl-again ( -- )
  get-msecs last-try - d# 3000 u< if exit then
  nic-reset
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
  /auth 2* alloc-mem to auth-body
  h# 200 alloc-mem to bip-buf
;

: radio-open ( -- ok? ) wl-buffers radio-start ;

: find-nets ( -- n )
  0 to nets#
  joined? if nic-reset radio-start 0= if 0 exit then then
  radio-scan drop nets#
;

: wl-join ( name len key -- error )
  wl-key /wl-key move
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
