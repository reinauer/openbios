\ tag: start the cgsix on the board of a SPARCstation LX
\
\ The display has no FCode of its own, and no picture after power on. Unlike
\ the cards, which have an oscillator for each mode, it has one clock chip that
\ makes them all. Set up that chip and the timing for the monitor and the size
\ of the memory. cgsix.fs does the rest.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

0 value dac
0 value alt
0 value fhc                            \ with the thc one page later
0 value vram

: map-reg ( offset size -- virt )
  >r my-address + my-space r> " map-in" $call-parent
;
: unmap-reg ( virt size -- ) " map-out" $call-parent ;

: map-regs ( -- )
  h# 200000 h# 10 map-reg to dac
  h# 280000 4 map-reg to alt
  h# 800000 h# 200000 map-reg to vram
;
: unmap-regs ( -- )
  vram h# 200000 unmap-reg  alt 4 unmap-reg  dac h# 10 unmap-reg
;

: thc! ( n reg -- ) fhc + h# 1000 + rl! ;
: thc@ ( reg -- n ) fhc + h# 1000 + rl@ ;
: thc-on ( bits reg -- ) dup >r thc@ or r> thc! ;

\ -------------------------------------------------------------------------
\ Modes. Each one has two bytes for the clock and a byte with flags. Then, in
\ units of 8 pixels, the horizontal front porch, back porch, sync and width,
\ the vertical ones in lines, and the height in units of 4 lines, minus 1.
\ -------------------------------------------------------------------------

: modes ( -- addr )
  " "(202513051a10901f0402e0)"(324594041810901f0402e0)"(312411021410801d0602bf)" drop
;
: more-modes ( -- addr )
  " "(313592041610801f0402bf)"(345696042408a0200802ff)"(3245ac03231bc83208023f)" drop
;

: mode ( n -- addr )
  dup 3 < if modes else 3 - more-modes then
  swap d# 11 * +
;

0 value md
: m@ ( n -- byte ) md + c@ ;
: pixels ( n -- pixels ) m@ 8 * ;
: width ( -- n ) 6 pixels ;
: height ( -- n ) d# 10 m@  2 m@ h# 20 and 3 lshift +  1+ 4 * ;

\ One or two MB. With one, it is there twice.
: #banks ( -- n )
  h# 5aa51234 vram rl!  h# 12345aa5 vram h# 100000 + rl!
  vram rl@ h# 5aa51234 =
  vram h# 100000 + rl@ h# 12345aa5 = and if 2 else 1 then
;

\ The number comes from the cable of the monitor
: pick-mode ( #banks -- addr )
  2 = if " "(0001020100040503)" else " "(0001020100000003)" then drop
  fhc rl@ d# 24 rshift 7 and + c@ mode
;

\ -------------------------------------------------------------------------
\ The clock chip has 16 registers of 4 bits. Bit 27 takes the other four
\ as an address while it is 0, and as the data when it is 1.
\ -------------------------------------------------------------------------

: clock! ( n reg -- )
  d# 28 lshift alt rl!  d# 28 lshift h# 8000000 or alt rl!
;

: hi-lo ( byte -- lo hi ) dup h# f and swap 4 rshift ;

: set-clock ( -- )
  h# 20 0 do 0 0 clock! loop
  0 m@ hi-lo  0 clock!  0 1 clock!  2 clock!
  1 m@ hi-lo  3 clock!  8 4 clock!  1 5 clock!  0 6 clock!  0 7 clock!
  8 clock!  h# a 9 clock!  0 h# a clock!
  2 m@ 4 rshift 1 and  h# b clock!     \ 0: the double frequency
  0 h# c clock!
  0 h# f clock!                        \ take all of it
  h# 40 h# 94 thc-on  1 ms
;

: set-timing ( -- )
  3 m@ 1-            dup h# a0 thc!    \ sync
  5 m@ +             dup h# a4 thc!
  4 m@ +             dup h# a8 thc!    \ picture
  6 m@ +             dup h# b0 thc!
  5 m@ 3 m@ - -          h# ac thc!    \ sync during the vertical one
  9 m@ 1-            dup h# c0 thc!
  8 m@ +             dup h# c4 thc!
  7 m@ +             dup h# c8 thc!
  height +               h# cc thc!
  2 m@ h# f and h# 818 thc-on          \ cycles of a transfer to the shifter
;

: resolution-bits ( -- n )
  width case
    d# 1152 of h# 800 endof
    d# 1280 of h# 1000 endof
    d# 1600 of h# 1800 endof
    0 swap
  endcase
;

: int-prop ( n name-str name-len -- ) rot encode-int 2swap property ;

: properties ( -- )
  3 pixels " hfporch" int-prop
  4 pixels " hbporch" int-prop
  5 pixels " hsync" int-prop
  7 m@ " vbporch" int-prop
  8 m@ " vsync" int-prop
  9 m@ " vfporch" int-prop
;

: start-display ( -- )
  map-regs
  h# 1238 h# 94 thc!
  #banks dup " vmsize" int-prop
  dup 1- h# 94 thc-on
  pick-mode to md

  h# 8000 fhc rl!  h# 1bb fhc rl!
  h# 800 h# 94 thc-on
  fhc rl@ h# 10000 or resolution-bits or fhc rl!
  h# 94 thc@ h# 800 invert and h# 94 thc!
  h# ffe0ffe0 h# 8fc thc!              \ cursor off the screen
  h# 1000 h# 818 thc-on  1 ms
  h# 80 h# 818 thc-on                  \ sync on

  set-timing
  set-clock
  2 m@ h# 80 and h# 94 thc-on          \ no pedestal under the picture
  h# 9000000 dac rl!  h# 6000000 dac 8 + rl!
  vram width height * 0 fill
  properties
  width height " (setup-video)" $find if execute else 2drop 2drop then
  unmap-regs
;

\ If there is a sync, something has started the display already. This is always
\ so in QEMU.
: ?start-display ( -- )
  h# 300000 h# 2000 map-reg to fhc
  h# 818 thc@ h# 80 and 0= if start-display then
  fhc h# 2000 unmap-reg
;

?start-display

end0
