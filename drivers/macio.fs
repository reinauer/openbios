\ tag: PowerPC MacIO (Heathrow / Paddington / KeyLargo) I/O controller driver
\
\ FCode bus driver for Apple MacIO controllers on OldWorld (Heathrow /
\ Paddington) and NewWorld (KeyLargo) PowerMac systems. Provides decode-unit,
\ encode-unit, map-in/map-out, and parent DMA relays; probes OpenPIC,
\ GPIO, ESCC/ESCC-legacy serial ports, MacIO ATA/IDE channels, CHRP NVRAM
\ (+ arch-nvram hooks), UniNorth (/uni-n), and VIA-CUDA / VIA-PMU nodes.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver (drivers/macio.c):
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ MacIO register offsets and sizes (drivers/macio.h, macio.c)
\ -------------------------------------------------------------------------

h# 00040000 constant io-openpic-offset
h# 00040000 constant io-openpic-size

h# 00012000 constant io-escc-leg-offset
h# 00001000 constant io-escc-leg-size
h# 00013000 constant io-escc-offset
h# 00001000 constant io-escc-size

h# 00016000 constant io-via-offset
h# 00002000 constant io-via-size

h# 00020000 constant io-ata-offset
h# 00001000 constant io-ata-stride
h# 00008b00 constant io-ata-dbdma-off
h# 00000200 constant io-ata-dbdma-sz

h# 00060000 constant ow-nvram-offset
h# 00020000 constant ow-nvram-size
4           constant ow-nvram-shift

h# fff04000 constant nw-nvram-offset
h# 00004000 constant nw-nvram-size

\ QEMU fw_cfg selectors (include/arch/common/fw_cfg.h)
h# 0006     constant fw-cfg-machine-id
h# 8008     constant fw-cfg-ppc-nvram-addr
h# 800a     constant fw-cfg-ppc-nvram-flat
h# 800b     constant fw-cfg-ppc-viaconfig

1           constant arch-mac99
2           constant arch-heathrow
3           constant arch-mac99-u3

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
" (property)"         (find-xt) value (property)-xt
" (is-user-word)"     (find-xt) value is-user-word-xt
" is-call-parent"     (find-xt) value is-call-parent-xt
" is-open"            (find-xt) value is-open-xt
" open-dev"           (find-xt) value open-dev-xt
" fw-cfg-read-i16"    (find-xt) value fw-cfg-i16-xt
" fw-cfg-read-i32"    (find-xt) value fw-cfg-i32-xt
" (nvconf-init)"      (find-xt) value nvconf-init-xt
" (ide-probe-chan)"   (find-xt) value ide-probe-chan-xt
" evaluate"           (find-xt) value evaluate-xt

\ -------------------------------------------------------------------------
\ Global MacIO state & dedicated static-buffer-safe path storage
\ -------------------------------------------------------------------------

0 value macio-ph
0 value macio-base
false value macio-ow?
false value macio-pmu?
false value macio-adb?

0 value macio-nv-virt
0 value macio-nv-off
0 value macio-nv-sz
0 value macio-nv-shift
0 value macio-nv-bytes

\ Dedicated path buffers so pocket overwrites inside get-package-path or
\ eval-fcode-module never corrupt the stored MacIO path.
create macio-path-buf  d# 128 allot
0 value macio-path-len

create child-path-buf d# 160 allot
0 value child-path-len

create nv-path-buf    d# 128 allot
0 value nv-path-len

create macio-unit-buf d# 16 allot

\ -------------------------------------------------------------------------
\ Package, path, and property helpers
\ -------------------------------------------------------------------------

\ Always check active-package first so new-device children resolve accurately
\ even when my-self is non-zero (e.g. opened on "/").
: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if
    execute ?dup if exit then
  then
  my-self ?dup if
    ihandle>phandle
  else
    0
  then
;

: set-active-pkg ( ph -- )
  active-pkg!-xt ?dup if execute else drop then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if execute else 2drop false then
;

: do-eval ( str len -- )
  evaluate-xt ?dup if execute else 2drop then
;

: eval-mod? ( str len -- found? )
  eval-mod-xt ?dup if execute else 2drop false then
;

: set-node-prop ( prop-addr prop-len name-str name-len ph -- )
  (property)-xt ?dup if execute else drop 2drop 2drop then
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

: macio-path-store ( str len -- )
  d# 127 min dup to macio-path-len
  macio-path-buf swap move
  0 macio-path-buf macio-path-len + c!
;

: macio-path@ ( -- str len )
  macio-path-buf macio-path-len
;

0 value mcp-slen
0 value mcp-blen

: make-child-path ( base-str base-len suffix-str suffix-len -- str len )
  d# 159 min to mcp-slen               ( base-str base-len sfx-str )
  >r d# 159 mcp-slen - min to mcp-blen ( base-str  R: sfx-str )
  child-path-buf mcp-blen move
  r> child-path-buf mcp-blen + mcp-slen move
  mcp-blen mcp-slen + to child-path-len
  0 child-path-buf child-path-len + c!
  child-path-buf child-path-len
;

: nv-path-store ( str len -- )
  d# 127 min dup to nv-path-len
  nv-path-buf swap move
  0 nv-path-buf nv-path-len + c!
;

0 value sa-alias
0 value sa-alen

: set-alias ( path-str path-len alias-str alias-len -- )
  to sa-alen to sa-alias
  " /aliases" do-find-dev if
    >r encode-string sa-alias sa-alen r> set-node-prop
  else
    2drop
  then
;

: do-is-open ( -- )
  is-open-xt ?dup if
    execute
  else
    " : open true ; : close ;" do-eval
  then
;

: install-dma-relays ( -- )
  is-call-parent-xt ?dup if
    " dma-alloc"   2 pick execute
    " dma-free"    2 pick execute
    " dma-map-in"  2 pick execute
    " dma-map-out" 2 pick execute
    " dma-sync"    2 pick execute
    drop
  then
;

\ -------------------------------------------------------------------------
\ MacIO bus methods (IEEE 1275 unit-address & MMIO mapping)
\ -------------------------------------------------------------------------

0 value du-ptr
0 value du-end

: hex-digit? ( ch -- n true | false )
  dup h# 30 >= over h# 39 <= and if h# 30 - true exit then
  dup h# 41 >= over h# 46 <= and if h# 37 - true exit then
  dup h# 61 >= over h# 66 <= and if h# 57 - true exit then
  drop false
;

: macio-du-peek ( -- ch | -1 )
  du-ptr du-end u< if du-ptr c@ else -1 then
;

external

: open ( -- flag )
  true
;

: close ( -- )
;

: decode-unit ( str len -- addr )
  over + to du-end
  to du-ptr
  0
  begin
    macio-du-peek dup -1 <> if
      hex-digit?
    else
      drop false
    then
  while
    swap 4 lshift or
    du-ptr 1+ to du-ptr
  repeat
;

: encode-unit ( addr -- str len )
  base @ >r hex
  <# u#s u#>
  r> base !
  d# 15 min tuck macio-unit-buf swap move
  macio-unit-buf swap
;

: map-in ( offs size -- virt )
  drop macio-base +
;

: map-out ( virt size -- )
  2drop
;

headerless

\ -------------------------------------------------------------------------
\ Platform detection & MacIO BAR base resolution
\ -------------------------------------------------------------------------

: detect-macio-model ( -- )
  fw-cfg-i16-xt ?dup if
    fw-cfg-machine-id swap execute
    arch-heathrow = to macio-ow?
  else
    " device-id" prop-int? if
      dup h# 10 = swap h# 17 = or to macio-ow?
    else
      false to macio-ow?
    then
  then

  macio-ow? if
    false to macio-pmu?
    true  to macio-adb?
  else
    fw-cfg-i32-xt ?dup if
      fw-cfg-ppc-viaconfig swap execute
      dup 0<> to macio-pmu?
      dup 0= swap 2 = or to macio-adb?
    else
      true to macio-pmu?
      false to macio-adb?
    then
  then
;

0 value rmb-hi
0 value rmb-lo

: resolve-macio-base ( -- phys )
  " AAPL,address" prop-int? if
    ?dup if exit then
  then

  " assigned-addresses" cur-phandle ?dup if
    get-package-property 0= if
      begin dup d# 20 >= while
        decode-int to rmb-hi
        decode-int drop                \ mid
        decode-int to rmb-lo           \ lo
        decode-int drop                \ size.hi
        decode-int drop                \ size.lo
        rmb-hi h# ff and h# 10 = if
          2drop
          rmb-lo h# 0f invert and exit
        then
      repeat
      2drop
    then
  then

  " reg" cur-phandle ?dup if
    get-package-property 0= if
      begin dup d# 20 >= while
        decode-int to rmb-hi
        decode-int drop
        decode-int to rmb-lo
        decode-int drop
        decode-int drop
        rmb-hi h# ff and h# 10 = rmb-lo 0<> and if
          2drop
          rmb-lo h# 0f invert and exit
        then
      repeat
      2drop
    then
  then

  h# 80800000
;

\ -------------------------------------------------------------------------
\ UniNorth (/uni-n) root node creation on NewWorld platforms
\ -------------------------------------------------------------------------

0 value unin-save-ph

: macio-ensure-unin ( -- )
  macio-ow? if exit then
  " /uni-n" do-find-dev if
    drop exit
  then
  " /" do-find-dev 0= if exit then
  cur-phandle to unin-save-ph
  set-active-pkg

  new-device
  " uni-n" device-name
  " memory-controller" device-type
  " uni-north" encode-string " compatible" property
  7 encode-int " device-rev" property
  h# f8000000 encode-int h# 01000000 encode-int encode+ " reg" property
  finish-device

  unin-save-ph set-active-pkg
;

\ -------------------------------------------------------------------------
\ OpenPIC interrupt controller (KeyLargo NewWorld)
\ -------------------------------------------------------------------------

: macio-openpic-init ( -- )
  new-device
  " interrupt-controller" device-name
  " open-pic" device-type
  " chrp,open-pic" encode-string " compatible" property
  0 0 " built-in" property
  io-openpic-offset encode-int io-openpic-size encode-int encode+ " reg" property
  2 encode-int " #interrupt-cells" property
  0 encode-int " #address-cells" property
  0 0 " interrupt-controller" property
  d# 4166666 encode-int " clock-frequency" property
  finish-device
;

\ -------------------------------------------------------------------------
\ MacIO GPIO (KeyLargo PMU)
\ -------------------------------------------------------------------------

: macio-gpio-init ( -- )
  new-device
  " gpio" device-name
  " gpio" device-type
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  " mac-io-gpio" encode-string " compatible" property
  h# 50 encode-int h# 30 encode-int encode+ " reg" property

  new-device
  " extint-gpio1" device-name
  h# 2f encode-int 1 encode-int encode+ " interrupts" property
  h# 09 encode-int " reg" property
  " keywest-gpio1" encode-string " gpio" encode-string encode+
  " compatible" property
  finish-device

  new-device
  " programmer-switch" device-name
  " programmer-switch" device-type
  h# 37 encode-int 0 encode-int encode+ " interrupts" property
  finish-device

  finish-device
;

\ -------------------------------------------------------------------------
\ CHRP NVRAM + arch-nvram hooks (OldWorld Heathrow MacIO NVRAM)
\ -------------------------------------------------------------------------

: macio-nv-arch-size ( -- size )
  macio-nv-bytes
;

0 value nvg-buf

: macio-nv-arch-get ( buf -- )
  to nvg-buf
  macio-nv-bytes 0 ?do
    macio-nv-virt i macio-nv-shift lshift + rb@
    nvg-buf i + c!
  loop
;

: macio-nv-arch-put ( buf -- )
  to nvg-buf
  macio-nv-bytes 0 ?do
    nvg-buf i + c@
    macio-nv-virt i macio-nv-shift lshift + rb!
  loop
;

: register-arch-nvram-hooks ( -- )
  " (arch-nvram-size)" $find if
    drop exit
  then
  2drop
  is-user-word-xt ?dup if
    " (arch-nvram-size)" ['] macio-nv-arch-size 3 pick execute
    " (arch-nvram-get)"  ['] macio-nv-arch-get  3 pick execute
    " (arch-nvram-put)"  ['] macio-nv-arch-put  3 pick execute
    drop
  then
;

0 value nv-node-ph

: macio-nvram-init ( -- )
  macio-ow? if
    ow-nvram-shift to macio-nv-shift
    ow-nvram-size  to macio-nv-sz
    fw-cfg-i32-xt ?dup if
      fw-cfg-ppc-nvram-addr swap execute
      dup 0= if drop ow-nvram-offset then
    else
      ow-nvram-offset
    then
    to macio-nv-off
  else
    fw-cfg-i32-xt ?dup if
      fw-cfg-ppc-nvram-flat swap execute
      if 0 else 1 then
    else
      1
    then
    to macio-nv-shift
    nw-nvram-size to macio-nv-sz
    fw-cfg-i32-xt ?dup if
      fw-cfg-ppc-nvram-addr swap execute
      dup 0= if drop nw-nvram-offset then
    else
      nw-nvram-offset
    then
    to macio-nv-off
  then

  macio-nv-sz macio-nv-shift rshift to macio-nv-bytes
  macio-ow? if
    macio-base macio-nv-off +
  else
    macio-nv-off
  then
  to macio-nv-virt

  register-arch-nvram-hooks

  new-device
  cur-phandle to nv-node-ph
  " nvram" eval-mod? 0= if
    " nvram" device-name
  then
  macio-nv-bytes encode-int " #bytes" property
  macio-nv-off encode-int macio-nv-sz encode-int encode+ " reg" property
  " nvram" device-type
  macio-ow? 0= if
    " nvram,flash" encode-string " compatible" property
  then

  \ Copy NVRAM node path into dedicated buffer before open-dev touches pocket
  get-pkg-path-xt ?dup if
    nv-node-ph swap execute nv-path-store
  else
    macio-path@ " /nvram" make-child-path nv-path-store
  then

  finish-device

  " (nvconf-init)" $find if execute else 2drop then

  open-dev-xt ?dup if
    nv-path-buf nv-path-len rot execute ?dup if
      " /chosen" do-find-dev if
        >r encode-int " nvram" r> set-node-prop
      else
        drop
      then
    then
  then

  nv-path-buf nv-path-len " nvram" set-alias
;

0 value nv-save-ph

: macio-ensure-nvram ( -- )
  " /nvram" do-find-dev if
    drop exit
  then
  " /" do-find-dev 0= if exit then
  cur-phandle to nv-save-ph
  set-active-pkg
  macio-nvram-init
  nv-save-ph set-active-pkg
;

\ -------------------------------------------------------------------------
\ ESCC & ESCC-legacy serial ports (delegates channel init to "escc")
\ -------------------------------------------------------------------------

0 value es-num
0 value es-idx
0 value es-leg?
0 value es-base
0 value es-r0
0 value es-r1
0 value es-r2
0 value es-db0
0 value es-db1
0 value es-compat-n

create escc-sfx-buf d# 16 allot

: macio-escc-add-channel ( ch-char esnum -- )
  to es-num                            ( ch-char )
  es-num case
    2 of 1 to es-idx false to es-leg? endof
    3 of 0 to es-idx false to es-leg? endof
    4 of 1 to es-idx true  to es-leg? endof
    5 of 0 to es-idx true  to es-leg? endof
    drop exit
  endcase

  " ch-a" escc-sfx-buf swap move
  dup escc-sfx-buf 3 + c!              ( ch-char )

  es-idx 0= if
    6 to es-db0  7 to es-db1
  else
    4 to es-db0  5 to es-db1
  then

  es-leg? if
    io-escc-leg-offset to es-base
    es-idx 0= if
      0 to es-r0  4 to es-r1  8 to es-r2
    else
      2 to es-r0  6 to es-r1  h# 0a to es-r2
    then
  else
    io-escc-offset to es-base
    es-idx 0= if
      h# 00 to es-r0  h# 10 to es-r1  h# 40 to es-r2
    else
      h# 20 to es-r0  h# 30 to es-r1  h# 50 to es-r2
    then
  then

  new-device
  escc-sfx-buf 4 device-name
  " serial" device-type

  " chrp,es0" escc-sfx-buf swap move
  h# 30 es-num + escc-sfx-buf 7 + c!
  escc-sfx-buf 8 encode-string " compatible" property

  es-base es-r0 + encode-int 1 encode-int encode+
  es-base es-r1 + encode-int encode+ 1 encode-int encode+
  es-base es-r2 + encode-int encode+ 1 encode-int encode+
  h# 8000 es-db0 h# 100 * + encode-int encode+ h# 100 encode-int encode+
  h# 8000 es-db1 h# 100 * + encode-int encode+ h# 100 encode-int encode+
  " reg" property

  macio-base es-base + es-r0 +
  dup encode-int " address" property
  macio-ow? if
    encode-int " AAPL,address" property
    h# 10 es-idx - encode-int " AAPL,interrupts" property
  else
    drop
    h# 24 es-idx + encode-int
    1 encode-int encode+
    es-db0 encode-int encode+
    0 encode-int encode+
    es-db1 encode-int encode+
    0 encode-int encode+
    " interrupts" property
  then

  0 encode-int " slot-names" property

  " escc" eval-mod? drop
  finish-device

  \ Register /aliases/scca, /aliases/sccb (and OldWorld ttya/ttyb)
  \ from dedicated macio-path-buf instead of volatile pocket.
  es-leg? 0= if
    dup                                ( ch-char ch-char )
    " /escc/ch-a" escc-sfx-buf swap move
    escc-sfx-buf 9 + c!                ( ch-char )
    macio-path@ escc-sfx-buf d# 10 make-child-path ( ch-char pstr plen )
    2 pick                             ( ch-char pstr plen ch-char )
    " scca" escc-sfx-buf swap move
    escc-sfx-buf 3 + c!                ( ch-char pstr plen )
    2dup escc-sfx-buf 4 set-alias
    macio-ow? if
      rot                              ( pstr plen ch-char )
      " ttya" escc-sfx-buf swap move
      escc-sfx-buf 3 + c!              ( pstr plen )
      escc-sfx-buf 4 set-alias
    else
      2drop drop
    then
  else
    drop
  then
;

: macio-escc-init ( -- )
  new-device
  " escc" device-name
  1 encode-int " #address-cells" property
  io-escc-offset encode-int io-escc-size encode-int encode+ " reg" property
  " escc" device-type
  " escc" encode-string " CHRP,es0" encode-string encode+ " compatible" property
  0 0 " ranges" property
  do-is-open
  h# 61 2 macio-escc-add-channel
  h# 62 3 macio-escc-add-channel
  finish-device

  new-device
  " escc-legacy" device-name
  1 encode-int " #address-cells" property
  io-escc-leg-offset encode-int io-escc-leg-size encode-int encode+ " reg" property
  " escc-legacy" device-type
  " chrp,es1" encode-string " compatible" property
  0 0 " ranges" property
  do-is-open
  h# 61 4 macio-escc-add-channel
  h# 62 5 macio-escc-add-channel
  finish-device
;

\ -------------------------------------------------------------------------
\ MacIO ATA / IDE channels (delegates drive probing to "ide")
\ -------------------------------------------------------------------------

0 value ide-ch
0 value ide-regbase
0 value ide-dbdma

: macio-probe-ide-channels ( -- )
  2 0 do
    i to ide-ch
    io-ata-offset ide-ch io-ata-stride * + to ide-regbase
    io-ata-dbdma-off ide-ch io-ata-dbdma-sz * + to ide-dbdma

    new-device
    " ata-3" device-name
    " ide" device-type
    1 encode-int " #address-cells" property
    0 encode-int " #size-cells" property
    macio-ow? if " heathrow-ata" else " keylargo-ata" then
    encode-string " compatible" property
    ide-ch 0= if " ata-3" else " ata-4" then
    encode-string " model" property
    " ata" encode-string " AAPL,connector" property
    1 encode-int " mmio?" property
    4 encode-int " reg-shift" property
    ide-ch encode-int " AAPL,bus-id" property

    h# 526 encode-int
    h# 85  encode-int encode+
    h# 25  encode-int encode+
    h# 25  encode-int encode+
    h# 25  encode-int encode+
    0      encode-int encode+
    0      encode-int encode+
    0      encode-int encode+
    " AAPL,pio-timing" property

    macio-ow? if
      ide-ch 0= if h# 0d encode-int 2 else h# 0e encode-int 3 then
      encode-int encode+ " AAPL,interrupts" property
      macio-base ide-regbase + encode-int
      macio-base ide-dbdma   + encode-int encode+ " AAPL,address" property
    else
      ide-ch 0= if
        h# 0d encode-int 1 encode-int encode+ 2
      else
        h# 0e encode-int 1 encode-int encode+ 3
      then
      encode-int encode+ 0 encode-int encode+ " interrupts" property
      2 encode-int " #interrupt-cells" property
    then

    ide-regbase encode-int io-ata-stride encode-int encode+
    ide-dbdma   encode-int encode+ io-ata-dbdma-sz encode-int encode+ " reg" property
    macio-base ide-regbase + encode-int " address" property

    ide-probe-chan-xt ?dup if
      execute
    else
      " ide" eval-mod? drop
    then
    finish-device
  loop
;

\ -------------------------------------------------------------------------
\ VIA-CUDA / VIA-PMU nodes (delegates to "cuda"/"pmu" modules when present,
\ otherwise installs Open Firmware RTC, power-mgt, and power/reset hooks)
\ -------------------------------------------------------------------------

create pmu-prim-info-bytes
  h# 00 c, h# 00 c, h# 00 c, h# ff c,
  h# 00 c, h# 00 c, h# 00 c, h# 2c c,
  h# 00 c, h# 03 c, h# 0d c, h# 40 c,
  h# 00 c, h# 01 c, h# e7 c, h# 05 c,
  h# 00 c, h# 00 c, h# 34 c, h# 00 c,
  h# 00 c, h# 00 c, h# 00 c, h# 00 c,
  h# 00 c, h# 00 c, h# 26 c, h# 0d c,
  h# 46 c, h# 00 c, h# 02 c, h# 78 c,
  h# 78 c, h# 3c c, h# 00 c,

0 value via-base

\ VIA register offsets (0x200 stride)
h# 0000 constant via-b
h# 1400 constant via-sr
h# 1600 constant via-acr
h# 1a00 constant via-ifr

h# 08 constant cuda-treq
h# 10 constant cuda-tack
h# 20 constant cuda-tip

h# 08 constant pmu-tack
h# 10 constant pmu-treq

h# 10 constant via-sr-out
h# 04 constant via-sr-int

: cuda-wait-sr ( -- )
  begin
    via-base via-ifr + rb@
    dup h# 7f and via-base via-ifr + rb!
    via-sr-int and
  until
;

: cuda-xfer-byte ( byte -- )
  cuda-wait-sr
  via-base via-sr + rb!
  via-base via-b + rb@ cuda-tack xor via-base via-b + rb!
;

create cuda-obuf d# 16 allot

: cuda-cmd ( cmd -- obuf-len )
  >r
  via-base via-acr + rb@ via-sr-out or via-base via-acr + rb!
  1 via-base via-sr + rb!              \ CUDA_PACKET = 1
  via-base via-b + rb@ cuda-tip invert and via-base via-b + rb!
  r> cuda-xfer-byte
  cuda-wait-sr
  via-base via-acr + rb@ via-sr-out invert and via-base via-acr + rb!
  via-base via-sr + rb@ drop
  via-base via-b + rb@ cuda-tip or cuda-tack or via-base via-b + rb!

  cuda-wait-sr
  via-base via-sr + rb@ drop
  via-base via-b + rb@ cuda-tip invert and via-base via-b + rb!
  0
  begin
    cuda-wait-sr
    via-base via-sr + rb@
    over d# 16 < if
      over cuda-obuf + c!
      1+
    else
      drop
    then
    via-base via-b + rb@ cuda-treq and if
      true
    else
      via-base via-b + rb@ cuda-tack xor via-base via-b + rb!
      false
    then
  until
  via-base via-b + rb@ cuda-tip or cuda-tack or via-base via-b + rb!
  cuda-wait-sr
  via-base via-sr + rb@ drop
;

: macio-cuda-poweroff ( -- )  h# 0a cuda-cmd drop ;
: macio-cuda-reset ( -- )     h# 11 cuda-cmd drop ;

: pmu-send-byte ( byte -- )
  via-base via-acr + rb@ via-sr-out or via-base via-acr + rb!
  via-base via-sr + rb!
  via-base via-b + rb@ pmu-treq invert and via-base via-b + rb!
  begin via-base via-b + rb@ pmu-tack and 0= until
  via-base via-b + rb@ pmu-treq or via-base via-b + rb!
  begin via-base via-b + rb@ pmu-tack and until
;

: pmu-recv-byte ( -- byte )
  via-base via-acr + rb@ via-sr-out invert and via-base via-acr + rb!
  via-base via-sr + rb@ drop
  via-base via-b + rb@ pmu-treq invert and via-base via-b + rb!
  begin via-base via-b + rb@ pmu-tack and 0= until
  via-base via-b + rb@ pmu-treq or via-base via-b + rb!
  begin via-base via-b + rb@ pmu-tack and until
  via-base via-sr + rb@
;

: macio-pmu-poweroff ( -- )
  h# 7e pmu-send-byte
;

: macio-pmu-reset ( -- )
  h# d0 pmu-send-byte
;

: install-power-reset-words ( pmu? -- )
  is-user-word-xt ?dup if
    swap if
      " power-off" ['] macio-pmu-poweroff 3 pick execute
      " reset-all" ['] macio-pmu-reset    3 pick execute
    else
      " power-off" ['] macio-cuda-poweroff 3 pick execute
      " reset-all" ['] macio-cuda-reset    3 pick execute
    then
    drop
  else
    drop
  then
;

: install-rtc-methods ( -- )
  " : open true ; : close ; : get-time 0 0 0 1 1 d# 2026 ; : set-time 3drop 3drop ;" do-eval
;

: macio-rtc-and-powermgt-init ( via-pfx via-plen pmu? -- )
  >r                                   ( via-pfx via-plen  R: pmu? )
  \ RTC child
  new-device
  " rtc" device-name
  " rtc" device-type
  r@ if " rtc,via-pmu" else " rtc" then encode-string " compatible" property
  install-rtc-methods
  finish-device

  " /rtc" make-child-path " rtc" set-alias

  \ Power management child
  new-device
  " power-mgt" device-name
  " power-mgt" device-type
  r@ if
    " via-pmu-99" encode-string " compatible" property
    " extint-gpio1" encode-string " registry-name" property
    pmu-prim-info-bytes d# 35 encode-bytes " prim-info" property
  else
    " min-consumption-pwm-led" encode-string " mgt-kind" property
    " cuda" encode-string " compatible" property
  then
  install-rtc-methods
  finish-device
  r> drop
;

: macio-via-cuda-init ( -- )
  macio-base io-via-offset + to via-base

  new-device
  " via-cuda" device-name
  " via-cuda" device-type
  " cuda" encode-string " compatible" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  io-via-offset encode-int io-via-size encode-int encode+ " reg" property
  via-base encode-int " address" property

  macio-ow? if
    h# 12 encode-int " AAPL,interrupts" property
  else
    h# 19 encode-int 0 encode-int encode+ " interrupts" property
    2 encode-int " #interrupt-cells" property
  then

  " cuda" eval-mod? 0= if
    do-is-open
    \ Initialize VIA B-side TREQ/TIP lines
    via-base via-b + rb@ cuda-treq or cuda-tip or via-base via-b + rb!
    macio-path@ " /via-cuda" make-child-path
    2dup " via-cuda" set-alias
    false macio-rtc-and-powermgt-init
    false install-power-reset-words
  then

  finish-device
;

: macio-via-pmu-init ( -- )
  macio-base io-via-offset + to via-base

  new-device
  " via-pmu" device-name
  " via-pmu" device-type
  " pmu" encode-string " compatible" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  io-via-offset encode-int io-via-size encode-int encode+ " reg" property
  h# 19 encode-int 1 encode-int encode+ " interrupts" property
  h# d0330c encode-int " pmu-version" property
  via-base encode-int " address" property

  " pmu" eval-mod? 0= if
    do-is-open
    macio-path@ " /via-pmu" make-child-path
    2dup " via-pmu" set-alias
    true macio-rtc-and-powermgt-init
    true install-power-reset-words
  then

  finish-device
;

\ -------------------------------------------------------------------------
\ MacIO controller initialization entry point
\ -------------------------------------------------------------------------

0 value mr-acc-a
0 value mr-acc-l
0 value mr-hi
0 value mr-mid
0 value mr-lo
0 value mr-sz

: macio-build-ranges ( -- )
  " ranges" has-prop? if exit then
  " assigned-addresses" cur-phandle ?dup 0= if drop exit then
  get-package-property if exit then
  0 to mr-acc-l
  begin dup d# 20 >= while
    decode-int to mr-hi
    decode-int to mr-mid
    decode-int to mr-lo
    decode-int drop
    decode-int to mr-sz
    0 encode-int
    mr-hi encode-int encode+
    mr-mid encode-int encode+
    mr-lo encode-int encode+
    mr-sz encode-int encode+
    mr-acc-l if
      mr-acc-a mr-acc-l 2swap encode+
    then
    to mr-acc-l to mr-acc-a
  repeat
  2drop
  mr-acc-l if
    mr-acc-a mr-acc-l " ranges" property
  then
;

: macio-set-identity ( -- )
  " mac-io" device-name
  " mac-io" device-type
  1 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  1 encode-int " #interrupt-cells" property
  " device-id" prop-int? if
    case
      h# 10 of
        " AAPL,343S1201" model
        " heathrow" encode-string " compatible" property
      endof
      h# 17 of
        " AAPL,343S1211" model
        " paddington" encode-string " heathrow" encode-string encode+
        " compatible" property
      endof
      h# 22 of
        " AAPL,Keylargo" model
        " Keylargo" encode-string " compatible" property
      endof
    endcase
  then
;

: macio-init ( -- )
  cur-phandle to macio-ph
  macio-set-identity
  macio-build-ranges
  detect-macio-model
  resolve-macio-base to macio-base

  \ Snapshot /pci/.../mac-io path into dedicated macio-path-buf before any
  \ child creation or eval-fcode-module call overwrites pocket.
  macio-ph ?dup if
    get-pkg-path-xt ?dup if
      execute macio-path-store
    else
      drop " /pci/mac-io" macio-path-store
    then
  else
    " /pci/mac-io" macio-path-store
  then

  install-dma-relays

  macio-ow? if
    macio-via-cuda-init
    macio-nvram-init
    macio-escc-init
    macio-probe-ide-channels
  else
    macio-pmu? if
      macio-gpio-init
      macio-via-pmu-init
    else
      macio-via-cuda-init
    then
    macio-escc-init
    macio-ensure-nvram
    macio-probe-ide-channels
    macio-openpic-init
    macio-ensure-unin
  then

  macio-path@ " mac-io" set-alias
;

macio-init

end0
