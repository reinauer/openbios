\ tag: wireless networks: settings and commands
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

[IFDEF] CONFIG_WIFI

\ What is stored is made from the password and the name of the network, and
\ is all that is needed to connect: the key of WPA2 as 64 digits, zeros if
\ the network does not use it, and for WPA3 another 128 digits. Only for the
\ first access points with WPA3 that is not enough, and the password itself
\ follows after a colon.
s" "         s" wifi-network"         str-config
s" "         s" wifi-key"             str-config

\ The same as the driver wants it (wl-key in drivers/net/wifi.fs)
d# 168 constant /wifi-key
create wifi-key-buf /wifi-key allot
: wifi-psk ( -- addr ) wifi-key-buf 8 + ;
: wifi-element ( -- addr ) wifi-key-buf 28 + ;
: wifi-password ( -- addr ) wifi-key-buf 68 + ;
create wifi-pass-buf 40 allot

: (wifi-has) ( bit -- ) wifi-key-buf c@ or wifi-key-buf c! ;

: (hex-digit) ( n -- char ) dup 9 > if 57 else 30 then + ;

d# 260 constant /wifi-hex
create wifi-hex-buf /wifi-hex allot
0 value wifi-hex-len
: (hex,) ( addr len -- )
  bounds ?do
    i c@ dup 4 rshift (hex-digit) swap f and (hex-digit)
    wifi-hex-buf wifi-hex-len + tuck 1+ c! c!
    wifi-hex-len 2+ to wifi-hex-len
  loop
;

: (wifi-key>str) ( -- str len )
  0 to wifi-hex-len
  wifi-key-buf c@ 0= if s" " exit then
  wifi-psk 20 (hex,)
  wifi-key-buf c@ 2 and if wifi-element 40 (hex,) then
  wifi-key-buf c@ 4 and if
    [char] : wifi-hex-buf wifi-hex-len + c!
    wifi-password wifi-hex-buf wifi-hex-len + 1+ wifi-key-buf 1+ c@ move
    wifi-hex-len 1+ wifi-key-buf 1+ c@ + to wifi-hex-len
  then
  wifi-hex-buf wifi-hex-len
;

\ Convert 2 * len digits
: (hex>) ( str addr len -- ok? )
  0 ?do                                ( str addr )
    over i 2* + dup c@ 10 digit 0= if 2drop 2drop false unloop exit then
    swap 1+ c@ 10 digit 0= if 2drop 2drop false unloop exit then
    swap 4 lshift or over i + c!
  loop
  2drop true
;

: (wifi-keep-password) ( str len -- )
  40 min dup wifi-key-buf 1+ c! wifi-password swap move 4 (wifi-has)
;

: (str>wifi-key) ( str len -- ok? )
  wifi-key-buf /wifi-key erase
  dup 0= if 2drop true exit then
  dup 40 < if 2drop false exit then
  over wifi-psk 20 (hex>) 0= if 2drop false exit then
  0 wifi-psk 20 bounds do i c@ or loop if 1 (wifi-has) then
  40 /string
  dup 80 >= if
    over c@ [char] : <> if
      over wifi-element 40 (hex>) 0= if 2drop false exit then
      2 (wifi-has) 80 /string
    then
  then
  dup if
    over c@ [char] : <> if 2drop false exit then
    1 /string (wifi-keep-password)
  else 2drop then
  true
;

\ The network to use without asking
: (wifi-stored) ( -- name len key true | false )
  wifi-network dup 0= if 2drop false exit then
  wifi-key (str>wifi-key) 0= if 2drop false exit then
  wifi-key-buf true
;

: (wifi-error$) ( error -- str len )
  case
    1 of s" The network is not in range" endof
    2 of s" The access point refuses the connection" endof
    3 of s" The access point does not accept the password" endof
    4 of s" The card does not work" endof
    5 of s" This kind of security is not supported" endof
    6 of s" A password has at least 8 characters" endof
    >r s" Unknown error" r>
  endcase
;
: .wifi-error ( error -- ) ." Wi-Fi: " (wifi-error$) type cr ;

\ -------------------------------------------------------------------------
\ List of networks
\ -------------------------------------------------------------------------

\ An access point has a number in the driver. Networks with several of them
\ are shown once, with the strongest.
40 constant #wifi-list
create wifi-list #wifi-list allot
0 value wifi-count
0 value wifi-ih

: (wifi-net) ( n -- name len channel signal security )
  " network" wifi-ih $call-method
;
: (wifi-name) ( n -- name len ) (wifi-net) 3drop ;
: (wifi-signal) ( n -- signal ) (wifi-net) drop nip nip nip ;
: (wifi-nth) ( i -- n ) wifi-list + c@ ;

: (wifi-same) ( n -- i true | false )
  (wifi-name)
  wifi-count 0 ?do
    2dup i (wifi-nth) (wifi-name) $= if 2drop i true unloop exit then
  loop
  2drop false
;

: (wifi-note) ( n -- )
  dup (wifi-name) nip 0= if drop exit then
  dup (wifi-same) if
    dup (wifi-nth) (wifi-signal) 2 pick (wifi-signal) >
    if wifi-list + c! else 2drop then
    exit
  then
  wifi-count #wifi-list = if drop exit then
  wifi-list wifi-count + c!  wifi-count 1+ to wifi-count
;

: (wifi-sort) ( -- )                   \ the strongest first
  wifi-count 0 ?do
    wifi-count i 1+ ?do
      i (wifi-nth) (wifi-signal) j (wifi-nth) (wifi-signal) < if
        i (wifi-nth) j (wifi-nth) wifi-list i + c! wifi-list j + c!
      then
    loop
  loop
;

: (wifi-look) ( ih -- )
  to wifi-ih 0 to wifi-count
  " scan" wifi-ih $call-method
  0 ?do i (wifi-note) loop
  (wifi-sort)
;

: (wifi-row) ( i -- name len channel signal security ) (wifi-nth) (wifi-net) ;

\ What the network uses (see drivers/net/wifi.fs)
: (wifi-usable?) ( security -- flag )
  dup 0= if drop true exit then
  dup 10 and 0<> swap e and 0<> and
;

: .wifi-security ( security -- )
  dup 0= if drop ." open" exit then
  dup (wifi-usable?) 0= if ." not supported " then
  dup 6 and if ." WPA2 " then
  8 and if ." WPA3 " then
;

: .wifi-list ( -- )
  wifi-count 0= if ." No wireless networks found" cr exit then
  base @ >r decimal
  wifi-count 0 ?do
    i (wifi-row)                       ( name len channel signal security )
    i 1+ 3 .r space space
    >r 2swap dup >r type 22 r> - 1 max spaces
    ." -" 0 .r ."  dBm  channel " 4 .r space space
    r> .wifi-security cr
  loop
  r> base !
;

\ -------------------------------------------------------------------------
\ Choosing one
\ -------------------------------------------------------------------------

create wifi-line 8 allot
: (wifi-choice) ( -- i true | false )
  ." Number of the network (Return for none): "
  wifi-line 8 accept cr wifi-line swap
  dup 0= if 2drop false exit then
  base @ >r decimal $number r> base ! if false exit then
  1- dup 0 wifi-count within 0= if drop ." There is no such number" cr false exit then
  true
;

: (wifi-store) ( name len -- )
  (wifi-key>str) s" wifi-key" ($setenv)
  s" wifi-network" $setenv
  wifi-hex-buf /wifi-hex erase
;

\ 64 digits are the key of WPA2 itself
0 value wifi-security
: (wifi-make-key) ( name len password len -- error )
  wifi-key-buf /wifi-key erase
  dup 40 = if
    drop wifi-psk 20 (hex>) nip nip if 1 (wifi-has) 0 else 3 then exit
  then
  dup 8 < if 2drop 2drop 6 exit then
  2swap                                ( password len name len )
  wifi-security 6 and if
    2over 2over wifi-psk s" (wifi-psk)" $find if execute 1 (wifi-has) else
      2drop 3drop 2drop
    then
  then
  wifi-security 8 and if
    2over 2over wifi-element s" (sae-element)" $find if execute 2 (wifi-has) else
      2drop 3drop 2drop
    then
    \ Without hash to element the password is needed every time
    wifi-security 40 and 0= if 2over (wifi-keep-password) then
  then
  2drop 2drop 0
;

\ Connect to a network of the list, and store it if that works
: (wifi-join) ( i password len -- error )
  2>r (wifi-row) nip nip dup to wifi-security      ( name len security )
  dup (wifi-usable?) 0= if 3drop 2r> 2drop 5 exit then
  wifi-key-buf /wifi-key erase
  if
    2dup 2r> (wifi-make-key) ?dup if >r 2drop r> exit then
  else 2r> 2drop then                  ( name len )
  2dup wifi-key-buf " connect" wifi-ih $call-method
  ?dup if >r 2drop r> exit then
  (wifi-store) 0
;

: (wifi-try) ( i -- ok? )
  dup (wifi-row) nip nip nip nip       ( i security )
  dup (wifi-usable?) 0= if 2drop 5 .wifi-error false exit then
  if
    ." Password: " wifi-pass-buf 40 (read-password)
    dup 0= if 2drop false exit then
  else 0 then                          ( i len )
  ." Connecting to " over (wifi-row) 3drop type ." ..." cr
  wifi-pass-buf swap (wifi-join)
  wifi-pass-buf 40 erase
  dup if .wifi-error false else drop true then
;

\ Let the user choose a network for a card that has been opened. The choice
\ is stored if it works.
: (wifi-ask) ( ih -- connected? )
  unattended? if
    drop ." Wi-Fi: use set-wifi-network to choose a network" cr false exit
  then
  ." Looking for wireless networks..." cr
  (wifi-look) .wifi-list
  wifi-count 0= if false exit then
  begin
    (wifi-choice) 0= if false exit then
    (wifi-try) if true exit then
  again
;

: (wifi-open) ( -- ih | 0 )
  s" wifi:scan" open-dev
  dup 0= if ." There is no wireless network card" cr then
;

: wifi-scan ( -- )
  (wifi-open) ?dup if dup (wifi-look) .wifi-list close-dev then
;

: set-wifi-network ( -- )
  (wifi-open) ?dup if
    dup (wifi-ask) if ." Connected. The network is stored." cr then
    close-dev
  then
;

: forget-wifi-network ( -- )
  s" " s" wifi-key" ($setenv)
  s" " s" wifi-network" $setenv
;

\ "net" is the wireless card if there is no other
: (wifi-net-alias) ( -- )
  s" /aliases" find-dev 0= if exit then
  >r s" net" r@ get-package-property if
    s" wifi" r@ get-package-property 0= if
      s" net" r@ (property)
    then
  else 2drop then
  r> drop
;

[THEN]
