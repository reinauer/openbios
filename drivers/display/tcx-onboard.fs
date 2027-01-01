\ tag: start the display on the board of a SPARCstation 4
\
\ The display has no FCode of its own, and no picture after power on. The chip
\ needs a clock, which comes from an ICS2572, the timing for the monitor, and
\ the setup of its memory and of the DAC. tcx.fs does the rest.
\
\ The registers for the timing are in the TEC, and can be read in the THC.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

0 value dac
0 value dhc
0 value alt
0 value thc
0 value tec
0 value vram

: map-reg ( offset size -- virt )
  >r my-address + my-space r> " map-in" $call-parent
;
: unmap-reg ( virt size -- ) " map-out" $call-parent ;

: map-regs ( -- )
  h# 200000 h# 10 map-reg to dac
  h# 240000 h# 10 map-reg to dhc
  h# 280000 4 map-reg to alt
  h# 300000 h# 81c map-reg to thc
  h# 700000 h# 1000 map-reg to tec
  h# 800000 h# 200000 map-reg to vram
;
: unmap-regs ( -- )
  vram h# 200000 unmap-reg  tec h# 1000 unmap-reg  thc h# 81c unmap-reg
  alt 4 unmap-reg  dhc h# 10 unmap-reg  dac h# 10 unmap-reg
;

: tec! ( n reg -- ) tec + rl! ;
: setup@ ( -- n ) thc h# 40 + rl@ ;
: setup! ( n -- ) thc h# 40 + rl! ;
: misc-on ( bits -- ) thc h# 818 + rl@ or h# 98 tec! ;

\ QEMU has the display, but not these registers
: real-chip? ( -- flag )
  setup@ h# 10000000 or setup!
  setup@ h# 10000000 and 0<>
;

\ -------------------------------------------------------------------------
\ Clock chip. Four wires: bit 3 is the clock, bit 2 the data. Without a
\ transfer they choose one of the first 16 frequencies. The last four are for
\ the memory.
\ -------------------------------------------------------------------------

: wires! ( n -- ) d# 24 lshift alt rl! 1 ms ;

: bits! ( n #bits -- )
  0 do
    dup i rshift 1 and 2 lshift dup wires! 8 or wires!
  loop
  drop
;

: multiplier ( slot -- n )
  " "(00211032b4dff9121f3c41676f8e91cb21544332)" drop + c@
;

: set-clock ( slot -- )
  0 wires! 4 wires! 0 wires! 8 wires!
  0 1 bits!                            \ write
  dup 5 bits!
  dup multiplier 8 bits!
  dup 0= 1 and 1 bits!                 \ 0 is the external clock
  dup 7 < if 2 min else drop 3 then 2 bits!
  4 wires! h# c wires! 4 wires! h# c wires!
;

\ -------------------------------------------------------------------------
\ Memory
\ -------------------------------------------------------------------------

: memory? ( addr -- flag )
  h# 5aa51234 over rl!  0 vram 8 + rl!
  rl@ h# 5aa51234 =
;

: reset-chip ( -- )
  0 0 tec!  0 h# 98 tec!
  1 ms
  setup@ h# 1000129b or setup!         \ refresh
  1 ms
  setup@ h# 20000000 or setup!
  \ Size 3 until we know it
  setup@ h# 73f0ffff and h# c0b0000 or setup!
  h# f000000 h# 80 tec!
  h# 80 h# 98 tec!
  0 h# 9c tec!
;

: #banks ( -- n )
  vram h# 100000 + memory? if 2 else 1 then
  dup 1- d# 26 lshift setup@ h# f3ffffff and or setup!
;

\ -------------------------------------------------------------------------
\ Timing. Each mode has the slot of its clock, the horizontal front porch,
\ back porch, sync and width in units of 8 pixels, the vertical ones in lines,
\ and the height in units of 4 lines, minus 1.
\ -------------------------------------------------------------------------

: modes ( -- addr )
  " "(08041610801f0402bf)"(09041810901f0402e0)"(0c02220890210802e0)" drop
;
: more-modes ( -- addr )
  " "(0b021a0c90210802e0)"(0602111180200602bf)"(0a032408901b0802e0)" drop
;
: big-modes ( -- addr )
  " "(0f042408a0200802ff)"(0d021c0ea0210802ff)" drop
;

: mode ( n -- addr )
  dup 3 < if modes else
    3 - dup 3 < if more-modes else 3 - big-modes then
  then
  swap 9 * +
;

\ The number comes from the cable of the monitor
: pick-mode ( #banks -- addr )
  2 = if " "(0001060107040705)" else " "(0001020103040305)" then drop
  thc h# 80 + rl@ d# 28 rshift 7 and + c@ mode
;

0 value md
: m@ ( n -- byte ) md + c@ ;
: pixels ( n -- pixels ) m@ 8 * ;
: width ( -- n ) 4 pixels ;
: height ( -- n ) 8 m@ 1+ 4 * ;

: int-prop ( n name-str name-len -- ) rot encode-int 2swap property ;

: set-timing ( -- )
  1 m@ 2* 1-         dup h# a0 tec!    \ sync
  3 m@ 2* +          dup h# a4 tec!
  2 m@ 2* +          dup h# a8 tec!    \ picture
  4 m@ 2* +          dup h# b0 tec!
  3 m@ 1 m@ - 2* -       h# ac tec!    \ sync during the vertical one
  7 m@ 1-            dup h# c0 tec!
  6 m@ +             dup h# c4 tec!
  5 m@ +             dup h# c8 tec!
  height +               h# cc tec!
  0 m@ wires!
;

: timing-properties ( -- )
  1 pixels " hfporch" int-prop
  2 pixels " hbporch" int-prop
  3 pixels " hsync" int-prop
  5 m@ " vbporch" int-prop
  6 m@ " vsync" int-prop
  7 m@ " vfporch" int-prop
;

\ -------------------------------------------------------------------------
\ DAC, a Bt458
\ -------------------------------------------------------------------------

: dac-reg! ( byte reg -- )
  d# 24 lshift dhc rl!  d# 24 lshift dhc 8 + rl!
;

: init-dac ( -- )
  0 dac rl!
  h# 100 0 do i d# 24 lshift 3 0 do dup dac 4 + rl! loop drop loop
  h# ff 4 dac-reg!                     \ all planes
  0 5 dac-reg!                         \ no blinking
  h# 7f 6 dac-reg!
  8 7 dac-reg!
  h# ff000000 dhc rl!
;

: start-display ( -- )
  map-regs
  real-chip? if
    0 wires!
    reset-chip
    d# 20 d# 16 do i set-clock loop
    #banks dup " vram" int-prop pick-mode to md
    0 m@ set-clock
    vram width height * 0 fill
    init-dac
    set-timing timing-properties
    width height " (setup-video)" $find if execute else 2drop 2drop then
    h# 400 misc-on                     \ picture on
  then
  unmap-regs
;

start-display

end0
