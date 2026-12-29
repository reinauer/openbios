\ tag: Mostek M48T02 / M48T08 / M48T59 NVRAM and RTC driver
\
\ Shared parameterized FCode driver for Mostek M48T02, M48T08, and M48T59
\ battery-backed NVRAM + Timekeeper RTC across SPARC32 (MMIO via obio),
\ SPARC64 (ISA/EBus direct PIO or MMIO), and PowerPC PReP (indexed PIO
\ 0x74..0x77). Exposes IEEE 1275 NVRAM (open, close, size, seek, read,
\ write) and RTC (get-time, set-time) methods, and publishes the
\ (arch-nvram-size), (arch-nvram-get), and (arch-nvram-put) hooks
\ consumed by packages/nvram.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C drivers (drivers/obio.c, packages/nvram.c):
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\   Copyright (C) 2004 Stefan Reinauer
\   Copyright (C) 2005 Ed Schouten <ed@fxq.nl>
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ M48T02 / M48T08 / M48T59 constants
\ -------------------------------------------------------------------------

h# 0800 constant m48t02-size
h# 2000 constant m48t08-size
h# 2000 constant m48t59-size
h# 28   constant def-idprom-size        \ with the clock, at the end
d# 1968 constant def-year-base

\ Indexed register offsets (PPC PReP ISA 0x74..0x77)
0 constant idx-addr-lo
1 constant idx-addr-hi
3 constant idx-data

\ RTC register offsets relative to (chip-size - 8)
0 constant rtc-ctl
1 constant rtc-sec
2 constant rtc-min
3 constant rtc-hour
4 constant rtc-wday
5 constant rtc-day
6 constant rtc-month
7 constant rtc-year

\ RTC Control register bits
h# 40 constant rtc-ctl-read            \ Freeze clock for atomic read
h# 80 constant rtc-ctl-write           \ Halt clock updates during write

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
\ Global active NVRAM backing parameters (for (arch-nvram-*) hooks)
\ -------------------------------------------------------------------------

h# 2000 value arch-nv-base
false value arch-nv-mmio?
false value arch-nv-indexed?
m48t59-size value arch-nv-chip-size
0 value arch-nv-ob-start
h# 1fd0 value arch-nv-ob-size

\ -------------------------------------------------------------------------
\ Per-instance NVRAM/RTC state
\ -------------------------------------------------------------------------

h# 2000 instance value nv-base
false instance value nv-mmio?
false instance value nv-indexed?
m48t59-size instance value nv-chip-size
def-year-base instance value nv-year-base
0 instance value mark-lo
0 instance value mark-hi

\ -------------------------------------------------------------------------
\ Property inspection & BCD helpers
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

: str=? ( a1 l1 a2 l2 -- flag )
  rot over <> if 2drop drop false exit then
  comp 0=
;

\ Extract ( addr size true | false ) from 1-cell or 2-cell reg property
: reg-addr-size? ( -- addr size true | false )
  cur-phandle ?dup 0= if false exit then
  " reg" rot get-package-property if false exit then
  dup d# 12 = if
    \ 2-cell phys + 1-cell size (e.g. SPARC32 obio / SPARC64 EBus)
    decode-int drop                    ( prop len )
    decode-int >r                      ( prop len  R: addr )
    decode-int nip nip r> swap true exit
  then
  dup 8 >= if
    \ 1-cell phys + 1-cell size (e.g. PReP ISA)
    decode-int >r
    decode-int nip nip r> swap true exit
  then
  2drop false
;

: bcd>bin ( bcd -- bin )
  dup h# 0f and
  swap 4 rshift d# 10 * +
;

: bin>bcd ( bin -- bcd )
  dup d# 10 / 4 lshift
  swap d# 10 mod or
;

\ -------------------------------------------------------------------------
\ Hardware byte accessors (direct MMIO, direct PIO, or indexed I/O)
\ -------------------------------------------------------------------------

: hw-c@ ( offset base mmio? indexed? -- byte )
  if
    \ Indexed mode: write addr_lo, addr_hi, read data
    2 pick h# ff and
    2 pick idx-addr-lo + 2 pick if rb! else do-ioc! then
    2 pick 8 rshift h# ff and
    2 pick idx-addr-hi + 2 pick if rb! else do-ioc! then
    rot drop swap idx-data + swap if rb@ else do-ioc@ then
  else
    \ Direct mode
    -rot + swap if rb@ else do-ioc@ then
  then
  h# ff and
;

: hw-c! ( byte offset base mmio? indexed? -- )
  if
    \ Indexed mode: write addr_lo, addr_hi, write data
    2 pick h# ff and
    2 pick idx-addr-lo + 2 pick if rb! else do-ioc! then
    2 pick 8 rshift h# ff and
    2 pick idx-addr-hi + 2 pick if rb! else do-ioc! then
    >r rot drop r> swap idx-data + swap if rb! else do-ioc! then
  else
    \ Direct mode
    -rot + swap if rb! else do-ioc! then
  then
;

: nv-c@ ( offset -- byte )
  nv-base nv-mmio? nv-indexed? hw-c@
;

: nv-c! ( byte offset -- )
  nv-base nv-mmio? nv-indexed? hw-c!
;

: arch-nv-c@ ( offset -- byte )
  arch-nv-base arch-nv-mmio? arch-nv-indexed? hw-c@
;

: arch-nv-c! ( byte offset -- )
  arch-nv-base arch-nv-mmio? arch-nv-indexed? hw-c!
;

\ -------------------------------------------------------------------------
\ Configuration detection across SPARC32 obio, SPARC64 ISA/EBus, PPC PReP
\ -------------------------------------------------------------------------

: m48t59-configure ( -- )
  \ Chip size (2 KiB M48T02 vs 8 KiB M48T08/M48T59)
  m48t59-size to nv-chip-size
  " model" cur-phandle ?dup if
    get-package-property 0= if
      decode-string 2swap 2drop
      2dup " mk48t02" str=? -rot " m48t02" str=? or if
        m48t02-size to nv-chip-size
      then
    then
  then
  " nvram-size" prop-int? if
    dup 0> if to nv-chip-size else drop then
  then

  \ Determine direct vs indexed addressing
  " indexed?" prop-int? if
    0<> to nv-indexed?
  else
    reg-addr-size? if
      nip d# 16 <= to nv-indexed?
    else
      false to nv-indexed?
    then
  then

  \ Determine MMIO vs PIO
  " mmio?" prop-int? if
    0<> to nv-mmio?
  else
    " address" prop-int? if
      h# 10000 u>= to nv-mmio?
    else
      false to nv-mmio?
    then
  then

  \ Determine base address (mapped MMIO virtual address or PIO port)
  nv-mmio? if
    " address" prop-int? if
      to nv-base
    else
      " io-base" prop-int? if
        to nv-base
      else
        reg-addr-size? if
          my-self if
            nip my-space swap " map-in" $call-parent
          else
            drop
          then
          to nv-base
        else
          h# 2000 to nv-base
        then
      then
    then
  else
    " io-base" prop-int? if
      to nv-base
    else
      reg-addr-size? if
        drop to nv-base
      else
        " address" prop-int? if
          to nv-base
        else
          h# 2000 to nv-base
        then
      then
    then
  then

  " year-base" prop-int? if
    to nv-year-base
  else
    def-year-base to nv-year-base
  then
;

: rtc-base ( -- offset )
  nv-chip-size 8 -
;

\ -------------------------------------------------------------------------
\ Global hooks for packages/nvram.fs
\ -------------------------------------------------------------------------

: m48t59-arch-nvram-size ( -- size )
  arch-nv-ob-size
;

: m48t59-arch-nvram-get ( buf -- )
  arch-nv-ob-size 0 ?do
    arch-nv-ob-start i + arch-nv-c@
    over i + c!
  loop
  drop
;

: m48t59-arch-nvram-put ( buf -- )
  arch-nv-ob-size 0 ?do
    dup i + c@
    arch-nv-ob-start i + arch-nv-c!
  loop
  drop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 NVRAM & RTC package methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  m48t59-configure
  0 to mark-lo
  0 to mark-hi
  true
;

: close ( -- )
;

: size ( -- n )
  nv-chip-size
;

: seek ( pos.lo pos.hi -- status )
  to mark-hi
  to mark-lo
  mark-hi 0<> mark-lo nv-chip-size u>= or if
    -1 exit
  then
  0
;

: read ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  mark-lo nv-chip-size u>= if 2drop 0 exit then
  nv-chip-size mark-lo - min           ( addr actual )
  dup 0<= if 2drop 0 exit then
  dup 0 ?do
    mark-lo i + nv-c@
    2 pick i + c!
  loop
  nip
  dup mark-lo + to mark-lo
;

: write ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  mark-lo nv-chip-size u>= if 2drop 0 exit then
  nv-chip-size mark-lo - min           ( addr actual )
  dup 0<= if 2drop 0 exit then
  dup 0 ?do
    over i + c@
    mark-lo i + nv-c!
  loop
  nip
  dup mark-lo + to mark-lo
;

: get-time ( -- second minute hour day month year )
  \ Freeze time registers with R bit
  rtc-base rtc-ctl + nv-c@
  dup rtc-ctl-read or rtc-base rtc-ctl + nv-c!

  rtc-base rtc-sec   + nv-c@ h# 7f and bcd>bin
  rtc-base rtc-min   + nv-c@ h# 7f and bcd>bin
  rtc-base rtc-hour  + nv-c@ h# 3f and bcd>bin
  rtc-base rtc-day   + nv-c@ h# 3f and bcd>bin
  rtc-base rtc-month + nv-c@ h# 1f and bcd>bin
  rtc-base rtc-year  + nv-c@ h# ff and bcd>bin

  nv-year-base d# 1900 = if
    dup d# 70 < if d# 2000 + else d# 1900 + then
  else
    nv-year-base +
  then

  \ Unfreeze time registers
  >r >r >r >r >r >r
  rtc-ctl-read invert and rtc-base rtc-ctl + nv-c!
  r> r> r> r> r> r>
;

: set-time ( second minute hour day month year -- )
  \ Halt clock updates with W bit
  rtc-base rtc-ctl + nv-c@
  dup rtc-ctl-write or rtc-base rtc-ctl + nv-c!
  >r                                   ( sec min hr day mon yr  R: old-ctl )

  nv-year-base d# 1900 = if
    d# 100 mod
  else
    nv-year-base -
  then
  dup 0< if drop 0 then
  d# 100 mod bin>bcd rtc-base rtc-year  + nv-c!
  bin>bcd h# 1f and  rtc-base rtc-month + nv-c!
  bin>bcd h# 3f and  rtc-base rtc-day   + nv-c!
  bin>bcd h# 3f and  rtc-base rtc-hour  + nv-c!
  bin>bcd h# 7f and  rtc-base rtc-min   + nv-c!
  bin>bcd h# 7f and  rtc-base rtc-sec   + nv-c!

  \ Resume clock updates
  r> rtc-ctl-write invert and rtc-base rtc-ctl + nv-c!
;

headerless

\ -------------------------------------------------------------------------
\ Device node & NVRAM hook initialization
\ -------------------------------------------------------------------------

: m48t59-init ( -- )
  " name" has-prop? 0= if
    " eeprom" device-name
  then
  " model" has-prop? 0= if
    " mk48t59" model
  then

  m48t59-configure

  \ Record active NVRAM backing parameters for packages/nvram.fs hooks
  nv-base      to arch-nv-base
  nv-mmio?     to arch-nv-mmio?
  nv-indexed?  to arch-nv-indexed?
  nv-chip-size to arch-nv-chip-size

  " nv-start" prop-int? if to arch-nv-ob-start else 0 to arch-nv-ob-start then

  " nv-len" prop-int? if
    to arch-nv-ob-size
  else
    " idprom?" prop-int? if
      0<>
    else
      \ Direct 8 KiB chips on SPARC32/64 reserve 32-byte IDPROM at 0x1fd8
      nv-indexed? 0= nv-chip-size m48t08-size = and
    then
    if
      nv-chip-size def-idprom-size -
    else
      nv-chip-size 8 -
    then
    arch-nv-ob-start -
    h# 0f invert and
    to arch-nv-ob-size
  then

  \ Wire packages/nvram.fs architecture hooks
  " (arch-nvram-size)" ['] m48t59-arch-nvram-size (is-user-word)
  " (arch-nvram-get)"  ['] m48t59-arch-nvram-get  (is-user-word)
  " (arch-nvram-put)"  ['] m48t59-arch-nvram-put  (is-user-word)
;

m48t59-init

end0
