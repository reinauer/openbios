\ tag: SPARC sun4m OBIO (on-board I/O) bus driver
\
\ FCode driver for SPARC32/64 sun4m Slavio (NCR89C105) on-board I/O bus.
\ Provides bus address translation and mapping (reg, ranges, decode-unit,
\ encode-unit, map-in, map-out) and probes on-board devices while preserving
\ Solaris 2.6 SPARC32 ABI invariants (zs serial/keyboard ordering, eeprom +
\ /idprom, SUNW,fdtwo, slavioconfig, eccmemctl, auxio, power/reset, counter,
\ interrupt). Delegates chip drivers (escc, m48t59, floppy) via
\ eval-fcode-module.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/obio.c):
\   Copyright (C) 2004 Stefan Reinauer
\   Copyright (C) 2005 Ed Schouten <ed@fxq.nl>
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ Slavio (NCR89C105) & Sun4m OBIO address/IRQ constants (drivers/obio.h)
\ -------------------------------------------------------------------------

h# 00000000 constant slavio-zs
h# 00100000 constant slavio-zs1
8           constant zs-regs
h# 2c       constant zs-intr

h# 00200000 constant slavio-nvram
h# 2000     constant nvram-size
h# 1fd8     constant nvram-idprom

h# 00400000 constant slavio-fd
d# 15       constant fd-regs
h# 2b       constant fd-intr

h# 00500000 constant am7930-offset
h# 2d       constant am7930-intr

h# 00800000 constant slavio-sconfig
1           constant sconfig-regs

1           constant auxio-regs
1           constant auxio2-regs
h# 22       constant auxio2-intr

h# 00d00000 constant slavio-counter
h# 10       constant counter-regs

h# 00e00000 constant slavio-interrupt
h# 10       constant interrupt-regs

h# 00f00000 constant slavio-reset
1           constant reset-regs

h# 00000000 constant ecc-phys-lo
h# 0000000f constant ecc-phys-hi
h# 20       constant ecc-size

\ Instead of the two zs, the JavaStation-1 has chips from the PC world
h# 003002f8 constant js1-serial
h# 00300060 constant js1-8042
d# 13       constant js1-intr
d# 38       constant js1-id

h# 01000000 constant slavio-size
h# 1000     constant obio-page-size

\ The master enable, and all devices, because NetBSD expects that. The sources
\ for hardware errors, bits 27 to 30, stay as they are.
h# 87ffffff constant sun4m-int-enable
h# 009c4000 constant sun4m-l14-limit

h# 0006     constant fw-cfg-machine-id

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups for optional firmware words
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"    (find-xt) value active-pkg-xt
" active-package!"   (find-xt) value active-pkg!-xt
" find-dev"          (find-xt) value find-dev-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" map-pages"         (find-xt) value map-pages-xt
" (ofmem-map-io)"    (find-xt) value ofmem-map-io-xt
" ofmem-map-io"      (find-xt) value ofmem-map-io2-xt
" (property)"        (find-xt) value (property)-xt
" fw-cfg-read-i16"   (find-xt) value fw-cfg-i16-xt
" is-deblocker"      (find-xt) value is-deblocker-xt
" (is-user-word)"    (find-xt) value is-user-word-xt
" (set-counter-regs)" (find-xt) value set-cnt-regs-xt
" (set-int-regs)"     (find-xt) value set-int-regs-xt
" (set-nvram-addr)"   (find-xt) value set-nvram-addr-xt

\ -------------------------------------------------------------------------
\ OBIO bus configuration & platform register pointers
\ -------------------------------------------------------------------------

h# 71000000 value obio-base-lo
0           value obio-base-hi
slavio-fd   value obio-fd-off
slavio-counter value obio-cnt-off
slavio-interrupt value obio-int-off
1           value obio-ncpu
h# 00900000 value obio-aux1-off
h# 00910000 value obio-aux2-off
d# 32       value obio-mach-id

0 value obio-power-reg
0 value obio-reset-reg
0 value obio-counter-regs
0 value obio-int-regs

\ Fallback I/O VA allocator when parent/ofmem map-in words are absent
h# fe800000 value obio-iova-cursor

create unit-str-buf d# 32 allot

\ -------------------------------------------------------------------------
\ Helpers for packages, properties, and FCode module delegation
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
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

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if 2drop false exit then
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

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

\ -------------------------------------------------------------------------
\ Address translation via /obio ranges and MMU/ofmem mapping
\ -------------------------------------------------------------------------

: u32-mask ( -- mask )
  h# ffff h# ffff wljoin
;

0 value xl-chi
0 value xl-clo
0 value xl-phi
0 value xl-plo
0 value xl-sz

\ Translate OBIO child ( phys.lo phys.hi ) via /obio ranges to ( host.lo host.hi )
: obio-xlate ( phys.lo phys.hi -- host.lo host.hi )
  " /obio" do-find-dev 0= if
    drop obio-base-lo + obio-base-hi exit
  then
  " ranges" rot get-package-property if
    drop obio-base-lo + obio-base-hi exit
  then                                 ( phys.lo phys.hi prop len )
  begin dup d# 20 >= while
    decode-int to xl-chi
    decode-int to xl-clo
    decode-int to xl-phi
    decode-int to xl-plo
    decode-int to xl-sz               ( phys.lo phys.hi prop' len' )
    2 pick xl-chi =
    3 pick u32-mask and xl-clo u32-mask and u>= and
    3 pick u32-mask and xl-clo u32-mask and - xl-sz u32-mask and u< and if
      2drop                            ( phys.lo phys.hi )
      drop xl-clo - xl-plo + u32-mask and
      xl-phi exit
    then
  repeat
  2drop
  drop obio-base-lo + obio-base-hi
;

: do-map-pages ( pa.lo pa.hi va size -- )
  map-pages-xt ?dup if
    execute
  else
    2drop 2drop
  then
;

0 value alloc-vm-xt

: alloc-iova ( size -- va )
  " /virtual-memory" do-find-dev if
    " claim" 2 pick find-method if
      to alloc-vm-xt drop              ( size )
      " /virtual-memory" open-package ?dup if
        >r                             ( size  R: ih )
        0 swap obio-page-size          ( 0 size align  R: ih )
        alloc-vm-xt r@ call-package    ( va  R: ih )
        r> close-package
        exit
      then
    else
      drop
    then
  then
  \ Bump-allocate page-aligned I/O VA
  obio-iova-cursor swap                ( va size )
  obio-page-size 1- + obio-page-size negate and
  over + to obio-iova-cursor
;

0 value hm-size
0 value hm-off
0 value hm-va

: host-map-in ( host.lo host.hi size -- virt )
  " map-in" parent-method? if
    my-parent call-package exit
  then
  ofmem-map-io-xt ?dup if
    execute exit
  then
  ofmem-map-io2-xt ?dup if
    execute exit
  then
  map-pages-xt if
    to hm-size                         ( host.lo host.hi )
    over obio-page-size 1- and to hm-off
    swap obio-page-size negate and     ( host.hi pa.lo )
    swap                               ( pa.lo pa.hi )
    hm-size hm-off + obio-page-size 1- + obio-page-size negate and
    dup alloc-iova to hm-va            ( pa.lo pa.hi aligned-sz )
    hm-va swap do-map-pages
    hm-va hm-off +
    exit
  then
  drop nip
;

: obio-map-in ( phys.lo phys.hi size -- virt )
  >r obio-xlate r> host-map-in
;

: obio-map-out ( virt size -- )
  " map-out" parent-method? if
    my-parent call-package exit
  then
  2drop
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 /obio bus methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  true
;

: close ( -- )
;

: decode-unit ( str len -- lo hi )
  base @ >r hex
  parse-2int
  r> base !
;

: encode-unit ( lo hi -- str len )
  base @ >r hex
  swap                                 ( hi lo )
  <# u#s drop h# 2c hold u#s u#>       ( str len )
  unit-str-buf swap d# 31 min          ( str buf len )
  dup >r move
  unit-str-buf r>
  r> base !
;

: map-in ( phys.lo phys.hi size -- virt )
  obio-map-in
;

: map-out ( virt size -- )
  obio-map-out
;

headerless

\ -------------------------------------------------------------------------
\ OBIO child property & device builders
\ -------------------------------------------------------------------------

: encode-obio-reg ( offset size -- )
  >r 0                                 ( phys.lo phys.hi  R: size )
  r> reg
;

: encode-obio-intr ( intr -- )
  encode-int 0 encode-int encode+ " intr" property
;

: map-obio-reg ( offset size -- virt )
  >r dup 0 r@ obio-map-in              ( offset virt  R: size )
  swap r> encode-obio-reg
  dup encode-int " address" property
;

0 value zs-off
0 value zs-intr-val
0 value zs-slave
0 value zs-kbd?

\ Zilog Z8530 SCC (serial ports + Sun Type 4/5 keyboard)
: obio-zs-init ( offset intr slave keyboard? -- )
  to zs-kbd?
  to zs-slave
  to zs-intr-val
  to zs-off

  new-device
  " zs" device-name
  " serial" device-type

  zs-off zs-regs map-obio-reg drop

  zs-slave encode-int " slave" property
  zs-kbd? if
    0 0 " keyboard" property
    0 0 " mouse" property
  then

  zs-intr-val encode-obio-intr
  0 0 " port-a-ignore-cd" property
  0 0 " port-b-ignore-cd" property

  " escc" run-fcode-module drop

  finish-device

  \ Register /aliases for ttya, ttyb, and keyboard
  base @ >r hex
  zs-off <# u#s u#>                    ( off-str off-len  R: base )
  r> base !
  zs-kbd? if
    \ "/obio/zs@0,<off>"
    dup d# 12 + alloc-mem >r
    " /obio/zs@0," r@ swap move
    2dup r@ d# 11 + swap move          ( off-str off-len  R: buf )
    nip                                ( off-len  R: buf )
    r@ over d# 11 + " keyboard" set-alias
    r> swap d# 12 + free-mem
  else
    \ "/obio/zs@0,<off>:a" and ":b"
    dup d# 14 + alloc-mem >r
    " /obio/zs@0," r@ swap move
    2dup r@ d# 11 + swap move          ( off-str off-len  R: buf )
    nip                                ( off-len  R: buf )
    h# 3a over r@ + d# 11 + c!
    h# 61 over r@ + d# 12 + c!
    r@ over d# 13 + " ttya" set-alias
    h# 62 over r@ + d# 12 + c!
    r@ over d# 13 + " ttyb" set-alias
    r> swap d# 14 + free-mem
  then
;

\ Serial port and PS/2 connectors of the JavaStation-1
: obio-js1-init ( -- )
  new-device
  " su" device-name
  " serial" device-type
  js1-serial 8 map-obio-reg drop
  js1-intr encode-int " interrupts" property
  d# 1843200 encode-int " clock-frequency" property
  " pc-serial" run-fcode-module drop
  finish-device
  " /obio/su:a" " ttya" set-alias

  new-device
  " 8042" device-name
  js1-8042 8 map-obio-reg              ( virt )
  js1-intr encode-int " interrupts" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  " : open true ; : close ;" evaluate
  new-device
  " kb_ps2" device-name
  " keyboard" device-type
  0 encode-int " reg" property
  encode-int " address" property
  " pc-kbd" run-fcode-module drop      \ goes on to the mouse
  finish-device
  finish-device
  " /obio/8042/kb_ps2" " keyboard" set-alias
;

0 value obio-nv-virt

\ Mostek M48T08 NVRAM / Timekeeper RTC + /idprom
: obio-nvram-init ( -- )
  new-device
  " eeprom" device-name
  " mk48t08" model

  slavio-nvram nvram-size map-obio-reg to obio-nv-virt
  1 encode-int " mmio?" property
  1 encode-int " idprom?" property

  " m48t59" run-fcode-module drop

  finish-device

  \ Populate /idprom from NVRAM offset 0x1fd8 (32 bytes) and aliases
  " /obio/eeprom@0,200000" " eeprom" set-alias
  " /obio/eeprom@0,200000" " rtc" set-alias
  " /obio/eeprom@0,200000" " nvram" set-alias

  obio-nv-virt if
    set-nvram-addr-xt ?dup if
      obio-nv-virt swap execute
    then
    " /" do-find-dev if
      >r
      obio-nv-virt nvram-idprom + d# 32 encode-bytes
      " idprom" r> set-node-prop
    then
  then
;

\ 82078 Floppy Disk Controller (SUNW,fdtwo)
: obio-fd-init ( -- )
  obio-fd-off -1 = if exit then
  new-device
  " SUNW,fdtwo" device-name
  " block" device-type

  obio-fd-off fd-regs map-obio-reg drop
  fd-intr encode-obio-intr
  1 encode-int " mmio?" property

  " floppy" run-fcode-module drop

  finish-device

  " /obio/SUNW,fdtwo" " floppy" set-alias
;

\ Am7930 sound chip of the SPARCserver 600MP
: obio-audio-init ( -- )
  am7930-offset 0 8 obio-map-in        ( virt )
  dup cpeek dup if nip then swap       ( there? virt )
  8 obio-map-out
  0= if exit then
  new-device
  " audio" device-name
  am7930-offset 8 encode-obio-reg
  am7930-intr encode-obio-intr
  d# 13 encode-int " interrupts" property
  " am7930" run-fcode-module drop
  finish-device
  " /obio/audio" " audio" set-alias
;

\ SS-5 / SS-4 / Tadpole SLAVIO config register
: obio-slavioconfig-init ( -- )
  new-device
  " slavioconfig" device-name
  slavio-sconfig sconfig-regs encode-obio-reg
  finish-device
;

\ Auxiliary I/O register (auxio)
: obio-auxio-init ( -- )
  new-device
  " auxio" device-name
  obio-aux1-off auxio-regs map-obio-reg drop
  finish-device
;

: obio-power-off ( -- )
  obio-power-reg ?dup if 1 swap rb! then
;

: obio-reset-all ( -- )
  obio-reset-reg ?dup if 1 swap rl! then
;

\ SLAVIO reset register
: obio-reset-init ( -- )
  slavio-reset 0 reset-regs obio-map-in to obio-reset-reg

  is-user-word-xt ?dup if
    drop
    " sparc32-reset-all" ['] obio-reset-all is-user-word-xt execute
    " reset-all" $find if
      drop " ['] sparc32-reset-all to reset-all" evaluate
    else
      2drop
    then
  then
;

\ AUX2 software powerdown
: obio-power-init ( -- )
  obio-aux2-off -1 = if exit then
  new-device
  " power" device-name

  obio-aux2-off auxio2-regs map-obio-reg to obio-power-reg
  auxio2-intr encode-obio-intr

  is-user-word-xt ?dup if
    drop
    " sparc32-power-off" ['] obio-power-off is-user-word-xt execute
    " power-off" $find if
      drop " ['] sparc32-power-off to power-off" evaluate
    else
      2drop
    then
  then

  finish-device
;

\ Sun4m per-CPU L14 and master L10 counter/timer registers
: obio-counter-init ( -- )
  new-device
  " counter" device-name

  \ Build multi-entry reg property: NCPU per-CPU timers + 1 global L10 timer
  obio-ncpu 0 ?do
    0 encode-int i 0<> if encode+ then
    obio-cnt-off i obio-page-size * + encode-int encode+
    counter-regs encode-int encode+
  loop
  0 encode-int encode+
  obio-cnt-off h# 10000 + encode-int encode+
  counter-regs encode-int encode+
  " reg" property

  obio-cnt-off 0 h# 10014 obio-map-in to obio-counter-regs
  obio-counter-regs if
    h# fffffffe obio-counter-regs h# 10010 + rl!
    0           obio-counter-regs h# 10000 + rl!
    sun4m-l14-limit obio-counter-regs rl!
    1           obio-counter-regs h# 0c + rl!

    obio-ncpu 0 ?do
      obio-counter-regs i obio-page-size * + encode-int
      i 0<> if encode+ then
    loop
    obio-counter-regs h# 10000 + encode-int encode+
    " address" property

    set-cnt-regs-xt ?dup if
      obio-counter-regs swap execute
    then
  then

  finish-device
;

\ Sun4m per-CPU and master interrupt controller registers
: obio-interrupt-init ( -- )
  new-device
  " interrupt" device-name

  obio-ncpu 0 ?do
    0 encode-int i 0<> if encode+ then
    obio-int-off i obio-page-size * + encode-int encode+
    interrupt-regs encode-int encode+
  loop
  0 encode-int encode+
  obio-int-off h# 10000 + encode-int encode+
  interrupt-regs encode-int encode+
  " reg" property

  obio-int-off 0 h# 10014 obio-map-in to obio-int-regs
  obio-int-regs if
    sun4m-int-enable         obio-int-regs h# 10008 + rl!
    h# 00017fff invert       obio-int-regs h# 00004 + rl!

    obio-ncpu 0 ?do
      obio-int-regs i obio-page-size * + encode-int
      i 0<> if encode+ then
    loop
    obio-int-regs h# 10000 + encode-int encode+
    " address" property

    set-int-regs-xt ?dup if
      obio-int-regs swap execute
    then
  then

  finish-device
;

0 value ecc-saved-self
0 value ecc-saved-pkg

\ Sun4m SS-10/SS-20/SS-600MP ECC memory controller (child of /)
: obio-eccmemctl-init ( -- )
  " /" do-find-dev 0= if exit then
  my-self to ecc-saved-self
  active-pkg-xt ?dup if execute else 0 then to ecc-saved-pkg
  active-pkg!-xt ?dup if execute else drop exit then

  " 0 to my-self" evaluate
  new-device
  " eccmemctl" device-name
  h# 20 encode-int " width" property

  ecc-phys-lo ecc-phys-hi ecc-size reg
  ecc-phys-lo ecc-phys-hi ecc-size host-map-in
  dup encode-int " address" property

  ?dup if
    rl@ h# f0000000 and
    case
      h# 00000000 of " MCC" endof
      h# 10000000 of " EMC" endof
      " SMC" rot
    endcase
  else
    " SMC"
  then
  encode-string " mc-type" property

  finish-device
  ecc-saved-pkg active-pkg!-xt ?dup if execute else drop then
  ecc-saved-self " to my-self" evaluate
;

\ -------------------------------------------------------------------------
\ Platform geometry detection & OBIO initialization
\ -------------------------------------------------------------------------

: obio-detect-platform ( -- )
  " machine-id" prop-int? if
    to obio-mach-id
  else
    fw-cfg-i16-xt ?dup if
      fw-cfg-machine-id swap execute to obio-mach-id
    then
  then

  obio-mach-id d# 64 >= if
    \ SS-10 / SS-20 / SS-600MP
    h# f1000000 to obio-base-lo
    h# 0000000f to obio-base-hi
    h# 00300000 to obio-cnt-off
    h# 00400000 to obio-int-off
    4           to obio-ncpu
    h# 00800000 to obio-aux1-off
    h# 00a01000 to obio-aux2-off
    obio-mach-id d# 66 = if
      -1 to obio-fd-off
    else
      h# 00700000 to obio-fd-off
    then
  else
    \ SS-5 / SS-4 / Voyager / LX / Classic / Tadpole
    h# 71000000 to obio-base-lo
    0           to obio-base-hi
    slavio-fd   to obio-fd-off
    slavio-counter   to obio-cnt-off
    slavio-interrupt to obio-int-off
    1           to obio-ncpu
    h# 00900000 to obio-aux1-off
    h# 00910000 to obio-aux2-off
  then

  \ Allow an explicit ranges property on /obio to override base
  " ranges" cur-phandle ?dup if
    get-package-property 0= if
      dup d# 20 >= if
        decode-int drop decode-int drop
        decode-int to obio-base-hi
        decode-int to obio-base-lo
      then
      2drop
    then
  then
;

0 value obio-saved-pkg

\ The two slots of an SS-10SX or SS-20 for video memory. Spaces 1 and 2 have
\ the registers, 3 and 4 the memory.
: video-range ( prop len space addr -- prop' len' )
  >r encode-int encode+  0 encode-int encode+
  0 encode-int encode+  r> encode-int encode+
  h# 4000000 encode-int encode+
;
: video-ranges ( prop len regs1 regs2 -- prop' len' )
  >r >r
  1 r@ video-range  2 r> r@ swap >r video-range
  3 r> h# 60000000 + video-range  4 r> h# 60000000 + video-range
;

: obio-init ( -- )
  active-pkg-xt ?dup if execute else 0 then to obio-saved-pkg
  " /obio" do-find-dev if
    active-pkg!-xt ?dup if execute else drop then
  then
  " name" has-prop? 0= if
    " obio" device-name
  then
  " device_type" has-prop? 0= if
    " hierarchical" device-type
  then
  " #address-cells" has-prop? 0= if
    2 encode-int " #address-cells" property
  then
  " #size-cells" has-prop? 0= if
    1 encode-int " #size-cells" property
  then

  obio-detect-platform

  " ranges" has-prop? 0= if
    0 encode-int
    0 encode-int encode+
    obio-base-hi encode-int encode+
    obio-base-lo encode-int encode+
    slavio-size encode-int encode+
    obio-mach-id case
      d# 64 of h# 90000000 h# 94000000 video-ranges endof
      d# 65 of h# 90000000 h# 9c000000 video-ranges endof
    endcase
    " ranges" property
  then

  \ Probe OBIO children in exact Solaris/Linux order:
  \ zs@0,100000 (ttya/ttyb) MUST precede zs@0,0 (keyboard/mouse)
  obio-mach-id js1-id = if
    -1 to obio-fd-off
    -1 to obio-aux2-off
    obio-js1-init
  else
    slavio-zs1 zs-intr 0 false obio-zs-init
    slavio-zs  zs-intr 1 true  obio-zs-init
  then

  obio-nvram-init
  obio-fd-init

  obio-mach-id case
    d# 32 of obio-slavioconfig-init endof
    d# 35 of obio-slavioconfig-init endof
    d# 37 of obio-slavioconfig-init endof
    d# 66 of obio-audio-init endof
  endcase

  obio-auxio-init
  obio-reset-init
  obio-power-init
  obio-counter-init
  obio-interrupt-init

  obio-mach-id d# 64 >= if
    obio-eccmemctl-init
  then

  obio-saved-pkg active-pkg!-xt ?dup if execute else drop then
;

obio-init

end0
