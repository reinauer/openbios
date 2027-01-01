\ tag: SPARC sun4m SBus bus driver
\
\ FCode driver for SPARC32 sun4m SBus host bus adapter.
\ Implements the IEEE 1275 SBus Bus Binding (open, close, decode-unit,
\ encode-unit, map-in, map-out, sbus-intr>cpu, probe-self-sbus) and
\ probes SBus slot FCode ROMs and built-in platform devices while
\ preserving Solaris 2.6 SPARC32 ABI invariants (espdma -> esp,
\ ledma -> le, QEMU,tcx / QEMU,cgthree, SUNW,CS4231, power-management,
\ SUNW,bpp).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/sbus.c) and FCode (drivers/sbus.fs):
\   Copyright (C) 2004 Stefan Reinauer
\   Copyright (C) 2005 Ed Schouten <ed@fxq.nl>
\   Copyright (C) 2010 Mark Cave-Ayland
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ SBus & sun4m MACIO / SLAVIO constants (drivers/sbus.c)
\ -------------------------------------------------------------------------

h# 28       constant sbus-regs-sz
d# 16       constant sbus-slots
h# 10000000 constant sbus-slot-size
h# 10000    constant sbus-rom-size
h# 1000     constant sbus-page-size
h# 01443fd0 constant sbus-clk-freq

h# 0a000000 constant apc-offset
h# 10       constant apc-regs-sz

h# 0c000000 constant cs4231-offset
h# 200      constant cs4231-regs-sz

h# 0c800000 constant bpp-offset
h# 04800000 constant bpp-offset-sun4m    \ SS-10 and SS-20
h# 1c       constant bpp-regs-sz

h# 01300000 constant pmc-offset          \ Voyager

h# 00400000 constant macio-espdma
h# 00800000 constant macio-esp
h# 00c00000 constant macio-le
h# 00400010 constant macio-ledma

h# 00081000 constant ss600mp-espdma
h# 00080000 constant ss600mp-esp
h# 00060000 constant ss600mp-le
h# 00081010 constant ss600mp-ledma       \ only in QEMU

d# 32       constant ss5-id
d# 33       constant voyager-id
d# 34       constant lx-id
d# 35       constant ss4-id
d# 38       constant js1-id              \ JavaStation-1, without SCSI
d# 64       constant ss10-id
d# 65       constant ss20-id
d# 66       constant ss600mp-id

h# 00040000 constant lebuffer-offset
h# 00020000 constant lebuffer-size

h# 10       constant espdma-regs-sz
h# 40       constant esp-regs-sz
h# 20       constant ledma-regs-sz
4           constant le-regs-sz
h# 26       constant le-intr
7           constant le-busmaster-val

\ Solaris assumes the LANCE DMA base address register (dmaregs[3]) is
\ pre-initialized to 0xff000000 by firmware when configuring IOMMU DVMA.
h# ff000000 constant le-dvma-base

h# 0004     constant fw-cfg-nographic
h# 0006     constant fw-cfg-machine-id

\ The sun4c machines have no IOMMU, and what is on the board is in slot 0
h# 02000000 constant sun4c-slot-size
h# f8000000 constant sun4c-sbus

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
" open-dev"          (find-xt) value open-dev-xt
" close-dev"         (find-xt) value close-dev-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" map-pages"         (find-xt) value map-pages-xt
" (ofmem-map-io)"    (find-xt) value ofmem-map-io-xt
" ofmem-map-io"      (find-xt) value ofmem-map-io2-xt
" ofmem-release-io"  (find-xt) value ofmem-rel-io-xt
" (property)"        (find-xt) value (property)-xt
" fw-cfg-read-i16"   (find-xt) value fw-cfg-i16-xt
" is-call-parent"    (find-xt) value is-call-parent-xt
" (is-user-word)"    (find-xt) value is-user-word-xt
" (dma-alloc)"       (find-xt) value (dma-alloc)-xt
" (dma-free)"        (find-xt) value (dma-free)-xt
" (dma-map-in)"      (find-xt) value (dma-map-in)-xt
" (dma-map-out)"     (find-xt) value (dma-map-out)-xt
" (dma-sync)"        (find-xt) value (dma-sync)-xt

\ -------------------------------------------------------------------------
\ State & scratch buffers
\ -------------------------------------------------------------------------

d# 32       value sbus-mach-id
0           value sbus-probe-fcode?
0           value sbus-slot-answers?
h# fea00000 value sbus-iova-cursor

create sbus-unit-buf d# 32 allot
create sbus-slot-buf d# 16 allot

\ -------------------------------------------------------------------------
\ Helpers for packages, properties, and FCode module delegation
\ -------------------------------------------------------------------------

: u32-mask ( -- mask )
  h# ffff h# ffff wljoin
;

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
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

: do-open-dev ( str len -- ih | 0 )
  open-dev-xt ?dup if
    execute exit
  then
  do-find-dev if
    0 0 rot open-package
  else
    0
  then
;

: do-close-dev ( ih -- )
  dup 0= if drop exit then
  close-dev-xt ?dup if
    execute
  else
    close-package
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

: encode-sbus-reg ( phys.lo phys.hi size -- )
  >r encode-phys r> encode-int encode+ " reg" property
;

: fmt-sbus-unit ( lo hi buf -- str len )
  >r
  base @ >r hex
  swap                                 ( hi lo )
  <# u#s drop h# 2c hold u#s u#>       ( str len )
  r> base !
  d# 31 min                            ( str len )
  tuck r@ swap move                    ( len )
  r> swap                              ( buf len )
;

false value sun4c?
false value sun4d?

: iommu$ ( -- path$ )
  sun4d? if " /io-unit" else " /iommu" then
;

: sbus$ ( -- path$ )
  sun4d? if " /io-unit/sbi" exit then
  sun4c? if " /sbus" else " /iommu/sbus" then
;

\ -------------------------------------------------------------------------
\ SBus address translation & mapping
\ -------------------------------------------------------------------------

0 value sxl-chi
0 value sxl-clo
0 value sxl-phi
0 value sxl-plo
0 value sxl-sz

: sbus-ph ( -- ph | 0 )
  cur-phandle ?dup if
    " ranges" 2 pick get-package-property if
      drop
    else
      2drop exit
    then
  then
  sbus$ do-find-dev if exit then
  0
;

\ Translate SBus child ( phys.lo phys.hi ) via ranges -> ( host.lo host.hi )
: sbus-unit>addr ( phys.lo phys.hi -- host.lo host.hi )
  sbus-ph ?dup 0= if exit then
  " ranges" rot get-package-property if exit then
                                       ( phys.lo phys.hi prop len )
  begin dup d# 20 >= while
    decode-int to sxl-chi
    decode-int to sxl-clo
    decode-int to sxl-phi
    decode-int to sxl-plo
    decode-int to sxl-sz               ( phys.lo phys.hi prop' len' )
    2 pick sxl-chi =
    3 pick u32-mask and sxl-clo u32-mask and u>= and
    3 pick u32-mask and sxl-clo u32-mask and - sxl-sz u32-mask and u< and if
      2drop                            ( phys.lo phys.hi )
      drop sxl-clo - sxl-plo + u32-mask and
      sxl-phi exit
    then
  repeat
  2drop
;

0 value alloc-vm-xt

: sbus-alloc-iova ( size -- va )
  " /virtual-memory" do-find-dev if
    " claim" 2 pick find-method if
      to alloc-vm-xt drop
      " /virtual-memory" do-open-dev ?dup if
        >r 0 swap sbus-page-size
        alloc-vm-xt r@ call-package
        r> do-close-dev
        exit
      then
    else
      drop
    then
  then
  sbus-iova-cursor swap
  sbus-page-size 1- + sbus-page-size negate and
  over + to sbus-iova-cursor
;

0 value sm-sz
0 value sm-off
0 value sm-va

: host-map-in ( host.lo host.hi size -- virt )
  " map-in" parent-method? if
    my-parent call-package exit
  then
  iommu$ do-find-dev if
    " map-in" 2 pick find-method if
      nip
      iommu$ do-open-dev ?dup if
        >r r@ call-package
        r> do-close-dev
        exit
      else
        drop
      then
    else
      drop
    then
  then
  ofmem-map-io-xt ?dup if
    execute exit
  then
  ofmem-map-io2-xt ?dup if
    execute exit
  then
  map-pages-xt ?dup if
    drop
    to sm-sz
    over sbus-page-size 1- and to sm-off
    swap sbus-page-size negate and swap
    sm-sz sm-off + sbus-page-size 1- + sbus-page-size negate and
    dup sbus-alloc-iova to sm-va
    sm-va swap map-pages-xt execute
    sm-va sm-off +
    exit
  then
  drop nip
;

: host-map-out ( virt size -- )
  " map-out" parent-method? if
    my-parent call-package exit
  then
  ofmem-rel-io-xt ?dup if
    execute exit
  then
  2drop
;

: sbus-map-in ( phys.lo phys.hi size -- virt )
  >r sbus-unit>addr r> host-map-in
;

: sbus-map-out ( virt size -- )
  host-map-out
;

\ The CPU level for each SBus level. sun4m adds 30 for interrupts from SBus.
\ Other numbers than 1 to 7 are CPU levels already.
: (sparc-sbus-intr>cpu) ( sbus-intr# -- cpu-intr# )
  dup 1 8 within 0= if exit then
  1-
  sun4c? if " "(01020305070809)" else " "(02030507090b0d)" then
  drop + c@
  sun4c? sun4d? or 0= if h# 30 or then
;

\ Both properties for an SBus interrupt level
: sbus-intr ( sbus-intr# -- )
  dup (sparc-sbus-intr>cpu) encode-int 0 encode-int encode+ " intr" property
  encode-int " interrupts" property
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 SBus methods
\ -------------------------------------------------------------------------

0 value ps-arg-str
0 value ps-arg-len
0 value ps-reg-str
0 value ps-reg-len
0 value ps-fcode-str
0 value ps-fcode-len
0 value ps-virt
0 value sbus-last-key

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
  sbus-unit-buf fmt-sbus-unit
;

: map-in ( phys.lo phys.hi size -- virt )
  sbus-map-in
;

: map-out ( virt size -- )
  sbus-map-out
;

overload
: dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if
    my-parent call-package exit
  then
  (dma-alloc)-xt ?dup if
    execute exit
  then
  alloc-mem
;

: dma-free ( virt size -- )
  " dma-free" parent-method? if
    my-parent call-package exit
  then
  (dma-free)-xt ?dup if
    execute exit
  then
  free-mem
;

: dma-map-in ( virt size cacheable? -- devaddr )
  " dma-map-in" parent-method? if
    my-parent call-package exit
  then
  (dma-map-in)-xt ?dup if
    execute exit
  then
  2drop
;

: dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if
    my-parent call-package exit
  then
  (dma-map-out)-xt ?dup if
    execute exit
  then
  3drop
;

: dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if
    my-parent call-package exit
  then
  (dma-sync)-xt ?dup if
    execute exit
  then
  3drop
;

overload
: sbus-intr>cpu ( sbus-intr# -- cpu-intr# )
  (sparc-sbus-intr>cpu)
;

: probe-self-sbus ( arg-str arg-len reg-str reg-len fcode-str fcode-len -- )
  to ps-fcode-len to ps-fcode-str
  to ps-reg-len  to ps-reg-str
  to ps-arg-len  to ps-arg-str

  false to sbus-probe-fcode?
  false to sbus-slot-answers?
  ps-fcode-str ps-fcode-len decode-unit ( off slot )
  sbus-rom-size sbus-map-in to ps-virt

  ps-virt cpeek dup to sbus-slot-answers? if
    dup h# f0 >= over h# f3 <= and swap h# fd = or if
      new-device
      ps-arg-str ps-arg-len ps-reg-str ps-reg-len set-args
      ps-virt 1 byte-load
      finish-device
      true to sbus-probe-fcode?
    then
  then

  ps-virt sbus-rom-size sbus-map-out
;

: probe-self ( arg-str arg-len reg-str reg-len fcode-str fcode-len -- )
  probe-self-sbus
;

\ A number from 1 to h# ef for transparent bridges between two SBuses
: unique-key ( -- byte )
  sbus-last-key h# ef mod 1+ dup to sbus-last-key
;

headerless

\ -------------------------------------------------------------------------
\ Legacy compatibility user words for Forth/C tree helpers
\ -------------------------------------------------------------------------

: probe-fcode? ( -- flag )
  sbus-probe-fcode?
;

: install-user-word ( xt name-str name-len -- )
  is-user-word-xt ?dup if
    >r rot r> execute
  else
    2drop drop
  then
;

: sbus-install-compat-words ( -- )
  ['] decode-unit    " decode-unit-sbus" install-user-word
  ['] encode-unit    " encode-unit-sbus" install-user-word
  ['] sbus-unit>addr " sbus-unit>addr"    install-user-word
  ['] probe-self-sbus " probe-self-sbus" install-user-word
  ['] probe-fcode?   " probe-fcode?"     install-user-word

  \ Hook deferred compatibility words in forth if present, else install user words
  " map-in-sbus" $find if
    drop ['] sbus-map-in " to map-in-sbus" evaluate
  else
    2drop ['] sbus-map-in " map-in-sbus" install-user-word
  then
  " map-out-sbus" $find if
    drop ['] sbus-map-out " to map-out-sbus" evaluate
  else
    2drop ['] sbus-map-out " map-out-sbus" install-user-word
  then

  \ Hook global IEEE 1275 sbus-intr>cpu defer in forth-wordlist
  active-pkg-xt ?dup if execute else 0 then >r
  0 set-active-pkg
  " sbus-intr>cpu" $find if
    drop
    ['] (sparc-sbus-intr>cpu)
    " to sbus-intr>cpu" evaluate
  else
    2drop
  then
  r> set-active-pkg
;

\ -------------------------------------------------------------------------
\ Child DMA/unit method installers & slot device builders
\ -------------------------------------------------------------------------

: install-child-dma ( -- )
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  else
    " external" evaluate
    " : dma-alloc "(22 20)dma-alloc"(22) $call-parent ;" evaluate
    " : dma-free "(22 20)dma-free"(22) $call-parent ;" evaluate
    " : dma-map-in "(22 20)dma-map-in"(22) $call-parent ;" evaluate
    " : dma-map-out "(22 20)dma-map-out"(22) $call-parent ;" evaluate
    " : dma-sync "(22 20)dma-sync"(22) $call-parent ;" evaluate
  then
;

: install-child-unit-sbus ( -- )
  " external" evaluate
  " : encode-unit encode-unit-sbus ;" evaluate
  " : decode-unit decode-unit-sbus ;" evaluate
;

0 value sb-saved-pkg
0 value sb-saved-self
0 value sb-opened-ih
0 value sb-dev-new?
0 value ent-name-str
0 value ent-name-len

: push-sbus-context ( -- )
  active-pkg-xt ?dup if execute else 0 then to sb-saved-pkg
  my-self to sb-saved-self
  0 to sb-opened-ih
  sbus$ do-find-dev if
    set-active-pkg
  then
  sbus$ do-open-dev ?dup if
    dup to sb-opened-ih
    " to my-self" evaluate
  then
;

: pop-sbus-context ( -- )
  sb-opened-ih ?dup if
    do-close-dev
    0 to sb-opened-ih
  then
  sb-saved-self " to my-self" evaluate
  sb-saved-pkg set-active-pkg
;

\ Ensure a child exists at path under parent-path, or create it cleanly.
: enter-or-create-child ( path$ name$ -- new? )
  to ent-name-len to ent-name-str
  do-find-dev if
    set-active-pkg
    false
  else
    new-device
    ent-name-str ent-name-len device-name
    true
  then
;

: leave-child ( new? -- )
  if finish-device then
;

\ A display without FCode of its own
0 value disp-found?

: sbus-has-display? ( -- flag )
  false to disp-found?
  sbus$ do-find-dev 0= if false exit then
  child
  begin ?dup while
    " device_type" 2 pick get-package-property 0= if
      decode-string 2swap 2drop
      " display" rot over = if
        comp 0=
      else
        2drop drop false
      then if
        true to disp-found?
      then
    then
    peer
  repeat
  disp-found?
;

: sbus-peek ( offset slot -- byte true | false )
  h# 20 sbus-map-in                    ( virt )
  dup >r cpeek r> h# 20 sbus-map-out
;

\ A cgsix has its configuration at 300000. The registers of cgthree and bwtwo
\ are where a tcx has nothing, and their status tells which one it is.
\ The display on the board of an IPX is a cgsix.
: sbus-display-driver ( slot -- name-str name-len )
  sun4c? sbus-mach-id h# 57 = and if drop " cgsix" exit then
  h# 300000 over sbus-peek if 2drop " cgsix" exit then
  h# 400011 swap sbus-peek if
    h# f and 1 = if " QEMU,cgthree" else " bwtwo" then
  else " QEMU,tcx" then
;

0 value disp-name
0 value disp-name-len

: sbus-probe-display-fallback ( slot -- )
  \ Under QEMU, skip display fallback when fw_cfg reports -nographic mode.
  fw-cfg-i16-xt ?dup if
    fw-cfg-nographic swap execute 0<> if drop exit then
  then
  sbus-slot-answers? 0= if drop exit then
  sbus-has-display? if drop exit then
  push-sbus-context
  dup sbus-display-driver              ( slot name-str name-len )
  to disp-name-len to disp-name
  new-device
  0 0 0 3 roll sbus-slot-buf fmt-sbus-unit set-args
  sbus-mach-id case
    ss4-id of " tcx-onboard" run-fcode-module drop endof
    lx-id of " cgsix-onboard" run-fcode-module drop endof
  endcase
  disp-name disp-name-len run-fcode-module drop
  finish-device
  pop-sbus-context
;

\ -------------------------------------------------------------------------
\ Devices on the board
\ -------------------------------------------------------------------------

\ A driver that looks for a chip that is not there ends with a bus error, so
\ only make nodes for what the machine has
: sbus-answers? ( offset slot -- flag )
  4 sbus-map-in                        ( virt )
  dup >r lpeek dup if nip then
  r> 4 sbus-map-out
;

: enter-sbus ( -- )
  sbus$ do-find-dev if set-active-pkg then
;

: sbus-has-child? ( name-str name-len -- flag )
  sbus$ do-find-dev 0= if 2drop false exit then
  child
  begin ?dup while                     ( name-str name-len ph )
    >r 2dup " name" r@ get-package-property if
      false
    else
      decode-string 2swap 2drop        ( name$ name$ child$ )
      rot over = if comp 0= else 2drop drop false then
    then                               ( name-str name-len flag )
    if r> 3drop true exit then
    r> peer
  repeat
  2drop false
;

0 value bn-off
0 value bn-slot
0 value bn-size

\ finish-device is up to the caller, if there is a new node
: new-board-node? ( offset slot size name-str name-len -- new? )
  2dup sbus-has-child? if 2drop 3drop false exit then
  to ent-name-len to ent-name-str
  to bn-size to bn-slot to bn-off
  enter-sbus
  new-device ent-name-str ent-name-len device-name
  bn-off bn-slot bn-size encode-sbus-reg
  true
;

: sbus-cs4231-init ( slot -- )
  cs4231-offset swap cs4231-regs-sz " SUNW,CS4231" new-board-node? 0= if
    exit
  then
  5 sbus-intr
  " audio" encode-string " alias" property
  finish-device
  " /iommu/sbus/SUNW,CS4231" " audio" set-alias
;

: sbus-dbri-init ( offset slot -- )
  2dup sbus-answers? 0= if 2drop exit then
  h# 100 " SUNW,DBRIe" new-board-node? 0= if exit then
  5 sbus-intr
  finish-device
  " /iommu/sbus/SUNW,DBRIe" " audio" set-alias
;

: sbus-bpp-init ( offset slot -- )
  2dup sbus-answers? 0= if 2drop exit then
  bpp-regs-sz " SUNW,bpp" new-board-node? 0= if exit then
  2 sbus-intr
  finish-device
;

: sbus-apc-init ( slot -- )
  apc-offset swap apc-regs-sz " power-management" new-board-node? if
    finish-device
  then
;

: sbus-pmc-init ( slot -- )
  pmc-offset swap apc-regs-sz " SUNW,pmc" new-board-node? if
    2 encode-int " interrupts" property
    finish-device
  then
;

\ LANCE Ethernet (ledma + le)
0 value le-dma-virt
0 value le-slot
0 value le-off
0 value le-dma-off
0 value le-dma-new?
0 value le-node-new?

: sbus-setup-le ( slot le-off dma-off -- )
  to le-dma-off
  to le-off
  to le-slot
  sbus$ do-find-dev 0= if exit then
  set-active-pkg

  " /iommu/sbus/ledma" " ledma" enter-or-create-child to le-dma-new?
  h# 3f encode-int " burst-sizes" property
  le-dma-off le-slot ledma-regs-sz encode-sbus-reg
  le-dma-new? if
    install-child-unit-sbus
    install-child-dma
  then

  le-dma-off le-slot ledma-regs-sz sbus-map-in to le-dma-virt
  le-dma-virt if
    le-dvma-base le-dma-virt d# 12 + rl!
    le-dma-virt ledma-regs-sz sbus-map-out
  then

  " /iommu/sbus/ledma/le" " le" enter-or-create-child to le-node-new?
  " network" device-type
  le-busmaster-val encode-int " busmaster-regval" property
  le-intr encode-int 0 encode-int encode+ " intr" property
  le-off le-slot le-regs-sz encode-sbus-reg
  le-node-new? if
    install-child-dma
  then
  " le" run-fcode-module drop
  le-node-new? leave-child
  le-dma-new? leave-child
  " /iommu/sbus/ledma:tpe/le" " net-tpe" set-alias
  " /iommu/sbus/ledma:aui/le" " net-aui" set-alias
;

\ ESP SCSI (espdma + esp)
0 value esp-slot
0 value esp-off
0 value esp-dma-off
0 value esp-dma-new?
0 value esp-node-new?

: sbus-setup-esp ( slot esp-off dma-off -- )
  to esp-dma-off
  to esp-off
  to esp-slot
  sbus$ do-find-dev 0= if exit then
  set-active-pkg

  " /iommu/sbus/espdma" " espdma" enter-or-create-child to esp-dma-new?
  esp-dma-off esp-slot espdma-regs-sz encode-sbus-reg
  esp-dma-new? if
    install-child-unit-sbus
    install-child-dma
  then

  " /iommu/sbus/espdma/esp" " esp" enter-or-create-child to esp-node-new?
  " scsi" device-type
  esp-off esp-slot esp-regs-sz encode-sbus-reg
  " esp" run-fcode-module drop
  esp-node-new? leave-child
  esp-dma-new? leave-child
;

0 value sm-slot
0 value sm-base

: sbus-macio-init ( slot base-off -- )
  to sm-base to sm-slot
  sm-slot sm-base macio-esp + sm-base macio-espdma + sbus-setup-esp
  sm-slot sm-base macio-le  + sm-base macio-ledma  + sbus-setup-le
;

\ sun4c: DMA controller, SCSI and Ethernet are siblings. The Ethernet chip
\ uses the MMU without the DMA controller.
: sbus-sun4c-init ( -- )
  sbus$ do-find-dev 0= if exit then
  set-active-pkg
  new-device
    " dma" device-name
    macio-espdma 0 espdma-regs-sz encode-sbus-reg
  finish-device
  new-device
    " esp" device-name
    " scsi" device-type
    macio-esp 0 h# 40 encode-sbus-reg
    3 encode-int 0 encode-int encode+ " intr" property
    3 encode-int " interrupts" property
    d# 25000000 encode-int " clock-frequency" property
    install-child-dma
    " esp" run-fcode-module drop
  finish-device
  new-device
    " le" device-name
    " network" device-type
    le-busmaster-val encode-int " busmaster-regval" property
    macio-le 0 le-regs-sz encode-sbus-reg
    5 encode-int 0 encode-int encode+ " intr" property
    4 encode-int " interrupts" property
    install-child-dma
    " le" run-fcode-module drop
  finish-device
;

: install-child-open ( -- )
  " external" evaluate
  " : open true ;" evaluate
  " : close ;" evaluate
;

: delete-child ( name-str name-len -- )
  sbus$ do-find-dev 0= if 2drop exit then
  child
  begin ?dup while                     ( name-str name-len ph )
    >r 2dup " name" r@ get-package-property 0= if
      decode-string 2swap 2drop
      rot over = if comp 0= else 2drop drop false then
    else false then
    if 2drop r> " delete-device" $find if execute else 3drop then exit then
    r> peer
  repeat
  2drop
;

0 value dma-slot
0 value dma-clock

\ sun4d and the 600MP: the SCSI controller is below "dma"
: sbus-setup-dma-esp ( slot clock -- )
  to dma-clock to dma-slot
  " dma" sbus-has-child? if exit then
  enter-sbus
  new-device
    " dma" device-name
    ss600mp-espdma dma-slot espdma-regs-sz encode-sbus-reg
    install-child-open
    install-child-unit-sbus
    install-child-dma
    new-device
      " esp" device-name
      " scsi" device-type
      ss600mp-esp dma-slot h# 40 encode-sbus-reg
      sun4d? if
        3 sbus-intr
      else
        h# 24 encode-int 0 encode-int encode+ " intr" property
      then
      dma-clock encode-int " clock-frequency" property
      " esp" run-fcode-module drop
    finish-device
  finish-device
;

\ There the Ethernet chip only reaches the memory of its lebuffer
: sbus-setup-lebuffer ( slot -- )
  to dma-slot
  " lebuffer" sbus-has-child? if exit then
  enter-sbus
  new-device
    " lebuffer" device-name
    lebuffer-offset dma-slot lebuffer-size encode-sbus-reg
    h# 3f encode-int " burst-sizes" property
    install-child-open
    install-child-unit-sbus
    new-device
      " le" device-name
      " network" device-type
      ss600mp-le dma-slot le-regs-sz encode-sbus-reg
      5 encode-int " busmaster-regval" property
      sun4d? if
        4 sbus-intr
      else
        le-intr encode-int 0 encode-int encode+ " intr" property
      then
      " le" encode-string " alias" property
    finish-device
  finish-device
;

: sbus-sun4d-init ( -- )
  0 d# 40000000 sbus-setup-dma-esp
  0 sbus-setup-lebuffer
;

\ QEMU has no lebuffer there, but the DMA controller of other machines
: sbus-600mp-init ( -- )
  " espdma" delete-child
  h# f d# 25000000 sbus-setup-dma-esp
  lebuffer-offset h# f sbus-answers? if
    " ledma" delete-child
    h# f sbus-setup-lebuffer
  else
    h# f ss600mp-le ss600mp-ledma sbus-setup-le
  then
;

\ -------------------------------------------------------------------------
\ Platform detection, SBus ranges setup, and slot probing
\ -------------------------------------------------------------------------

0 value sr-buf
0 value sr-len

\ The smaller machines have five slots, from 30000000 on. The SS-5 has one
\ more before them, so the devices on its board have higher slot numbers.
0 value slots-before

: sbus-set-slots ( -- )
  sbus-mach-id ss5-id = sbus-mach-id js1-id = or 0= if 1 else 0 then
  to slots-before
;

0 value sr-slot
0 value sr-phi
0 value sr-plo

: append-sbus-range ( slot parent.hi parent.lo -- )
  to sr-plo to sr-phi to sr-slot
  sr-slot encode-int                   ( addr len )
  0       encode-int encode+           ( child.lo = 0 )
  sr-phi  encode-int encode+           ( parent.hi )
  sr-plo  encode-int encode+           ( parent.lo )
  sun4c? if sun4c-slot-size else sbus-slot-size then
  encode-int encode+                   ( size )
  sr-len if
    sr-buf sr-len 2swap encode+
  then
  to sr-len to sr-buf
;

: sbus-build-ranges ( -- )
  " ranges" has-prop? if exit then
  0 to sr-buf
  0 to sr-len
  sun4c? if
    4 0 do
      i 1 sun4c-sbus i sun4c-slot-size * + append-sbus-range
    loop
    sr-buf sr-len " ranges" property exit
  then
  sbus-mach-id d# 64 >= if
    0 h# 0e h# 00000000 append-sbus-range
    1 h# 0e h# 10000000 append-sbus-range
    2 h# 0e h# 20000000 append-sbus-range
    3 h# 0e h# 30000000 append-sbus-range
    sbus-mach-id ss20-id = if h# e h# 0e h# e0000000 append-sbus-range then
    h# f h# 0e h# f0000000 append-sbus-range
  else
    6 slots-before do
      i slots-before - 0 i 2+ d# 28 lshift append-sbus-range
    loop
  then
  sr-buf sr-len " ranges" property
;

0 value sc-lo
0 value sc-hi

: sbus-init-controller ( -- )
  " name" has-prop? 0= if
    " sbus" device-name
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
  " clock-frequency" has-prop? 0= if
    sbus-clk-freq encode-int " clock-frequency" property
  then
  " slot-address-bits" has-prop? 0= if
    h# 1c encode-int " slot-address-bits" property
  then
  " burst-sizes" has-prop? 0= if
    h# 3f encode-int " burst-sizes" property
  then

  sbus-build-ranges
  sun4c? sun4d? or if exit then

  " reg" cur-phandle ?dup if
    get-package-property 0= if
      dup d# 12 >= if
        decode-int to sc-hi
        decode-int to sc-lo
        2drop
      else
        2drop
        0 to sc-lo 0 to sc-hi
      then
    else
      0 to sc-lo 0 to sc-hi
    then
  else
    0 to sc-lo 0 to sc-hi
  then

  sc-lo 0= sc-hi 0= and if
    " /iommu" do-find-dev if
      " reg" rot get-package-property 0= if
        dup 8 >= if
          decode-int to sc-hi
          decode-int h# 1000 + u32-mask and to sc-lo
        then
        2drop
      then
    then
  then

  sc-lo 0= sc-hi 0= and if
    sbus-mach-id d# 64 >= if
      h# 0f to sc-hi
      h# e0001000 to sc-lo
    else
      0 to sc-hi
      h# 10001000 to sc-lo
    then
  then

  " reg" has-prop? 0= if
    sc-lo sc-hi sbus-regs-sz encode-sbus-reg
  then

  " address" has-prop? 0= if
    sc-lo sc-hi sbus-regs-sz host-map-in
    dup encode-int " address" property drop
  then
;

: #sbus-slots ( -- n )
  sun4c? sun4d? or if 4 exit then
  sbus-mach-id d# 64 >= if sbus-slots else 6 slots-before - then
;

: sbus-probe-slot-rom ( slot -- )
  0 swap sbus-slot-buf fmt-sbus-unit  ( str len )
  push-sbus-context
  0 0 2over 2dup probe-self-sbus
  2drop
  pop-sbus-context
;

0 value sbus-probed-mask
0 value sbus-pl-ok?

: sbus-hex-digit ( ch -- n true | false )
  dup h# 30 >= over h# 39 <= and if h# 30 - true exit then
  dup h# 41 >= over h# 46 <= and if h# 37 - true exit then
  dup h# 61 >= over h# 66 <= and if h# 57 - true exit then
  drop false
;

: sbus-probe-sun4m ( slot -- )
  case
    2 of 2 sbus-probe-display-fallback endof
    h# e of sbus-mach-id ss20-id = if h# 10000 h# e sbus-dbri-init then endof
    h# f of
      sbus-mach-id ss600mp-id = if sbus-600mp-init exit then
      h# f 0 sbus-macio-init
      bpp-offset-sun4m h# f sbus-bpp-init
      sbus-mach-id ss10-id = if h# 08010000 h# f sbus-dbri-init then
    endof
  endcase
;

\ With the slot numbers of the SS-5
: sbus-probe-small ( slot -- )
  dup slots-before +                   ( slot ss5-slot )
  case
    3 of
      dup sbus-probe-display-fallback
      sbus-mach-id voyager-id = if h# 10000 over sbus-dbri-init then
    endof
    4 of
      sbus-mach-id case
        ss5-id of dup sbus-cs4231-init dup sbus-apc-init endof
        ss4-id of
          \ Not every SS-4 has sound
          cs4231-offset over sbus-peek if drop dup sbus-cs4231-init then
          dup sbus-apc-init
        endof
        js1-id of dup sbus-cs4231-init endof
        over sbus-probe-display-fallback
      endcase
    endof
    5 of
      sbus-mach-id js1-id = if
        dup h# 08c00000 h# 08400010 sbus-setup-le
      else
        dup h# 08000000 sbus-macio-init
        bpp-offset over sbus-bpp-init
        sbus-mach-id voyager-id = if dup sbus-pmc-init then
      then
    endof
  endcase
  drop
;

: sbus-probe-slot ( slot -- )
  dup 0< over #sbus-slots >= or if drop exit then
  1 over lshift
  sbus-probed-mask over and if 2drop exit then
  sbus-probed-mask or to sbus-probed-mask

  sun4c? if
    dup 0= if drop sbus-sun4c-init exit then
    dup sbus-probe-slot-rom
    sbus-probe-fcode? if drop else sbus-probe-display-fallback then
    exit
  then

  sun4d? if
    dup sbus-probe-slot-rom
    sbus-probe-fcode? if drop exit then
    ?dup if sbus-probe-display-fallback else sbus-sun4d-init then
    exit
  then

  dup sbus-probe-slot-rom
  sbus-probe-fcode? if drop exit then
  sbus-mach-id d# 64 >= if sbus-probe-sun4m else sbus-probe-small then
;

: sbus-probe-slots ( -- )
  0 to sbus-probed-mask
  false to sbus-pl-ok?
  " sbus-probe-list" $find if
    execute
    dup 0> if
      true to sbus-pl-ok?
      bounds ?do
        i c@ sbus-hex-digit if
          sbus-probe-slot
        then
      loop
    else
      2drop
    then
  else
    2drop
  then
  sbus-pl-ok? 0= if
    0 sbus-probe-slot
    1 sbus-probe-slot
    2 sbus-probe-slot
    3 sbus-probe-slot
  then
  sun4c? sun4d? or if 0 sbus-probe-slot exit then
  \ Probe built-in motherboard slots if not already covered by sbus-probe-list
  sbus-mach-id d# 64 >= if
    sbus-mach-id ss20-id = if h# e sbus-probe-slot then
    h# f sbus-probe-slot
  else
    6 4 do i slots-before - sbus-probe-slot loop
  then
;

\ The user can probe a slot again, for example after inserting a card
: probe-slot ( slot# -- )
  1 over lshift invert sbus-probed-mask and to sbus-probed-mask
  sbus-probe-slot
;

\ A kernel that has ended may leave the chips on the board running. Keep them in
\ reset, as they must not use its addresses any more. The drivers end that.
\ There may be no current instance, which decode-phys would need.
: stop-dma ( ph -- )
  " reg" rot get-package-property if exit then
  decode-int >r decode-int nip nip r>  ( offset slot )
  4 sbus-map-in                        ( virt )
  dup rl@ h# 80 or over rl!
  4 sbus-map-out
;

: dma-node? ( ph -- flag )
  >r false
  " name" r> get-package-property 0= if
    decode-string 2swap 2drop          ( false name$ )
    2dup " espdma" rot over = if comp 0= else 2drop drop false then >r
    2dup " ledma" rot over = if comp 0= else 2drop drop false then >r
    " dma" rot over = if comp 0= else 2drop drop false then
    r> or r> or or
  then
;

: sbus-stop ( -- )
  sbus$ do-find-dev 0= if exit then
  child
  begin ?dup while
    dup dma-node? if dup stop-dma then
    peer
  repeat
;

: sbus-install-commands ( -- )
  ['] sbus-stop        " (sbus-stop)" install-user-word
  ['] probe-slot       " probe-slot" install-user-word
  ['] sbus-probe-slots " probe-sbus" install-user-word
;

: sbus-detect-machine ( -- )
  " machine-id" prop-int? if
    to sbus-mach-id
  else
    fw-cfg-i16-xt ?dup if
      fw-cfg-machine-id swap execute to sbus-mach-id
    then
  then
;

0 value sbus-init-saved-pkg

: sbus-init ( -- )
  active-pkg-xt ?dup if execute else 0 then to sbus-init-saved-pkg
  " /io-unit" do-find-dev if drop true to sun4d? then
  iommu$ do-find-dev if drop else true to sun4c? then
  sbus$ do-find-dev if
    set-active-pkg
  then
  sbus-detect-machine
  sbus-set-slots
  sbus-init-controller
  sbus-install-compat-words
  sbus-install-commands

  sbus-probe-slots
  sbus-init-saved-pkg set-active-pkg
;

sbus-init

end0
