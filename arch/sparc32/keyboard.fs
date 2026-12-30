\ Look for a Sun keyboard
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ It is behind the second serial chip, with 1200 baud
create kbd-setup
  9 c, h# 80 c,  4 c, h# 44 c,  d# 11 c, h# 50 c,  d# 12 c, d# 126 c,
  d# 13 c, 0 c,  d# 14 c, 3 c,  3 c, h# c1 c,  5 c, h# 6a c,
here kbd-setup - constant /kbd-setup

: kbd-byte ( virt msecs -- byte | -1 )
  -1 swap 0 do                         ( virt byte )
    over rb@ 1 and if drop dup 2+ rb@ leave then
    1 ms
  loop
  nip
;

\ A keyboard answers to a reset with ff and its type, in half a second. Other
\ bytes are noise: the line of a missing keyboard is open. The registers are
\ those of the first channel.
: sun-keyboard? ( virt -- flag )
  /kbd-setup 0 do kbd-setup i + c@ over rb! loop
  1 over 2+ rb!
  false swap                           ( flag virt )
  d# 500 0 do
    dup 1 kbd-byte h# ff = if
      dup d# 100 kbd-byte 1 h# 10 within
      if nip true swap leave then
    then
  loop
  drop
;
