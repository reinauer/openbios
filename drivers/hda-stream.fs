\ tag: the part of Intel's High Definition Audio that all controllers share
\
\ A driver loads pci-nic.fs for registers and memory, and then this file. It
\ resets the controller and plays from a ring in memory, which the controller
\ reads on its own. The format is always 48 kHz, 16 bits, stereo. The driver
\ defines
\   sound-start ( -- ok? )    everything between stream and speakers
\   sound-stop ( -- )
\ and loads hda-methods.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

h# 11 constant stream-format           \ 48 kHz, 16 bits, 2 channels
1 constant stream-tag

\ Two seconds in 6 parts. The list of the parts is at the beginning of the
\ memory, and there is room for what a driver has to put before the ring.
d# 6 constant #parts
h# 10000 constant /part
#parts /part * constant /ring
h# 1000 constant ring
ring /ring + constant /sound-mem

0 value sd                             \ registers of our stream
0 value ring-in                        \ where to write next
0 value ring-out                       \ where the controller was last
0 value ring-count                     \ bytes that are not played yet
false value playing?

\ Wait until (reg AND mask) = value
: hda-wait ( mask value reg -- ok? )
  d# 200 0 do
    dup nic-l@ 3 pick and 2 pick = if 3drop true unloop exit then
    1 ms
  loop
  3drop false
;

: hda-reset ( -- ok? )
  8 nic-l@ 1 invert and 8 nic-l!
  1 0 8 hda-wait 0= if false exit then
  1 ms
  8 nic-l@ 1 or 8 nic-l!
  1 1 8 hda-wait
  2 ms                                 \ the codecs need 521 us to report
;

\ The output streams come after the input streams
: find-stream ( -- )
  0 nic-w@ 8 rshift h# f and h# 20 * h# 80 + to sd
;

: sd-l@ ( reg -- u32 ) sd + nic-l@ ;
: sd-l! ( u32 reg -- ) sd + nic-l! ;

\ The register at 0 has three bytes, the fourth is the status
: sd-ctl@ ( -- u24 ) 0 sd-l@ h# ffffff and ;
: sd-ctl! ( u24 -- ) 0 sd-l! ;

: stream-stop ( -- )
  sd 0= if exit then
  sd-ctl@ 2 invert and sd-ctl!
  2 0 sd hda-wait drop
  false to playing?
;

: dma-lo ( offset -- u32 ) dma-dev + h# ffffffff and ;
: dma-hi ( offset -- u32 ) dma-dev + d# 16 rshift d# 16 rshift ;

: ring-clear ( -- )
  dma-base ring + /ring 0 fill
  ring /ring nic-sync
  0 to ring-in 0 to ring-out 0 to ring-count
;

: stream-setup ( -- )
  stream-stop
  sd-ctl@ 1 or sd-ctl!  1 1 sd hda-wait drop
  sd-ctl@ 1 invert and sd-ctl!  1 0 sd hda-wait drop
  #parts 0 do
    i h# 10 * dma-base +               ( entry )
    i /part * ring + dup dma-lo 2 pick desc-l!
    dma-hi over 4 + desc-l!
    /part over 8 + desc-l!
    0 swap h# c + desc-l!
  loop
  0 #parts h# 10 * nic-sync
  ring-clear
  0 dma-lo h# 18 sd-l!  0 dma-hi h# 1c sd-l!
  /ring 8 sd-l!
  #parts 1- sd h# c + nic-w!
  stream-format sd h# 12 + nic-w!
  stream-tag d# 20 lshift sd-ctl!
;

\ Find out how much has been played since the last time. That is only right
\ if we are asked at least every two seconds.
: ring-update ( -- )
  playing? 0= if exit then
  4 sd-l@ 3 invert and dup /ring >= if drop 0 then
  dup ring-out - dup 0< if /ring + then       ( now played )
  swap to ring-out
  dup ring-count > if
    \ We have been too slow: what is in the ring is old
    drop ring-clear 4 sd-l@ 3 invert and /ring mod dup to ring-out
    h# 1000 + /ring mod to ring-in
  else
    ring-count swap - to ring-count
  then
;

: ring-room ( -- n ) ring-update /ring ring-count - h# 1000 - 0 max ;

\ Take back the last n bytes, which must not be more than ring-count
: ring-forget ( n -- n )
  ring-count over - to ring-count
  ring-in over - dup 0< if /ring + then to ring-in
;

: ring-write ( addr len -- actual )
  ring-room min 3 invert and dup >r
  begin dup while                      ( addr len )
    dup /ring ring-in - min >r         ( addr len  R: total n )
    over ring-in ring + dma-base + r@ move
    ring-in ring + r@ nic-sync
    ring-in r@ + dup /ring = if drop 0 then to ring-in
    r> tuck - >r + r>
  repeat
  2drop
  r> dup ring-count + to ring-count
;
