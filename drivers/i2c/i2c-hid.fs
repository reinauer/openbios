\ tag: touch screens and touchpads with HID over I2C
\
\ The report descriptor of the device tells where the position of the first
\ finger is in the reports. The parent provides i2c-transfer.
\
\ A touchpad is a "mouse" with the method of the Device Support Extensions
\ recommended practice,
\
\   get-event ( ms -- dx dy buttons true | false )
\
\ A short touch without a movement is a click. With two fingers, the pointer
\ stays where it is, and
\
\   get-scroll ( -- n )
\
\ tells how far they have moved since the last call, in 1/16 of a line,
\ positive away from the user. A touch screen has
\
\   get-touch ( ms -- x y buttons true | false )
\
\ instead, where x and y go from 0 to h# ffff, and bit 0 of buttons is set
\ while a finger is on the screen.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" is-xt-func"       (find-xt) value is-xt-func-xt

: my-int ( str len -- n )
  active-pkg-xt execute get-package-property if 0 exit then
  decode-int nip nip
;

: le-w@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: le-l@ ( addr -- u32 ) dup le-w@ swap 2+ le-w@ wljoin ;

" reg" my-int            value target
" hid-descr-addr" my-int value descr-reg

create hid-descr  h# 1e allot
create cmd-buf    4 allot

: report-descr-len ( -- n ) hid-descr 4 + le-w@ ;
: report-descr-reg ( -- n ) hid-descr 6 + le-w@ ;
: input-len        ( -- n ) hid-descr h# 0a + le-w@ ;
: command-reg      ( -- n ) hid-descr h# 10 + le-w@ ;

: transfer ( waddr wlen raddr rlen -- ok? )
  target " i2c-transfer" $call-parent
;

: cmd-w! ( u16 offset -- )
  cmd-buf + >r wbsplit r@ 1+ c! r> c!
;

: read-reg ( addr len reg -- ok? )
  0 cmd-w!
  cmd-buf 2 2swap transfer
;

\ The commands are 1 for a reset, and 8 to set the power state, 0 is on
: command ( opcode -- )
  command-reg 0 cmd-w!
  8 lshift 2 cmd-w!
  cmd-buf 4 0 0 transfer drop
;

\ -------------------------------------------------------------------------
\ Report descriptor
\ -------------------------------------------------------------------------

h# 10001 constant usage-unused
h# 10030 constant usage-x
h# 10031 constant usage-y
h# d0004 constant usage-touch-screen
h# d0005 constant usage-touchpad
h# d0042 constant usage-tip
h# 90001 constant usage-button

0 value kind                           \ the usage of the collection we use
0 value collection                     \ the usage of the current collection
0 value report-id                      \ of the reports with the finger

\ Bit offset in the report, and size. The size is 0 if there is no such field
0 value tip-bit    0 value tip-size
0 value tip2-bit   0 value tip2-size   \ of the second finger
0 value x-bit      0 value x-size     0 value x-max
0 value y-bit      0 value y-size     0 value y-max
0 value button-bit 0 value button-size

0 value h-page
0 value h-max
0 value h-size
0 value h-count
0 value h-id
0 value h-bits                         \ in the current report so far
0 value h-depth

d# 16 constant MAX-USAGES
MAX-USAGES cells buffer: usages
0 value #usages
0 value usage-min

: usage+ ( usage -- )
  #usages MAX-USAGES < if
    usages #usages cells + !
    #usages 1+ to #usages
  else
    drop
  then
;

\ Usages 1 to n: only the first one matters here
: full-usage ( n size -- usage )
  4 < if h-page d# 16 lshift or then
;

: usage# ( index -- usage )
  #usages 0= if drop 0 exit then
  #usages 1- min cells usages + @
;

: found ( bit usage -- )
  case
    usage-tip of
      tip-size 0= if
        dup to tip-bit h-size to tip-size
        h-id to report-id collection to kind
      else
        tip2-size 0= h-id report-id = and if
          dup to tip2-bit h-size to tip2-size
        then
      then
    endof
    usage-x of
      x-size 0= tip-size 0<> and if
        dup to x-bit h-size to x-size h-max to x-max
      then
    endof
    usage-y of
      y-size 0= tip-size 0<> and if
        dup to y-bit h-size to y-size h-max to y-max
      then
    endof
    usage-button of
      button-size 0= if dup to button-bit h-size to button-size then
    endof
  endcase
  drop
;

: our-collection? ( -- flag )
  collection usage-touch-screen = collection usage-touchpad = or
  kind 0= kind collection = or and
;

: input-item ( flags -- )
  1 and 0= our-collection? and if
    h-count h# 40 min 0 ?do
      h-bits i h-size * + i usage# found
    loop
  then
  h-bits h-count h-size * + to h-bits
;

: parse-item ( data size tag -- )
  case
    \ global items
    h# 04 of over to h-page endof
    h# 24 of over to h-max endof
    h# 74 of over to h-size endof
    h# 94 of over to h-count endof
    h# 84 of over to h-id 0 to h-bits endof
    \ local items
    h# 08 of 2dup full-usage usage+ endof
    h# 18 of 2dup full-usage usage+ endof
    \ main items, which use the local ones up
    h# 80 of over input-item 0 to #usages endof
    h# 90 of 0 to #usages endof
    h# b0 of 0 to #usages endof
    h# a0 of
      h-depth 0= if 0 usage# to collection then
      h-depth 1+ to h-depth 0 to #usages
    endof
    h# c0 of h-depth 1- to h-depth 0 to #usages endof
  endcase
  2drop
;

: item-data ( addr size -- data )
  case
    0 of drop 0 endof
    1 of c@ endof
    2 of le-w@ endof
    drop le-l@ 0
  endcase
;

0 value p-size

: parse-report-descr ( addr len -- )
  over + swap                          ( end addr )
  begin 2dup > while
    dup c@ 3 and dup 3 = if drop 4 then to p-size
    dup 1+ p-size item-data            ( end addr data )
    over c@ h# fc and p-size swap parse-item
    1+ p-size +
  repeat
  2drop
;

\ -------------------------------------------------------------------------
\ Reports
\ -------------------------------------------------------------------------

0 value report                         \ buffer

\ The length, the report ID, and the fields
: field@ ( bit size -- n )
  >r 8 /mod                            ( bit byte  R: size )
  report + 2+ report-id if 1+ then
  le-l@ swap rshift
  1 r> lshift 1- and
;

: poll-report ( -- flag )
  0 0 report input-len transfer 0= if false exit then
  report le-w@ dup 3 < swap input-len > or if false exit then
  report-id if report 2+ c@ report-id = else true then
;

: tip? ( -- flag ) tip-bit tip-size field@ 0<> ;

: two? ( -- flag )
  tip2-size if tip2-bit tip2-size field@ 0<> else false then
;

: button? ( -- flag )
  button-size if button-bit button-size field@ 0<> else false then
;

: position ( -- x y ) x-bit x-size field@ y-bit y-size field@ ;

false value was-tip?
0 value last-x
0 value last-y
0 value last-buttons

\ -------------------------------------------------------------------------
\ Touch screen
\ -------------------------------------------------------------------------

: poll-touch ( -- x y buttons true | false )
  poll-report 0= if false exit then
  tip? if
    position
    h# ffff * y-max / h# ffff min swap
    h# ffff * x-max / h# ffff min swap  ( x y )
    2dup to last-y to last-x
    true to was-tip? 1 true exit
  then
  was-tip? if
    false to was-tip? last-x last-y 0 true exit
  then
  false
;

\ -------------------------------------------------------------------------
\ Touchpad
\ -------------------------------------------------------------------------

d# 1600 constant COUNTS                \ for a movement over the whole pad
d# 640  constant SCROLL                \ the same for two fingers, 40 lines
d# 200  constant TAP-MS

0 value rest-x
0 value rest-y
0 value start-x
0 value start-y
0 value start-ms
0 value rest-s
0 value scrolled                       \ not asked for yet
false value was-two?
false value moved?
false value tap?                       \ the button is to be released again

\ The part that is less than a count is kept for the next movement
: >part ( delta max rest total -- counts rest' )
  >r rot r> * + swap                   ( n max )
  2dup / dup >r * - r> swap
;

: >counts ( delta max rest -- counts rest' ) COUNTS >part ;

\ The other finger can be the first one from now on
: finger-count ( x y -- x y )
  two? was-two? = if exit then
  two? to was-two?
  2dup to last-y to last-x
  true to moved?                       \ this is not a click any more
;

: two-fingers ( x y -- )
  last-y over - y-max rest-s SCROLL >part to rest-s
  scrolled + to scrolled
  to last-y to last-x
;

: moved-far? ( x y -- flag )
  start-y - abs y-max d# 40 / > swap
  start-x - abs x-max d# 40 / > or
;

: poll-pad ( -- dx dy buttons true | false )
  tap? if false to tap? 0 to last-buttons 0 0 0 true exit then
  poll-report 0= if false exit then
  tip? if
    position                           ( x y )
    was-tip? 0= if
      true to was-tip? false to moved?
      2dup to last-y to last-x 2dup to start-y to start-x
      0 to rest-x 0 to rest-y 0 to rest-s
      false to was-two?
      get-msecs to start-ms
    then
    finger-count
    two? if
      two-fingers 0 0
    else
      2dup moved-far? if true to moved? then
      over last-x - x-max rest-x >counts to rest-x
      over last-y - y-max rest-y >counts to rest-y
      2swap to last-y to last-x          ( dx dy )
    then
  else
    was-tip? if
      false to was-tip?
      moved? get-msecs start-ms - TAP-MS > or button? or last-buttons or
      0= if
        true to tap? 0 0 1 true exit
      then
    then
    0 0
  then
  button? 1 and                        ( dx dy buttons )
  2 pick 2 pick or over last-buttons <> or if
    dup to last-buttons true
  else
    3drop false
  then
;

: wait-event ( ms xt -- event.. true | false )
  over 0= if
    nip begin dup execute until 3 roll drop true exit
  then
  swap get-msecs +                     ( xt end )
  begin
    over execute if 3 roll drop 3 roll drop true exit then
    dup get-msecs - 0>
  while
    1 ms
  repeat
  2drop false
;

external

: open ( -- flag )
  input-len 4 + alloc-mem to report
  8 command                            \ power on
  1 command                            \ reset
  d# 20 ms
  false to was-tip? false to tap? 0 to last-buttons 0 to scrolled
  true
;

: close ( -- )
  report input-len 4 + free-mem
;

headerless

: set-alias ( name-str name-len -- )
  find-dev-xt 0= get-pkg-path-xt 0= or (property)-xt 0= or if 2drop exit then
  active-pkg-xt execute get-pkg-path-xt execute encode-string
  " /aliases" find-dev-xt execute if
    >r 2swap r> (property)-xt execute
  else
    2drop 2drop
  then
;

\ The kind of the device decides on the methods
: pad-scroll  ( -- n ) scrolled 0 to scrolled ;
: pad-event   ( ms -- dx dy buttons true | false ) ['] poll-pad wait-event ;
: touch-event ( ms -- x y buttons true | false ) ['] poll-touch wait-event ;

0 value descr

: hid-probe ( -- )
  " hid" device-name
  " hid-over-i2c" encode-string " compatible" property
  hid-descr h# 1e descr-reg read-reg 0= if exit then
  hid-descr le-w@ h# 1e <> if exit then
  hid-descr h# 14 + le-w@ encode-int " vendor-id" property
  hid-descr h# 16 + le-w@ encode-int " product-id" property

  report-descr-len alloc-mem to descr
  descr report-descr-len report-descr-reg read-reg if
    descr report-descr-len parse-report-descr
  then
  descr report-descr-len free-mem
  x-size 0= y-size 0= or x-max 0= or y-max 0= or is-xt-func-xt 0= or
  if exit then

  kind usage-touchpad = if
    " touchpad" device-name
    " mouse" device-type
    1 encode-int " #buttons" property
    ['] pad-event " get-event" is-xt-func-xt execute
    ['] pad-scroll " get-scroll" is-xt-func-xt execute
    " touchpad" set-alias
  else
    " touchscreen" device-name
    " touchscreen" device-type
    ['] touch-event " get-touch" is-xt-func-xt execute
    " touchscreen" set-alias
  then
;

hid-probe

end0
