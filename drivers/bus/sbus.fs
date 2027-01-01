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
h# 40       constant cs4231-regs-sz
5           constant cs4231-intr

h# 0c800000 constant bpp-offset
h# 1c       constant bpp-regs-sz
h# 33       constant bpp-intr

h# 00400000 constant macio-espdma
h# 00800000 constant macio-esp
h# 00c00000 constant macio-le
h# 00400010 constant macio-ledma

h# 00081000 constant ss600mp-espdma
h# 00080000 constant ss600mp-esp
h# 00060000 constant ss600mp-le
h# 00081010 constant ss600mp-ledma

d# 38       constant js1-id              \ JavaStation-1, without SCSI

h# 00040000 constant lebuffer-offset
h# 00020000 constant lebuffer-size

h# 10       constant espdma-regs-sz
h# 10       constant esp-regs-sz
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
  disp-name disp-name-len run-fcode-module drop
  finish-device
  pop-sbus-context
;

\ CS4231 Audio (SUNW,CS4231)
0 value cs-slot

: sbus-cs4231-init ( slot -- )
  to cs-slot
  sbus$ do-find-dev 0= if exit then
  set-active-pkg
  " /iommu/sbus/SUNW,CS4231" " SUNW,CS4231" enter-or-create-child >r
  " serial" device-type
  cs4231-offset cs-slot cs4231-regs-sz encode-sbus-reg
  cs4231-intr encode-int 0 encode-int encode+ " intr" property
  cs4231-intr encode-int " interrupts" property
  r> leave-child
  " /iommu/sbus/SUNW,CS4231" " audio" set-alias
;

\ APC Power Management
0 value apc-slot
0 value apc-base

: sbus-apc-init ( slot base -- )
  to apc-base
  to apc-slot
  sbus$ do-find-dev 0= if exit then
  set-active-pkg
  " /iommu/sbus/power-management" " power-management" enter-or-create-child >r
  apc-base apc-slot apc-regs-sz encode-sbus-reg
  r> leave-child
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

\ sun4d: the Ethernet chip only reaches the memory of its lebuffer
: sbus-sun4d-init ( -- )
  sbus$ do-find-dev 0= if exit then
  set-active-pkg
  new-device
    " dma" device-name
    ss600mp-espdma 0 espdma-regs-sz encode-sbus-reg
    install-child-open
    install-child-unit-sbus
    install-child-dma
    new-device
      " esp" device-name
      " scsi" device-type
      ss600mp-esp 0 h# 40 encode-sbus-reg
      5 encode-int 0 encode-int encode+ " intr" property
      3 encode-int " interrupts" property
      d# 40000000 encode-int " clock-frequency" property
      " esp" run-fcode-module drop
    finish-device
  finish-device
  new-device
    " lebuffer" device-name
    lebuffer-offset 0 lebuffer-size encode-sbus-reg
    h# 3f encode-int " burst-sizes" property
    install-child-open
    install-child-unit-sbus
    new-device
      " le" device-name
      " network" device-type
      ss600mp-le 0 le-regs-sz encode-sbus-reg
      5 encode-int " busmaster-regval" property
      7 encode-int 0 encode-int encode+ " intr" property
      4 encode-int " interrupts" property
    finish-device
  finish-device
;

\ -------------------------------------------------------------------------
\ Platform detection, SBus ranges setup, and slot probing
\ -------------------------------------------------------------------------

0 value sr-buf
0 value sr-len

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
    h# f h# 0e h# f0000000 append-sbus-range
  else
    0 0 h# 20000000 append-sbus-range
    1 0 h# 30000000 append-sbus-range
    2 0 h# 40000000 append-sbus-range
    3 0 h# 50000000 append-sbus-range
    4 0 h# 60000000 append-sbus-range
    5 0 h# 70000000 append-sbus-range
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

: sbus-probe-slot ( slot -- )
  dup 0< over sun4c? sun4d? or if 4 else sbus-slots then >= or if drop exit then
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
  sbus-probe-fcode? 0= if
    sbus-mach-id d# 66 = if
      case
        2 of 2 sbus-probe-display-fallback endof
        h# f of
          h# f ss600mp-esp ss600mp-espdma sbus-setup-esp
          h# f ss600mp-le  ss600mp-ledma  sbus-setup-le
          h# f apc-offset sbus-apc-init
        endof
      endcase
    else
      sbus-mach-id d# 64 = sbus-mach-id d# 65 = or if
        case
          2 of 2 sbus-probe-display-fallback endof
          h# f of h# f 0 sbus-macio-init h# f apc-offset sbus-apc-init endof
        endcase
      else
        case
          3 of 3 sbus-probe-display-fallback endof
          4 of
            4 sbus-cs4231-init
            sbus-mach-id js1-id <> if 4 apc-offset sbus-apc-init then
          endof
          5 of
            sbus-mach-id js1-id = if
              5 h# 08c00000 h# 08400010 sbus-setup-le
            else
              5 h# 08000000 sbus-macio-init
            then
          endof
        endcase
      then
    then
  else
    drop
  then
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
    h# f sbus-probe-slot
  else
    4 sbus-probe-slot
    5 sbus-probe-slot
  then
;

\ The user can probe a slot again, for example after inserting a card
: probe-slot ( slot# -- )
  1 over lshift invert sbus-probed-mask and to sbus-probed-mask
  sbus-probe-slot
;

: sbus-install-commands ( -- )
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
  sbus-init-controller
  sbus-install-compat-words
  sbus-install-commands

  sbus-probe-slots
  sbus-init-saved-pkg set-active-pkg
;

sbus-init

end0
