\ tag: driver for cgfourteen, the display of the SPARCstation 10SX and 20
\
\ Its memory and its chips are on a module in one of two slots for memory. It
\ has no FCode, and no picture after power on. This sets up the clock and the
\ timing for the monitor, the refresh of the memory and the DAC, for 8 bits in
\ a pixel. The arguments are the bit that makes the memory controller refresh the
\ module, which has to stop when the display does it, and the clock of the
\ MBus in kHz.
\
\ Only tested with a model of the registers, not with a real module.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

h# 10000 constant /regs

0 value refresh-bit
0 value mbus-khz

0 value regs
0 value vram-size
-1 value fb-addr

: map-in ( offset space size -- virt ) " map-in" $call-parent ;
: map-out ( virt size -- ) " map-out" $call-parent ;
: >reg ( space size -- addr len )
  >r 0 swap encode-phys r> encode-int encode+
;
: int-prop ( n name-str name-len -- ) rot encode-int 2swap property ;

: regb@ ( reg -- byte ) regs + c@ ;
: regb! ( byte reg -- ) regs + c! ;
: reg@ ( reg -- n ) regs + l@ ;
: reg! ( n reg -- ) regs + l! ;

\ The first version of each chip is different
: old-mdi? ( -- flag ) 6 regb@ h# f0 and 0= ;
: old-vbc? ( -- flag ) h# 20c reg@ h# c00 and 0= ;
: old-dac? ( -- flag ) h# 200b regb@ h# 8c = ;

\ -------------------------------------------------------------------------
\ Modes. The bytes are: the pixel clock in units of 1.125 MHz, its divider, two
\ bytes for the clock chip, the horizontal front porch, sync and back porch in
\ units of 4 pixels, the width in units of 8, the vertical ones and the height
\ in lines, and the refresh rate.
\ -------------------------------------------------------------------------

0 value md

: 1024x768@60 ( -- addr len ) " "(390813420420288002061d03003c)" ;
: 1600x1280@76 ( -- addr len ) " "(c007235402126ec802083205004c)" ;
: 1280x1024@76 ( -- addr len ) " "(78054365081048a002082004004c)" ;
: 1152x900@66 ( -- addr len ) " "(540202520a10449002081b038442)" ;
: 1152x900@76 ( -- addr len ) " "(600323540710419002082103844c)" ;

\ The number comes from the cable of the monitor. 7 is no monitor.
: pick-mode ( -- )
  4 regb@ 1 rshift 7 and case
    0 of 1024x768@60 endof
    1 of 1600x1280@76 endof
    2 of 1280x1024@76 endof
    4 of 1152x900@76 endof
    5 of 1024x768@60 endof
    6 of 1152x900@76 endof
    >r 1152x900@66 r>
  endcase
  drop to md
;

: m@ ( n -- byte ) md + c@ ;
: khz ( -- n ) 0 m@ d# 1125 * ;
: hfporch ( -- pixels ) 4 m@ 4 * ;
: hsync ( -- pixels ) 5 m@ 4 * ;
: hbporch ( -- pixels ) 6 m@ 4 * ;
: xres ( -- pixels ) 7 m@ 8 * ;
: vfporch ( -- lines ) 8 m@ ;
: vsync ( -- lines ) 9 m@ ;
: vbporch ( -- lines ) d# 10 m@ ;
: yres ( -- lines ) d# 11 m@ 8 lshift d# 12 m@ or ;

\ -------------------------------------------------------------------------
\ Memory
\ -------------------------------------------------------------------------

: with-vram ( offset -- virt ) my-space 2 + 4 map-in ;
: vram@ ( offset -- n true | false ) with-vram dup >r lpeek r> 4 map-out ;
: vram! ( n offset -- ) with-vram dup >r rl! r> 4 map-out ;

\ Is there something else at the offset than at the begin?
: more-vram? ( offset -- flag )
  dup vram@ 0= if drop false exit then drop
  h# 5aa51234 over vram!  h# 12345aa5 0 vram!
  vram@ if h# 5aa51234 = else false then
;

: size-vram ( -- )
  h# 1000000 h# 200000 do
    i more-vram? 0= if i to vram-size unloop exit then
  i +loop
  h# 1000000 to vram-size
;

\ Without these, the display reads garbage
: (vconfig) ( -- config port-size )
  vram-size case
    h# 200000 of 1 h# 100 endof
    h# 400000 of 2 h# 200 endof
    >r 3 h# 200 r>
  endcase
;

: >mapped ( lo hi size -- virt ) " (ofmem-map-io)" evaluate ;
: unmapped ( virt size -- ) " ofmem-release-io" evaluate ;

: stop-refresh ( -- )
  0 h# f 4 >mapped
  dup rl@ refresh-bit invert and over rl!
  4 unmapped
;

\ The delay of the memory controller, in cycles of the pixel clock / 8
: memory-delay ( -- n )
  4 h# f 4 >mapped
  dup rl@ h# 1c00 and 6 rshift
  swap 4 unmapped
;

\ The first version needs to know how long a line of the memory lasts
: start-refresh ( -- )
  0 h# 200 reg!
  (vconfig) old-vbc? if                ( config port-size )
    dup " sam-port-size" int-prop
    memory-delay dup " mih-delay" int-prop
    h# 20 + khz 8 / * mbus-khz / -
    swap 9 lshift or
  else
    drop 2 lshift 1 or
  then
  h# 204 reg!
  h# 651 h# 208 reg!
  vram-size h# 400000 > old-mdi? 0= and if 1 h# d regb! then
;

\ -------------------------------------------------------------------------
\ Clock. The chip has 16 registers of 4 bits.
\ -------------------------------------------------------------------------

\ The address first, then the data, both in the upper four bits. The bit that
\ tells them apart is not the same one in both versions.
: clock! ( n reg -- )
  4 lshift old-mdi? if
    7 regb!  4 lshift 1 or 7 regb!
  else
    4 or 7 regb!  4 lshift 6 or 7 regb!
  then
;
: hi-lo ( byte -- lo hi ) dup h# f and swap 4 rshift ;

: start-clock ( -- )
  0 regb@ 1 invert and 0 regb!         \ sync off
  1 m@ h# 100 regb!
  old-mdi? if 1 else 6 then 7 regb!
  2 m@ hi-lo swap 0 clock!  0 1 clock!  2 clock!
  3 m@ hi-lo swap 3 clock!  8 4 clock!  1 5 clock!  0 6 clock!  0 7 clock!
  8 clock!  h# a 9 clock!  0 h# a clock!
  khz d# 150000 < if 1 else 0 then h# b clock!
  0 h# c clock!
  h# 20 0 do 0 h# f clock! loop        \ take all of it
  old-mdi? if 3 7 regb! then
  d# 500 ms
;

\ -------------------------------------------------------------------------
\ Timing. All registers have the last cycle, and a cycle has 4 pixels.
\ -------------------------------------------------------------------------

: timing! ( n reg -- ) swap 1- 0 max swap regs + w! ;

: set-timing ( -- )
  hfporch hsync + hbporch +            ( pixels )
  dup xres + 4 / h# 18 timing!         \ blank
  4 / h# 1a timing!
  hfporch 4 / h# 1c timing!            \ sync
  hfporch hsync + 4 / h# 1e timing!
  hfporch hbporch + xres + 4 / h# 20 timing!
  vfporch vsync + vbporch +            ( lines )
  dup yres + h# 22 timing!
  h# 24 timing!
  vfporch h# 26 timing!
  vfporch vsync + h# 28 timing!
  old-mdi? if                          \ when to fetch the next line
    h# 18 regs + w@ khz 8 * mbus-khz / - h# 2a timing!
    h# 1a regs + w@ khz 4 * mbus-khz / - 1- h# 2c timing!
  then
;

\ -------------------------------------------------------------------------
\ Colors. Pixels go through a table, which has blue in the upper byte, then
\ green and red. The DAC only gets what comes out of it.
\ -------------------------------------------------------------------------

external

: color! ( r g b index -- )
  >r 0 bljoin r> 2 lshift h# 4000 + reg!
;

headerless

: dac-control! ( value index -- ) h# 2000 regb! h# 2200 regb! ;

: start-dac ( -- )
  3 h# 2300 regb!  2 h# 2300 regb!  3 h# 2300 regb!     \ reset
  0 h# 2000 regb!
  h# 100 0 do
    3 0 do j h# 2100 regb!  0 h# 2100 regb! loop         \ 10 bits
  loop
  old-dac? 0= if 5 5 dac-control! then
  h# e0 6 dac-control!
  h# 43 7 dac-control!
;

: start-colors ( -- )
  h# 40 1 regb!
  h# 100 0 do
    h# 40 h# 3000 i + regb!            \ use the first table
    0 0 0 i color!
  loop
  h# ff h# ff h# ff 0 color!
;

\ -------------------------------------------------------------------------

: properties ( -- )
  my-space /regs >reg
  my-space 2 + vram-size >reg encode+ " reg" property
  h# 28 encode-int 0 encode-int encode+ " intr" property
  8 " interrupts" int-prop
  8 " depth" int-prop
  xres " linebytes" int-prop
  xres " width" int-prop
  yres " height" int-prop
  d# 13 m@ " vfreq" int-prop
  khz d# 1000 * " pixfreq" int-prop
  hfporch " hfporch" int-prop
  vfporch " vfporch" int-prop
  hsync " hsync" int-prop
  vsync " vsync" int-prop
  hbporch " hbporch" int-prop
  vbporch " vbporch" int-prop
;

: cgfourteen-install ( -- )
  fb-addr -1 = if
    0 my-space 2 + xres yres * map-in to fb-addr
    fb-addr xres yres * 0 fill
    \ NetBSD would use the addresses in a property "address", but it does not
    \ keep our mappings there. Without it, it makes its own.
    regs encode-int fb-addr encode-int encode+ " _address" property
    0 regb@ h# 40 or 0 regb!           \ picture on
  then
  fb-addr to frame-buffer-adr
  xres " to openbios-video-width" evaluate
  yres " to openbios-video-height" evaluate
  xres " to line-bytes" evaluate
  8 " to depth-bits" evaluate
  default-font set-font
  xres yres over char-width / over char-height /
  fb8-install
;

: cgfourteen-init ( -- )
  " cgfourteen" device-name
  " display" device-type
  my-args ascii , left-parse-string
  $number 0= if to refresh-bit then
  $number 0= if to mbus-khz then

  0 my-space /regs map-in to regs
  0 0 regb!                            \ picture off
  size-vram
  pick-mode
  start-clock
  stop-refresh start-refresh
  start-dac start-colors
  h# c regb@ h# f7 and h# c regb!
  set-timing
  properties
  0 regb@ 1 or 0 regb!                 \ sync on

  ['] cgfourteen-install is-install
;

cgfourteen-init

end0
