\ tag: Apple VIA-PMU controller driver (ADB, RTC, power/reset)
\
\ FCode driver for the VIA-PMU Power Management Unit on Core99 / PowerBook
\ Apple systems (Mac-IO offset 0x16000). Implements the VIA shift-register
\ TACK/TREQ handshake, PMU command length table, (adb-req) ADB-over-PMU
\ forwarding, Apple RTC (get-time / set-time), power-mgt prim-info,
\ power-off / reset-all, and optional ADB bus probing via adb.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/pmu.c):
\   Copyright (C) 1998 Paul Mackerras and Fabio Riccardi
\   Copyright (C) 2001-2002 Benjamin Herrenschmidt
\   Copyright (C) 2006-2007 Johannes Berg
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ VIA-PMU register offsets & command definitions (drivers/pmu.c)
\ -------------------------------------------------------------------------

h# 00016000 constant io-pmu-offset
h# 00002000 constant io-pmu-size
h# 200      constant via-rs

0           constant via-b
d# 10 via-rs * constant via-sr
d# 11 via-rs * constant via-acr

h# 08       constant pmu-tack
h# 10       constant pmu-treq
h# 0c       constant pmu-sr-ext
h# 10       constant pmu-sr-out

h# 20       constant pmu-adb-cmd
h# 30       constant pmu-set-rtc
h# 38       constant pmu-read-rtc
h# 78       constant pmu-int-ack
h# 7e       constant pmu-shutdown
h# d0       constant pmu-reset
h# 00d0330c constant pmu-version-id

h# 800b     constant fw-cfg-ppc-viaconfig
1           constant via-cfg-pmu-noadb

d# 128      constant pmu-max-req
d# 1000000  constant pmu-hs-timeout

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
" fw-cfg-read-i32"   (find-xt) value fw-cfg-i32-xt

\ -------------------------------------------------------------------------
\ State & scratch buffers
\ -------------------------------------------------------------------------

0 value pmu-base
0 value pmu-node-ph

create pmu-adb-buf  d# 128 allot
create pmu-rtc-buf  8 allot
create pmu-path-buf d# 96 allot

create days-month
  d# 31 c, d# 28 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
  d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,
create days-month-leap
  d# 31 c, d# 29 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c,
  d# 31 c, d# 31 c, d# 30 c, d# 31 c, d# 30 c, d# 31 c,

\ PMU opcode table: 256 x 2 signed bytes (in_len, out_len; 0xff = -1 = variable)
create pmu-data-len
  h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  1 c, 0 c, 1 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, 1 c, 0 c, 1 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, 0 c, 0 c,
  h# ff c, 0 c, 0 c, 0 c, 2 c, 0 c, 1 c, 0 c, 1 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, h# ff c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, 0 c, h# ff c,
  4 c, 0 c, d# 20 c, 0 c, h# ff c, 0 c, 3 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, 4 c, 0 c, d# 20 c, 2 c, h# ff c, 2 c, 1 c, 3 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, 4 c, 0 c,
  1 c, 0 c, 1 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, 1 c, 0 c, 1 c, h# ff c, h# ff c, 1 c, 0 c, 1 c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  1 c, 0 c, 0 c, 0 c, 2 c, 0 c, 2 c, 0 c, h# ff c, 0 c, 1 c, 0 c, 3 c, 0 c, 1 c, 0 c,
  0 c, 1 c, 1 c, 0 c, 0 c, 2 c, 0 c, 2 c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  2 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, 3 c, 0 c, 3 c, 0 c, 2 c, 0 c, 8 c, 0 c, h# ff c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  1 c, 0 c, 1 c, 0 c, 1 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, h# ff c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, 5 c, 1 c, 4 c, 1 c, 4 c, 1 c,
  4 c, 0 c, h# ff c, 0 c, 0 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, 5 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  1 c, 0 c, 2 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  0 c, 1 c, 0 c, 1 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  2 c, 0 c, 2 c, 0 c, 2 c, 0 c, 4 c, 0 c, h# ff c, 0 c, 0 c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  1 c, 1 c, 1 c, 0 c, 3 c, 0 c, 2 c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  0 c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  1 c, 1 c, 1 c, 1 c, h# ff c, h# ff c, h# ff c, h# ff c, 0 c, 1 c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,
  h# ff c, 0 c, 4 c, 0 c, 0 c, 1 c, h# ff c, 0 c, h# ff c, 0 c, 4 c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  3 c, h# ff c, h# ff c, h# ff c, 0 c, 1 c, h# ff c, h# ff c, 0 c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, 0 c, 0 c,
  h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c, h# ff c, 0 c,
  h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c, h# ff c,

create pmu-prim-info
  h# 00 c, h# 00 c, h# 00 c, h# ff c,
  h# 00 c, h# 00 c, h# 00 c, h# 2c c,
  h# 00 c, h# 03 c, h# 0d c, h# 40 c,
  h# 00 c, h# 01 c, h# e7 c, h# 05 c,
  h# 00 c, h# 00 c, h# 34 c, h# 00 c,
  h# 00 c, h# 00 c, h# 00 c, h# 00 c,
  h# 00 c, h# 00 c,
  h# 26 c, h# 0d c,
  h# 46 c, h# 00 c, h# 02 c, h# 78 c,
  h# 78 c, h# 3c c, h# 00 c,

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

: pmu-reg@ ( reg -- val )
  pmu-base + rb@
;

: pmu-reg! ( val reg -- )
  pmu-base + rb!
;

\ -------------------------------------------------------------------------
\ VIA-PMU handshake and packet transfer
\ -------------------------------------------------------------------------

: pmu-wait-tack-lo ( -- )
  pmu-hs-timeout 0 do
    via-b pmu-reg@ pmu-tack and 0= if unloop exit then
  loop
;

: pmu-wait-tack-hi ( -- )
  pmu-hs-timeout 0 do
    via-b pmu-reg@ pmu-tack and 0<> if unloop exit then
  loop
;

: pmu-handshake ( -- )
  via-b pmu-reg@ pmu-treq invert and via-b pmu-reg!
  pmu-wait-tack-lo
  via-b pmu-reg@ pmu-treq or via-b pmu-reg!
  pmu-wait-tack-hi
;

: pmu-send-byte ( val -- )
  via-acr pmu-reg@ pmu-sr-out or pmu-sr-ext or via-acr pmu-reg!
  via-sr pmu-reg!
  pmu-handshake
;

: pmu-recv-byte ( -- val )
  via-acr pmu-reg@ pmu-sr-out invert and pmu-sr-ext or via-acr pmu-reg!
  via-sr pmu-reg@ drop
  pmu-handshake
  via-sr pmu-reg@
;

: pmu-tbl-sbyte ( cmd idx -- n )
  swap h# ff and 2* + pmu-data-len + c@
  dup h# 80 >= if h# 100 - then
;

0 value pr-cmd
0 value pr-ilen
0 value pr-ibuf
0 value pr-max
0 value pr-obuf
0 value pr-ocnt
0 value pr-exp

: pmu-request ( cmd in-len in-buf max-out out-buf -- actual-out | -1 )
  to pr-obuf to pr-max to pr-ibuf to pr-ilen to pr-cmd
  pmu-base 0= if -1 exit then

  pr-cmd 0 pmu-tbl-sbyte to pr-exp
  pr-exp 0>= pr-ilen pr-exp <> and if
    -1 exit
  then

  pmu-wait-tack-hi

  pr-cmd pmu-send-byte
  pr-exp 0< if
    pr-ilen pmu-send-byte
  then
  pr-ilen 0 ?do
    pr-ibuf i + c@ pmu-send-byte
  loop

  pr-cmd 1 pmu-tbl-sbyte to pr-exp
  pr-exp 0< if
    pmu-recv-byte to pr-exp
  then

  0 to pr-ocnt
  pr-exp 0 ?do
    pmu-recv-byte
    i pr-max < pr-obuf 0<> and if
      pr-obuf i + c!
      pr-ocnt 1+ to pr-ocnt
    else
      drop
    then
  loop
  pr-ocnt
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

: pmu-rtc-get ( -- sec min hr day mon yr )
  pmu-read-rtc 0 0 4 pmu-rtc-buf pmu-request drop

  pmu-rtc-buf c@ d# 24 lshift
  pmu-rtc-buf 1+ c@ d# 16 lshift or
  pmu-rtc-buf 2 + c@ d# 8 lshift or
  pmu-rtc-buf 3 + c@ or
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

: pmu-rtc-set ( sec min hr day mon yr -- )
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

  rtc-now d# 24 rshift h# ff and pmu-rtc-buf c!
  rtc-now d# 16 rshift h# ff and pmu-rtc-buf 1+ c!
  rtc-now 8 rshift h# ff and pmu-rtc-buf 2 + c!
  rtc-now h# ff and pmu-rtc-buf 3 + c!
  pmu-set-rtc 4 pmu-rtc-buf 0 0 pmu-request drop
;

\ -------------------------------------------------------------------------
\ Power control
\ -------------------------------------------------------------------------

: pmu-power-off ( -- )
  " MATT" drop pmu-rtc-buf 4 move
  pmu-shutdown 4 pmu-rtc-buf 0 0 pmu-request drop
;

: pmu-reset-all ( -- )
  pmu-reset 0 0 0 0 pmu-request drop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 & ADB-over-PMU transport methods
\ -------------------------------------------------------------------------

0 value ar-snd
0 value ar-slen
0 value ar-rcv
0 value ar-len

external

: open ( -- flag )
  true
;

: close ( -- )
;

: (adb-req) ( snd-buf snd-len rcv-buf -- rcv-len )
  to ar-rcv to ar-slen to ar-snd
  ar-slen pmu-max-req 1- >= if -1 exit then

  ar-snd c@ pmu-adb-buf c!
  0 pmu-adb-buf 1+ c!
  ar-slen 1- pmu-adb-buf 2 + c!
  ar-slen 1 > if
    ar-snd 1+ pmu-adb-buf 3 + ar-slen 1- move
  then

  pmu-adb-cmd ar-slen 2 + pmu-adb-buf 0 0 pmu-request 0< if
    0 exit
  then

  pmu-int-ack 0 0 pmu-max-req pmu-adb-buf pmu-request to ar-len
  ar-len 2 <= if
    0 exit
  then

  ar-len 3 - 0 max 8 min to ar-len
  ar-rcv 0<> ar-len 0> and if
    pmu-adb-buf 3 + ar-rcv ar-len move
  then
  ar-len
;

headerless

\ -------------------------------------------------------------------------
\ Initialization & child nodes (rtc, power-mgt, optional adb)
\ -------------------------------------------------------------------------

0 value ap-cstr
0 value ap-clen
0 value ap-astr
0 value ap-alen
0 value ap-plen

: append-pmu-alias ( child-str child-len alias-str alias-len -- )
  to ap-alen to ap-astr to ap-clen to ap-cstr
  pmu-node-ph 0= get-pkg-path-xt 0= or if exit then
  pmu-node-ph get-pkg-path-xt execute
  dup d# 70 > if 2drop exit then
  dup to ap-plen
  pmu-path-buf swap move
  h# 2f pmu-path-buf ap-plen + c!
  ap-plen 1+ to ap-plen
  ap-cstr pmu-path-buf ap-plen + ap-clen move
  ap-plen ap-clen + to ap-plen
  pmu-path-buf ap-plen ap-astr ap-alen set-alias
;

: pmu-has-adb? ( -- flag )
  pmu-node-ph if
    " adb?" pmu-node-ph prop-int? if 0<> exit then
  then
  fw-cfg-i32-xt ?dup if
    fw-cfg-ppc-viaconfig swap execute
    via-cfg-pmu-noadb <> exit
  then
  true
;

: pmu-register-words ( -- )
  ['] (adb-req)     " (adb-req)"     install-user-word
  ['] pmu-rtc-get   " (pmu-rtc-get)" install-user-word
  ['] pmu-rtc-set   " (pmu-rtc-set)" install-user-word
  ['] pmu-power-off " pmu-power-off" install-user-word
  ['] pmu-reset-all " pmu-reset-all" install-user-word
;

: pmu-rtc-init ( -- )
  new-device
  " rtc" device-name
  " rtc" device-type
  " rtc,via-pmu" encode-string " compatible" property
  " external" evaluate
  " : open true ;" evaluate
  " : close ;" evaluate
  " : get-time (pmu-rtc-get) ;" evaluate
  " : set-time (pmu-rtc-set) ;" evaluate
  finish-device

  " rtc" " rtc" append-pmu-alias
;

: pmu-pwrmgt-init ( -- )
  new-device
  " power-mgt" device-name
  " power-mgt" device-type
  " via-pmu-99" encode-string " compatible" property
  " extint-gpio1" encode-string " registry-name" property
  pmu-prim-info d# 35 encode-bytes " prim-info" property
  " external" evaluate
  " : open true ;" evaluate
  " : close ;" evaluate
  " : get-time (pmu-rtc-get) ;" evaluate
  " : set-time (pmu-rtc-set) ;" evaluate
  finish-device
;

0 value pm-created?

: pmu-resolve-base ( -- )
  pmu-node-ph 0= if exit then
  " address" pmu-node-ph prop-int? if
    to pmu-base exit
  then
  " io-base" pmu-node-ph prop-int? if
    io-pmu-offset + to pmu-base exit
  then
  my-self if
    " map-in" my-parent ?dup if ihandle>phandle find-method else false then if
      io-pmu-offset io-pmu-size my-parent call-package
      to pmu-base exit
    then
  then
  " mac-io" " /aliases" do-find-dev if
    get-package-property 0= if
      decode-string 2swap 2drop
      do-find-dev if
        " assigned-addresses" 2 pick get-package-property 0= if
          dup d# 12 >= if
            decode-int drop decode-int drop
            decode-int io-pmu-offset + to pmu-base
            2drop drop exit
          then
          2drop
        then
        " address" 2 pick prop-int? if
          io-pmu-offset + to pmu-base drop exit
        then
        drop
      then
    then
  else
    2drop
  then
;

: pmu-init ( -- )
  0 to pm-created?
  pkg-phandle ?dup if
    " name" 2 pick get-package-property 0= if
      decode-string 2swap 2drop
      " via-pmu" str=? if
        to pmu-node-ph
      else
        drop
        new-device
        1 to pm-created?
        pkg-phandle to pmu-node-ph
      then
    else
      drop
      new-device
      1 to pm-created?
      pkg-phandle to pmu-node-ph
    then
  else
    new-device
    1 to pm-created?
    pkg-phandle to pmu-node-ph
  then

  " name" has-prop? 0= if
    " via-pmu" device-name
  then
  " device_type" has-prop? 0= if
    " via-pmu" device-type
  then
  " compatible" has-prop? 0= if
    " pmu" encode-string " compatible" property
  then
  " #address-cells" has-prop? 0= if
    1 encode-int " #address-cells" property
  then
  " #size-cells" has-prop? 0= if
    0 encode-int " #size-cells" property
  then
  " reg" has-prop? 0= if
    io-pmu-offset encode-int io-pmu-size encode-int encode+ " reg" property
  then
  " interrupts" has-prop? 0= if
    h# 19 encode-int 1 encode-int encode+ " interrupts" property
  then
  " pmu-version" has-prop? 0= if
    pmu-version-id encode-int " pmu-version" property
  then

  pmu-resolve-base

  get-pkg-path-xt ?dup if
    pmu-node-ph swap execute
    " via-pmu" set-alias
  then

  pmu-register-words

  pmu-has-adb? if
    " adb" run-fcode-module drop
  then

  pmu-rtc-init
  pmu-pwrmgt-init

  pm-created? if
    finish-device
  then

  " power-off" $find if
    drop
    ['] pmu-power-off " to power-off" evaluate
  else
    2drop
  then
  " reset-all" $find if
    drop
    ['] pmu-reset-all " to reset-all" evaluate
  else
    2drop
  then
;

pmu-init

end0
