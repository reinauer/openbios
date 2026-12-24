\ tag: compute the default program load address from the installed RAM
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ Join the RAM size halves; saturate if the size does not fit in a cell
: (ram-size) ( ram-lo ram-hi -- size )
  /n 8 = if
    d# 32 lshift or
  else
    if drop -1 then
  then
;

\ Place load-base above the firmware heap. The gap leaves room for programs
\ linked low in RAM: half of the free memory, but at most 16 MiB.
\ Returns false if the heap does not end inside RAM.
: (pick-load-base) ( heap-end ram-base ram-size -- addr true | false )
  >r tuck -                             ( ram-base heap-offs  R: ram-size )
  dup r@ u< 0= if r> 3drop false exit then
  r@ over - 1 rshift                    ( ram-base heap-offs gap )
  dup h# 1000000 u> if drop h# 1000000 then
  over + h# 1fffff + h# 1fffff invert and
  dup r> u< if                          ( ram-base heap-offs offs )
    nip
  else
    drop h# fff + h# fff invert and     \ too little RAM to round up
  then
  + true
;

\ Replace the built-in load-base default. A value the user has set is kept.
: init-load-base ( ram-base ram-lo ram-hi -- )
  (ram-size)
  " (heap-end)" $find 0= if 2drop 2drop exit then
  execute -rot                          ( heap-end ram-base ram-size )
  (pick-load-base) 0= if exit then      ( addr )
  " load-base" find-config ?dup 0= if drop exit then
  swap base @ >r hex (u.) r> base !     ( cfg str len )
  2 pick >cf.default 2@ (parse-hex-int) if
    " load-base" evaluate =
  else
    false
  then
  >r 2 pick config-default r>           ( cfg unchanged? )
  if (set-default) else drop then
;
