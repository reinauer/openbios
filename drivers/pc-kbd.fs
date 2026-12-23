\ tag: i8042 PS/2 keyboard and mouse controller driver
\
\ Shared parameterized FCode driver for i8042 PS/2 keyboard and mouse
\ across x86, amd64, sparc64 (EBus kb_ps2), and ppc (PReP). Supports
\ PIO (ioc@/ioc!) and MMIO (rb@/rb!), configurable io-base/reg-shift,
\ Scancode Set 1 and Set 2 translation, and 8042 controller/child methods.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2003, 2004 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ i8042 register offsets and status bits
\ -------------------------------------------------------------------------

0 constant kbd-reg-data                \ Data port (0x60)
4 constant kbd-reg-stat                \ Status (RO) / Command (WO) port (0x64)

h# 01 constant kbd-stat-obf            \ Output buffer full
h# 02 constant kbd-stat-ibf            \ Input buffer full
h# 20 constant kbd-stat-aux            \ Auxiliary (mouse) data

h# 60 constant def-kbd-iobase
8     constant kbd-reg-size

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups for optional bus I/O words
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" ioc@" (find-xt) value ioc@-xt
" ioc!" (find-xt) value ioc!-xt
" active-package" (find-xt) value active-pkg-xt

: do-ioc@ ( port -- val )
  ioc@-xt ?dup if execute else drop 0 then
;

: do-ioc! ( val port -- )
  ioc!-xt ?dup if execute else 2drop then
;

\ -------------------------------------------------------------------------
\ Per-instance keyboard state
\ -------------------------------------------------------------------------

def-kbd-iobase instance value kbd-base
false instance value kbd-mmio?
0 instance value kbd-shift
1 instance value kbd-scancode-set      \ 1 = translated Set 1, 2 = raw Set 2
false instance value key-ext?
false instance value key-break?
false instance value key-lshift?
false instance value key-rshift?
false instance value key-ctrl?
false instance value key-caps?
d# 16 instance buffer: kbd-fifo
0 instance value kbd-fifo-head
0 instance value kbd-fifo-tail
0 instance value kbd-fifo-cnt

\ -------------------------------------------------------------------------
\ Scancode Set 1 ASCII lookup tables (84 entries: 0x00..0x53)
\ -------------------------------------------------------------------------

create kbd-normal
  h# 00 c, h# 1b c, h# 31 c, h# 32 c, h# 33 c, h# 34 c, h# 35 c, h# 36 c,
  h# 37 c, h# 38 c, h# 39 c, h# 30 c, h# 2d c, h# 3d c, h# 08 c, h# 09 c,
  h# 71 c, h# 77 c, h# 65 c, h# 72 c, h# 74 c, h# 79 c, h# 75 c, h# 69 c,
  h# 6f c, h# 70 c, h# 5b c, h# 5d c, h# 0a c, h# 00 c, h# 61 c, h# 73 c,
  h# 64 c, h# 66 c, h# 67 c, h# 68 c, h# 6a c, h# 6b c, h# 6c c, h# 3b c,
  h# 27 c, h# 60 c, h# 00 c, h# 5c c, h# 7a c, h# 78 c, h# 63 c, h# 76 c,
  h# 62 c, h# 6e c, h# 6d c, h# 2c c, h# 2e c, h# 2f c, h# 00 c, h# 2a c,
  h# 00 c, h# 20 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c,
  h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c,
  h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c,
  h# 00 c, h# 00 c, h# 30 c, h# 7f c,

create kbd-shifted
  h# 00 c, h# 1b c, h# 21 c, h# 40 c, h# 23 c, h# 24 c, h# 25 c, h# 5e c,
  h# 26 c, h# 2a c, h# 28 c, h# 29 c, h# 5f c, h# 2b c, h# 08 c, h# 09 c,
  h# 51 c, h# 57 c, h# 45 c, h# 52 c, h# 54 c, h# 59 c, h# 55 c, h# 49 c,
  h# 4f c, h# 50 c, h# 7b c, h# 7d c, h# 0a c, h# 00 c, h# 41 c, h# 53 c,
  h# 44 c, h# 46 c, h# 47 c, h# 48 c, h# 4a c, h# 4b c, h# 4c c, h# 3a c,
  h# 22 c, h# 7e c, h# 00 c, h# 7c c, h# 5a c, h# 58 c, h# 43 c, h# 56 c,
  h# 42 c, h# 4e c, h# 4d c, h# 3c c, h# 3e c, h# 3f c, h# 00 c, h# 2a c,
  h# 00 c, h# 20 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c,
  h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 37 c,
  h# 38 c, h# 39 c, h# 00 c, h# 34 c, h# 35 c, h# 36 c, h# 00 c, h# 31 c,
  h# 32 c, h# 33 c, h# 30 c, h# 7f c,

\ Scancode Set 2 -> Set 1 translation table (132 entries: 0x00..0x83)
create kbd-set2>set1
  \ 0x00..0x0f
  h# 00 c, h# 43 c, h# 00 c, h# 3f c, h# 3d c, h# 3b c, h# 3c c, h# 58 c,
  h# 00 c, h# 44 c, h# 42 c, h# 40 c, h# 3e c, h# 0f c, h# 29 c, h# 00 c,
  \ 0x10..0x1f
  h# 00 c, h# 38 c, h# 2a c, h# 00 c, h# 1d c, h# 10 c, h# 02 c, h# 00 c,
  h# 00 c, h# 00 c, h# 2c c, h# 1f c, h# 1e c, h# 11 c, h# 03 c, h# 00 c,
  \ 0x20..0x2f
  h# 00 c, h# 2e c, h# 2d c, h# 20 c, h# 12 c, h# 05 c, h# 04 c, h# 00 c,
  h# 00 c, h# 39 c, h# 2f c, h# 21 c, h# 14 c, h# 13 c, h# 06 c, h# 00 c,
  \ 0x30..0x3f
  h# 00 c, h# 31 c, h# 30 c, h# 23 c, h# 22 c, h# 15 c, h# 07 c, h# 00 c,
  h# 00 c, h# 00 c, h# 32 c, h# 24 c, h# 16 c, h# 08 c, h# 09 c, h# 00 c,
  \ 0x40..0x4f
  h# 00 c, h# 33 c, h# 25 c, h# 17 c, h# 18 c, h# 0b c, h# 0a c, h# 00 c,
  h# 00 c, h# 34 c, h# 35 c, h# 26 c, h# 27 c, h# 19 c, h# 0c c, h# 00 c,
  \ 0x50..0x5f
  h# 00 c, h# 00 c, h# 28 c, h# 00 c, h# 1a c, h# 0d c, h# 00 c, h# 00 c,
  h# 3a c, h# 36 c, h# 1c c, h# 1b c, h# 00 c, h# 2b c, h# 00 c, h# 00 c,
  \ 0x60..0x6f
  h# 00 c, h# 56 c, h# 00 c, h# 00 c, h# 00 c, h# 00 c, h# 0e c, h# 00 c,
  h# 00 c, h# 4f c, h# 00 c, h# 4b c, h# 47 c, h# 00 c, h# 00 c, h# 00 c,
  \ 0x70..0x7f
  h# 52 c, h# 53 c, h# 50 c, h# 4c c, h# 4d c, h# 48 c, h# 01 c, h# 45 c,
  h# 57 c, h# 4e c, h# 51 c, h# 4a c, h# 37 c, h# 49 c, h# 46 c, h# 00 c,
  \ 0x80..0x83
  h# 00 c, h# 00 c, h# 00 c, h# 41 c,

\ -------------------------------------------------------------------------
\ Property inspection helpers
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if
    2drop false exit
  then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if
    2drop false exit
  then
  get-package-property if
    false exit
  then
  dup 4 >= if
    decode-int nip nip true
  else
    2drop false
  then
;

: reg-iobase? ( -- addr true | false )
  cur-phandle ?dup 0= if false exit then
  " reg" rot get-package-property if false exit then
  dup d# 12 = if
    \ 2-cell phys + 1-cell size (e.g. SPARC64 EBus: phys.hi=0x14, phys.lo=0x60, size=8)
    decode-int drop decode-int nip nip true exit
  then
  dup 8 >= if
    \ 1-cell phys + 1-cell size
    decode-int nip nip true exit
  then
  2drop false
;

\ -------------------------------------------------------------------------
\ Parameterized i8042 register accessors
\ -------------------------------------------------------------------------

: kbd-reg-addr ( off -- addr )
  kbd-shift lshift kbd-base +
;

: kbd-reg@ ( off -- val )
  kbd-reg-addr
  kbd-mmio? if rb@ else do-ioc@ then
  h# ff and
;

: kbd-reg! ( val off -- )
  kbd-reg-addr
  kbd-mmio? if rb! else do-ioc! then
;

: kbd-data@ ( -- val )  kbd-reg-data kbd-reg@ ;
: kbd-data! ( val -- )  kbd-reg-data kbd-reg! ;
: kbd-stat@ ( -- val )  kbd-reg-stat kbd-reg@ ;
: kbd-stat! ( val -- )  kbd-reg-stat kbd-reg! ;

: kbd-wait-ibf ( -- )
  h# 10000 0 do
    kbd-stat@ kbd-stat-ibf and 0= if leave then
  loop
;

: kbd-cmd ( cmd val -- )
  swap kbd-data!
  kbd-wait-ibf
  kbd-data!
  kbd-wait-ibf
;

: kbd-ctrl-cmd ( cmd val -- )
  swap kbd-stat!
  kbd-wait-ibf
  kbd-data!
  kbd-wait-ibf
;

\ -------------------------------------------------------------------------
\ Scancode Set 1 / Set 2 decoding
\ -------------------------------------------------------------------------

: kbd-xlate-scancode ( raw -- set1 | 0 )
  dup h# e0 = if
    drop true to key-ext? 0 exit
  then
  dup h# f0 = if
    drop true to key-break? 0 exit
  then

  kbd-scancode-set 2 = key-break? or if
    dup d# 132 u>= if
      drop false to key-break? false to key-ext? 0 exit
    then
    kbd-set2>set1 + c@
    dup 0= if
      false to key-break? false to key-ext? exit
    then
    key-break? if
      h# 80 or
      false to key-break?
    then
  then
;

: kbd-fifo-reset ( -- )
  0 to kbd-fifo-head
  0 to kbd-fifo-tail
  0 to kbd-fifo-cnt
;

: kbd-fifo-push ( ch -- )
  kbd-fifo-cnt d# 16 >= if drop exit then
  kbd-fifo kbd-fifo-tail + c!
  kbd-fifo-tail 1+ d# 15 and to kbd-fifo-tail
  kbd-fifo-cnt 1+ to kbd-fifo-cnt
;

: kbd-fifo-pop ( -- ch )
  kbd-fifo-cnt 0<= if 0 exit then
  kbd-fifo kbd-fifo-head + c@
  kbd-fifo-head 1+ d# 15 and to kbd-fifo-head
  kbd-fifo-cnt 1- to kbd-fifo-cnt
;

: kbd-fifo-push-csi ( ch -- )
  h# 1b kbd-fifo-push
  h# 5b kbd-fifo-push
  kbd-fifo-push
;

: kbd-fifo-push-del ( -- )
  h# 1b kbd-fifo-push
  h# 5b kbd-fifo-push
  h# 33 kbd-fifo-push
  h# 7e kbd-fifo-push
;

: kbd-handle-ext ( set1 -- )
  false to key-ext?
  dup h# 80 and if drop exit then
  h# 7f and
  case
    h# 1c of h# 0a kbd-fifo-push endof       \ Keypad Enter
    h# 35 of h# 2f kbd-fifo-push endof       \ Keypad '/'
    h# 48 of h# 41 kbd-fifo-push-csi endof   \ Up:     ESC [ A
    h# 50 of h# 42 kbd-fifo-push-csi endof   \ Down:   ESC [ B
    h# 4d of h# 43 kbd-fifo-push-csi endof   \ Right:  ESC [ C
    h# 4b of h# 44 kbd-fifo-push-csi endof   \ Left:   ESC [ D
    h# 47 of h# 48 kbd-fifo-push-csi endof   \ Home:   ESC [ H
    h# 4f of h# 46 kbd-fifo-push-csi endof   \ End:    ESC [ F
    h# 53 of kbd-fifo-push-del endof         \ Delete: ESC [ 3 ~
  endcase
;

: kbd-poll-one ( -- )
  kbd-stat@ dup kbd-stat-obf and 0= if
    drop exit
  then
  kbd-stat-aux and if
    \ Discard mouse packet byte when polling keyboard
    kbd-data@ drop exit
  then
  kbd-data@
  kbd-xlate-scancode dup 0= if drop exit then

  key-ext? if
    kbd-handle-ext exit
  then

  case
    h# 2a of true  to key-lshift? exit endof
    h# 36 of true  to key-rshift? exit endof
    h# aa of false to key-lshift? exit endof
    h# b6 of false to key-rshift? exit endof
    h# 1d of true  to key-ctrl?   exit endof
    h# 9d of false to key-ctrl?   exit endof
    h# 3a of
      key-caps? if
        false to key-caps?
        h# ed 0 kbd-cmd
      else
        true to key-caps?
        h# ed 4 kbd-cmd
      then
      exit
    endof

    dup h# 80 and if
      drop exit                        \ ignore key release
    then

    dup d# 84 u>= if
      drop exit
    then

    key-lshift? key-rshift? or if
      key-caps? if kbd-normal else kbd-shifted then
    else
      key-caps? if kbd-shifted else kbd-normal then
    then
    over + c@

    key-ctrl? over 0<> and if
      h# 1f and
    then
    ?dup if kbd-fifo-push then
  endcase
;

: kbd-dataready? ( -- flag )
  kbd-fifo-cnt 0> if true exit then
  begin kbd-stat@ kbd-stat-obf and 0<> while
    kbd-poll-one
    kbd-fifo-cnt 0> if true exit then
  repeat
  false
;

: kbd-readdata ( -- ch )
  begin kbd-dataready? until
  kbd-fifo-pop
;

\ -------------------------------------------------------------------------
\ Configuration & controller reset
\ -------------------------------------------------------------------------

: kbd-configure ( -- )
  " reg-shift" prop-int? if to kbd-shift else 0 to kbd-shift then
  " scancode-set" prop-int? if
    dup 2 = if to kbd-scancode-set else drop 1 to kbd-scancode-set then
  else
    1 to kbd-scancode-set
  then

  " mmio?" prop-int? if
    0<> to kbd-mmio?
  else
    " address" prop-int? if
      h# 10000 u>= to kbd-mmio?
    else
      false to kbd-mmio?
    then
  then

  " address" prop-int? if
    \ Note: address property may store legacy I/O offset (e.g. 0x60) when mmio?=false
    to kbd-base
  else
    " io-base" prop-int? if
      to kbd-base
    else
      reg-iobase? 0= if
        my-self if
          my-address ?dup 0= if def-kbd-iobase then
        else
          def-kbd-iobase
        then
      then
      to kbd-base
    then
  then

  \ If address property held an offset but mmio? was requested via map-in
  kbd-mmio? kbd-base h# 10000 u< and if
    my-self if
      kbd-base my-space kbd-reg-size " map-in" $call-parent
      to kbd-base
    then
  then
;

: kbd-reset ( -- )
  \ Enable first PS/2 port
  h# ae kbd-stat!
  kbd-wait-ibf

  \ Write controller command byte: Set 2->Set 1 translation (bit 6 = 0x40)
  kbd-scancode-set 1 = if
    h# 60 h# 40 kbd-ctrl-cmd
  else
    h# 60 h# 00 kbd-ctrl-cmd
  then

  \ Reset keyboard device and drain 0xFA / 0xAA responses
  h# ff kbd-data!
  kbd-wait-ibf
  d# 100 0 do
    kbd-stat@ kbd-stat-obf and if
      kbd-data@ drop
    then
  loop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 keyboard & 8042 methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  kbd-configure
  false to key-ext?
  false to key-break?
  false to key-lshift?
  false to key-rshift?
  false to key-ctrl?
  false to key-caps?
  kbd-fifo-reset
  true
;

: close ( -- )
;

: read ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  kbd-dataready? 0= if 2drop -2 exit then
  0 -rot bounds ?do
    kbd-dataready? 0= if leave then
    kbd-readdata i c!
    1+
  loop
;

: install-abort ( -- )
;

: remove-abort ( -- )
;

: selftest ( -- fail-code )
  kbd-configure
  kbd-base 0= if 1 exit then
  kbd-stat@ h# ff = if 2 exit then
  d# 16 0 do
    kbd-stat@ kbd-stat-obf and 0= if leave then
    kbd-data@ drop
  loop
  kbd-wait-ibf
  h# aa kbd-stat!
  kbd-wait-ibf
  0
  d# 1000 0 do
    kbd-stat@ kbd-stat-obf and if
      drop kbd-data@ leave
    then
  loop
  h# ae kbd-stat!
  h# 55 = if 0 else 3 then
;

\ 8042 parent bus unit helpers
: decode-unit ( str len -- unit )
  0 -rot bounds ?do
    i c@
    dup h# 30 >= over h# 39 <= and if
      h# 30 -
    else
      dup h# 41 >= over h# 46 <= and if
        h# 37 -
      else
        dup h# 61 >= over h# 66 <= and if
          h# 57 -
        else
          drop leave
        then
      then
    then
    swap d# 16 * +
  loop
;

: encode-unit ( unit -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
;

headerless

\ -------------------------------------------------------------------------
\ Node initialization
\ -------------------------------------------------------------------------

: pc-kbd-init ( -- )
  " name" has-prop? 0= if
    " keyboard" device-name
  then
  " device_type" has-prop? 0= if
    " keyboard" device-type
  then
  " compatible" has-prop? 0= if
    " pnpPNP,303" encode-string " compatible" property
  then
  " keyboard" has-prop? 0= if
    -1 encode-int " keyboard" property
  then

  kbd-configure
  kbd-reset
;

pc-kbd-init

end0
