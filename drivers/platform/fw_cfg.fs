\ tag: QEMU fw_cfg firmware configuration device driver
\
\ Shared parameterized FCode driver for QEMU fw_cfg supporting both
\ MMIO (PPC, SPARC32) and PIO (SPARC64, x86, amd64), big-endian and
\ little-endian selectors, byte reads, and optional DMA transfers.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver: drivers/fw_cfg.c
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ -------------------------------------------------------------------------
\ fw_cfg selector and DMA constants (arch/common/fw_cfg.h)
\ -------------------------------------------------------------------------

h# 00 constant fw-cfg-signature
h# 01 constant fw-cfg-id
h# 02 constant fw-cfg-uuid
h# 03 constant fw-cfg-ram-size
h# 04 constant fw-cfg-nographic
h# 05 constant fw-cfg-nb-cpus
h# 06 constant fw-cfg-machine-id
h# 07 constant fw-cfg-kernel-addr
h# 08 constant fw-cfg-kernel-size
h# 09 constant fw-cfg-kernel-cmdline
h# 0a constant fw-cfg-initrd-addr
h# 0b constant fw-cfg-initrd-size
h# 0c constant fw-cfg-boot-device
h# 0d constant fw-cfg-numa
h# 0e constant fw-cfg-boot-menu
h# 0f constant fw-cfg-max-cpus
h# 10 constant fw-cfg-kernel-entry
h# 11 constant fw-cfg-kernel-data
h# 12 constant fw-cfg-initrd-data
h# 13 constant fw-cfg-cmdline-addr
h# 14 constant fw-cfg-cmdline-size
h# 15 constant fw-cfg-cmdline-data
h# 16 constant fw-cfg-setup-addr
h# 17 constant fw-cfg-setup-size
h# 18 constant fw-cfg-setup-data
h# 19 constant fw-cfg-file-dir
h# 20 constant fw-cfg-file-first
h# 8000 constant fw-cfg-arch-local
h# ffff constant fw-cfg-invalid

h# 02 constant fw-cfg-ver-dma
h# 01 constant fw-cfg-dma-error
h# 02 constant fw-cfg-dma-read-bit
h# 04 constant fw-cfg-dma-skip-bit
h# 08 constant fw-cfg-dma-select-bit
h# 10 constant fw-cfg-dma-write-bit

h# 510 constant def-fw-cfg-iobase

headerless

\ -------------------------------------------------------------------------
\ Dictionary lookups for optional bus I/O and DMA words
\ -------------------------------------------------------------------------

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" ioc@" (find-xt) value ioc@-xt
" iow!" (find-xt) value iow!-xt
" iol!" (find-xt) value iol!-xt
" active-package" (find-xt) value active-pkg-xt
" (dma-map-in)" (find-xt) value (dma-map-in)-xt

: do-ioc@ ( port -- val )
  ioc@-xt ?dup if execute else drop 0 then
;

: do-iow! ( val port -- )
  iow!-xt ?dup if execute else 2drop then
;

: do-iol! ( val port -- )
  iol!-xt ?dup if execute else 2drop then
;

\ -------------------------------------------------------------------------
\ Endianness and unaligned helpers
\ -------------------------------------------------------------------------

: host-bigendian? ( -- flag )
  2 alloc-mem
  1 over rw!
  dup rb@ 0=                           ( buf be? )
  swap 2 free-mem
;

host-bigendian? constant cpu-be?

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-l@ ( addr -- u32 )
  dup buf-le-w@ swap 2+ buf-le-w@ wljoin
;

: buf-be-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ swap bwjoin
;

: buf-be-l@ ( addr -- u32 )
  dup 3 + c@
  over 2 + c@
  2 pick 1+ c@
  3 pick c@
  bljoin nip
;

: buf-be-l! ( u32 addr -- )
  swap lbsplit                         ( addr b0 b1 b2 b3 )
  4 pick c!
  3 pick 1+ c!
  2 pick 2 + c!
  swap 3 + c!
;

: cstr-len ( addr max -- len )
  0 -rot
  begin dup 0> while
    over c@ 0= if 2drop exit then
    rot 1+ -rot
    swap 1+ swap 1-
  repeat
  2drop
;

: str=? ( a1 l1 a2 l2 -- flag )
  rot over <> if 2drop drop false exit then
  comp 0=
;

\ -------------------------------------------------------------------------
\ Parameterized hardware configuration state
\ -------------------------------------------------------------------------

0 value fw-ctl-addr                    \ selector register (MMIO virt or PIO port)
0 value fw-data-addr                   \ data register (MMIO virt or PIO port)
0 value fw-dma-addr                    \ DMA register (0 if disabled/unavailable)
false value fw-mmio?                   \ true = MMIO (rb@/rw!), false = PIO (ioc@/iow!)
false value fw-sel-be?                 \ true = big-endian selector write
false value fw-dma?                    \ true = QEMU fw_cfg DMA interface supported

\ -------------------------------------------------------------------------
\ Property inspection helpers
\ -------------------------------------------------------------------------

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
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

\ -------------------------------------------------------------------------
\ Register accessors (parameterized for MMIO vs PIO, BE vs LE selector)
\ -------------------------------------------------------------------------

: fw-select ( cmd -- )
  h# ffff and
  fw-mmio? if
    fw-sel-be? cpu-be? <> if wbflip then
    fw-ctl-addr rw!
  else
    fw-sel-be? if wbflip then
    fw-ctl-addr do-iow!
  then
;

: fw-data-c@ ( -- byte )
  fw-mmio? if
    fw-data-addr rb@
  else
    fw-data-addr do-ioc@
  then
  h# ff and
;

: fw-cfg-read-bytes ( buf len -- )
  0 ?do
    fw-data-c@ over i + c!
  loop
  drop
;

: fw-virt>dma ( virt len -- dma.lo dma.hi )
  drop
  (dma-map-in)-xt if
    \ Note: on platforms without explicit IOMMU mapping for fw_cfg, virt==phys
    \ when 1:1 mapped; caller can supply custom dma-map-in on parent if needed.
  then
  0                                    \ ( dma.lo dma.hi ) for 32-bit cells
;

\ -------------------------------------------------------------------------
\ Public fw_cfg interface (device methods + global user words)
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  true
;

: close ( -- )
;

: fw-cfg-read ( cmd buf len -- )
  rot fw-select
  fw-cfg-read-bytes
;

: fw-cfg-read-i16 ( cmd -- u16 )
  2 alloc-mem dup >r
  2 fw-cfg-read
  r@ buf-le-w@
  r> 2 free-mem
;

: fw-cfg-read-i32 ( cmd -- u32 )
  4 alloc-mem dup >r
  4 fw-cfg-read
  r@ buf-le-l@
  r> 4 free-mem
;

\ Returns 64-bit little-endian value as ( lo32 hi32 ) on all cell widths
: fw-cfg-read-i64 ( cmd -- lo32 hi32 )
  8 alloc-mem dup >r
  8 fw-cfg-read
  r@ buf-le-l@
  r@ 4 + buf-le-l@
  r> 8 free-mem
;

: cell-split ( x -- lo32 hi32 )
  dup h# ffffffff and
  swap d# 16 rshift d# 16 rshift
;

: (fw-cfg-dma-xfer) ( cmd buf len ctl-bit -- ok? )
  fw-dma? 0= fw-dma-addr 0= or if
    2drop 2drop false exit
  then
  over 0<= if
    2drop 2drop true exit
  then
  2 pick 0= if
    2drop 2drop false exit
  then

  \ Allocate 16-byte FWCfgDmaAccess structure (control, length, address)
  h# 10 alloc-mem dup 0= if
    drop 2drop 2drop false exit
  then
  >r                                   ( cmd buf len ctl-bit  R: dma-desc )

  \ control = (cmd << 16) | SELECT | ctl-bit
  >r rot d# 16 lshift
  fw-cfg-dma-select-bit or
  r> or
  r@ buf-be-l!                         ( buf len  R: dma-desc )

  \ length
  r@ 4 + buf-be-l!                     ( buf  R: dma-desc )

  \ 64-bit big-endian buffer address (hi32 at +8, lo32 at +12)
  cell-split                           ( buf.lo buf.hi  R: dma-desc )
  r@ 8 + buf-be-l!
  r@ h# 0c + buf-be-l!

  \ Trigger DMA by writing big-endian 64-bit address of descriptor to fw-dma-addr
  r@ cell-split                        ( desc.lo desc.hi  R: dma-desc )
  fw-mmio? if
    cpu-be? if
      fw-dma-addr rl!
      fw-dma-addr 4 + rl!
    else
      lbflip fw-dma-addr rl!
      lbflip fw-dma-addr 4 + rl!
    then
  else
    \ PIO iol! writes little-endian on bus; lbflip puts big-endian bytes on bus
    lbflip fw-dma-addr do-iol!
    lbflip fw-dma-addr 4 + do-iol!
  then

  r@ buf-be-l@ 0=                      ( ok?  R: dma-desc )
  r> h# 10 free-mem
;

: fw-cfg-dma-read ( cmd buf len -- ok? )
  fw-cfg-dma-read-bit (fw-cfg-dma-xfer)
;

: fw-cfg-dma-write ( cmd buf len -- ok? )
  fw-cfg-dma-write-bit (fw-cfg-dma-xfer)
;

0 value ff-entry

: fw-cfg-find-file ( fname-str fname-len -- select size -1 | 0 )
  fw-cfg-file-dir
  4 alloc-mem dup >r
  4 fw-cfg-read
  r@ buf-be-l@                         ( fname-str fname-len count  R: cnt-buf )
  r> 4 free-mem

  dup 0<= if
    drop 2drop 0 exit
  then

  h# 40 alloc-mem dup 0= if
    drop 2drop 0 exit
  then
  to ff-entry

  0 ?do
    ff-entry h# 40 fw-cfg-read-bytes
    ff-entry 8 + d# 56 cstr-len
    ff-entry 8 + swap                  ( fname-str fname-len name-addr name-len )
    2over str=? if
      2drop
      ff-entry 4 + buf-be-w@           ( select )
      ff-entry buf-be-l@               ( select size )
      ff-entry h# 40 free-mem
      -1 unloop exit
    then
  loop

  ff-entry h# 40 free-mem
  2drop 0
;

: fw-cfg-read-file ( fname-str fname-len -- buf len -1 | 0 )
  fw-cfg-find-file 0= if
    0 exit
  then                                 ( select size )
  dup 0= if
    2drop 0 0 -1 exit
  then
  dup alloc-mem dup 0= if
    drop 2drop 0 exit
  then                                 ( select size buf )
  >r
  swap r@ 2 pick                       ( size select buf size  R: buf )
  fw-dma? over d# 64 >= and if
    3dup fw-cfg-dma-read 0= if
      fw-cfg-read
    else
      3drop
    then
  else
    fw-cfg-read
  then
  r> swap -1
;

headerless

\ -------------------------------------------------------------------------
\ Device configuration & initialization
\ -------------------------------------------------------------------------

: fw-cfg-probe-dma ( -- )
  false to fw-dma?
  fw-dma-addr 0= if exit then
  \ Check signature "QEMU" before reading FW_CFG_ID
  4 alloc-mem dup >r
  fw-cfg-signature over 4 fw-cfg-read
  r@ 4 " QEMU" str=? if
    fw-cfg-id fw-cfg-read-i32
    fw-cfg-ver-dma and 0<> to fw-dma?
  then
  r> 4 free-mem
;

: fw-cfg-configure ( -- )
  \ Determine MMIO vs PIO mode
  " mmio?" prop-int? if
    0<> to fw-mmio?
  else
    " address" prop-int? if
      drop true to fw-mmio?
    else
      false to fw-mmio?
    then
  then

  \ Determine selector byte order (MMIO fw_cfg_mem is big-endian; PIO is LE)
  " sel-be?" prop-int? if
    0<> to fw-sel-be?
  else
    fw-mmio? to fw-sel-be?
  then

  \ Determine control register address
  " address" prop-int? if
    to fw-ctl-addr
  else
    fw-mmio? if
      my-self if
        my-address ?dup if
          my-space h# 18 " map-in" $call-parent
        else
          def-fw-cfg-iobase
        then
      else
        def-fw-cfg-iobase
      then
      to fw-ctl-addr
    else
      " io-base" prop-int? if
        to fw-ctl-addr
      else
        my-self if
          my-address ?dup 0= if def-fw-cfg-iobase then
        else
          def-fw-cfg-iobase
        then
        to fw-ctl-addr
      then
    then
  then

  \ Data register address: explicit data-address, data-offset, or default (+2 MMIO / +1 PIO)
  " data-address" prop-int? if
    to fw-data-addr
  else
    " data-offset" prop-int? if
      fw-ctl-addr + to fw-data-addr
    else
      fw-mmio? if 2 else 1 then
      fw-ctl-addr + to fw-data-addr
    then
  then

  \ DMA register offset: enabled only when explicit dma-offset is provided
  " dma-offset" prop-int? if
    fw-ctl-addr + to fw-dma-addr
  else
    0 to fw-dma-addr
  then

  fw-cfg-probe-dma
;

: fw-cfg-publish-words ( -- )
  " fw-cfg-read"      ['] fw-cfg-read      (is-user-word)
  " fw-cfg-read-i16"  ['] fw-cfg-read-i16  (is-user-word)
  " fw-cfg-read-i32"  ['] fw-cfg-read-i32  (is-user-word)
  " fw-cfg-read-i64"  ['] fw-cfg-read-i64  (is-user-word)
  " fw-cfg-find-file" ['] fw-cfg-find-file (is-user-word)
  " fw-cfg-read-file" ['] fw-cfg-read-file (is-user-word)
  " fw-cfg-dma-read"  ['] fw-cfg-dma-read  (is-user-word)
  " fw-cfg-dma-write" ['] fw-cfg-dma-write (is-user-word)
;

: fw-cfg-init ( -- )
  " qemu,fw-cfg" device-name
  " fw-cfg" device-type
  fw-cfg-configure
  fw-cfg-publish-words
;

fw-cfg-init

end0
