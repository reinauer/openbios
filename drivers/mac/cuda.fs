\ tag: Apple VIA-CUDA controller driver (ADB, RTC, power/reset)
\
\ FCode driver for the VIA-CUDA microcontroller found on OldWorld and early
\ NewWorld PowerMac systems (Mac-IO offset 0x16000). Implements VIA shift-
\ register handshake, (adb-req) ADB packet forwarding, Apple RTC (get-time /
\ set-time), power-off / reset-all, and delegates ADB bus probing to adb.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/cuda.c):
\   Copyright (C) 2004-2006 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ VIA-CUDA register offsets and bit definitions (drivers/cuda.c)
\ -------------------------------------------------------------------------

h# 00016000 constant io-cuda-offset
h# 00002000 constant io-cuda-size
h# 200      constant via-rs

0           constant via-b
d# 10 via-rs * constant via-sr
d# 11 via-rs * constant via-acr
d# 13 via-rs * constant via-ifr

h# 08       constant cuda-treq
h# 10       constant cuda-tack
h# 20       constant cuda-tip
h# 10       constant cuda-sr-out
h# 04       constant cuda-sr-int

h# 10       constant cuda-buf-size
0           constant cuda-pkt-adb
1           constant cuda-pkt-cuda

h# 03       constant cuda-cmd-get-time
h# 09       constant cuda-cmd-set-time
h# 0a       constant cuda-cmd-powerdown
h# 11       constant cuda-cmd-reset

d# 1000000  constant cuda-irq-timeout

headerless

\ -------------------------------------------------------------------------
\ Optional firmware word lookups
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"    (find-xt) value active-pkg-xt
" active-package!"   (find-xt) value active-pkg!-xt
" find-dev"          (find-xt) value find-dev-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" (property)"        (find-xt) value (property)-xt
" (is-user-word)"    (find-xt) value is-user-word-xt
" get-package-path"  (find-xt) value get-pkg-path-xt

\ -------------------------------------------------------------------------
\ Controller state & scratch buffers
\ -------------------------------------------------------------------------

0 value cuda-base
0 value cuda-node-ph

create cuda-obuf     d# 64 allot
create cuda-cmd-buf  8 allot
create cuda-path-buf d# 96 allot

create days-month
  d# 31 c, d# 28 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
  d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
create days-month-leap
  d# 31 c, d# 29 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
  d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,

\ -------------------------------------------------------------------------
\ Package, property, and register helpers
\ -------------------------------------------------------------------------

: pkg-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if
    execute ?dup if exit then
  then
  my-self ?dup if ihandle>phandle else 0 then
;

: set-active-pkg ( ph -- )
  active-pkg!-xt ?dup if execute else drop then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if
    execute
  else
    2drop false
  then
;

: set-node-prop ( prop-addr prop-len name-str name-len ph -- )
  (property)-xt ?dup if
    execute
  else
    drop 2drop 2drop
  then
;

: set-alias ( path-str path-len alias-str alias-len -- )
  " /aliases" do-find-dev if
    >r 2swap encode-string 2swap r> set-node-prop
  else
    2drop 2drop
  then
;

: str=? ( a1 l1 a2 l2 -- flag )
  rot over <> if
    3drop false
  else
    comp 0=
  then
;

: has-prop? ( str len -- flag )
  pkg-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len ph -- val true | false )
  get-package-property if false exit then
  dup 4 >= if
    decode-int nip nip true
  else
    2drop false
  then
;

: run-fcode-module ( name-str name-len -- found? )
  eval-mod-xt ?dup if
    execute
  else
    2drop false
  then
;

: install-user-word ( xt name-str name-len -- )
  is-user-word-xt ?dup if
    >r rot r> execute
  else
    2drop drop
  then
;

: cuda-reg@ ( reg -- val )
  cuda-base + rb@
;

: cuda-reg! ( val reg -- )
  cuda-base + rb!
;

\ -------------------------------------------------------------------------
\ VIA-CUDA shift-register protocol
\ -------------------------------------------------------------------------

: cuda-wait-irq ( -- )
  cuda-irq-timeout 0 do
    via-ifr cuda-reg@
    dup h# 7f and via-ifr cuda-reg!
    cuda-sr-int and if unloop exit then
  loop
;

0 value cr-pkt
0 value cr-buf
0 value cr-len
0 value cr-obuf
0 value cr-olen

: cuda-request ( pkt-type buf len obuf -- olen )
  to cr-obuf to cr-len to cr-buf to cr-pkt
  cuda-base 0= if 0 exit then

  via-acr cuda-reg@ cuda-sr-out or via-acr cuda-reg!
  cr-pkt via-sr cuda-reg!
  via-b cuda-reg@ cuda-tip invert and via-b cuda-reg!

  cr-buf 0<> cr-len 0> and if
    cr-len 0 do
      cuda-wait-irq
      cr-buf i + c@ via-sr cuda-reg!
      via-b cuda-reg@ cuda-tack xor via-b cuda-reg!
    loop
  then

  cuda-wait-irq
  via-acr cuda-reg@ cuda-sr-out invert and via-acr cuda-reg!
  via-sr cuda-reg@ drop
  via-b cuda-reg@ cuda-tip or cuda-tack or via-b cuda-reg!

  0 to cr-olen
  cr-obuf if
    cuda-wait-irq
    via-sr cuda-reg@ drop
    via-b cuda-reg@ cuda-tip invert and via-b cuda-reg!
    begin
      cuda-wait-irq
      via-sr cuda-reg@
      cr-olen cuda-buf-size < if
        cr-obuf cr-olen + c!
        cr-olen 1+ to cr-olen
      else
        drop
      then
      via-b cuda-reg@ cuda-treq and 0=
    while
      via-b cuda-reg@ cuda-tack xor via-b cuda-reg!
    repeat
    via-b cuda-reg@ cuda-tip or cuda-tack or via-b cuda-reg!
    cuda-wait-irq
    via-sr cuda-reg@ drop
  then
  cr-olen
;

\ -------------------------------------------------------------------------
\ RTC calendar conversion (seconds since 1904-01-01)
\ -------------------------------------------------------------------------

0 value rtc-now
0 value rtc-sec
0 value rtc-min
0 value rtc-hr
0 value rtc-day
0 value rtc-mon
0 value rtc-yr
0 value rtc-cur
0 value rtc-days

: is-leap? ( year -- flag )
  dup 4 mod 0=
  over d# 100 mod 0<> and
  swap d# 400 mod 0= or
;

: cuda-rtc-get ( -- sec min hr day mon yr )
  cuda-cmd-get-time cuda-cmd-buf c!
  cuda-pkt-cuda cuda-cmd-buf 1 cuda-obuf cuda-request drop

  cuda-obuf 3 + c@ d# 24 lshift
  cuda-obuf 4 + c@ d# 16 lshift or
  cuda-obuf 5 + c@ d# 8 lshift or
  cuda-obuf 6 + c@ or
  to rtc-now

  rtc-now d# 60 u/mod to rtc-now to rtc-sec
  rtc-now d# 60 u/mod to rtc-now to rtc-min
  rtc-now d# 24 u/mod to rtc-now to rtc-hr

  rtc-now d# 100 * d# 36525 u/mod nip to rtc-yr
  rtc-now rtc-yr d# 36525 * d# 100 / - to rtc-now
  rtc-yr d# 1904 + to rtc-yr

  rtc-yr is-leap? if days-month-leap else days-month then to rtc-days
  0 to rtc-cur
  0 to rtc-mon
  begin
    rtc-mon d# 12 < if
      rtc-now rtc-cur rtc-days rtc-mon + c@ + >
    else
      false
    then
  while
    rtc-cur rtc-days rtc-mon + c@ + to rtc-cur
    rtc-mon 1+ to rtc-mon
  repeat
  rtc-mon 1+ to rtc-mon
  rtc-now rtc-cur - to rtc-day

  rtc-sec rtc-min rtc-hr rtc-day rtc-mon rtc-yr
;

: cuda-rtc-set ( sec min hr day mon yr -- )
  to rtc-yr to rtc-mon to rtc-day to rtc-hr to rtc-min to rtc-sec

  rtc-yr is-leap? if days-month-leap else days-month then to rtc-days
  rtc-yr d# 1904 - d# 36525 * d# 100 / rtc-day +
  rtc-mon 1- 0 max d# 11 min 0 ?do
    rtc-days i + c@ +
  loop
  d# 24 * rtc-hr +
  d# 60 * rtc-min +
  d# 60 * rtc-sec +
  to rtc-now

  cuda-cmd-set-time cuda-cmd-buf c!
  rtc-now d# 24 rshift h# ff and cuda-cmd-buf 1+ c!
  rtc-now d# 16 rshift h# ff and cuda-cmd-buf 2 + c!
  rtc-now 8 rshift h# ff and cuda-cmd-buf 3 + c!
  rtc-now h# ff and cuda-cmd-buf 4 + c!
  cuda-pkt-cuda cuda-cmd-buf 5 cuda-obuf cuda-request drop
;

\ -------------------------------------------------------------------------
\ Power control
\ -------------------------------------------------------------------------

: cuda-power-off ( -- )
  cuda-cmd-powerdown cuda-cmd-buf c!
  cuda-pkt-cuda cuda-cmd-buf 1 cuda-obuf cuda-request drop
;

: cuda-reset-all ( -- )
  cuda-cmd-reset cuda-cmd-buf c!
  cuda-pkt-cuda cuda-cmd-buf 1 cuda-obuf cuda-request drop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 & ADB transport methods
\ -------------------------------------------------------------------------

0 value ar-snd
0 value ar-slen
0 value ar-rcv
0 value ar-pos
0 value ar-len

external

: open ( -- flag )
  true
;

: close ( -- )
;

: (adb-req) ( snd-buf snd-len rcv-buf -- rcv-len )
  to ar-rcv to ar-slen to ar-snd
  cuda-pkt-adb ar-snd ar-slen cuda-obuf cuda-request to ar-len

  \ The CUDA puts the command in front of the data, but QEMU before 11.2
  \ does not. ADB data has at least two bytes, so an answer of four cannot have
  \ the command, even if the first byte of the data looks like it.
  ar-len 1 > cuda-obuf c@ cuda-pkt-adb = and if
    ar-len 2 > ar-len 4 <> and cuda-obuf 2 + c@ ar-snd c@ = and if
      cuda-obuf 3 + to ar-pos
      ar-len 3 - to ar-len
    else
      cuda-obuf 2 + to ar-pos
      ar-len 2 - to ar-len
    then
  else
    ar-len 0> if
      cuda-obuf 1+ to ar-pos
      ar-len 1- to ar-len
    else
      cuda-obuf to ar-pos
      0 to ar-len
    then
  then

  ar-len 0 max 8 min to ar-len
  ar-rcv 0<> ar-len 0> and if
    ar-pos ar-rcv ar-len move
  then
  ar-len
;

headerless

\ -------------------------------------------------------------------------
\ Initialization & child nodes (rtc, power-mgt, adb)
\ -------------------------------------------------------------------------

0 value ac-cstr
0 value ac-clen
0 value ac-astr
0 value ac-alen
0 value ac-plen

: append-cuda-alias ( child-str child-len alias-str alias-len -- )
  to ac-alen to ac-astr to ac-clen to ac-cstr
  cuda-node-ph 0= get-pkg-path-xt 0= or if exit then
  cuda-node-ph get-pkg-path-xt execute
  dup d# 70 > if 2drop exit then
  dup to ac-plen
  cuda-path-buf swap move
  h# 2f cuda-path-buf ac-plen + c!
  ac-plen 1+ to ac-plen
  ac-cstr cuda-path-buf ac-plen + ac-clen move
  ac-plen ac-clen + to ac-plen
  cuda-path-buf ac-plen ac-astr ac-alen set-alias
;

: cuda-register-words ( -- )
  ['] (adb-req)      " (adb-req)"      install-user-word
  ['] cuda-rtc-get   " (cuda-rtc-get)" install-user-word
  ['] cuda-rtc-set   " (cuda-rtc-set)" install-user-word
  ['] cuda-power-off " ppc32-power-off" install-user-word
  ['] cuda-reset-all " ppc32-reset-all" install-user-word
;

: cuda-rtc-init ( -- )
  new-device
  " rtc" device-name
  " rtc" device-type
  " rtc" encode-string " compatible" property
  " external" evaluate
  " : open true ;" evaluate
  " : close ;" evaluate
  " : get-time (cuda-rtc-get) ;" evaluate
  " : set-time (cuda-rtc-set) ;" evaluate
  finish-device

  " rtc" " rtc" append-cuda-alias
;

: cuda-pwrmgt-init ( -- )
  new-device
  " power-mgt" device-name
  " power-mgt" device-type
  " min-consumption-pwm-led" encode-string " mgt-kind" property
  " cuda" encode-string " compatible" property
  " external" evaluate
  " : open true ;" evaluate
  " : close ;" evaluate
  " : get-time (cuda-rtc-get) ;" evaluate
  " : set-time (cuda-rtc-set) ;" evaluate
  finish-device
;

0 value cd-created?

: cuda-resolve-base ( -- )
  cuda-node-ph 0= if exit then
  " address" cuda-node-ph prop-int? if
    to cuda-base exit
  then
  " io-base" cuda-node-ph prop-int? if
    io-cuda-offset + to cuda-base exit
  then
  my-self if
    " map-in" my-parent ?dup if ihandle>phandle find-method else false then if
      io-cuda-offset io-cuda-size my-parent call-package
      to cuda-base exit
    then
  then
  " mac-io" " /aliases" do-find-dev if
    get-package-property 0= if
      decode-string 2swap 2drop
      do-find-dev if
        " assigned-addresses" 2 pick get-package-property 0= if
          dup d# 12 >= if
            decode-int drop decode-int drop
            decode-int io-cuda-offset + to cuda-base
            2drop drop exit
          then
          2drop
        then
        " address" 2 pick prop-int? if
          io-cuda-offset + to cuda-base drop exit
        then
        drop
      then
    then
  else
    2drop
  then
;

: cuda-init ( -- )
  0 to cd-created?
  pkg-phandle ?dup if
    " name" 2 pick get-package-property 0= if
      decode-string 2swap 2drop
      " via-cuda" str=? if
        to cuda-node-ph
      else
        drop
        new-device
        1 to cd-created?
        pkg-phandle to cuda-node-ph
      then
    else
      drop
      new-device
      1 to cd-created?
      pkg-phandle to cuda-node-ph
    then
  else
    new-device
    1 to cd-created?
    pkg-phandle to cuda-node-ph
  then

  " name" has-prop? 0= if
    " via-cuda" device-name
  then
  " device_type" has-prop? 0= if
    " via-cuda" device-type
  then
  " compatible" has-prop? 0= if
    " cuda" encode-string " compatible" property
  then
  " #address-cells" has-prop? 0= if
    1 encode-int " #address-cells" property
  then
  " #size-cells" has-prop? 0= if
    0 encode-int " #size-cells" property
  then
  " reg" has-prop? 0= if
    io-cuda-offset encode-int io-cuda-size encode-int encode+ " reg" property
  then

  cuda-resolve-base
  cuda-base if
    via-b cuda-reg@ cuda-treq or cuda-tip or via-b cuda-reg!
  then

  get-pkg-path-xt ?dup if
    cuda-node-ph swap execute
    " via-cuda" set-alias
  then

  cuda-register-words
  " adb" run-fcode-module drop
  cuda-rtc-init
  cuda-pwrmgt-init

  cd-created? if
    finish-device
  then

  " power-off" $find if
    drop
    ['] cuda-power-off " to power-off" evaluate
  else
    2drop
  then
  " reset-all" $find if
    drop
    ['] cuda-reset-all " to reset-all" evaluate
  else
    2drop
  then
;

cuda-init

end0
