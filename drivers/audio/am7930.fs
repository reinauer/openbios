\ tag: driver for the Am7930 sound chip of early SPARC machines
\
\ The chip is made for ISDN telephones. It plays 8000 samples per second, in
\ mu-law with 8 bits. There is no DMA: it takes a byte whenever it has played
\ the one before, so write returns when all has been played.
\
\ The bus has set the name, the registers and the interrupt.
\
\ Only tested with a model for QEMU, not with a real chip.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

8 constant /regs
-1 value regs

\ Most registers are behind two others: one for the number, one for the data
: am! ( value number -- ) regs c! regs 1+ c! ;
: ir@ ( -- status ) regs c@ ;          \ reading clears it
: sample! ( byte -- ) regs 5 + c! ;

h# 10 constant sample-wanted           \ in the interrupt register

\ The chip is active, but does not interrupt the CPU
: chip-on ( -- )
  5 h# 21 am!
  h# 43 h# 41 am!                      \ from the CPU to the converter
  0 h# 69 am!                          \ mu-law, without filters
  2 h# 6a am!                          \ to the loudspeaker
  h# 08 h# 44 am!                      \ tell when a sample is wanted
  ir@ drop
;
: chip-off ( -- ) 0 h# 44 am! 0 h# 21 am! ;

\ A sample takes 1/8 ms, so without an answer the chip does not work
: wait-sample ( -- ok? )
  get-msecs d# 20 +
  begin
    ir@ sample-wanted and if drop true exit then
    get-msecs over - 0>
  until
  drop false
;

external

: open ( -- flag )
  regs -1 = if
    " reg" get-my-property if false exit then
    decode-phys 2swap 2drop            ( phys.lo phys.hi )
    /regs " map-in" $call-parent to regs
  then
  chip-on true
;

: close ( -- )
  regs -1 = if exit then
  chip-off
  regs /regs " map-out" $call-parent
  -1 to regs
;

overload
: write ( addr len -- actual )
  dup 0 ?do                            ( addr len )
    wait-sample 0= if 2drop i unloop exit then
    over i + c@ sample!
  loop
  nip
;

headerless

\ One period of 500 Hz, about a quarter of the full volume
create tone
  h# a0 c, h# a0 c, h# a0 c, h# a0 c, h# a0 c, h# a0 c, h# a0 c, h# a0 c,
  h# 20 c, h# 20 c, h# 20 c, h# 20 c, h# 20 c, h# 20 c, h# 20 c, h# 20 c,

external

: beep ( -- )
  d# 100 0 do                          \ 0.2 seconds
    tone d# 16 write d# 16 <> if unloop exit then
  loop
;

\ Something to hear, and an error if the chip takes no samples
: selftest ( -- error? )
  open 0= if true exit then
  beep tone d# 16 write d# 16 <>
  close
;

end0
