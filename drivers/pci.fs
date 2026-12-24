\ tag: IEEE 1275-1994 PCI Bus Binding Rev 2.1 host & bridge driver
\
\ Clean-room FCode PCI bus driver implementing IEEE Std 1275-1994 PCI Bus
\ Binding Rev 2.1 across PPC (Grackle / UniNorth / U3 / Raven PReP), SPARC64
\ (Sabre / Simba / EBus), and x86/amd64 (i440FX / i82378). Provides config
\ space accessors (config-b@/w@/l@/b!/w!/l!), decode-unit / encode-unit,
\ map-in / pci-map-in / map-out, dma-* relays, allocation of buses, BARs and
\ bridge windows (or the use of those the firmware before us has assigned),
\ PCI-to-PCI bridge recursion, interrupt-map wiring, multi-image 'PCIR'
\ Option ROM FCode probing via byte-load, QEMU VGA NDRV loading, and
\ built-in FCode module dispatch via $eval-fcode-module.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/pci.c, drivers/pci_database.c):
\   Copyright (C) 2004 Stefan Reinauer
\   Copyright (C) 2005 Ed Schouten <ed@fxq.nl>
\   Copyright (c) 2004-2005 Jocelyn Mayer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ PCI configuration register & address space constants
\ -------------------------------------------------------------------------

h# 00 constant pci-reg-vendor-id
h# 02 constant pci-reg-device-id
h# 04 constant pci-reg-command
h# 06 constant pci-reg-status
h# 08 constant pci-reg-revision-id
h# 09 constant pci-reg-class-prog
h# 0a constant pci-reg-class-device
h# 0c constant pci-reg-cache-line
h# 0e constant pci-reg-header-type
h# 10 constant pci-reg-bar0
h# 18 constant pci-reg-primary-bus
h# 19 constant pci-reg-secondary-bus
h# 1a constant pci-reg-subordinate-bus
h# 1c constant pci-reg-io-base
h# 1d constant pci-reg-io-limit
h# 20 constant pci-reg-mem-base
h# 22 constant pci-reg-mem-limit
h# 24 constant pci-reg-pref-base
h# 26 constant pci-reg-pref-limit
h# 28 constant pci-reg-pref-base-hi
h# 2c constant pci-reg-pref-limit-hi
h# 2c constant pci-reg-subsys-vid
h# 2e constant pci-reg-subsys-id
h# 30 constant pci-reg-rom-addr
h# 30 constant pci-reg-io-base-hi
h# 32 constant pci-reg-io-limit-hi
h# 34 constant pci-reg-cap-list
h# 38 constant pci-reg-bridge-rom
h# 3c constant pci-reg-intr-line
h# 3d constant pci-reg-intr-pin
h# 3e constant pci-reg-min-gnt
h# 3f constant pci-reg-max-lat

h# 0001 constant pci-cmd-io
h# 0002 constant pci-cmd-mem
h# 0004 constant pci-cmd-bus-master

h# 0010 constant pci-sts-cap-list
h# 0020 constant pci-sts-66mhz
h# 0040 constant pci-sts-udf
h# 0080 constant pci-sts-fast-back

h# 00 constant pci-space-cfg
h# 01 constant pci-space-io
h# 02 constant pci-space-mem32
h# 03 constant pci-space-mem64

h# 80000000 constant pci-flag-nonreloc
h# 40000000 constant pci-flag-pref
h# 20000000 constant pci-flag-aliased

\ PCI class / subclass codes
h# 01 constant pci-cls-storage
h# 02 constant pci-cls-network
h# 03 constant pci-cls-display
h# 05 constant pci-cls-memory
h# 06 constant pci-cls-bridge
h# 0c constant pci-cls-serial

h# 00 constant pci-sub-host
h# 01 constant pci-sub-isa
h# 04 constant pci-sub-pci
h# 80 constant pci-sub-other

\ Host platform types
0 constant plat-x86
1 constant plat-prep
2 constant plat-mac99
3 constant plat-mac99-u3
4 constant plat-heathrow
5 constant plat-sabre
6 constant plat-gpex

\ Config access modes
0 constant cfg-mode-pio                \ 0xcf8 / 0xcfc x86 PIO
1 constant cfg-mode-ind                \ indirect cfg-addr / cfg-data MMIO
2 constant cfg-mode-mmio               \ direct physical MMIO (SPARC64 Sabre)
3 constant cfg-mode-ecam               \ PCIe ECAM MMIO (GPEX)

h# 0006 constant fw-cfg-machine-id
h# 1d   constant asi-phys-le           \ SPARC64 ASI_PHYS_BYPASS_EC_E_L

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups & endianness helpers
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"     (find-xt) value active-pkg-xt
" active-package!"    (find-xt) value active-pkg!-xt
" find-dev"           (find-xt) value find-dev-xt
" get-package-path"   (find-xt) value get-pkg-path-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" find-fcode-module"  (find-xt) value find-mod-xt
" (property)"         (find-xt) value (property)-xt
" (is-user-word)"     (find-xt) value is-user-word-xt
" is-call-parent"     (find-xt) value is-call-parent-xt
" is-open"            (find-xt) value is-open-xt
" is-deblocker"       (find-xt) value is-deblocker-xt
" external"           (find-xt) value external-xt
" open-dev"           (find-xt) value open-dev-xt
" evaluate"           (find-xt) value evaluate-xt
" fw-cfg-read-i16"    (find-xt) value fw-cfg-i16-xt
" fw-cfg-read-file"   (find-xt) value fw-cfg-file-xt
" setup-video"        (find-xt) value setup-video-xt
" map-pages"          (find-xt) value map-pages-xt
" (pci-map-io)"       (find-xt) value pci-map-io-xt
" (ofmem-map-io)"     (find-xt) value ofmem-map-io-xt
" ofmem-map-io"       (find-xt) value ofmem-map-io2-xt
" ioc@"               (find-xt) value ioc@-xt
" iow@"               (find-xt) value iow@-xt
" iol@"               (find-xt) value iol@-xt
" ioc!"               (find-xt) value ioc!-xt
" iow!"               (find-xt) value iow!-xt
" iol!"               (find-xt) value iol!-xt
" spacec@"            (find-xt) value spacec@-xt
" spacew@"            (find-xt) value spacew@-xt
" spacel@"            (find-xt) value spacel@-xt
" spacec!"            (find-xt) value spacec!-xt
" spacew!"            (find-xt) value spacew!-xt
" spacel!"            (find-xt) value spacel!-xt
" (ide-probe-bus)"    (find-xt) value ide-probe-bus-xt
" keep-pci-allocation?" (find-xt) value keep-alloc-xt
" (phys-bits)"        (find-xt) value phys-bits-xt

: host-bigendian? ( -- flag )
  2 alloc-mem
  1 over rw!
  dup rb@ 0=
  swap 2 free-mem
;

host-bigendian? constant cpu-be?

: u32-mask ( -- mask )
  h# ffff h# ffff wljoin
;

: u32 ( n -- u32 )  u32-mask and ;

\ Address cells are 32 or 64 bits wide
: cell64? ( -- flag )  1 cells 8 = ;
: hi32 ( u -- hi32 )  cell64? if d# 32 rshift else drop 0 then ;
: mk64 ( lo32 hi32 -- u64 )
  cell64? if d# 32 lshift swap u32 or else drop then
;

: le-rw@ ( addr -- u16 )
  rw@ cpu-be? if wbflip then h# ffff and
;

: le-rw! ( u16 addr -- )
  swap h# ffff and cpu-be? if wbflip then swap rw!
;

: le-rl@ ( addr -- u32 )
  rl@ cpu-be? if lbflip then u32-mask and
;

: le-rl! ( u32 addr -- )
  swap u32-mask and cpu-be? if lbflip then swap rl!
;

\ -------------------------------------------------------------------------
\ Platform host-bridge configuration & global scan state
\ -------------------------------------------------------------------------

plat-x86      value pci-plat
cfg-mode-pio  value pci-cfg-mode
0             value pci-cfg-addr
0             value pci-cfg-data
0             value pci-cfg-base
0             value pci-cfg-len
0             value pci-host-mem-off     \ host_pci_base
0             value pci-mem-base         \ window for BARs
0             value pci-mem-limit
0             value pci-io-base          \ host I/O aperture base
0             value pci-io-first         \ first port for BARs
0             value pci-io-limit
0             value pci-bus-cursor
0             value pci-mem64-base       \ window above 4 GiB
0             value pci-mem64-limit
0             value pci-host-ph
0             value pci-pic-ph

create pci-irq-map d# 4 cells allot
create pci-unit-buf d# 48 allot
create pci-path-buf d# 160 allot
0 value pci-path-len

\ Per-device scan arrays (7 BARs: 0..5 + expansion ROM at 6)
create dev-regions  d# 7 cells allot
create dev-assigned d# 7 cells allot
create dev-sizes    d# 7 cells allot

\ -------------------------------------------------------------------------
\ Operating systems for sun4u may expect the addresses that a simple count
\ upwards in scan order has always given
: pci-fixed-layout? ( -- flag )
  pci-plat plat-sabre =
;

\ -------------------------------------------------------------------------
\ Package, property, and string helpers
\ -------------------------------------------------------------------------

\ Device-tree construction phandle (active-package first)
: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if
    execute ?dup if exit then
  then
  my-self ?dup if
    ihandle>phandle exit
  then
  0
;

\ Runtime instance phandle (my-self first)
: inst-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if execute else 2drop false then
;

: do-eval ( str len -- )
  evaluate-xt ?dup if execute else 2drop then
;

: do-is-open ( -- )
  external-xt ?dup if execute then
  is-open-xt ?dup if
    execute
  else
    " : open true ; : close ;" do-eval
  then
;

: set-node-prop ( prop-addr prop-len name-str name-len ph -- )
  (property)-xt ?dup if execute else drop 2drop 2drop then
;

: set-alias ( path-str path-len alias-str alias-len -- )
  " /aliases" do-find-dev if
    >r 2swap encode-string 2swap r> set-node-prop
  else
    2drop 2drop
  then
;

: has-fcode-module? ( str len -- flag )
  find-mod-xt ?dup if
    execute if 2drop true else false then
  else
    2drop false
  then
;

: run-fcode-module ( str len -- found? )
  eval-mod-xt ?dup if execute else 2drop false then
;

: has-prop? ( str len -- flag )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: ph-int? ( str len ph -- val true | false )
  ?dup 0= if 2drop false exit then
  get-package-property if false exit then
  dup 4 >= if
    decode-int nip nip true
  else
    2drop false
  then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ph-int?
;

: inst-prop-int? ( str len -- val true | false )
  inst-phandle ph-int?
;

0 value pc-sub
0 value pc-slen

: prop-contains? ( prop len substr slen -- flag )
  to pc-slen to pc-sub                 ( prop len )
  begin dup 0> while
    decode-string                      ( prop' len' s l )
    dup pc-slen = if
      over pc-sub pc-slen comp 0= if
        2drop 2drop true exit
      then
    then
    2drop
  repeat
  2drop false
;

: root-has-compat? ( str len -- flag )
  " /" do-find-dev 0= if 2drop false exit then
  " compatible" rot get-package-property if
    2drop false exit
  then
  2swap prop-contains?
;

: cur-has-compat? ( str len -- flag )
  " compatible" cur-phandle get-package-property if
    2drop false exit
  then
  2swap prop-contains?
;

: root-int? ( str len -- val )
  " /" do-find-dev if
    ph-int? 0= if 1 then
  else
    2drop 1
  then
;

0 value sp-sfx
0 value sp-slen

\ Snapshot current node path + suffix into dedicated pci-path-buf (pocket-safe)
: make-cur-child-path ( sfx-str sfx-len -- str len )
  to sp-slen to sp-sfx
  0 to pci-path-len
  get-pkg-path-xt ?dup if
    cur-phandle swap execute
    d# 159 sp-slen - min to pci-path-len
    pci-path-buf pci-path-len move
  then
  sp-sfx pci-path-buf pci-path-len + sp-slen move
  pci-path-len sp-slen + to pci-path-len
  0 pci-path-buf pci-path-len + c!
  pci-path-buf pci-path-len
;

: set-cur-nvram-aliases ( dev-sfx sfx-len -- )
  make-cur-child-path
  2dup " eeprom" set-alias
  2dup " rtc"    set-alias
       " nvram"  set-alias
;

\ -------------------------------------------------------------------------
\ PCI configuration space accessors (Mechanism #1 PIO, indirect, MMIO)
\ -------------------------------------------------------------------------

: cfg-addr-split ( cfg-addr -- reg bdf-key )
  dup h# ff and swap
  h# ffff00 and
;

: cfg-pio-sel ( cfg-addr -- reg-off )
  cfg-addr-split
  over 3 invert and or h# 80000000 or
  h# cf8
  iol!-xt ?dup if execute else 2drop then
  3 and
;

: cfg-ind-sel ( cfg-addr -- reg-off )
  cfg-addr-split
  over 3 invert and or h# 80000000 or
  pci-cfg-addr le-rl!
  3 and
;

: cfg-ecam-addr ( cfg-addr -- phys )
  dup h# ffff00 and 4 lshift
  swap h# ff and or
  pci-cfg-addr +
;

: cfg-b@ ( cfg-addr -- b )
  pci-cfg-mode case
    cfg-mode-pio of
      cfg-pio-sel h# cfc + ioc@-xt ?dup if execute else drop 0 then
    endof
    cfg-mode-ind of
      cfg-ind-sel pci-cfg-data + rb@
    endof
    cfg-mode-mmio of
      h# ffffff and pci-cfg-addr +
      spacec@-xt ?dup if
        asi-phys-le swap execute
      else
        rb@
      then
    endof
    cfg-mode-ecam of
      cfg-ecam-addr rb@
    endof
    drop 0 swap
  endcase
  h# ff and
;

: cfg-w@ ( cfg-addr -- w )
  pci-cfg-mode case
    cfg-mode-pio of
      cfg-pio-sel 2 and h# cfc + iow@-xt ?dup if execute else drop 0 then
    endof
    cfg-mode-ind of
      cfg-ind-sel 2 and pci-cfg-data + le-rw@
    endof
    cfg-mode-mmio of
      h# ffffff and pci-cfg-addr +
      spacew@-xt ?dup if
        asi-phys-le swap execute
      else
        le-rw@
      then
    endof
    cfg-mode-ecam of
      cfg-ecam-addr le-rw@
    endof
    drop 0 swap
  endcase
  h# ffff and
;

: cfg-l@ ( cfg-addr -- l )
  pci-cfg-mode case
    cfg-mode-pio of
      cfg-pio-sel drop h# cfc iol@-xt ?dup if execute else drop 0 then
    endof
    cfg-mode-ind of
      cfg-ind-sel drop pci-cfg-data le-rl@
    endof
    cfg-mode-mmio of
      h# ffffff and pci-cfg-addr +
      spacel@-xt ?dup if
        asi-phys-le swap execute
      else
        le-rl@
      then
    endof
    cfg-mode-ecam of
      cfg-ecam-addr le-rl@
    endof
    drop 0 swap
  endcase
  u32-mask and
;

: cfg-b! ( b cfg-addr -- )
  pci-cfg-mode case
    cfg-mode-pio of
      cfg-pio-sel h# cfc + ioc!-xt ?dup if execute else 2drop then
    endof
    cfg-mode-ind of
      cfg-ind-sel pci-cfg-data + rb!
    endof
    cfg-mode-mmio of
      h# ffffff and pci-cfg-addr +
      spacec!-xt ?dup if
        asi-phys-le swap execute
      else
        rb!
      then
    endof
    cfg-mode-ecam of
      cfg-ecam-addr rb!
    endof
    2drop
  endcase
;

: cfg-w! ( w cfg-addr -- )
  pci-cfg-mode case
    cfg-mode-pio of
      cfg-pio-sel 2 and h# cfc + iow!-xt ?dup if execute else 2drop then
    endof
    cfg-mode-ind of
      cfg-ind-sel 2 and pci-cfg-data + le-rw!
    endof
    cfg-mode-mmio of
      h# ffffff and pci-cfg-addr +
      spacew!-xt ?dup if
        asi-phys-le swap execute
      else
        le-rw!
      then
    endof
    cfg-mode-ecam of
      cfg-ecam-addr le-rw!
    endof
    2drop
  endcase
;

: cfg-l! ( l cfg-addr -- )
  pci-cfg-mode case
    cfg-mode-pio of
      cfg-pio-sel drop h# cfc iol!-xt ?dup if execute else 2drop then
    endof
    cfg-mode-ind of
      cfg-ind-sel drop pci-cfg-data le-rl!
    endof
    cfg-mode-mmio of
      h# ffffff and pci-cfg-addr +
      spacel!-xt ?dup if
        asi-phys-le swap execute
      else
        le-rl!
      then
    endof
    cfg-mode-ecam of
      cfg-ecam-addr le-rl!
    endof
    2drop
  endcase
;

\ -------------------------------------------------------------------------
\ Host address mapping (map-in / pci-map-in / map-out)
\ -------------------------------------------------------------------------

0 value alloc-vm-xt
h# fe800000 value pci-iova-cursor

: pci-alloc-iova ( size -- va )
  " /virtual-memory" do-find-dev if
    " claim" 2 pick find-method if
      to alloc-vm-xt drop
      " /virtual-memory" open-package ?dup if
        >r
        h# 1000                        ( size align  R: ih )
        alloc-vm-xt r@ call-package    ( va  R: ih )
        r> close-package
        exit
      then
    else
      drop
    then
  then
  pci-iova-cursor swap
  h# fff + h# fff invert and
  over + to pci-iova-cursor
;

0 value hm-off
0 value hm-va
0 value mp-phys
0 value mp-sz

: map-host-region ( host-phys size -- virt )
  to mp-sz to mp-phys
  pci-map-io-xt ?dup if
    >r mp-phys 0 mp-sz r> execute
    exit
  then
  ofmem-map-io-xt ?dup if
    >r mp-phys 0 mp-sz r> execute exit
  then
  ofmem-map-io2-xt ?dup if
    >r mp-phys 0 mp-sz r> execute exit
  then
  map-pages-xt if
    mp-phys h# fff and to hm-off
    mp-sz hm-off + h# fff + h# fff invert and
    dup pci-alloc-iova to hm-va
    >r mp-phys h# fff invert and 0 hm-va r> map-pages-xt execute
    hm-va hm-off +
    exit
  then
  mp-phys
;

: map-ebus-region ( host-phys size -- virt )
  ofmem-map-io-xt ?dup if
    >r 0 swap r> execute exit
  then
  ofmem-map-io2-xt ?dup if
    >r 0 swap r> execute exit
  then
  map-host-region
;

0 value pv-sz

: pci-phys>virt ( phys.lo phys.mid phys.hi size -- virt )
  to pv-sz                             ( lo mid hi )
  dup d# 24 rshift 3 and               ( lo mid hi ss )
  case
    pci-space-cfg of
      nip nip                          ( hi )
      pci-cfg-mode cfg-mode-ecam = if
        cfg-ecam-addr
      else
        h# ffffff and pci-cfg-base +
      then
    endof
    pci-space-io of
      2drop                            ( lo )
      pci-io-base +
      pci-plat plat-x86 <> if
        pv-sz map-host-region
      then
    endof
    \ MEMORY_SPACE_32 or MEMORY_SPACE_64
    drop drop mk64                     ( phys )
    pci-host-mem-off +
    pv-sz map-host-region
    0                                  ( virt dummy-for-endcase )
  endcase
;

\ -------------------------------------------------------------------------
\ IEEE 1275 PCI encode-unit / decode-unit helpers
\ -------------------------------------------------------------------------

0 value du-ptr
0 value du-end
0 value du-ss
0 value du-n
0 value du-p
0 value du-t
0 value du-dev
0 value du-fn
0 value du-reg
0 value du-lo
0 value du-mid

: du-getc ( -- ch | -1 )
  du-ptr du-end u< if
    du-ptr c@
    du-ptr 1+ to du-ptr
  else
    -1
  then
;

: du-peekc ( -- ch | -1 )
  du-ptr du-end u< if du-ptr c@ else -1 then
;

: hex-digit? ( ch -- n true | false )
  dup h# 30 >= over h# 39 <= and if h# 30 - true exit then
  dup h# 41 >= over h# 46 <= and if h# 37 - true exit then
  dup h# 61 >= over h# 66 <= and if h# 57 - true exit then
  drop false
;

: du-parse-hex ( -- val )
  0
  begin
    du-peekc dup -1 <> if
      hex-digit?
    else
      drop false
    then
  while
    swap 4 lshift or
    du-ptr 1+ to du-ptr
  repeat
;

: du-parse-hex64 ( -- lo32 hi32 )
  0 0
  begin
    du-peekc dup -1 <> if
      hex-digit?
    else
      drop false
    then
  while
    rot
    dup d# 28 rshift h# 0f and
    >r
    4 lshift u32-mask and
    over or
    nip
    swap 4 lshift u32-mask and
    r> or
    du-ptr 1+ to du-ptr
  repeat
;

: du-skip-comma ( -- flag )
  du-peekc h# 2c = if
    du-ptr 1+ to du-ptr true
  else
    false
  then
;

: pci-decode-unit-str ( str len -- lo mid hi )
  over + to du-end to du-ptr
  0 to du-n  0 to du-p  0 to du-t
  0 to du-dev 0 to du-fn 0 to du-reg
  0 to du-lo 0 to du-mid

  du-peekc h# 6e = if                  \ 'n' = non-relocatable
    pci-flag-nonreloc to du-n
    du-getc drop
  then

  du-peekc case
    h# 69 of                           \ 'i' = IO space
      pci-space-io to du-ss du-getc drop
      du-peekc h# 74 = if pci-flag-aliased to du-t du-getc drop then
      du-parse-hex to du-dev
      du-skip-comma if du-parse-hex to du-fn then
      du-skip-comma if du-parse-hex to du-reg then
      du-skip-comma if du-parse-hex to du-lo then
    endof
    h# 6d of                           \ 'm' = 32-bit memory space
      pci-space-mem32 to du-ss du-getc drop
      du-peekc h# 74 = if pci-flag-aliased to du-t du-getc drop then
      du-peekc h# 70 = if pci-flag-pref    to du-p du-getc drop then
      du-parse-hex to du-dev
      du-skip-comma if du-parse-hex to du-fn then
      du-skip-comma if du-parse-hex to du-reg then
      du-skip-comma if du-parse-hex to du-lo then
    endof
    h# 78 of                           \ 'x' = 64-bit memory space
      pci-space-mem64 to du-ss du-getc drop
      du-peekc h# 70 = if pci-flag-pref to du-p du-getc drop then
      du-parse-hex to du-dev
      du-skip-comma if du-parse-hex to du-fn then
      du-skip-comma if du-parse-hex to du-reg then
      du-skip-comma if du-parse-hex64 to du-mid to du-lo then
    endof
    \ Configuration space: "DD" or "DD,F"
    pci-space-cfg to du-ss
    du-parse-hex to du-dev
    du-skip-comma if du-parse-hex to du-fn then
  endcase

  " bus-range" inst-prop-int? 0= if 0 then
  d# 16 lshift
  du-n or du-p or du-t or
  du-ss d# 24 lshift or
  du-dev h# 1f and d# 11 lshift or
  du-fn  h# 07 and d# 08 lshift or
  du-reg h# ff and or
  du-lo du-mid rot
;

0 value eu-pos

: eu-emit-c ( ch -- )
  pci-unit-buf eu-pos + c!
  eu-pos 1+ to eu-pos
;

: eu-emit-hex ( u -- )
  base @ >r hex
  <# u#s u#>
  dup >r pci-unit-buf eu-pos + swap move
  eu-pos r> + to eu-pos
  r> base !
;

: eu-emit-hex8 ( u -- )
  base @ >r hex
  <# u# u# u# u# u# u# u# u# u#>
  dup >r pci-unit-buf eu-pos + swap move
  eu-pos r> + to eu-pos
  r> base !
;

: pci-encode-unit-str ( lo mid hi -- str len )
  0 to eu-pos
  dup pci-flag-nonreloc and if h# 6e eu-emit-c then
  dup d# 24 rshift 3 and               ( lo mid hi ss )
  case
    pci-space-cfg of
      dup d# 11 rshift h# 1f and eu-emit-hex
      8 rshift 7 and ?dup if
        h# 2c eu-emit-c eu-emit-hex
      then
      2drop
    endof
    pci-space-io of
      h# 69 eu-emit-c
      dup pci-flag-aliased and if h# 74 eu-emit-c then
      dup d# 11 rshift h# 1f and eu-emit-hex h# 2c eu-emit-c
      dup 8 rshift 7 and eu-emit-hex h# 2c eu-emit-c
      dup h# ff and eu-emit-hex h# 2c eu-emit-c
      pci-flag-aliased and if swap h# 3ff and else swap then
      eu-emit-hex
      drop
    endof
    pci-space-mem32 of
      h# 6d eu-emit-c
      dup pci-flag-aliased and if h# 74 eu-emit-c then
      dup pci-flag-pref and if h# 70 eu-emit-c then
      dup d# 11 rshift h# 1f and eu-emit-hex h# 2c eu-emit-c
      dup 8 rshift 7 and eu-emit-hex h# 2c eu-emit-c
      h# ff and eu-emit-hex h# 2c eu-emit-c
      drop eu-emit-hex
    endof
    pci-space-mem64 of
      h# 78 eu-emit-c
      dup pci-flag-pref and if h# 70 eu-emit-c then
      dup d# 11 rshift h# 1f and eu-emit-hex h# 2c eu-emit-c
      dup 8 rshift 7 and eu-emit-hex h# 2c eu-emit-c
      h# ff and eu-emit-hex h# 2c eu-emit-c
      ?dup if
        eu-emit-hex eu-emit-hex8
      else
        eu-emit-hex
      then
    endof
    drop 2drop
  endcase
  pci-unit-buf eu-pos
;

\ EBus (2-cell: bar,offset) and ISA (1-cell: addr) unit codecs
: ebus-decode-unit ( str len -- lo hi )
  over + to du-end to du-ptr
  0 to du-mid 0 to du-lo
  du-parse-hex to du-mid
  du-skip-comma if
    du-parse-hex to du-lo
  else
    du-mid to du-lo 0 to du-mid
  then
  du-lo du-mid
;

: ebus-encode-unit ( lo hi -- str len )
  0 to eu-pos
  eu-emit-hex
  h# 2c eu-emit-c
  eu-emit-hex
  pci-unit-buf eu-pos
;

: isa-decode-unit ( str len -- addr )
  over + to du-end to du-ptr
  du-parse-hex
;

: isa-encode-unit ( addr -- str len )
  0 to eu-pos
  eu-emit-hex
  pci-unit-buf eu-pos
;

defer probe-pci-vec

\ -------------------------------------------------------------------------
\ Public IEEE 1275 PCI Bus Binding Rev 2.1 methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  true
;

: close ( -- )
;

: config-b@ ( cfg-addr -- b )   cfg-b@ ;
: config-w@ ( cfg-addr -- w )   cfg-w@ ;
: config-l@ ( cfg-addr -- l )   cfg-l@ ;
: config-b! ( b cfg-addr -- )   cfg-b! ;
: config-w! ( w cfg-addr -- )   cfg-w! ;
: config-l! ( l cfg-addr -- )   cfg-l! ;

: decode-unit ( str len -- phys.lo phys.mid phys.hi )
  pci-decode-unit-str
;

: encode-unit ( phys.lo phys.mid phys.hi -- str len )
  pci-encode-unit-str
;

: map-in ( phys.lo phys.mid phys.hi size -- virt )
  pci-phys>virt
;

: pci-map-in ( phys.lo phys.mid phys.hi size -- virt )
  pci-phys>virt
;

: map-out ( virt size -- )
  2drop
;

: pci-map-out ( virt size -- )
  2drop
;

: probe-pci ( -- )
  probe-pci-vec
;

headerless

: install-dma-relays ( -- )
  external-xt ?dup if execute then
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  then
;

\ Helper words exported for FCode drivers (e.g., vga.fs, usb*.fs)
external

: pci-addr-encode ( addr.lo addr.mid addr.hi -- prop len )
  rot >r swap >r
  encode-int
  r> encode-int encode+
  r> encode-int encode+
;

: pci-len-encode ( len.lo len.hi -- prop len )
  encode-int
  rot encode-int encode+
;

0 value pb-reg
0 value pb-hi
0 value pb-mid
0 value pb-lo
0 value pb-sz

: pci-bar>pci-addr ( bar-reg -- addr.lo addr.mid addr.hi size -1 | 0 )
  to pb-reg
  " assigned-addresses" cur-phandle ?dup 0= if
    drop 0 exit
  then
  get-package-property 0= if
    begin dup d# 20 >= while
      decode-int to pb-hi
      decode-int to pb-mid
      decode-int to pb-lo
      decode-int drop
      decode-int to pb-sz
      pb-hi h# ff and pb-reg = if
        2drop
        pb-lo pb-mid pb-hi pb-sz true exit
      then
    repeat
    2drop
  then
  0
;

headerless

: publish-pci-helpers ( -- )
  is-user-word-xt ?dup if
    " pci-addr-encode"    ['] pci-addr-encode   3 pick execute
    " pci-len-encode"     ['] pci-len-encode    3 pick execute
    " pci-bar>pci-addr"   ['] pci-bar>pci-addr  3 pick execute
    " (pci-decode-unit)"  ['] decode-unit       3 pick execute
    " (pci-encode-unit)"  ['] encode-unit       3 pick execute
    " (ebus-decode-unit)" ['] ebus-decode-unit  3 pick execute
    " (ebus-encode-unit)" ['] ebus-encode-unit  3 pick execute
    " (isa-decode-unit)"  ['] isa-decode-unit   3 pick execute
    " (isa-encode-unit)"  ['] isa-encode-unit   3 pick execute
    " probe-pci"          ['] probe-pci         3 pick execute
    drop
  then
;

\ -------------------------------------------------------------------------
\ Property encoding helpers for PCI nodes
\ -------------------------------------------------------------------------

: encode-pci-phys ( flags space dev reg addr.lo -- prop len )
  >r >r >r                             ( flags space  R: lo reg dev )
  d# 24 lshift or
  r> h# ffffff and or
  r> h# ff and or                      ( phys.hi  R: lo )
  encode-int
  r@ hi32 encode-int encode+
  r> encode-int encode+
;

\ One cell, or two if the address is above 4 GiB
: encode-address ( addr -- prop len )
  pci-fixed-layout? 0= over hi32 0<> and if
    dup hi32 encode-int rot encode-int encode+
  else
    encode-int
  then
;

\ Map a BAR for a driver that expects a 32-bit address
: map-bar32 ( phys.lo phys.mid phys.hi size -- virt | 0 )
  pci-phys>virt
  pci-fixed-layout? 0= over hi32 0<> and if drop 0 then
;

: encode-pci-size64 ( sz -- prop len )
  dup hi32 encode-int
  rot encode-int encode+
;

: encode-host-cell ( u64-lo ncells -- prop len )
  case
    1 of encode-int endof
    2 of dup hi32 encode-int rot encode-int encode+ endof
    drop encode-int 0
  endcase
;

0 value prop-acc-addr
0 value prop-acc-len

: append-prop ( p2 l2 -- )
  prop-acc-len 0= if
    to prop-acc-len to prop-acc-addr
  else
    prop-acc-addr prop-acc-len 2swap encode+
    to prop-acc-len to prop-acc-addr
  then
;

: decode-bar-raw ( raw -- flags space mask )
  dup 1 and if
    drop 0 pci-space-io 1
  else
    dup 4 and if
      pci-space-mem64 pci-flag-nonreloc
    else
      pci-space-mem32 0
    then
    rot 8 and if pci-flag-pref or then
    swap h# 0f
  then
;

\ -------------------------------------------------------------------------
\ PCI resources
\ -------------------------------------------------------------------------
\
\ A resource is a BAR, an expansion ROM or a window of a bridge. pci-init
\ needs four passes, because the window of a bridge depends on everything
\ behind the bridge:
\
\   scan    number the buses, find the resources and their sizes
\   place   find an address for every resource
\   store   write the addresses into BARs and bridge windows
\   nodes   create the device nodes and start the drivers
\
\ If keep-pci-allocation? is set, the firmware that started us has done this
\ already. The scan reads its bus numbers and addresses, and nothing is
\ placed or stored. A BAR without an address, or with decoding turned off,
\ stays off: the firmware may have a reason for it.

\ Types
0 constant res-io
1 constant res-mem                     \ 32-bit window of a bridge
2 constant res-pref                    \ prefetchable memory

\ Flags
h# 01 constant res-64bit               \ can be above 4 GiB
h# 02 constant res-window
h# 04 constant res-rom
h# 08 constant res-assigned            \ res>base is valid
h# 10 constant res-placed              \ the place pass is done with it
h# 20 constant res-stored
h# 40 constant res-failed              \ no room

0 value res-table
0 value res-count
0 value res-max

: res>bus    ( res -- addr ) ;
: res>bdf    ( res -- addr )  1 cells + ;
: res>reg    ( res -- addr )  2 cells + ;
: res>type   ( res -- addr )  3 cells + ;
: res>flags  ( res -- addr )  4 cells + ;
: res>size   ( res -- addr )  5 cells + ;
: res>align  ( res -- addr )  6 cells + ;
: res>base   ( res -- addr )  7 cells + ;
: res>raw    ( res -- addr )  8 cells + ; \ BAR before we changed it
: res>attr   ( res -- addr )  9 cells + ; \ type bits of the BAR
: res>sec    ( res -- addr )  d# 10 cells + ; \ bus behind a window
: /res       ( -- n )         d# 11 cells ;

: res ( index -- res )  /res * res-table + ;

: res-flag? ( res flag -- flag? )  swap res>flags @ and 0<> ;
: res-set   ( res flag -- )        over res>flags @ or swap res>flags ! ;

: new-res ( -- res )
  res-count res-max = if
    res-max d# 64 + /res * alloc-mem   ( new )
    res-table over res-count /res * move
    res-table ?dup if res-max /res * free-mem then
    to res-table
    res-max d# 64 + to res-max
  then
  res-count res dup /res 0 fill
  res-count 1+ to res-count
;

: keep-allocation? ( -- flag )
  keep-alloc-xt ?dup if execute else false then
;

: umax ( u1 u2 -- u )  2dup u< if swap then drop ;
: align-to ( n align -- n' )  1- tuck + swap invert and ;

\ -------------------------------------------------------------------------
\ Pass 1: scan
\ -------------------------------------------------------------------------

\ Bits of a register that can change. Read-only registers have none.
: moving-l ( cfg-addr -- bits )
  dup cfg-l@ >r
  u32-mask over cfg-l!  dup cfg-l@     ( cfg-addr ones )
  0 2 pick cfg-l!       over cfg-l@    ( cfg-addr ones zeros )
  xor r> rot cfg-l!
;

: moving-w ( cfg-addr -- bits )
  dup cfg-w@ >r
  h# ffff over cfg-w!   dup cfg-w@
  0 2 pick cfg-w!       over cfg-w@
  xor r> rot cfg-w!
;

: decode-on ( bits bdf -- )
  pci-reg-command + dup cfg-w@ rot or swap cfg-w!
;

: decode-off ( bits bdf -- )
  pci-reg-command + dup cfg-w@ rot invert and swap cfg-w!
;

0 value ps-bus
0 value ps-bdf
0 value ps-cmd
0 value ps-raw
0 value ps-moving
0 value ps-attr
0 value ps-res

\ Does the firmware before us want this BAR or window to be used?
: ps-in-use? ( type -- flag )
  res-io = if pci-cmd-io else pci-cmd-mem then ps-cmd and 0<>
;

: ps-new-bar ( reg type flags -- )
  new-res to ps-res
  ps-res res>flags !
  ps-res res>type !
  ps-res res>reg !
  ps-bus ps-res res>bus !
  ps-bdf ps-res res>bdf !
  ps-raw ps-res res>raw !
  ps-attr ps-res res>attr !
  ps-moving dup negate and
  dup ps-res res>size ! ps-res res>align !
  keep-allocation? if
    ps-raw ps-moving and dup 0<> ps-res res>type @ ps-in-use? and if
      ps-res res>base !
      ps-res res-assigned res-set
    else
      drop
    then
  then
;

: scan-bar ( reg -- next-reg )
  ps-bdf over + cfg-l@ to ps-raw
  ps-bdf over + moving-l to ps-moving
  ps-raw ps-moving invert and h# 0f and to ps-attr
  ps-attr 1 and if
    1 to ps-attr
    ps-moving if dup res-io 0 ps-new-bar then
    4 + exit
  then
  ps-attr 6 and 4 <> if
    ps-moving if
      dup ps-attr 8 and if res-pref else res-mem then 0 ps-new-bar
    then
    4 + exit
  then
  \ 64-bit BAR
  ps-bdf over + 4 + cfg-l@
  cell64? 0= over 0<> and if
    drop ps-attr to ps-raw             \ we cannot reach this address
  else
    ps-raw swap mk64 to ps-raw
  then
  ps-bdf over + 4 + moving-l
  cell64? 0= ps-moving 0= and over 0<> and if
    \ 4 GiB or more, but only 32-bit addresses
    drop
    dup ps-attr 8 and if res-pref else res-mem then
    res-64bit ps-new-bar               \ size 0: will not find a place
  else
    ps-moving swap mk64 to ps-moving
    ps-moving if
      dup ps-attr 8 and if res-pref else res-mem then res-64bit ps-new-bar
    then
  then
  8 +
;

: scan-rom ( reg -- )
  ps-bdf over + cfg-l@ to ps-raw
  ps-bdf over + moving-l h# 7ff invert and to ps-moving
  0 to ps-attr
  ps-moving if
    res-mem res-rom ps-new-bar
  else
    drop
  then
;

: scan-bars ( num-bars rom-reg -- )
  >r
  ps-bdf pci-reg-command + cfg-w@ to ps-cmd
  pci-cmd-io pci-cmd-mem or ps-bdf decode-off
  4 * pci-reg-bar0 + pci-reg-bar0
  begin 2dup > while scan-bar repeat 2drop
  r> scan-rom
  ps-cmd ps-bdf pci-reg-command + cfg-w!
;

\ Bridge windows. Base and limit include the upper halves.
0 value pw-lo
0 value pw-hi

: window-get ( type -- )
  case
    res-io of
      ps-bdf pci-reg-io-base + cfg-b@ h# f0 and 8 lshift
      ps-bdf pci-reg-io-base-hi + cfg-w@ d# 16 lshift or to pw-lo
      ps-bdf pci-reg-io-limit + cfg-b@ h# f0 and 8 lshift h# fff or
      ps-bdf pci-reg-io-limit-hi + cfg-w@ d# 16 lshift or to pw-hi
    endof
    res-mem of
      ps-bdf pci-reg-mem-base + cfg-w@ h# fff0 and d# 16 lshift to pw-lo
      ps-bdf pci-reg-mem-limit + cfg-w@ h# fff0 and d# 16 lshift
      h# fffff or to pw-hi
    endof
    res-pref of
      ps-bdf pci-reg-pref-base + cfg-w@ h# fff0 and d# 16 lshift
      ps-bdf pci-reg-pref-base-hi + cfg-l@ mk64 to pw-lo
      ps-bdf pci-reg-pref-limit + cfg-w@ h# fff0 and d# 16 lshift
      h# fffff or ps-bdf pci-reg-pref-limit-hi + cfg-l@ mk64 to pw-hi
    endof
  endcase
;

: window-put ( bdf type lo hi -- )
  to pw-hi to pw-lo
  swap to ps-bdf
  case
    res-io of
      pw-lo 8 rshift h# f0 and ps-bdf pci-reg-io-base + cfg-b!
      pw-lo d# 16 rshift h# ffff and ps-bdf pci-reg-io-base-hi + cfg-w!
      pw-hi 8 rshift h# f0 and ps-bdf pci-reg-io-limit + cfg-b!
      pw-hi d# 16 rshift h# ffff and ps-bdf pci-reg-io-limit-hi + cfg-w!
    endof
    res-mem of
      pw-lo d# 16 rshift h# fff0 and ps-bdf pci-reg-mem-base + cfg-w!
      pw-hi d# 16 rshift h# fff0 and ps-bdf pci-reg-mem-limit + cfg-w!
    endof
    res-pref of
      pw-lo d# 16 rshift h# fff0 and ps-bdf pci-reg-pref-base + cfg-w!
      pw-lo hi32 ps-bdf pci-reg-pref-base-hi + cfg-l!
      pw-hi d# 16 rshift h# fff0 and ps-bdf pci-reg-pref-limit + cfg-w!
      pw-hi hi32 ps-bdf pci-reg-pref-limit-hi + cfg-l!
    endof
  endcase
;

: scan-window ( reg type granularity secondary -- )
  new-res to ps-res
  ps-res res>sec !
  ps-res res>align !
  dup ps-res res>type !
  swap ps-res res>reg !                ( type )
  ps-bus ps-res res>bus !
  ps-bdf ps-res res>bdf !
  ps-res res-window res-set
  dup res-pref = cell64? and if
    ps-bdf pci-reg-pref-base + cfg-w@ h# 0f and 1 = if
      ps-res res-64bit res-set
    then
  then
  keep-allocation? if
    dup window-get
    ps-in-use? pw-lo 0<> and pw-lo pw-hi u<= and if
      pw-lo ps-res res>base !
      pw-hi pw-lo - 1+ ps-res res>size !
      ps-res res-assigned res-set
    then
  else
    drop
  then
;

: scan-windows ( secondary -- )
  ps-bdf pci-reg-io-base + moving-w if
    pci-reg-io-base res-io h# 1000 3 pick scan-window
  then
  pci-reg-mem-base res-mem h# 100000 3 pick scan-window
  \ With a fixed layout, all memory goes to the other window
  pci-fixed-layout? 0= if
    ps-bdf pci-reg-pref-base + moving-w if
      pci-reg-pref-base res-pref h# 100000 3 pick scan-window
    then
  then
  drop
;

defer scan-bus-vec

: scan-bridge ( -- )
  ps-bdf >r ps-bus >r
  keep-allocation? if
    ps-bdf pci-reg-secondary-bus + cfg-b@
    dup ps-bus > if
      ps-bdf pci-reg-subordinate-bus + cfg-b@ pci-bus-cursor max
      to pci-bus-cursor
      dup scan-windows
      dup scan-bus-vec
    then
    drop
  else
    pci-bus-cursor 1+ dup to pci-bus-cursor
    ps-bus ps-bdf pci-reg-primary-bus + cfg-b!
    dup    ps-bdf pci-reg-secondary-bus + cfg-b!
    h# ff  ps-bdf pci-reg-subordinate-bus + cfg-b!
    dup scan-windows
    scan-bus-vec
  then
  r> to ps-bus r> to ps-bdf
  keep-allocation? 0= if
    pci-bus-cursor ps-bdf pci-reg-subordinate-bus + cfg-b!
  then
;

: make-bdf ( bus dev fn -- cfg-bdf )
  8 lshift swap d# 11 lshift or swap d# 16 lshift or
;

-1 value mac-io-bdf

: ps-mac-io? ( -- flag )
  ps-bdf pci-reg-vendor-id + cfg-w@ h# 106b =
  ps-bdf pci-reg-class-device + cfg-w@ h# ff00 = and
;

: scan-function ( bus dev fn -- multi? )
  2 pick to ps-bus
  make-bdf to ps-bdf
  ps-bdf pci-reg-vendor-id + cfg-w@
  dup h# ffff = swap 0= or if false exit then
  ps-bdf pci-reg-header-type + cfg-b@          ( header-type )
  dup h# 7f and 1 = if
    2 pci-reg-bridge-rom scan-bars
    ps-bdf pci-reg-class-device + cfg-w@
    pci-cls-bridge 8 lshift pci-sub-pci or = if scan-bridge then
  else
    ps-mac-io? if ps-bdf to mac-io-bdf then
    6 pci-reg-rom-addr scan-bars
  then
  h# 80 and 0<>
;

: scan-slot ( bus dev -- )
  2dup 0 scan-function if
    8 1 do 2dup i scan-function drop loop
  then
  2drop
;

: scan-bus ( bus -- )
  d# 32 0 do dup i scan-slot loop drop
;
' scan-bus to scan-bus-vec

: scan-sabre-bus ( -- )
  \ The host bridge, then pciA (1.1) and pciB (1.0)
  0 0 0 scan-function drop
  0 1 1 scan-function drop
  0 1 0 scan-function drop
  d# 32 2 do 0 i 0 scan-function drop loop
;

\ -------------------------------------------------------------------------
\ Free address ranges
\ -------------------------------------------------------------------------

\ A list has a count and pairs of first and last address. A pair with
\ first > last is empty.
d# 48 constant max-ranges
: /ranges ( -- n )  max-ranges 2* 1+ cells ;
create io-ranges    max-ranges 2* 1+ cells allot
create mem-ranges   max-ranges 2* 1+ cells allot
create mem64-ranges max-ranges 2* 1+ cells allot
io-ranges    /ranges 0 fill
mem-ranges   /ranges 0 fill
mem64-ranges /ranges 0 fill

: range ( index list -- addr )  cell+ swap 2* cells + ;
: range@ ( index list -- first last )  range dup @ swap cell+ @ ;
: range! ( first last index list -- )  range tuck cell+ ! ! ;

: add-range ( first last list -- )
  2 pick 2 pick u> if 3drop exit then
  dup @ max-ranges = if 3drop exit then
  dup @ over >r swap range! 1 r> +!
;

0 value rr-first
0 value rr-last
0 value rr-list

: remove-range ( first last list -- )
  to rr-list to rr-last to rr-first
  rr-list @ 0 ?do
    i rr-list range@                   ( first last )
    2dup u> 0=
    2 pick rr-last u> 0= and
    over rr-first u< 0= and if
      \ They overlap. Keep what is in front and what is behind.
      over rr-first u< if
        over rr-first 1- i rr-list range!
        rr-last over u< if rr-last 1+ over rr-list add-range then
      else
        rr-last over u< if
          rr-last 1+ over i rr-list range!
        else
          1 0 i rr-list range!
        then
      then
    then
    2drop
  loop
;

0 value fr-size
0 value fr-align
0 value fr-best
0 value fr-from
0 value fr-found?

\ Take the lowest free address
: take-range ( size align list -- base true | false )
  to rr-list to fr-align to fr-size
  false to fr-found?
  rr-list @ 0 ?do
    i rr-list range@ 2dup u> if
      2drop
    else
      over fr-align align-to           ( first last base )
      \ Watch for addresses that wrap around
      dup 3 pick u< 0=                 ( first last base ok? )
      over fr-size 1- + 2 pick u< 0= and
      over fr-size 1- + 3 pick u> 0= and
      fr-found? if over fr-best u< and then if
        to fr-best over to fr-from true to fr-found?
      else
        drop
      then
      2drop
    then
  loop
  fr-found? if
    \ A fixed layout does not go back to fill gaps
    pci-fixed-layout? if fr-from else fr-best then
    fr-best fr-size 1- + rr-list remove-range
    fr-best true
  else
    false
  then
;

\ -------------------------------------------------------------------------
\ Pass 2: place
\ -------------------------------------------------------------------------

\ Give each BAR a page of its own, for all page sizes up to 64 KiB
: res-place-size ( res -- size )
  dup res>size @ swap
  dup res-window res-flag? if drop exit then
  res>type @ res-io = if h# 80 else h# 10000 then umax
;
: res-place-align ( res -- align )
  dup res>align @
  swap dup res-window res-flag? if drop else res-place-size umax then
;

0 value pf-bus
0 value pf-64?
0 value pf-found?

: find-pref-window ( bus -- )
  to pf-bus
  false to pf-found?
  res-count 0 ?do
    i res dup res-window res-flag?
    over res>type @ res-pref = and
    over res>sec @ pf-bus = and if
      res-64bit res-flag? to pf-64?
      true to pf-found? leave
    else
      drop
    then
  loop
;

\ The window that a resource needs. Only 64-bit BARs go to a 64-bit
\ prefetchable window, because it can be above 4 GiB. Without a matching
\ window, prefetchable memory can be behind the other one.
: res-window-type ( res -- type )
  dup res>type @ dup res-pref <> if nip exit then
  drop dup res>bus @ find-pref-window
  pf-found? if
    pf-64? 0= swap res-64bit res-flag? or if res-pref else res-mem then
  else
    drop res-mem
  then
;

\ MorphOS does not look up the address of mac-io in the device tree. It
\ expects the chip where Apple has it, at the start of the memory space.
\ Then place what needs the low addresses, then what is hardest to place.
: res-better? ( res1 res2 -- flag )
  over res>bdf @ mac-io-bdf = over res>bdf @ mac-io-bdf = <> if
    drop res>bdf @ mac-io-bdf = exit
  then
  over res-64bit res-flag? over res-64bit res-flag? <> if
    nip res-64bit res-flag? exit
  then
  2dup res-place-align swap res-place-align swap 2dup <> if
    2swap 2drop u> exit
  then
  2drop
  res-place-size swap res-place-size u<
;

0 value nx-bus
0 value nx-type
0 value nx-best

: next-res ( bus type -- res | 0 )
  to nx-type to nx-bus
  0 to nx-best
  res-count 0 ?do
    i res
    dup res>bus @ nx-bus =
    over res-placed res-flag? 0= and if
      dup res-window-type nx-type = if
        nx-best 0= if
          dup to nx-best
          pci-fixed-layout? if drop leave then
        else
          dup nx-best res-better? if dup to nx-best then
        then
      then
    then
    drop
  loop
  nx-best
;

: res-fail ( res -- )
  dup res-failed res-placed or res-set
  dup res-rom res-flag? if drop exit then
  cr ." PCI: no room for " dup res-window res-flag? if ." window " else ." BAR " then
  dup res>reg @ u. ." of "
  res>bdf @ dup d# 16 rshift h# ff and u.
  dup d# 11 rshift h# 1f and u. 8 rshift 7 and u. cr
;

\ A window with nothing behind it needs no place. A BAR of size 0 is too
\ large for our cells.
: res-empty? ( res -- flag )
  dup res>size @ if drop false exit then
  dup res-window res-flag? if res-placed res-set else res-fail then
  true
;

defer size-window-vec

\ Place everything behind a bridge at offsets from the start of the window
: size-window ( window -- )
  res-count 0 ?do
    i res
    dup res-window res-flag?
    over res>bus @ 3 pick res>sec @ = and if
      dup res-window-type 2 pick res>type @ = if
        dup size-window-vec
      then
    then
    drop
  loop
  0                                    ( window offset )
  begin
    over res>sec @ 2 pick res>type @ next-res ?dup
  while                                ( window offset res )
    dup res-empty? if
      drop
    else
      2dup res-place-align align-to    ( window offset res base )
      over res-place-size over +       ( window offset res base end )
      dup 4 pick u<
      5 pick res-64bit res-flag? 0= 2 pick h# 80000000 u32 u> and or if
        2drop res-fail
      else
        >r over res>base !
        dup res-placed res-set
        nip res-place-align over res>align @ umax over res>align !
        r>
      then
    then
  repeat                               ( window offset )
  over res>type @ res-io = if h# 1000 else h# 100000 then align-to
  swap res>size !
;
' size-window to size-window-vec

: res-put ( base res -- )
  tuck res>base ! res-assigned res-placed or res-set
;

: place-root ( type -- )
  begin 0 over next-res ?dup while     ( type res )
    dup res-empty? if
      drop
    else
      dup res-place-size over res-place-align
      3 pick res-io = if io-ranges else mem-ranges then take-range if
        over res-put drop
      else
        dup res-64bit res-flag? if
          dup res-place-size over res-place-align mem64-ranges take-range if
            over res-put drop
          else
            res-fail
          then
        else
          res-fail
        then
      then
    then
  repeat
  drop
;

\ Offsets become addresses. A window is always in front of the resources
\ behind it in the table.
: place-behind ( window -- )
  res-count 0 ?do
    i res
    dup res>bus @ 2 pick res>sec @ =
    over res-failed res-flag? 0= and
    over res-placed res-flag? and
    over res-assigned res-flag? 0= and if
      dup res-window res-flag? over res>size @ 0= and 0= if
        dup res-window-type 2 pick res>type @ = if
          over res-assigned res-flag? if
            over res>base @ over res>base @ + over res-put
          else
            dup res-failed res-set
          then
        then
      then
    then
    drop
  loop
  drop
;

\ The sun4u host bridge has fixed addresses for each of the Simba buses
: place-simba-a ( -- )
  res-count 0 ?do
    i res
    dup res-window res-flag? over res>bdf @ h# 0900 = and if
      dup res>size @ if
        dup res>type @ res-io = if 0 else h# 20000000 then over res-put
      else
        dup res-placed res-set
      then
    then
    drop
  loop
;

: place-resources ( -- )
  res-count 0 ?do
    i res dup res-window res-flag? over res>bus @ 0= and
    over res-placed res-flag? 0= and if
      size-window
    else
      drop
    then
  loop
  pci-plat plat-sabre = if place-simba-a then
  res-io place-root
  res-mem place-root
  res-count 0 ?do
    i res dup res-window res-flag? over res-stored res-flag? 0= and if
      place-behind
    else
      drop
    then
  loop
;

\ -------------------------------------------------------------------------
\ Pass 3: store
\ -------------------------------------------------------------------------

: store-bar ( res -- )
  dup res-assigned res-flag? if
    dup res>base @ over res>attr @ or
  else
    0
  then                                 ( res value )
  over dup res>bdf @ swap res>reg @ + >r
  dup u32 r@ cfg-l!
  swap res>attr @ 7 and 4 = if hi32 r@ 4 + cfg-l! else drop then
  r> drop
;

: store-window ( res -- )
  dup res>bdf @ over res>type @ rot
  dup res-assigned res-flag? if
    dup res>base @ swap res>size @ over + 1-
  else
    drop h# fffff000 u32 0             \ closed: the base is above the limit
  then
  window-put
;

: store-resources ( -- )
  res-count 0 ?do
    i res dup res-stored res-flag? 0= if
      pci-cmd-io pci-cmd-mem or over res>bdf @ decode-off
    then
    drop
  loop
  res-count 0 ?do
    i res dup res-stored res-flag? 0= if
      dup res-window res-flag? if dup store-window else dup store-bar then
    then
    drop
  loop
  res-count 0 ?do
    i res dup res-stored res-flag? 0= if
      dup res-assigned res-flag? if
        dup res>type @ res-io = if pci-cmd-io else pci-cmd-mem then
        over res>bdf @ decode-on
      then
      dup res-stored res-set
    then
    drop
  loop
  \ A BAR without an address must not decode address 0
  res-count 0 ?do
    i res dup res-failed res-flag?
    over res-window res-rom or res-flag? 0= and if
      dup res>type @ res-io = if pci-cmd-io else pci-cmd-mem then
      over res>bdf @ decode-off
    then
    drop
  loop
;

: allocate-resources ( -- )
  keep-allocation? 0= if place-resources store-resources then
;

\ -------------------------------------------------------------------------
\ Resources of the device that gets its node
\ -------------------------------------------------------------------------

0 value dev-off?                       \ it has BARs, but cannot use them
0 value gb-bdf
0 value gb-used

: get-bars ( cfg-bdf -- )
  to gb-bdf
  dev-assigned d# 7 cells 0 fill
  dev-sizes    d# 7 cells 0 fill
  dev-regions  d# 7 cells 0 fill
  false to dev-off?
  false to gb-used
  res-count 0 ?do
    i res dup res>bdf @ gb-bdf = over res-window res-flag? 0= and if
      dup res-rom res-flag? if
        6
      else
        dup res>reg @ pci-reg-bar0 - 2 rshift
        over res-assigned res-flag? if true to gb-used then
        over res-failed res-flag? if true to dev-off? then
      then cells                       ( res offset )
      over res>raw @   over dev-regions + !
      over res>size @  over dev-sizes + !
      over res-assigned res-flag? if
        over res>base @ 2 pick res>attr @ or over dev-assigned + !
      then
      drop
    then
    drop
  loop
  \ All its BARs may be off on purpose
  dev-sizes @ dev-sizes cell+ @ or dev-sizes 2 cells + @ or
  dev-sizes 3 cells + @ or dev-sizes 4 cells + @ or dev-sizes 5 cells + @ or
  0<> gb-used 0= and if true to dev-off? then
;

: assigned-size ( bar# -- size | 0 )
  dup cells dev-assigned + @ if cells dev-sizes + @ else drop 0 then
;

\ -------------------------------------------------------------------------
\ Compact PCI device metadata & class bindings
\ -------------------------------------------------------------------------

0 value cur-vid
0 value cur-did
0 value cur-cls
0 value cur-sub
0 value cur-if
0 value cur-irq-pin
0 value cur-irq-line

: apply-compact-device-props ( -- )
  cur-vid h# 106b = if
    cur-did case
      h# 004b of
        " pci" device-name " pci" device-type
        " AAPL,UniNorth" model
        " u3-agp" encode-string " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 001e of
        " pci" device-name " pci" device-type
        " AAPL,UniNorth" model
        " uni-north" encode-string " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 001f of
        " pci" device-name " pci" device-type
        " AAPL,UniNorth" model
        " uni-north" encode-string " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 0020 of
        " pci" device-name " pci" device-type
        " AAPL,UniNorth" model
        " uni-north" encode-string " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 0021 of
        " ethernet" device-name " network" device-type
        " gmac" encode-string " compatible" property
        exit
      endof
      h# 0010 of
        " mac-io" device-name " mac-io" device-type
        " AAPL,343S1201" model
        " heathrow" encode-string " compatible" property
        1 encode-int " #address-cells" property
        1 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 0017 of
        " mac-io" device-name " mac-io" device-type
        " AAPL,343S1211" model
        " paddington" encode-string " heathrow" encode-string encode+
        " compatible" property
        1 encode-int " #address-cells" property
        1 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 0022 of
        " mac-io" device-name " mac-io" device-type
        " AAPL,Keylargo" model
        " Keylargo" encode-string " compatible" property
        1 encode-int " #address-cells" property
        1 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 003f of
        " usb" device-name " usb" device-type
        " pci106b,3f" encode-string " pciclass,0c0310" encode-string encode+
        " compatible" property
        1 encode-int " #address-cells" property
        exit
      endof
    endcase
  then

  cur-vid h# 1057 = if
    cur-did case
      h# 0002 of
        " pci" device-name " pci" device-type " MOT,MPC106" model
        " grackle" encode-string " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 4801 of
        " pci" device-name " pci" device-type
        " PREP Host PCI Bridge - Motorola Raven" model
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
    endcase
  then

  cur-vid h# 108e = if
    cur-did case
      h# a000 of
        " pci" device-name " pci" device-type " SUNW,sabre" model
        " pci108e,a000" encode-string " pciclass,0" encode-string encode+
        " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 5000 of
        " pci" device-name " pci" device-type " SUNW,simba" model
        " pci108e,5000" encode-string " pciclass,060400" encode-string encode+
        " compatible" property
        3 encode-int " #address-cells" property
        2 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 1000 of
        " ebus" device-name " ebus" device-type " ebus" model
        " pci108e,1000" encode-string " pciclass,068000" encode-string encode+
        " compatible" property
        2 encode-int " #address-cells" property
        1 encode-int " #size-cells" property
        1 encode-int " #interrupt-cells" property
        exit
      endof
      h# 1001 of
        " network" device-name " network" device-type
        " SUNW,hme" encode-string " compatible" property
        h# 21 encode-int " hm-rev" property
        exit
      endof
    endcase
  then

  cur-vid h# 1234 = cur-did h# 1111 = and if
    " QEMU,VGA" device-name " display" device-type " QEMU VGA" model
    " VGA" encode-string " compatible" property
    exit
  then

  cur-vid h# 1002 = cur-did h# 5046 = and if
    " ATY" device-name " display" device-type " ATY Rage128" model
    " VGA" encode-string " compatible" property
    exit
  then

  cur-vid h# 1014 = if
    cur-did h# 0002 = if
      " MPIC" device-name " open-pic" device-type
      " chrp,open-pic" encode-string " compatible" property
      2 encode-int " #interrupt-cells" property
      exit
    then
    cur-did h# ffff = if
      " MPIC2" device-name " open-pic" device-type
      " chrp,open-pic" encode-string " compatible" property
      2 encode-int " #interrupt-cells" property
      exit
    then
  then

  cur-vid h# 1af4 = if
    cur-did h# 1001 = cur-did h# 1042 = or if
      cur-did h# 1001 = if " pci1af4,1001" else " pci1af4,1042" then
      2dup device-name " block" device-type
      encode-string " pciclass,01018f" encode-string encode+ " compatible" property
      exit
    then
    cur-did h# 1000 = cur-did h# 1041 = or if
      " virtio-net" device-name " network" device-type
      " pci1af4,1000" encode-string " pciclass,020000" encode-string encode+
      " compatible" property
      exit
    then
    cur-did h# 1004 = cur-did h# 1048 = or if
      " virtio-scsi" device-name " scsi" device-type
      " pci1af4,1004" encode-string " pciclass,010000" encode-string encode+
      " compatible" property
      exit
    then
    cur-did h# 1005 = cur-did h# 1044 = or if
      " virtio-rng" device-name " rng" device-type
      " pci1af4,1005" encode-string " compatible" property
      exit
    then
    cur-did h# 1050 = if
      " virtio-gpu" device-name " display" device-type
      " pci1af4,1050" encode-string " pciclass,038000" encode-string encode+
      " compatible" property
      exit
    then
    cur-did h# 1052 = if
      " virtio-input" device-name
      " pci1af4,1052" encode-string " compatible" property
      exit
    then
  then

  cur-vid h# 1000 = if
    cur-did 1 = cur-did 3 = or cur-did h# 0f = or if
      " lsi53c810" device-name " scsi" device-type
      " pci1000,1" encode-string " compatible" property
      exit
    then
  then

  cur-vid h# 1095 = cur-did h# 0646 = and if
    " ide" device-name " ide" device-type
    " pci1095,646" encode-string " pciclass,01018f" encode-string encode+
    " compatible" property
    exit
  then

  cur-vid h# 10ec = if
    cur-did h# 8139 = if
      " rtl8139" device-name " network" device-type " RTL8139 PCI" model
      " pci10ec,8139" encode-string " compatible" property
      exit
    then
    cur-did h# 8029 = if
      " NE2000" device-name " network" device-type " NE2000 PCI" model
      exit
    then
  then

  cur-vid h# 1022 = cur-did h# 2000 = and if
    " pcnet" device-name " network" device-type
    " pci1022,2000" encode-string " compatible" property
    exit
  then

  cur-vid h# 8086 = if
    cur-did h# 0484 = if
      " isa" device-name " isa" device-type " isa" model
      " pci8086,484" encode-string " compatible" property
      1 encode-int " #address-cells" property
      1 encode-int " #size-cells" property
      1 encode-int " #interrupt-cells" property
      exit
    then
    cur-did h# 100e = if
      " e1000" device-name " network" device-type
      " pci1086,100e" encode-string " compatible" property
      exit
    then
  then

  cur-vid h# 1011 = cur-did h# 0026 = and if
    " pci-bridge" device-name " pci" device-type " DEV,21154" model
    " DEV,21154" encode-string " pci-bridge" encode-string encode+
    " compatible" property
    3 encode-int " #address-cells" property
    2 encode-int " #size-cells" property
    1 encode-int " #interrupt-cells" property
    exit
  then
;

0 value fn-buf
0 value fn-pos

: format-pci-vid-did ( -- str len )
  d# 24 alloc-mem to fn-buf
  " pci" fn-buf swap move
  3 to fn-pos
  base @ >r hex
  cur-vid <# u#s u#>
  dup >r fn-buf fn-pos + swap move
  fn-pos r> + to fn-pos
  h# 2c fn-buf fn-pos + c!
  fn-pos 1+ to fn-pos
  cur-did <# u#s u#>
  dup >r fn-buf fn-pos + swap move
  fn-pos r> + to fn-pos
  r> base !
  fn-buf fn-pos
;

create pci-compat-buf d# 64 allot
0 value pc-pos

: pc-reset ( -- )
  0 to pc-pos
;

: pc-c! ( ch -- )
  pc-pos d# 63 < if
    pci-compat-buf pc-pos + c!
    pc-pos 1+ to pc-pos
  else
    drop
  then
;

: pc-str ( str len -- )
  bounds ?do i c@ pc-c! loop
;

: pc-hex ( u -- )
  base @ >r hex
  <# u#s u#> pc-str
  r> base !
;

: pc-hex2 ( u -- )
  base @ >r hex
  h# ff and <# u# u# u#> pc-str
  r> base !
;

: pc-append-compat ( -- )
  pci-compat-buf pc-pos encode-string append-prop
;

0 value sc-bdf
0 value sc-htype

0 value fbc-rev
0 value fbc-svid
0 value fbc-sdid

: build-fallback-pci-compat ( -- )
  sc-bdf pci-reg-revision-id + cfg-b@ to fbc-rev
  sc-htype h# 7f and 0= if
    sc-bdf pci-reg-subsys-vid + cfg-w@ to fbc-svid
    sc-bdf pci-reg-subsys-id  + cfg-w@ to fbc-sdid
  else
    0 to fbc-svid
    0 to fbc-sdid
  then
  0 to prop-acc-len

  fbc-svid 0<> if
    pc-reset " pci" pc-str cur-vid pc-hex h# 2c pc-c! cur-did pc-hex
    h# 2e pc-c! fbc-svid pc-hex h# 2e pc-c! fbc-sdid pc-hex
    h# 2e pc-c! fbc-rev pc-hex pc-append-compat

    pc-reset " pci" pc-str cur-vid pc-hex h# 2c pc-c! cur-did pc-hex
    h# 2e pc-c! fbc-svid pc-hex h# 2e pc-c! fbc-sdid pc-hex
    pc-append-compat

    pc-reset " pci" pc-str fbc-svid pc-hex h# 2c pc-c! fbc-sdid pc-hex
    pc-append-compat
  then

  pc-reset " pci" pc-str cur-vid pc-hex h# 2c pc-c! cur-did pc-hex
  h# 2e pc-c! fbc-rev pc-hex pc-append-compat

  pc-reset " pci" pc-str cur-vid pc-hex h# 2c pc-c! cur-did pc-hex
  pc-append-compat

  pc-reset " pciclass," pc-str cur-cls pc-hex2 cur-sub pc-hex2 cur-if pc-hex2
  pc-append-compat

  pc-reset " pciclass," pc-str cur-cls pc-hex2 cur-sub pc-hex2
  pc-append-compat

  prop-acc-addr prop-acc-len " compatible" property
;

: set-default-pci-identity ( -- )
  " name" has-prop? 0= if
    format-pci-vid-did 2dup device-name
    drop d# 24 free-mem
  then
  " compatible" has-prop? 0= if
    build-fallback-pci-compat
  then
  cur-cls pci-cls-network = if
    " network-type" has-prop? 0= if
      " ethernet" encode-string " network-type" property
      " network"  encode-string " removable" property
      " net"      encode-string " category" property
    then
  then
  " device_type" has-prop? 0= if
    cur-cls case
      pci-cls-storage of
        cur-sub 1 = if " ide" else " scsi" then device-type
      endof
      pci-cls-network of
        " network" device-type
      endof
      pci-cls-display of " display" device-type endof
      pci-cls-memory  of " memory-controller" device-type endof
      pci-cls-bridge  of
        cur-sub case
          pci-sub-isa of " isa" endof
          pci-sub-pci of " pci" endof
          pci-sub-host of " pci" endof
          " bridge" rot
        endcase
        device-type
        cur-sub pci-sub-pci = cur-sub pci-sub-host = or if
          3 encode-int " #address-cells" property
          2 encode-int " #size-cells" property
          1 encode-int " #interrupt-cells" property
        then
      endof
      pci-cls-serial of
        cur-sub 3 = if " usb" device-type then
        cur-sub 0 = if " ieee1394" device-type then
      endof
    endcase
  then
;

\ -------------------------------------------------------------------------
\ PCI property builders (reg, assigned-addresses, ranges, AAPL,address)
\ -------------------------------------------------------------------------

0 value sr-bdf
0 value sr-nbars
0 value bm-mask

: build-device-reg ( cfg-bdf num-bars -- )
  to sr-nbars to sr-bdf
  0 to prop-acc-len
  0 pci-space-cfg sr-bdf 0 0 encode-pci-phys
  0 encode-pci-size64 encode+
  append-prop

  sr-nbars 0 ?do
    dev-sizes i cells + @ ?dup if
      dev-regions i cells + @ decode-bar-raw       ( sz flags space mask )
      to bm-mask sr-bdf i 4 * pci-reg-bar0 +
      dev-regions i cells + @ bm-mask invert and
      encode-pci-phys
      rot encode-pci-size64 encode+
      append-prop
    then
  loop
  prop-acc-addr prop-acc-len " reg" property
;

: build-assigned-addresses ( cfg-bdf num-bars -- )
  to sr-nbars to sr-bdf
  0 to prop-acc-len
  sr-nbars 0 ?do
    i assigned-size ?dup if
      dev-assigned i cells + @ decode-bar-raw       ( sz flags space mask )
      to bm-mask sr-bdf i 4 * pci-reg-bar0 +
      dev-assigned i cells + @ bm-mask invert and
      encode-pci-phys
      rot encode-pci-size64 encode+
      append-prop
    then
  loop
  prop-acc-len if
    prop-acc-addr prop-acc-len " assigned-addresses" property
  then
;

\ Clean child-0 + parent-phys + size32 ranges builder (for mac-io)
: build-child-ranges ( cfg-bdf num-bars -- )
  to sr-nbars to sr-bdf
  0 to prop-acc-len
  sr-nbars 0 ?do
    i assigned-size ?dup if
      dev-assigned i cells + @ decode-bar-raw       ( sz flags space mask )
      to bm-mask sr-bdf i 4 * pci-reg-bar0 +
      dev-assigned i cells + @ bm-mask invert and
      encode-pci-phys                               ( sz p-addr p-len )
      0 encode-int 2swap encode+                    ( sz addr len )
      rot encode-int encode+
      append-prop
    then
  loop
  prop-acc-len if
    prop-acc-addr prop-acc-len " ranges" property
  then
;

\ EBus ranges builder: child(2 cells: bar,0) + parent(3 cells) + size(1 cell)
0 value er-ca
0 value er-cl

: build-ebus-ranges ( cfg-bdf num-bars -- )
  to sr-nbars to sr-bdf
  0 to prop-acc-len
  sr-nbars 0 ?do
    i assigned-size ?dup if
      dev-assigned i cells + @ decode-bar-raw       ( sz flags space mask )
      to bm-mask i 4 * pci-reg-bar0 +               ( sz flags space bar-off )
      dup encode-int 0 encode-int encode+           ( sz flags space bar-off c-a c-l )
      to er-cl to er-ca                             ( sz flags space bar-off )
      sr-bdf swap                                   ( sz flags space dev reg )
      dev-assigned i cells + @ bm-mask invert and   ( sz flags space dev reg addr.lo )
      encode-pci-phys                               ( sz p-a p-l )
      er-ca er-cl 2swap encode+                     ( sz a l )
      rot encode-int encode+
      append-prop
    then
  loop
  prop-acc-len if
    prop-acc-addr prop-acc-len " ranges" property
  then
;

: build-aapl-address ( num-bars -- )
  pci-plat plat-heathrow <> if drop exit then
  0 to prop-acc-len
  0 ?do
    i assigned-size if
      dev-assigned i cells + @ decode-bar-raw       ( flags space mask )
      rot drop
      dev-assigned i cells + @ swap invert and
      swap pci-space-io = if
        pci-io-base +
      else
        pci-host-mem-off +
      then
      encode-int append-prop
    then
  loop
  prop-acc-len if
    prop-acc-addr prop-acc-len " AAPL,address" property
  then
;

\ -------------------------------------------------------------------------
\ Multi-image 'PCIR' Option ROM FCode probing & QEMU VGA NDRV
\ -------------------------------------------------------------------------

0 value rom-virt
0 value rom-sz
0 value rom-img
0 value rom-end
0 value rom-pcir
0 value rom-ilen
0 value rom-claimed?

: pcir-sig? ( addr -- flag )
  dup rb@ h# 50 =
  over 1+ rb@ h# 43 = and
  over 2+ rb@ h# 49 = and
  swap 3 + rb@ h# 52 = and
;

: ndrv-sig? ( addr -- flag )
  dup rb@ h# 4e =
  over 1+ rb@ h# 44 = and
  over 2+ rb@ h# 52 = and
  swap 3 + rb@ h# 56 = and
;

: joy-sig? ( addr -- flag )
  dup rb@ h# 4a =
  over 1+ rb@ h# 6f = and
  over 2+ rb@ h# 79 = and
  swap 3 + rb@ h# 21 = and
;

: fcode-start-byte? ( b -- flag )
  dup h# f0 = over h# f1 = or over h# f2 = or over h# f3 = or
  swap h# fd = or
;

: probe-pci-option-rom ( cfg-bdf rom-off -- claimed? )
  false to rom-claimed?
  6 assigned-size dup 0= if
    drop 2drop false exit
  then
  to rom-sz

  \ Enable Expansion ROM BAR (bit 0) and map ROM space
  dev-assigned d# 6 cells + @ 1 or
  2 pick 2 pick + cfg-l!

  dev-assigned d# 6 cells + @ h# 7ff invert and
  0
  3 pick h# ffffff and pci-space-mem32 d# 24 lshift or
  3 pick or
  rom-sz pci-phys>virt to rom-virt

  rom-virt 0= if
    dev-assigned d# 6 cells + @ h# 7ff invert and
    rot rot + cfg-l!
    false exit
  then

  \ Check Apple NDRV / Joy! ROM payload on PowerPC
  pci-plat plat-mac99 = pci-plat plat-mac99-u3 = or pci-plat plat-heathrow = or if
    rom-sz 8 >= if
      rom-virt ndrv-sig? if
        rom-virt 8 + rom-virt 4 + le-rl@ rom-sz 8 - min
        encode-bytes " driver,AAPL,MacOS,PowerPC" property
      else
        rom-virt joy-sig? if
          rom-virt rom-sz encode-bytes " driver,AAPL,MacOS,PowerPC" property
        then
      then
    then
  then

  \ Walk multi-image PCI Expansion ROM ('PCIR') chain
  rom-virt to rom-img
  rom-virt rom-sz + to rom-end
  begin rom-img h# 1a + rom-end u<= while
    rom-img rb@ h# 55 <> rom-img 1+ rb@ h# aa <> or if
      rom-end to rom-img               \ stop scan
    else
      rom-img h# 18 + le-rw@ rom-img + to rom-pcir
      rom-pcir h# 18 + rom-end u> rom-pcir pcir-sig? 0= or if
        rom-end to rom-img
      else
        rom-pcir h# 10 + le-rw@ 9 lshift to rom-ilen
        rom-ilen 0= if
          rom-end to rom-img
        else
          rom-pcir h# 14 + rb@ 1 = if  \ codeType == 0x01 (Open Firmware FCode)
            rom-img 2+ le-rw@          ( fcode-off )
            dup 4 >= over rom-ilen < and if
              rom-img + dup rb@ fcode-start-byte? if
                1 byte-load
                true to rom-claimed?
              else
                drop
              then
            else
              drop
            then
          then
          rom-pcir h# 15 + rb@ h# 80 and if
            rom-end to rom-img
          else
            rom-img rom-ilen + to rom-img
          then
        then
      then
    then
  repeat

  \ Disable Expansion ROM BAR
  dev-assigned d# 6 cells + @ h# 7ff invert and
  rot rot + cfg-l!
  rom-claimed?
;

: maybe-attach-vga-ndrv ( -- )
  " driver,AAPL,MacOS,PowerPC" has-prop? if exit then
  " /options" find-package 0= if exit then
  " vga-ndrv?" rot get-package-property if exit then
  decode-string 2swap 2drop
  dup 4 <> if 2drop exit then
  drop " true" drop 4 comp 0<> if exit then
  fw-cfg-file-xt ?dup if
    " ndrv/qemu_vga.ndrv" rot execute if
      encode-bytes " driver,AAPL,MacOS,PowerPC" property
    then
  then
;

\ -------------------------------------------------------------------------
\ Device-specific configuration & built-in FCode module dispatch
\ -------------------------------------------------------------------------

0 value vt-cap-idx
0 value vt-vndr
0 value vt-cfg-type
0 value vt-bar
0 value vt-off
0 value vt-virt
0 value vt-found

0 value vt-mod-a
0 value vt-mod-l

: configure-virtio-pci ( cfg-bdf mod-a mod-l -- )
  to vt-mod-l to vt-mod-a
  dup pci-reg-status + cfg-w@ pci-sts-cap-list and 0= if drop exit then
  0 to vt-found
  dup pci-reg-cap-list + cfg-b@ to vt-cap-idx
  begin vt-cap-idx 0<> while
    dup vt-cap-idx + cfg-b@ to vt-vndr
    vt-vndr 9 = if                     \ PCI_CAP_ID_VNDR
      dup vt-cap-idx + 3 + cfg-b@ to vt-cfg-type
      dup vt-cap-idx + 4 + cfg-b@ to vt-bar
      dup vt-cap-idx + 8 + cfg-l@ to vt-off
      vt-bar 6 < if
        vt-bar 4 * pci-reg-bar0 + pci-bar>pci-addr if
          pci-phys>virt vt-off + to vt-virt
          vt-cfg-type case
            1 of
              vt-virt encode-address " common-cfg" property
              vt-found 1 or to vt-found
            endof
            2 of
              vt-virt encode-address " notify-base" property
              dup vt-cap-idx + d# 16 + cfg-l@ encode-int " notify-mult" property
              vt-found 2 or to vt-found
            endof
            4 of
              vt-virt encode-address " device-cfg" property
              vt-found 4 or to vt-found
            endof
          endcase
        then
      then
    then
    dup vt-cap-idx + 1+ cfg-b@ to vt-cap-idx
  repeat

  \ common-cfg (1) and notify-base (2) are required; device-cfg (4) is optional
  vt-found 3 and 3 = if
    dup pci-reg-command + cfg-w@ pci-cmd-mem or pci-cmd-bus-master or
    over pci-reg-command + cfg-w!
    vt-mod-a vt-mod-l run-fcode-module drop
  then
  drop
;

\ Serial ATA controller with the AHCI register interface in BAR 5
: configure-ahci ( cfg-bdf -- )
  dup pci-reg-command + cfg-w@ pci-cmd-mem or pci-cmd-bus-master or
  swap pci-reg-command + cfg-w!
  h# 24 pci-bar>pci-addr if
    map-bar32 ?dup if
      encode-int " address" property
      " ahci" run-fcode-module drop
    then
  then
;

0 value lsi-mmio
0 value lsi-ram

: configure-lsi ( cfg-bdf -- )
  dup pci-reg-command + cfg-w@ pci-cmd-bus-master or
  over pci-reg-command + cfg-w!
  drop
  0 to lsi-mmio
  0 to lsi-ram
  h# 14 pci-bar>pci-addr if
    drop h# 400 map-bar32 to lsi-mmio
  then
  h# 18 pci-bar>pci-addr if
    drop h# 400 map-bar32 to lsi-ram
  then
  lsi-mmio if
    lsi-mmio encode-int " address" property
    lsi-mmio encode-int " mmio" property
    lsi-ram ?dup if encode-int " ram" property then
    " lsi" run-fcode-module drop
  then
;

: set-active-pkg ( ph -- )
  active-pkg!-xt ?dup if execute else drop then
;

: ensure-ide-probe-bus ( -- )
  ide-probe-bus-xt if exit then
  " /packages" do-find-dev if
    cur-phandle >r
    set-active-pkg
    new-device
    " ide" run-fcode-module drop
    finish-device
    r> set-active-pkg
  then
  " (ide-probe-bus)" (find-xt) to ide-probe-bus-xt
;

: is-ppc-plat? ( -- flag )
  pci-plat plat-prep =
  pci-plat plat-mac99 = or
  pci-plat plat-mac99-u3 = or
  pci-plat plat-heathrow = or
;

: run-ide-probe-bus ( io0 ctl0 io1 ctl1 -- )
  ensure-ide-probe-bus
  ide-probe-bus-xt 0= if 2drop 2drop exit then
  is-ppc-plat? if
    " ata" " ata" 1 0
  else
    " ide" " ide" 0
    pci-plat plat-x86 = if 1 else 0 then
  then
  ide-probe-bus-xt execute
;

: configure-pci-ide ( cfg-bdf -- )
  drop
  dev-assigned @           h# 0f invert and
  dev-assigned 1 cells + @ h# 0f invert and 2+
  dev-assigned 2 cells + @ h# 0f invert and
  dev-assigned 3 cells + @ h# 0f invert and 2+
  run-ide-probe-bus
;

create gem-mac 6 allot

: configure-sungem ( -- )
  h# 10 pci-bar>pci-addr if
    drop h# 8000 map-bar32 ?dup if
      dup h# 6080 + le-rl@
      dup h# ff and       gem-mac 5 + c!
      8 rshift h# ff and  gem-mac 4 + c!
      dup h# 6084 + le-rl@
      dup h# ff and       gem-mac 3 + c!
      8 rshift h# ff and  gem-mac 2+  c!
      h# 6088 + le-rl@
      dup h# ff and       gem-mac 1+  c!
      8 rshift h# ff and  gem-mac     c!
      gem-mac 6 encode-bytes " local-mac-address" property
    then
  then
;

: install-ebus-methods ( -- )
  external-xt ?dup if execute then
  " : open true ; : close ; : decode-unit (ebus-decode-unit) ; : encode-unit (ebus-encode-unit) ;" do-eval
;

: install-isa-methods ( -- )
  external-xt ?dup if execute then
  " : open true ; : close ; : decode-unit (isa-decode-unit) ; : encode-unit (isa-encode-unit) ;" do-eval
;

0 value ebus-io-phys

: configure-ebus ( cfg-bdf -- )
  install-ebus-methods

  \ SPARC64 EBus interrupt-map, ranges, NVRAM, power, floppy, serial, kbd
  h# 14 encode-int h# 3f8 encode-int encode+ 1 encode-int encode+
  pci-host-ph encode-int encode+ h# 2b encode-int encode+
  h# 14 encode-int encode+ h# 60 encode-int encode+ 1 encode-int encode+
  pci-host-ph encode-int encode+ h# 29 encode-int encode+
  " interrupt-map" property

  h# 1ff encode-int h# ffffffff encode-int encode+ 3 encode-int encode+
  " interrupt-map-mask" property

  dup 6 build-ebus-ranges
  drop

  0 to ebus-io-phys
  6 0 do
    i assigned-size if
      dev-assigned i cells + @ decode-bar-raw
      rot drop swap pci-space-io = if
        dev-assigned i cells + @ swap invert and
        pci-io-base + to ebus-io-phys
        leave
      else
        drop
      then
    then
  loop

  \ eeprom (mk48t59)
  new-device
  " eeprom" device-name
  " mk48t59" model
  h# 14 encode-int h# 2000 encode-int encode+ h# 2000 encode-int encode+ " reg" property
  ebus-io-phys h# 2000 + h# 2000 map-ebus-region encode-int " address" property
  0 encode-int " mmio?" property
  h# 2000 encode-int " io-base" property
  " m48t59" run-fcode-module drop
  finish-device
  " /eeprom" set-cur-nvram-aliases

  \ power
  new-device
  " power" device-name
  h# 14 encode-int h# 7240 encode-int encode+ 4 encode-int encode+ " reg" property
  0 0 " button" property
  1 encode-int " interrupts" property
  ebus-io-phys h# 7240 + 4 map-ebus-region encode-int " address" property
  finish-device

  \ fdthree (floppy)
  " floppy" has-fcode-module? if
    new-device
    " fdthree" device-name " block" device-type
    0 encode-int 0 encode-int encode+ 0 encode-int encode+ " reg" property
    h# 3f0 encode-int " io-base" property
    0 encode-int " mmio?" property
    is-deblocker-xt ?dup if execute then
    " floppy" run-fcode-module drop
    finish-device
    " /fdthree" make-cur-child-path " floppy" set-alias
  then

  \ su (serial)
  new-device
  " su" device-name " serial" device-type
  h# 14 encode-int h# 3f8 encode-int encode+ 8 encode-int encode+ " reg" property
  1 encode-int " interrupts" property
  " pc-serial" run-fcode-module drop
  finish-device
  " /su" make-cur-child-path " ttya" set-alias

  \ 8042 / kb_ps2 (PS/2 keyboard)
  new-device
  " 8042" device-type " 8042" device-name
  do-is-open
  h# 14 encode-int h# 60 encode-int encode+ 8 encode-int encode+ " reg" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  1 encode-int " interrupts" property
  new-device
  " kb_ps2" device-name " keyboard" device-type
  0 encode-int " reg" property
  -1 encode-int " keyboard" property
  h# 60 encode-int " address" property
  " pc-kbd" run-fcode-module drop
  finish-device
  finish-device
  " /8042/kb_ps2" make-cur-child-path
  2dup " keyboard" set-alias
  open-dev-xt ?dup if
    execute " /chosen" do-find-dev if
      >r encode-int " keyboard" r> set-node-prop
    else
      drop
    then
  else
    2drop
  then
;

: configure-i82378-isa ( -- )
  install-isa-methods

  \ 8254 PIT timer
  new-device
  h# 40 encode-int " io-base" property
  0 encode-int " system-clock?" property
  " timer" run-fcode-module drop
  finish-device

  \ m48t59 NVRAM / RTC (indexed PIO 0x74..0x77)
  pci-plat plat-prep = if
    new-device
    " eeprom" device-name
    " mk48t59" model
    h# 74 encode-int 4 encode-int encode+ " reg" property
    h# 74 encode-int " io-base" property
    1 encode-int " indexed?" property
    0 encode-int " mmio?" property
    d# 1900 encode-int " year-base" property
    " m48t59" run-fcode-module drop
    finish-device
    " /eeprom" set-cur-nvram-aliases
  then

  \ NS16550 serial
  new-device
  " serial" device-name " serial" device-type
  h# 3f8 encode-int 8 encode-int encode+ " reg" property
  h# 3f8 encode-int " address" property
  " pc-serial" run-fcode-module drop
  finish-device
  " /serial" make-cur-child-path " ttya" set-alias

  \ 8042 / keyboard
  new-device
  " 8042" device-type " 8042" device-name
  do-is-open
  h# 60 encode-int 8 encode-int encode+ " reg" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  0 encode-int " interrupts" property
  new-device
  " keyboard" device-name " keyboard" device-type
  0 encode-int " reg" property
  -1 encode-int " keyboard" property
  h# 60 encode-int " address" property
  " pc-kbd" run-fcode-module drop
  finish-device
  finish-device
  " /8042/keyboard" make-cur-child-path
  2dup " keyboard" set-alias
  open-dev-xt ?dup if
    execute " /chosen" do-find-dev if
      >r encode-int " keyboard" r> set-node-prop
    else
      drop
    then
  else
    2drop
  then

  \ ISA IDE
  h# 1f0 h# 3f6 h# 170 h# 376 run-ide-probe-bus
;

0 value dp-bdf

: dispatch-pci-driver ( cfg-bdf rom-claimed? -- )
  swap to dp-bdf                       ( rom-claimed? )

  \ 1. MacIO controllers (Heathrow / Paddington / KeyLargo)
  cur-vid h# 106b =
  cur-did h# 0010 = cur-did h# 0017 = or cur-did h# 0022 = or and if
    drop dp-bdf 6 build-child-ranges
    " macio" run-fcode-module drop
    exit
  then

  \ 2. VGA display controller (only if Option ROM did not claim; skip VirtIO GPU/VGA)
  cur-cls pci-cls-display = cur-sub 0 = and cur-if 0 = and
  cur-vid h# 1af4 <> and if
    maybe-attach-vga-ndrv
    0= if
      dev-assigned @ dup 0<> swap hi32 0= and if
        " QEMU,VGA" run-fcode-module drop
      then
    then
    exit
  then
  drop

  \ 3. Apple UniNorth GMAC (sungem)
  cur-vid h# 106b = cur-did h# 0021 = and if
    configure-sungem exit
  then

  \ 4. VirtIO 1.0 PCI devices (blk, net, scsi, rng, gpu/vga, input)
  cur-vid h# 1af4 = if
    cur-did case
      h# 1001 of dp-bdf " virtio-blk"   configure-virtio-pci exit endof
      h# 1042 of dp-bdf " virtio-blk"   configure-virtio-pci exit endof
      h# 1000 of dp-bdf " virtio-net"   configure-virtio-pci exit endof
      h# 1041 of dp-bdf " virtio-net"   configure-virtio-pci exit endof
      h# 1004 of dp-bdf " virtio-scsi"  configure-virtio-pci exit endof
      h# 1048 of dp-bdf " virtio-scsi"  configure-virtio-pci exit endof
      h# 1005 of dp-bdf " virtio-rng"   configure-virtio-pci exit endof
      h# 1044 of dp-bdf " virtio-rng"   configure-virtio-pci exit endof
      h# 1050 of dp-bdf " virtio-gpu"   configure-virtio-pci exit endof
      h# 1052 of dp-bdf " virtio-input" configure-virtio-pci exit endof
    endcase
  then

  \ 5. LSI 53C810 / 53C895A SCSI
  cur-vid h# 1000 = cur-did 1 = cur-did 3 = or cur-did h# 0f = or and if
    dp-bdf configure-lsi exit
  then

  \ 6. PCI IDE
  cur-cls pci-cls-storage = cur-sub 1 = and if
    dp-bdf configure-pci-ide exit
  then

  cur-cls pci-cls-storage = cur-sub 6 = and cur-if 1 = and if
    dp-bdf configure-ahci exit
  then

  \ 7. USB host controllers (UHCI / OHCI / EHCI / xHCI)
  cur-cls pci-cls-serial = cur-sub 3 = and if
    cur-if case
      h# 00 of
        dp-bdf pci-reg-command + cfg-w@ pci-cmd-io or pci-cmd-bus-master or
        dp-bdf pci-reg-command + cfg-w!
        pci-reg-bar0 h# 10 + pci-bar>pci-addr if
          map-bar32 ?dup if
            dup h# 10000 u>= if
              encode-int " address" property
            else
              encode-int " io-base" property
            then
          then
        then
        " usbuhci" run-fcode-module drop
      endof
      h# 10 of
        dp-bdf pci-reg-command + cfg-w@ pci-cmd-mem or pci-cmd-bus-master or
        dp-bdf pci-reg-command + cfg-w!
        pci-reg-bar0 pci-bar>pci-addr if
          map-bar32 ?dup if
            encode-int " address" property
          then
        then
        " usbohci" run-fcode-module drop
      endof
      h# 20 of
        dp-bdf pci-reg-command + cfg-w@ pci-cmd-mem or pci-cmd-bus-master or
        dp-bdf pci-reg-command + cfg-w!
        pci-reg-bar0 pci-bar>pci-addr if
          map-bar32 ?dup if
            encode-int " address" property
          then
        then
        " usbehci" run-fcode-module drop
      endof
      h# 30 of
        dp-bdf pci-reg-command + cfg-w@ pci-cmd-mem or pci-cmd-bus-master or
        dp-bdf pci-reg-command + cfg-w!
        pci-reg-bar0 pci-bar>pci-addr if
          pci-phys>virt ?dup if
            encode-address " address" property
          then
        then
        " usbxhci" run-fcode-module drop
      endof
    endcase
    exit
  then

  \ 8. Sun EBus & Intel i82378 ISA bridge
  cur-vid h# 108e = cur-did h# 1000 = and if
    dp-bdf configure-ebus exit
  then
  cur-vid h# 8086 = cur-did h# 0484 = and if
    configure-i82378-isa exit
  then

  \ 9. Apple RTL8139 bus-master quirk
  cur-vid h# 10ec = cur-did h# 8139 = and if
    pci-plat plat-mac99 = pci-plat plat-mac99-u3 = or pci-plat plat-heathrow = or if
      dp-bdf pci-reg-command + cfg-w@ pci-cmd-bus-master or
      dp-bdf pci-reg-command + cfg-w!
    then
  then
;

\ -------------------------------------------------------------------------
\ PCI Bus & Bridge recursive scan + Interrupt-Map wiring
\ -------------------------------------------------------------------------

0 value sc-bus
0 value sc-dev
0 value sc-fn
0 value sc-multi
0 value sc-nbars
0 value sc-rom
0 value sc-host?
0 value sc-rom-ok

defer scan-pci-bus-vec

: set-bridge-alias ( -- )
  get-pkg-path-xt ?dup if
    cur-phandle swap execute " bridge" set-alias
  then
;

0 value sb-child
0 value sb-pin
0 value sb-bdf

: build-simba-b-interrupt-map ( simba-ph -- )
  0 to prop-acc-len
  child to sb-child
  begin sb-child 0<> while
    " interrupts" sb-child get-package-property 0= if
      decode-int to sb-pin 2drop
      sb-pin 0<> if
        " reg" sb-child get-package-property 0= if
          dup d# 12 >= if
            decode-int to sb-bdf
            2drop
            sb-bdf h# 03000000 and pci-space-cfg = if
              0 pci-space-cfg sb-bdf 0 0 encode-pci-phys
              sb-pin encode-int encode+
              pci-host-ph encode-int encode+
              0 encode-int encode+ 0 encode-int encode+ 0 encode-int encode+
              sb-bdf d# 11 rshift 2 lshift sb-pin + 1- h# 10 + h# 1f and
              encode-int encode+
              append-prop
            then
          else
            2drop
          then
        then
      then
    then
    sb-child peer to sb-child
  repeat

  prop-acc-len if
    prop-acc-addr prop-acc-len " interrupt-map" property
    h# 00fff800 encode-int 0 encode-int encode+ 0 encode-int encode+
    7 encode-int encode+ " interrupt-map-mask" property
  then
;

: configure-simba-bridge ( cfg-bdf -- )
  set-bridge-alias
  0 to prop-acc-len
  dup 8 rshift 7 and 1 = if
    \ pciA (fn 1): IO 0x1fe02000000-0x1fe027fffff, MEM 0x1ff20000000-0x1ff5fffffff
    h# 0f over h# de + cfg-b!
    h# 06 over h# df + cfg-b!
    0 pci-space-io 0 0 0 encode-pci-phys
    0 pci-space-io 0 0 0 encode-pci-phys encode+
    h# 00800000 encode-pci-size64 encode+ append-prop
    0 pci-space-mem32 0 0 h# 20000000 encode-pci-phys
    0 pci-space-mem32 0 0 h# 20000000 encode-pci-phys encode+
    h# 40000000 encode-pci-size64 encode+ append-prop
    prop-acc-addr prop-acc-len " ranges" property
    \ Interrupt map for onboard NIC (1:1.0 -> 0x21) & IDE (1:3.0 -> 0x20)
    0 pci-space-cfg h# 010800 0 0 encode-pci-phys
    1 encode-int encode+ pci-host-ph encode-int encode+
    0 encode-int encode+ 0 encode-int encode+ 0 encode-int encode+
    h# 21 encode-int encode+
    0 pci-space-cfg h# 011800 0 0 encode-pci-phys encode+
    1 encode-int encode+ pci-host-ph encode-int encode+
    0 encode-int encode+ 0 encode-int encode+ 0 encode-int encode+
    h# 20 encode-int encode+
    " interrupt-map" property
    h# 00fff800 encode-int 0 encode-int encode+ 0 encode-int encode+
    7 encode-int encode+ " interrupt-map-mask" property
  else
    \ pciB (fn 0): IO 0x1fe02800000-0x1fe02ffffff, MEM 0x1ff60000000-0x1ff9fffffff
    h# f0 over h# de + cfg-b!
    h# 18 over h# df + cfg-b!
    0 pci-space-io 0 0 h# 00800000 encode-pci-phys
    0 pci-space-io 0 0 h# 00800000 encode-pci-phys encode+
    h# 00800000 encode-pci-size64 encode+ append-prop
    0 pci-space-mem32 0 0 h# 60000000 encode-pci-phys
    0 pci-space-mem32 0 0 h# 60000000 encode-pci-phys encode+
    h# 40000000 encode-pci-size64 encode+ append-prop
    prop-acc-addr prop-acc-len " ranges" property
  then
  drop
;

0 value br-bdf
0 value br-sec

\ Forward only what the windows of the bridge let through
: build-bridge-ranges ( cfg-bdf -- )
  to br-bdf
  " ranges" has-prop? if exit then
  0 to prop-acc-len
  res-count 0 ?do
    i res dup res>bdf @ br-bdf = over res-window res-flag? and
    over res-assigned res-flag? and if
      dup res>type @ case
        res-io of 0 pci-space-io endof
        res-pref of pci-flag-pref over res>base @ hi32 if pci-space-mem64 else pci-space-mem32 then endof
        0 pci-space-mem32 rot
      endcase                          ( res flags space )
      2dup 0 0 6 pick res>base @ encode-pci-phys 2swap
      0 0 6 pick res>base @ encode-pci-phys encode+
      2 pick res>size @ encode-pci-size64 encode+
      append-prop
    then
    drop
  loop
  prop-acc-len if prop-acc-addr prop-acc-len " ranges" property then
;

\ Create the nodes behind a bridge
: configure-pci-bridge ( cfg-bdf -- )
  \ Save bridge state on return stack to support nested PCI-to-PCI bridges
  br-bdf >r br-sec >r
  dup pci-reg-secondary-bus + cfg-b@ to br-sec
  br-sec over d# 16 rshift h# ff and > if
    dup pci-reg-command + dup cfg-w@ pci-cmd-bus-master or swap cfg-w!
    br-sec encode-int
    2 pick pci-reg-subordinate-bus + cfg-b@ encode-int encode+
    " bus-range" property
    build-bridge-ranges
    br-sec scan-pci-bus-vec
  else
    drop
  then
  r> to br-sec r> to br-bdf
;

: configure-pci-irq ( cfg-bdf -- )
  dup pci-reg-intr-pin + cfg-b@ to cur-irq-pin
  cur-irq-pin if
    dup d# 11 rshift h# 1f and cur-irq-pin + 1- 3 and
    cells pci-irq-map + @ to cur-irq-line
    keep-allocation? if
      dup pci-reg-intr-line + cfg-b@ to cur-irq-line
    else
      cur-irq-line over pci-reg-intr-line + cfg-b!
    then
  else
    -1 to cur-irq-line
  then
  drop
;

: add-pci-std-props ( cfg-bdf -- )
  cur-vid encode-int " vendor-id" property
  cur-did encode-int " device-id" property
  dup pci-reg-revision-id + cfg-b@ encode-int " revision-id" property
  dup pci-reg-class-device + cfg-w@ 8 lshift
  over pci-reg-class-prog + cfg-b@ or encode-int " class-code" property

  cur-irq-pin if
    pci-plat plat-heathrow = if
      cur-irq-line encode-int " AAPL,interrupts" property
    else
      cur-irq-pin encode-int " interrupts" property
    then
  then

  sc-htype h# 7f and 0= if
    dup pci-reg-min-gnt + cfg-b@ encode-int " min-grant" property
    dup pci-reg-max-lat + cfg-b@ encode-int " max-latency" property
  then

  dup pci-reg-status + cfg-w@
  dup d# 10 rshift 3 and encode-int " devsel-speed" property
  dup pci-sts-fast-back and if 0 0 " fast-back-to-back" property then
  dup pci-sts-66mhz     and if 0 0 " 66mhz-capable" property then
  pci-sts-udf           and if 0 0 " udf-supported" property then

  sc-htype h# 7f and 0= if
    dup pci-reg-subsys-vid + cfg-w@ ?dup if encode-int " subsystem-vendor-id" property then
    dup pci-reg-subsys-id  + cfg-w@ ?dup if encode-int " subsystem-id" property then
  then
  pci-reg-cache-line + cfg-b@ ?dup if encode-int " cache-line-size" property then
;

: install-pci-bridge-methods ( -- )
  external-xt ?dup if execute then
  " : open true ; : close ; : decode-unit (pci-decode-unit) ; : encode-unit (pci-encode-unit) ;" do-eval
  is-call-parent-xt ?dup if
    " pci-map-in"  2 pick execute
    " map-in"      2 pick execute
    " pci-map-out" 2 pick execute
    " map-out"     2 pick execute
    drop
  then
  install-dma-relays
;

: set-host-bridge-reg ( -- )
  pci-plat plat-sabre = if exit then
  pci-cfg-len 0= if exit then
  \ The board code has set it
  pci-plat plat-gpex = " reg" has-prop? and if exit then
  " #address-cells" root-int?
  pci-cfg-base swap encode-host-cell
  " #size-cells" root-int?
  pci-cfg-len swap encode-host-cell encode+
  " reg" property
;

0 value cd-bus

: configure-pci-device ( bus dev fn -- multi? )
  \ Save caller scan state for nested PCI-to-PCI bridge recursion
  sc-fn >r sc-dev >r cd-bus >r sc-bdf >r sc-multi >r
  sc-host? >r sc-nbars >r sc-rom >r sc-rom-ok >r
  cur-vid >r cur-did >r cur-cls >r cur-sub >r cur-if >r
  cur-irq-pin >r cur-irq-line >r

  to sc-fn to sc-dev to cd-bus
  cd-bus d# 16 lshift
  sc-dev d# 11 lshift or
  sc-fn  8 lshift or to sc-bdf

  sc-bdf pci-reg-vendor-id + cfg-w@ to cur-vid
  sc-bdf pci-reg-device-id + cfg-w@ to cur-did
  cur-vid h# ffff = cur-vid 0= or if
    false
  else
    sc-bdf pci-reg-class-device + cfg-w@
    dup 8 rshift to cur-cls
    h# ff and to cur-sub
    sc-bdf pci-reg-class-prog + cfg-b@ to cur-if

    \ Legacy VGA class 0x0001 -> 0x0300
    cur-cls 0= cur-sub 1 = and if
      pci-cls-display to cur-cls 0 to cur-sub
    then

    sc-bdf pci-reg-header-type + cfg-b@ to sc-htype
    sc-fn 0= if
      sc-htype h# 80 and 0<> to sc-multi
    else
      false to sc-multi
    then

    cur-cls pci-cls-bridge = cur-sub pci-sub-host = and to sc-host?
    sc-host? " vendor-id" has-prop? and if
      sc-multi
    else
      sc-host? 0= if
        new-device
        0 0
        0 0 sc-bdf pci-encode-unit-str
        set-args
      then

      sc-htype h# 7f and 1 = if
        2 to sc-nbars pci-reg-bridge-rom to sc-rom
      else
        6 to sc-nbars pci-reg-rom-addr to sc-rom
      then

      sc-bdf configure-pci-irq
      sc-bdf get-bars
      sc-htype h# 7f and 1 <> dev-off? 0= and keep-allocation? 0= and if
        pci-cmd-io pci-cmd-mem or sc-bdf decode-on
      then

      apply-compact-device-props
      set-default-pci-identity
      sc-bdf add-pci-std-props

      sc-host? 0= if
        sc-bdf sc-nbars build-device-reg
        sc-bdf sc-nbars build-assigned-addresses
        sc-nbars build-aapl-address
      else
        set-host-bridge-reg
      then

      \ PCI-to-PCI bridge methods
      cur-cls pci-cls-bridge = cur-sub pci-sub-pci = and if
        install-pci-bridge-methods
        cur-vid h# 1011 = cur-did h# 0026 = and if
          set-bridge-alias
        then
      then

      \ Populate video dimensions before VGA Option ROM or built-in FCode runs
      sc-host? 0= cur-cls pci-cls-display = and cur-sub 0 = and cur-if 0 = and
      dev-assigned @ dup 0<> swap hi32 0= and and if
        setup-video-xt ?dup if execute then
      then

      \ Probe multi-image 'PCIR' Option ROM FCode before built-in fallback
      sc-host? 0= if
        dev-off? if false else sc-bdf sc-rom probe-pci-option-rom then to sc-rom-ok
      else
        false to sc-rom-ok
      then

      \ Dispatch built-in chip/device FCode module
      sc-host? 0= dev-off? 0= and if
        sc-bdf sc-rom-ok dispatch-pci-driver
      then

      \ Simba bridge pre-scan setup (SPARC64)
      cur-vid h# 108e = cur-did h# 5000 = and if
        sc-bdf configure-simba-bridge
      then

      \ Ensure every PCI node has open/close
      " open" cur-phandle find-method if drop else
        do-is-open
      then

      \ Recurse into secondary PCI buses behind PCI-to-PCI bridges
      cur-cls pci-cls-bridge = cur-sub pci-sub-pci = and if
        sc-bdf configure-pci-bridge
        \ Build Simba pciB interrupt-map after secondary bus devices are probed
        cur-vid h# 108e = cur-did h# 5000 = and sc-fn 0= and if
          cur-phandle build-simba-b-interrupt-map
        then
      then

      sc-host? 0= if
        finish-device
      then

      sc-multi
    then
  then

  r> to cur-irq-line r> to cur-irq-pin
  r> to cur-if r> to cur-sub r> to cur-cls r> to cur-did r> to cur-vid
  r> to sc-rom-ok r> to sc-rom r> to sc-nbars r> to sc-host?
  r> to sc-multi r> to sc-bdf r> to cd-bus r> to sc-dev r> to sc-fn
;

: scan-pci-bus-std ( bus -- )
  sc-bus >r
  to sc-bus
  d# 32 0 do
    false
    0                                  ( multi? fn )
    begin
      sc-bus i 2 pick configure-pci-device if
        over 0= if
          swap drop true swap
        then
      then
      1+
      2dup 8 < and 0=
    until
    2drop
  loop
  r> to sc-bus
;

: scan-sabre-pci-bus ( bus -- )
  drop
  \ Host bridge (0:0.0), then pciA (0:1.1), then pciB (0:1.0)
  0 0 0 configure-pci-device drop
  0 1 1 configure-pci-device drop
  0 1 0 configure-pci-device drop
  d# 32 2 do
    0 i 0 configure-pci-device drop
  loop
;

' scan-pci-bus-std to scan-pci-bus-vec

0 value psp-dev

: pci-slot-present? ( dev -- flag )
  to psp-dev
  pci-host-ph child
  begin dup while
    " reg" 2 pick get-package-property 0= if
      dup 4 >= if
        decode-int nip nip
        dup h# 03000000 and pci-space-cfg = if
          d# 11 rshift h# 1f and
          psp-dev = if drop true exit then
        else
          drop
        then
      else
        2drop
      then
    then
    peer
  repeat
  drop false
;

: probe-pci-slot ( dev -- )
  dup h# 1f u> if drop exit then
  dup pci-slot-present? if drop exit then
  0 over scan-slot allocate-resources
  false 0
  begin
    0 3 pick 2 pick configure-pci-device if
      over 0= if swap drop true swap then
    then
    1+
    2dup 8 < and 0=
  until
  2drop drop
;

: (probe-pci) ( -- )
  pci-host-ph 0= if exit then
  active-pkg-xt ?dup if execute else 0 then >r
  active-pkg!-xt ?dup if pci-host-ph swap execute then
  " pci-probe-list" $find if
    execute
    over + to du-end to du-ptr
    begin du-ptr du-end u< while
      du-peekc dup -1 <> if
        hex-digit? if
          drop
          du-parse-hex probe-pci-slot
          du-skip-comma drop
        else
          du-ptr 1+ to du-ptr
        then
      else
        drop
      then
    repeat
  else
    2drop
    d# 32 0 do i probe-pci-slot loop
  then
  r> active-pkg!-xt ?dup if execute else drop then
;

' (probe-pci) to probe-pci-vec

\ -------------------------------------------------------------------------
\ Host bridge setup, ranges, available, and interrupt-map
\ -------------------------------------------------------------------------

: set-host-ranges-ppc ( -- )
  0 to prop-acc-len
  \ IO space: child 0 -> parent pci-io-base
  0 pci-space-io 0 0 0 encode-pci-phys
  pci-io-base " #address-cells" root-int? encode-host-cell encode+
  pci-io-limit encode-pci-size64 encode+
  append-prop

  pci-plat plat-heathrow = if
    0 pci-space-mem32 0 0 0 encode-pci-phys
    h# fd000000 u32 " #address-cells" root-int? encode-host-cell encode+
    h# 01000000 encode-pci-size64 encode+
    append-prop
  then

  \ Memory space
  pci-plat plat-prep = if
    0 pci-space-mem32 0 0 0 encode-pci-phys
    h# c0100000 u32 " #address-cells" root-int? encode-host-cell encode+
    pci-mem-limit encode-pci-size64 encode+
  else
    0 pci-space-mem32 0 0 h# 80000000 u32 encode-pci-phys
    h# 80000000 u32 " #address-cells" root-int? encode-host-cell encode+
    pci-mem-limit h# 80000000 u32 - encode-pci-size64 encode+
  then
  append-prop

  prop-acc-addr prop-acc-len " ranges" property
;

: set-host-ranges-sabre ( -- )
  0 to prop-acc-len
  0 pci-space-cfg 0 0 0 encode-pci-phys
  h# 1fe encode-int encode+ h# 01000000 encode-int encode+
  h# 01000000 encode-pci-size64 encode+ append-prop

  0 pci-space-io 0 0 0 encode-pci-phys
  h# 1fe encode-int encode+ h# 02000000 encode-int encode+
  h# 01000000 encode-pci-size64 encode+ append-prop

  0 pci-space-mem32 0 0 0 encode-pci-phys
  h# 1ff encode-int encode+ 0 encode-int encode+
  h# f0000000 u32 encode-pci-size64 encode+ append-prop

  prop-acc-addr prop-acc-len " ranges" property

  h# 1fe encode-int 0 encode-int encode+ 0 encode-int encode+ h# 10000 encode-int encode+
  h# 1fe encode-int encode+ h# 01000000 encode-int encode+ 0 encode-int encode+
  h# 100 encode-int encode+ " reg" property

  h# c0000000 encode-int h# 20000000 encode-int encode+ " virtual-dma" property
  1 encode-int " #virtual-dma-size-cells" property
  1 encode-int " #virtual-dma-addr-cells" property
  0 0 " no-streaming-cache" property
  h# 7f0 encode-int h# 7ee encode-int encode+
  h# 7ef encode-int encode+ h# 7e5 encode-int encode+ " interrupts" property
  h# 1f encode-int " upa-portid" property
;

: set-host-ranges-gpex ( -- )
  0 to prop-acc-len
  \ I/O space: child 0 -> parent pci-io-base
  0 pci-space-io 0 0 0 encode-pci-phys
  pci-io-base " #address-cells" root-int? encode-host-cell encode+
  pci-io-limit encode-pci-size64 encode+
  append-prop

  \ 32-bit MMIO window: child pci-mem-base -> parent pci-mem-base
  0 pci-space-mem32 0 0 pci-mem-base encode-pci-phys
  pci-mem-base " #address-cells" root-int? encode-host-cell encode+
  pci-mem-limit pci-mem-base - encode-pci-size64 encode+
  append-prop

  prop-acc-addr prop-acc-len " ranges" property

  pci-cfg-base " #address-cells" root-int? encode-host-cell
  pci-cfg-len  " #size-cells"    root-int? encode-host-cell encode+
  " reg" property

  " pci-host-ecam-generic" encode-string " compatible" property
;

: append-available ( flags space list -- )
  dup @ 0 ?do
    i over range@ 2dup u> 0= if        ( flags space list first last )
      over - 1+ swap >r                ( flags space list size  R: first )
      3 pick 3 pick 0 0 r> encode-pci-phys
      2 pick encode-pci-size64 encode+ append-prop
      drop
    else
      2drop
    then
  loop
  3drop
;

: set-host-available ( -- )
  0 to prop-acc-len
  0 pci-space-mem32 mem-ranges append-available
  0 pci-space-mem64 mem64-ranges append-available
  0 pci-space-io io-ranges append-available
  prop-acc-len if prop-acc-addr prop-acc-len " available" property then
;

: set-iparent-if-found ( path-str path-len -- )
  do-find-dev if
    >r pci-pic-ph encode-int " interrupt-parent" r> set-node-prop
  then
;

: patch-macio-interrupt-parents ( -- )
  pci-pic-ph pci-host-ph = if exit then
  " /pci/mac-io"                       set-iparent-if-found
  " /pci/mac-io/escc/ch-a"             set-iparent-if-found
  " /pci/mac-io/escc/ch-b"             set-iparent-if-found
  " /pci/mac-io/escc-legacy/ch-a"      set-iparent-if-found
  " /pci/mac-io/escc-legacy/ch-b"      set-iparent-if-found
  " /pci/mac-io/ata-3@20000"           set-iparent-if-found
  " /pci/mac-io/ata-3@21000"           set-iparent-if-found
  " /pci/mac-io/via-cuda"              set-iparent-if-found
  " /pci/mac-io/via-pmu"               set-iparent-if-found
  " /pci/mac-io/gpio/extint-gpio1"     set-iparent-if-found
  " /pci/mac-io/gpio/programmer-switch" set-iparent-if-found
  pci-pic-ph encode-int " interrupt-parent" pci-host-ph set-node-prop
;

0 value imap-child
0 value imap-pin
0 value imap-bdf

: build-host-interrupt-map ( -- )
  pci-plat plat-heathrow = pci-plat plat-sabre = or
  pci-plat plat-x86 = or pci-plat plat-gpex = or if
    exit
  then

  " /pci/mac-io/interrupt-controller" do-find-dev if
    to pci-pic-ph
  else
    " /pci/mac-io/mpic" do-find-dev if
      to pci-pic-ph
    else
      pci-host-ph to pci-pic-ph
    then
  then

  patch-macio-interrupt-parents

  0 to prop-acc-len
  pci-host-ph child to imap-child
  begin imap-child 0<> while
    " interrupts" imap-child get-package-property 0= if
      decode-int to imap-pin 2drop
      imap-pin 0<> if
        " reg" imap-child get-package-property 0= if
          dup d# 12 >= if
            decode-int to imap-bdf
            2drop
            imap-bdf h# 03000000 and pci-space-cfg = if
              0 pci-space-cfg imap-bdf 0 0 encode-pci-phys
              imap-pin encode-int encode+
              pci-pic-ph encode-int encode+
              pci-plat plat-prep =
              imap-bdf h# ffff and h# 0800 = and if
                d# 13
              else
                imap-bdf d# 11 rshift h# 1f and imap-pin + 1- 3 and
                cells pci-irq-map + @
              then
              encode-int encode+
              1 encode-int encode+
              append-prop
            then
          else
            2drop
          then
        then
      then
    then
    imap-child peer to imap-child
  repeat

  prop-acc-len if
    prop-acc-addr prop-acc-len " interrupt-map" property
    h# 00fff800 encode-int 0 encode-int encode+ 0 encode-int encode+
    7 encode-int encode+ " interrupt-map-mask" property
  then
;

: detect-pci-platform ( -- )
  " sun4u" root-has-compat? if
    plat-sabre to pci-plat exit
  then
  " qemu,riscv-server-ref" root-has-compat? if
    plat-gpex to pci-plat exit
  then
  \ The board code found the bridge in a device tree
  " pci-host-ecam-generic" cur-has-compat? if
    plat-gpex to pci-plat exit
  then
  fw-cfg-i16-xt ?dup if
    fw-cfg-machine-id swap execute
    case
      0 of plat-prep     to pci-plat exit endof
      1 of plat-mac99    to pci-plat exit endof
      2 of plat-heathrow to pci-plat exit endof
      3 of plat-mac99-u3 to pci-plat exit endof
    endcase
  then
  plat-x86 to pci-plat
;

" (memmap@)" (find-xt) value memmap@-xt

\ x86 firmware can use what is not RAM or reserved, like the PCIe
\ configuration space. Call an xt for every region of the memory map.
0 value mm-xt
1 constant memrange-ram                \ from libopenbios/memmap.h

: each-memmap ( xt -- )
  to mm-xt
  memmap@-xt 0= if exit then
  0 begin dup memmap@-xt execute while ( index base.lo base.hi size.lo size.hi type )
    3 pick 0<> cell64? 0= and if
      3drop 2drop                      \ above our address space
    else
      >r mk64 >r mk64 r> r>            ( index base size type )
      over if mm-xt execute else 3drop then
    then
    1+
  repeat
  drop
;

: memmap-hole ( base size type -- )
  drop over + 1-                       ( first last )
  2dup mem-ranges remove-range mem64-ranges remove-range
;

: memmap-top ( base size type -- )
  memrange-ram <> if 2drop exit then
  + pci-mem64-base umax to pci-mem64-base
;

: memmap-ram-end ( base size type -- )
  memrange-ram <> if 2drop exit then
  + dup hi32 if drop else pci-mem-base umax to pci-mem-base then
;

\ The addresses that the firmware has given to PCI devices are behind the
\ RAM below 4 GiB. We use only a part.
: set-x86-mem-window ( -- )
  0 to pci-mem-base
  ['] memmap-ram-end each-memmap
  u32-mask to pci-mem-limit
  cell64? if
    0 1 mk64 to pci-mem64-base
    ['] memmap-top each-memmap
    1 phys-bits-xt ?dup if execute else d# 36 then lshift to pci-mem64-limit
    pci-mem64-base pci-mem64-limit 1- mem64-ranges add-range
  then
  h# 80000000 u32 h# efffffff u32 mem-ranges add-range
  ['] memmap-hole each-memmap
;

: set-host-ranges-x86 ( -- )
  0 to prop-acc-len
  0 pci-space-io 0 0 0 encode-pci-phys
  0 " #address-cells" root-int? encode-host-cell encode+
  pci-io-limit encode-pci-size64 encode+
  append-prop
  0 pci-space-mem32 0 0 pci-mem-base encode-pci-phys
  pci-mem-base " #address-cells" root-int? encode-host-cell encode+
  pci-mem-limit pci-mem-base - 1+ encode-pci-size64 encode+
  append-prop
  pci-mem64-limit if
    0 pci-space-mem64 0 0 pci-mem64-base encode-pci-phys
    pci-mem64-base " #address-cells" root-int? encode-host-cell encode+
    pci-mem64-limit pci-mem64-base - encode-pci-size64 encode+
    append-prop
  then
  prop-acc-addr prop-acc-len " ranges" property
;

\ Where BARs can go, without the addresses that are in use
: init-ranges ( -- )
  pci-io-first pci-io-limit 1- io-ranges add-range
  pci-plat plat-x86 <> if
    pci-mem-base pci-mem-limit 1- mem-ranges add-range
    pci-mem64-limit if
      pci-mem64-base pci-mem64-limit 1- mem64-ranges add-range
    then
  then
  \ The rest of the sun4u bus is behind the addresses of pciA
  pci-plat plat-sabre = if
    0 h# 007fffff io-ranges remove-range
    0 h# 5fffffff mem-ranges remove-range
  then
;

: remove-kept-ranges ( -- )
  keep-allocation? 0= if exit then
  res-count 0 ?do
    i res dup res>bus @ 0= over res-assigned res-flag? and if
      dup res>base @ over res>size @ over + 1- ( res first last )
      2 pick res>type @ res-io = if
        io-ranges remove-range
      else
        2dup mem-ranges remove-range mem64-ranges remove-range
      then
    then
    drop
  loop
;

\ Read "reg" and "ranges" if the board code has set them. Memory BARs go to
\ the window below 4 GiB.
: decode-u64 ( prop len -- prop' len' u64 )
  decode-int >r decode-int r> mk64
;

: use-bridge-props ( -- )
  " reg" cur-phandle get-package-property 0= if
    decode-u64 dup to pci-cfg-addr to pci-cfg-base
    decode-u64 to pci-cfg-len
    2drop
  then
  " ranges" cur-phandle get-package-property if exit then
  begin dup d# 28 >= while
    decode-int d# 24 rshift 3 and >r
    decode-int >r decode-int r> mk64 >r
    decode-u64 >r decode-u64           ( prop len size  R: space child parent )
    r> r> r> case                      ( prop len size parent child )
      pci-space-io of
        drop to pci-io-base to pci-io-limit
      endof
      pci-space-mem32 of
        dup to pci-mem-base
        - to pci-host-mem-off
        pci-mem-base + to pci-mem-limit
      endof
      pci-space-mem64 of
        \ A cell must hold the address, and the offset must be the same
        cell64? if
          dup to pci-mem64-base
          - pci-host-mem-off = if
            pci-mem64-base + to pci-mem64-limit
          else
            drop
          then
        else
          3drop
        then
      endof
      drop 2drop                       ( prop len size )
    endcase
  repeat
  2drop
;

: configure-pci-platform-params ( -- )
  detect-pci-platform
  pci-plat case
    plat-prep of
      cfg-mode-ind to pci-cfg-mode
      h# 80000cf8 u32 to pci-cfg-addr
      h# 80000cfc u32 to pci-cfg-data
      h# 80000000 u32 to pci-cfg-base
      h# 00100000     to pci-cfg-len
      h# c0000000 u32 to pci-host-mem-off
      h# 00100000     to pci-mem-base
      h# 10000000     to pci-mem-limit
      h# 80000000 u32 to pci-io-base
      h# 00000400     to pci-io-first
      h# 00010000     to pci-io-limit
      d# 15 dup pci-irq-map ! dup pci-irq-map 1 cells + !
      dup pci-irq-map 2 cells + ! pci-irq-map 3 cells + !
    endof
    plat-mac99 of
      cfg-mode-ind to pci-cfg-mode
      h# f2800000 u32 to pci-cfg-addr
      h# f2c00000 u32 to pci-cfg-data
      h# f2000000 u32 to pci-cfg-base
      h# 02000000     to pci-cfg-len
      0               to pci-host-mem-off
      h# 80000000 u32 to pci-mem-base
      h# 90000000 u32 to pci-mem-limit
      h# f2000000 u32 to pci-io-base
      h# 00000400     to pci-io-first
      h# 00800000     to pci-io-limit
      h# 1b pci-irq-map ! h# 1c pci-irq-map 1 cells + !
      h# 1d pci-irq-map 2 cells + ! h# 1e pci-irq-map 3 cells + !
    endof
    plat-mac99-u3 of
      cfg-mode-ind to pci-cfg-mode
      h# f0800000 u32 to pci-cfg-addr
      h# f0c00000 u32 to pci-cfg-data
      h# f0000000 u32 to pci-cfg-base
      h# 02000000     to pci-cfg-len
      0               to pci-host-mem-off
      h# 80000000 u32 to pci-mem-base
      h# 90000000 u32 to pci-mem-limit
      h# f2000000 u32 to pci-io-base
      h# 00000400     to pci-io-first
      h# 00800000     to pci-io-limit
      h# 1b pci-irq-map ! h# 1c pci-irq-map 1 cells + !
      h# 1d pci-irq-map 2 cells + ! h# 1e pci-irq-map 3 cells + !
    endof
    plat-heathrow of
      cfg-mode-ind to pci-cfg-mode
      h# fec00000 u32 to pci-cfg-addr
      h# fee00000 u32 to pci-cfg-data
      h# 80000000 u32 to pci-cfg-base
      h# 7f000000     to pci-cfg-len
      0               to pci-host-mem-off
      h# 80000000 u32 to pci-mem-base
      h# 90000000 u32 to pci-mem-limit
      h# fe000000 u32 to pci-io-base
      h# 00000400     to pci-io-first
      h# 00800000     to pci-io-limit
      d# 21 pci-irq-map ! d# 22 pci-irq-map 1 cells + !
      d# 23 pci-irq-map 2 cells + ! d# 24 pci-irq-map 3 cells + !
    endof
    plat-sabre of
      cfg-mode-mmio to pci-cfg-mode
      h# 01000000 h# 1fe mk64 to pci-cfg-addr
      0           h# 1ff mk64 to pci-cfg-data
      0           h# 1fe mk64 to pci-cfg-base
      h# 01000000             to pci-cfg-len
      0           h# 1ff mk64 to pci-host-mem-off
      h# 20000000             to pci-mem-base
      h# f0000000 u32         to pci-mem-limit
      h# 02000000 h# 1fe mk64 to pci-io-base
      h# 00000400             to pci-io-first
      h# 01000000             to pci-io-limit
      0 pci-irq-map ! 1 pci-irq-map 1 cells + !
      2 pci-irq-map 2 cells + ! 3 pci-irq-map 3 cells + !
    endof
    plat-gpex of
      cfg-mode-ecam to pci-cfg-mode
      h# 30000000             to pci-cfg-addr
      0                       to pci-cfg-data
      h# 30000000             to pci-cfg-base
      h# 10000000             to pci-cfg-len
      0                       to pci-host-mem-off
      h# 40000000             to pci-mem-base
      h# 80000000 u32         to pci-mem-limit
      h# 03000000             to pci-io-base
      h# 00001000             to pci-io-first
      h# 00010000             to pci-io-limit
      h# 20 pci-irq-map ! h# 21 pci-irq-map 1 cells + !
      h# 22 pci-irq-map 2 cells + ! h# 23 pci-irq-map 3 cells + !
      use-bridge-props
    endof
    \ plat-x86 (i440FX)
    cfg-mode-pio to pci-cfg-mode
    0               to pci-cfg-addr
    0               to pci-cfg-data
    0               to pci-cfg-base
    0               to pci-cfg-len
    0               to pci-host-mem-off
    set-x86-mem-window
    0               to pci-io-base
    h# 00001000     to pci-io-first
    h# 00010000     to pci-io-limit
    d# 11 pci-irq-map ! d# 10 pci-irq-map 1 cells + !
    d# 11 pci-irq-map 2 cells + ! d# 10 pci-irq-map 3 cells + !
  endcase
;

: pci-init ( -- )
  cur-phandle to pci-host-ph
  configure-pci-platform-params
  install-dma-relays
  publish-pci-helpers

  " name" has-prop? 0= if " pci" device-name then
  " device_type" has-prop? 0= if " pci" device-type then
  3 encode-int " #address-cells" property
  2 encode-int " #size-cells" property
  1 encode-int " #interrupt-cells" property
  0 encode-int " bus-range" property

  init-ranges
  0 to pci-bus-cursor
  pci-plat plat-sabre = if scan-sabre-bus else 0 scan-bus then
  allocate-resources
  remove-kept-ranges

  pci-plat plat-sabre = if
    set-host-ranges-sabre
    0 scan-sabre-pci-bus
  else
    pci-plat case
      plat-gpex of " ranges" has-prop? 0= if set-host-ranges-gpex then endof
      plat-x86  of set-host-ranges-x86 endof
      set-host-ranges-ppc
    endcase
    0 scan-pci-bus-vec
  then

  0 encode-int pci-bus-cursor encode-int encode+ " bus-range" property
  set-host-available
  build-host-interrupt-map
;

pci-init

end0
