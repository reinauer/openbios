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

\ A keyboard answers to a reset, in half a second. The registers are those of
\ the first channel.
: sun-keyboard? ( virt -- flag )
  /kbd-setup 0 do kbd-setup i + c@ over rb! loop
  1 over 2+ rb!
  false swap                           ( flag virt )
  d# 500 0 do
    dup rb@ 1 and if
      dup 2+ rb@ drop nip true swap leave
    then
    1 ms
  loop
  drop
;
