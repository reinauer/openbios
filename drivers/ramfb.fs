\ tag: QEMU ramfb (etc/ramfb over fw_cfg DMA) display driver
\
\ Shared FCode display driver for QEMU -device ramfb across riscv64,
\ arm64, arm, and any platform exposing QEMU fw_cfg with DMA support.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

d# 800 constant ramfb-def-width
d# 600 constant ramfb-def-height
d# 32  constant ramfb-def-depth

\ DRM_FORMAT_XRGB8888 = fourcc_code('X','R','2','4')
h# 34325258 constant drm-format-xrgb8888

0 value ramfb-addr
0 value ramfb-width
0 value ramfb-height
0 value ramfb-depth
0 value ramfb-stride
0 value ramfb-open-count

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

: (set-val) ( val str len -- )
  $find if
    " (to)" (find-xt) ?dup if execute else 2drop then
  else
    2drop drop
  then
;

" fw-cfg-find-file" (find-xt) value fw-find-xt
" fw-cfg-dma-write" (find-xt) value fw-dma-wr-xt
" setup-video"      (find-xt) value setup-video-xt

: be-l! ( u32 addr -- )
  swap lbsplit                         ( addr b0 b1 b2 b3 )
  4 pick c!
  3 pick 1+ c!
  2 pick 2 + c!
  swap 3 + c!
;

: cell-split ( x -- lo32 hi32 )
  dup h# ffffffff and
  swap d# 16 rshift d# 16 rshift
;

\ Send 28-byte big-endian RAMFBCfg structure via fw_cfg DMA write
: ramfb-configure ( select -- ok? )
  d# 28 alloc-mem dup 0= if
    drop drop false exit
  then
  >r                                   ( select  R: cfg )
  r@ d# 28 erase

  \ offset 0: 64-bit big-endian framebuffer physical address
  ramfb-addr cell-split                ( select lo32 hi32  R: cfg )
  r@ be-l!
  r@ 4 + be-l!

  \ offset 8: fourcc (XRGB8888), offset 12: flags (0)
  drm-format-xrgb8888 r@ 8 + be-l!
  0 r@ d# 12 + be-l!

  \ offset 16: width, offset 20: height, offset 24: stride
  ramfb-width  r@ d# 16 + be-l!
  ramfb-height r@ d# 20 + be-l!
  ramfb-stride r@ d# 24 + be-l!

  r@ d# 28 fw-dma-wr-xt execute        ( ok?  R: cfg )
  r> d# 28 free-mem
;

external

: color! ( r g b index -- )
  2drop 2drop
;

: selftest ( -- fail-code )
  ramfb-addr 0= if 1 exit then
  ramfb-addr rl@ >r
  h# 12345678 ramfb-addr rl!
  ramfb-addr rl@
  r> ramfb-addr rl!
  h# 12345678 = if 0 else 2 then
;

headerless

: ramfb-driver-install ( -- )
  ramfb-open-count 0= if
    ramfb-addr 0<> if
      ramfb-addr to frame-buffer-adr
      default-font set-font
      ramfb-width ramfb-height
      over char-width / over char-height /
      fb8-install
    then
  then
  ramfb-open-count 1+ to ramfb-open-count
;

: ramfb-driver-remove ( -- )
  ramfb-open-count 1- 0 max to ramfb-open-count
;

: ramfb-init ( -- )
  fw-find-xt 0= fw-dma-wr-xt 0= or if exit then
  " etc/ramfb" fw-find-xt execute 0= if exit then
  drop                                 ( select )

  ramfb-def-width  to ramfb-width
  ramfb-def-height to ramfb-height
  ramfb-def-depth  to ramfb-depth
  ramfb-width 4 *  to ramfb-stride

  ramfb-stride ramfb-height * alloc-mem dup 0= if
    2drop exit
  then
  to ramfb-addr
  ramfb-addr ramfb-stride ramfb-height * erase

  ramfb-configure 0= if
    ramfb-addr ramfb-stride ramfb-height * free-mem
    0 to ramfb-addr
    exit
  then

  " ramfb" device-name
  " display" device-type
  " qemu,ramfb" encode-string " compatible" property
  ramfb-width  encode-int " width" property
  ramfb-height encode-int " height" property
  ramfb-depth  encode-int " depth" property
  ramfb-stride encode-int " linebytes" property
  ramfb-addr   encode-int " address" property

  setup-video-xt ?dup if execute then
  ramfb-width  " openbios-video-width"  (set-val)
  ramfb-height " openbios-video-height" (set-val)
  ramfb-depth  " depth-bits"            (set-val)
  ramfb-stride " line-bytes"            (set-val)
  ramfb-addr   to frame-buffer-adr

  ['] ramfb-driver-install is-install
  ['] ramfb-driver-remove  is-remove
;

ramfb-init

end0
