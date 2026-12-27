\ tag: display modes from the EDID of a monitor
\
\ Included by drivers for displays. A driver has a word that reads the first
\ 128 bytes of the EDID, and one that tells if the hardware can show the mode
\ in the m-... values. With them,
\
\   ['] my-read-edid ['] my-mode-fits? edid-mode? 0= if default-mode then
\
\ sets the m-... values to a mode for the monitor.
\
\ Only the detailed timings of the first block are used. The first one is the
\ mode that the monitor prefers.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ A mode: the pixel clock, and for both directions the size of the picture,
\ of the blank part, of the gap in front of the sync pulse and of the pulse
0 value m-khz
0 value m-width
0 value m-hblank
0 value m-hfront
0 value m-hsync
0 value m-height
0 value m-vblank
0 value m-vfront
0 value m-vsync
false value m-hpos?                    \ are the sync pulses positive?
false value m-vpos?

: m-htotal ( -- n ) m-width m-hblank + ;
: m-vtotal ( -- n ) m-height m-vblank + ;

\ 1920x1080 with 60 Hz
: default-mode ( -- )
  d# 148500 to m-khz
  d# 1920 to m-width   d# 280 to m-hblank  d# 88 to m-hfront  d# 44 to m-hsync
  d# 1080 to m-height  d# 45 to m-vblank   4 to m-vfront      5 to m-vsync
  true to m-hpos?  true to m-vpos?
;

d# 128 constant /edid
/edid alloc-mem value edid

: edid-ok? ( -- flag )
  0 /edid 0 do edid i + c@ + loop h# ff and 0=
  edid c@ 0= and edid 1+ c@ h# ff = and
;

0 value d                              \ a detailed timing descriptor

: d@ ( i -- byte ) d + c@ ;

\ The low byte, and bits of another byte that go above it
: d-wide ( i-low i-high mask shift -- n )
  >r swap d@ and                       ( i-low bits  R: shift )
  r@ 0< if r> negate rshift else r> lshift then
  swap d@ or
;

: read-descriptor ( -- )
  0 d@ 1 d@ bwjoin d# 10 * to m-khz
  2 4 h# f0 4 d-wide to m-width
  3 4 h# 0f 8 d-wide to m-hblank
  5 7 h# f0 4 d-wide to m-height
  6 7 h# 0f 8 d-wide to m-vblank
  8 d# 11 h# c0 2 d-wide to m-hfront
  9 d# 11 h# 30 4 d-wide to m-hsync
  d# 10 d@ 4 rshift  d# 11 d@ h# 0c and 2 lshift or to m-vfront
  d# 10 d@ h# 0f and d# 11 d@ 3 and 4 lshift or to m-vsync
  d# 17 d@ h# 1a and h# 1a = to m-hpos?
  d# 17 d@ h# 1c and h# 1c = to m-vpos?
;

\ Does the timing make sense, and is it large enough for the menus?
: descriptor-ok? ( -- flag )
  m-width d# 640 >=
  m-height d# 480 >= and
  m-hsync 0> and  m-vsync 0> and
  m-hfront m-hsync + m-hblank <= and
  m-vfront m-vsync + m-vblank <= and
  d# 17 d@ h# 80 and 0= and            \ not interlaced
;

0 value edid-read-xt                   \ ( addr -- ok? )
0 value mode-fits-xt                   \ ( -- flag )

\ Take the first timing that works. The bus to the monitor may need more than
\ one attempt.
: edid-mode? ( read-xt fits-xt -- flag )
  to mode-fits-xt to edid-read-xt
  3 0 do
    edid edid-read-xt execute if
      edid-ok? if
        edid d# 126 + edid d# 54 + do
          i to d
          0 d@ 1 d@ or if              \ or else it is not a timing
            read-descriptor
            descriptor-ok? if
              mode-fits-xt execute if true unloop unloop exit then
            then
          then
        d# 18 +loop
        false unloop exit
      then
    then
  loop
  false
;
