\
\ Fcode payload for QEMU VGA graphics card
\
\ This is the Forth source for an Fcode payload to initialise
\ the QEMU VGA graphics card.
\
\ (C) Copyright 2013 Mark Cave-Ayland
\

fcode-version3

\
\ OpenBIOS vendor FCode hooks (0x600-0x609) & PCI BAR helper
\

: openbios-video-width  ( -- width )  tokenizer[ h# 06 emit-byte h# 00 emit-byte ]tokenizer ;
: openbios-video-height ( -- height ) tokenizer[ h# 06 emit-byte h# 01 emit-byte ]tokenizer ;
: depth-bits            ( -- depth )  tokenizer[ h# 06 emit-byte h# 02 emit-byte ]tokenizer ;
: line-bytes            ( -- bytes )  tokenizer[ h# 06 emit-byte h# 04 emit-byte ]tokenizer ;
: fb8-fillrect          ( col x y w h -- ) tokenizer[ h# 06 emit-byte h# 06 emit-byte ]tokenizer ;
: fw-cfg-read-file      ( str len -- buf size -1 | 0 ) tokenizer[ h# 06 emit-byte h# 07 emit-byte ]tokenizer ;
: ioc!                  ( val port -- ) tokenizer[ h# 06 emit-byte h# 08 emit-byte ]tokenizer ;
: iow!                  ( val port -- ) tokenizer[ h# 06 emit-byte h# 09 emit-byte ]tokenizer ;

create (vga-end-chk) 1 w,
(vga-end-chk) c@ 0= constant cpu-be?

: le-w!  ( w addr -- )
  cpu-be? if swap wbflip swap then
  rw!
;

\
\ PCI
\

: pci-bar>pci-addr ( bar-reg -- addr.lo addr.mid addr.hi size -1 | 0 )
  " assigned-addresses" get-my-property 0= if
    begin
      decode-phys    \ ( reg prop prop-len phys.lo phys.mid phys.hi )
      dup h# ff and 6 pick = if
        >r >r >r rot drop
        decode-int drop decode-int
        -rot 2drop
        r> swap r> r> rot
        -1 exit
      else
        3drop
      then
      \ Drop the size as we don't need it
      decode-int drop decode-int drop
      dup 0=
    until
    3drop
    0 exit
  else
    drop 0
  then
;

h# 10 constant cfg-bar0    \ Framebuffer BAR
h# 18 constant cfg-bar2    \ QEMU MMIO ioport BAR
-1 value fb-addr
-1 value mmio-addr
0  value open-count
0  value fb-size

\
\ VGA registers
\

h# 3c0 constant vga-addr
h# 3c8 constant dac-write-addr
h# 3c9 constant dac-data-addr

defer vga-ioc!

: vga-legacy-ioc!  ( val addr )
  ioc! 
;

: vga-mmio-ioc!  ( val addr )
  h# 3c0 - h# 400 + mmio-addr + rb!
;

: vga-color!  ( r g b index -- )
  \ Set the VGA colour registers
  dac-write-addr vga-ioc! rot
  2 >> dac-data-addr vga-ioc! swap
  2 >> dac-data-addr vga-ioc!
  2 >> dac-data-addr vga-ioc!
;

\
\ VBE registers
\

h# 0 constant VBE_DISPI_INDEX_ID
h# 1 constant VBE_DISPI_INDEX_XRES
h# 2 constant VBE_DISPI_INDEX_YRES
h# 3 constant VBE_DISPI_INDEX_BPP
h# 4 constant VBE_DISPI_INDEX_ENABLE
h# 5 constant VBE_DISPI_INDEX_BANK
h# 6 constant VBE_DISPI_INDEX_VIRT_WIDTH
h# 7 constant VBE_DISPI_INDEX_VIRT_HEIGHT
h# 8 constant VBE_DISPI_INDEX_X_OFFSET
h# 9 constant VBE_DISPI_INDEX_Y_OFFSET
h# a constant VBE_DISPI_INDEX_NB

h# 0 constant VBE_DISPI_DISABLED
h# 1 constant VBE_DISPI_ENABLED
h# 40 constant VBE_DISPI_LFB_ENABLED

\
\ Bochs VBE register writes
\

defer vbe-iow!

: vbe-legacy-iow!  ( val addr -- )
  h# 1ce iow!
  h# 1d0 iow!
;

: vbe-mmio-iow!  ( val addr -- )
  1 lshift h# 500 + mmio-addr + le-w!
;

\
\ Initialise Bochs VBE mode
\

: vbe-init  ( -- )
  \ Enable color VGA register mapping (0x3da) and RAM access via MSR (0x3c2)
  h# 67 h# 3c2 vga-ioc!
  mmio-addr -1 <> if mmio-addr h# 41a + rb@ drop then
  h# 0 vga-addr vga-ioc!    \ Enable blanking
  VBE_DISPI_DISABLED VBE_DISPI_INDEX_ENABLE vbe-iow!
  h# 0 VBE_DISPI_INDEX_X_OFFSET vbe-iow!
  h# 0 VBE_DISPI_INDEX_Y_OFFSET vbe-iow!
  openbios-video-width VBE_DISPI_INDEX_XRES vbe-iow!
  openbios-video-height VBE_DISPI_INDEX_YRES vbe-iow!
  depth-bits VBE_DISPI_INDEX_BPP vbe-iow!
  VBE_DISPI_ENABLED VBE_DISPI_LFB_ENABLED or VBE_DISPI_INDEX_ENABLE vbe-iow!
  mmio-addr -1 <> if mmio-addr h# 41a + rb@ drop then
  h# 20 vga-addr vga-ioc!   \ Disable blanking
;

\
\ PCI BAR mapping
\

: map-fb ( -- )
  cfg-bar0 pci-bar>pci-addr if   \ ( pci-addr.lo pci-addr.mid pci-addr.hi size )
    dup to fb-size
    " pci-map-in" $call-parent
    to fb-addr
  then
;

\ Only the card of QEMU has these registers. On other cards the BAR may be
\ anything, for example the framebuffer.
false value qemu-vga?

: map-mmio ( -- )
  qemu-vga? 0= if exit then
  cfg-bar2 pci-bar>pci-addr if   \ ( pci-addr.lo pci-addr.mid pci-addr.hi size )
    " pci-map-in" $call-parent
    to mmio-addr
  then
;

\
\ Legacy IO port or QEMU MMIO accesses
\
\ legacy: use standard VGA ioport registers
\ MMIO: use QEMU PCI MMIO VGA registers
\
\ If building for QEMU, default to MMIO access since it allows
\ programming of the VGA card regardless of its position in the
\ PCI topology
\

[IFDEF] CONFIG_QEMU
['] vga-mmio-ioc! to vga-ioc!
['] vbe-mmio-iow! to vbe-iow!
[ELSE]
['] vga-legacy-ioc! to vga-ioc!
['] vbe-legacy-iow! to vbe-iow!
[THEN]

\
\ Publically visible words
\

external

: color!  ( r g b index -- )
  vga-color!
;

: fill-rectangle  ( color_ind x y width height -- )
  fb8-fillrect
;

: dimensions  ( -- width height )
  openbios-video-width
  openbios-video-height
;

: selftest  ( -- fail-code )
  fb-addr -1 = if 1 exit then
  openbios-video-width 0<= openbios-video-height 0<= or if 2 exit then
  fb-addr rb@ >r
  h# a5 fb-addr rb!
  fb-addr rb@
  r> fb-addr rb!
  h# a5 = if 0 else 3 then
;

\
\ Cancel Bochs VBE mode
\

: vbe-deinit ( -- )
  \ Switching VBE on and off clears the framebuffer
  VBE_DISPI_DISABLED VBE_DISPI_INDEX_ENABLE vbe-iow!
  VBE_DISPI_ENABLED VBE_DISPI_INDEX_ENABLE vbe-iow!
  VBE_DISPI_DISABLED VBE_DISPI_INDEX_ENABLE vbe-iow!
;

headerless

\
\ Mode setting
\

: set-value ( val str len -- )
  $find 0= if 3drop exit then
  " (to)" $find if execute else 2drop 2drop then
;

: mode-props ( -- )
  openbios-video-width encode-int " width" property
  openbios-video-height encode-int " height" property
  depth-bits encode-int " depth" property
  line-bytes encode-int " linebytes" property
;

: install-terminal ( -- )
  fb-addr to frame-buffer-adr
  default-font set-font
  openbios-video-width openbios-video-height over char-width / over char-height /
  fb8-install
;

external

\ Does the display support this mode? The width has to be a multiple of 8.
: mode-ok? ( width height depth -- flag )
  7 + 8 / 2 pick * *                   ( width bytes )
  fb-size > 0= swap 7 and 0= and
  mmio-addr -1 <> and
;

\ Change the mode of an open display. This clears the screen.
: set-mode ( width height depth -- ok? )
  3dup mode-ok? 0= if 3drop false exit then
  dup " depth-bits" set-value
  7 + 8 / 2 pick * " line-bytes" set-value
  " openbios-video-height" set-value
  " openbios-video-width" set-value
  mode-props
  vbe-init
  install-terminal
  true
;

headerless

\
\ Installation
\

: qemu-vga-driver-install ( -- )
  mmio-addr -1 = if
    map-mmio
  then
  fb-addr -1 = if
    map-fb
    fb-addr -1 <> if
      fb-addr encode-int " address" property
    then
  then
  open-count 0= if
    mmio-addr -1 <> if
      ['] vga-mmio-ioc! to vga-ioc!
      ['] vbe-mmio-iow! to vbe-iow!
      vbe-init
    then
    fb-addr -1 <> if
      install-terminal
    then
  then
  open-count 1+ to open-count
;

: qemu-vga-driver-remove ( -- )
  open-count 1- 0 max to open-count
  open-count 0= mmio-addr -1 <> and if
    vbe-deinit
  then
;

: vga-prop-int? ( str len -- val true | false )
  get-my-property if false exit then
  decode-int nip nip true
;

: vga-id? ( -- flag )
  " vendor-id" vga-prop-int? if h# 1234 = else false then
  " device-id" vga-prop-int? if h# 1111 = else false then and
;

\ Is the BAR prefetchable? A framebuffer is, registers are not.
: bar-prefetch? ( bar -- flag )
  my-space + " config-l@" $call-parent 9 and 8 =
;

\ Which other cards can work: those that firmware or the emulator has set
\ up with a framebuffer in the first BAR. When coreboot has passed on its
\ framebuffer, that is used, and the card is not touched.
: usable? ( -- flag )
  qemu-vga? if true exit then
  " /firmware/coreboot/framebuffer" find-package if drop false exit then
  cfg-bar0 bar-prefetch?
;

: ndrv? ( -- flag )
  " driver,AAPL,MacOS,PowerPC" get-my-property if false else 2drop true then
;

: qemu-vga-driver-init
  vga-id? to qemu-vga?
  usable? 0= if exit then

  \ Enable PCI Bus Master (required by MacOS/PowerPC display drivers)
  my-space 4 + " config-w@" $call-parent
  4 or
  my-space 4 + " config-w!" $call-parent

  \ Require a 32-bit assigned framebuffer BAR0
  cfg-bar0 pci-bar>pci-addr 0= if exit then
  2drop                                ( lo mid )
  0<> swap 0= or if exit then

  qemu-vga? if
    " QEMU,VGA" device-name
    " display" device-type
    " QEMU VGA" model
    " VGA" encode-string
    " compatible" get-my-property 0= if encode-bytes encode+ then
    " compatible" property
  then

  openbios-video-width 0= if
    " setup-video" $find if execute else 2drop then
  then

  mode-props

  \ Is the VGA NDRV driver enabled? (PPC only)
  \ It is only for QEMU's own card, and the ROM may have brought a driver
  qemu-vga? ndrv? 0= and if
  " /options" find-package drop s" vga-ndrv?" rot get-package-property not if
    decode-string 2swap 2drop    \ ( addr len )
    s" true" drop -rot comp 0= if
      \ Embed NDRV driver via fw-cfg if it exists
      " ndrv/qemu_vga.ndrv" fw-cfg-read-file if
        encode-string " driver,AAPL,MacOS,PowerPC" property
      then
    then
  then
  then

  ['] qemu-vga-driver-install is-install
  ['] qemu-vga-driver-remove is-remove
;

qemu-vga-driver-init

end0
