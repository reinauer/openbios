\ tag: compute the default program load address from the installed RAM
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ Join 32-bit halves; saturate if the number does not fit in a cell
: (join-64) ( lo hi -- n )
  /n 8 = if
    d# 32 lshift or
  else
    if drop -1 then
  then
;

\ First free RAM at or above the end of the firmware heap
: (free-range) ( heap-end -- start size true | false )
  >r 0 begin dup memmap@ while          ( index base. size. type  R: heap-end )
    1 = >r (join-64) >r (join-64) r> r> ( index base size free? )
    2 pick r@ u< 0= and if
      r> drop rot drop true exit
    then
    2drop 1+
  repeat
  r> 2drop false
;

\ Leave a gap below load-base for programs linked low in RAM: half of the
\ free memory, but at most 16 MiB.
: (pick-load-base) ( start size -- addr )
  2dup 1 rshift dup h# 1000000 u> if drop h# 1000000 then
  + dup h# 1fffff + h# 1fffff invert and ( start size addr rounded )
  dup 4 pick - 3 pick u< if
    nip
  else
    drop h# fff + h# fff invert and     \ too little RAM to round up
  then
  nip nip
;

\ Replace the built-in load-base default. A value the user has set is kept.
: init-load-base ( -- )
  " (heap-end)" $find 0= if 2drop exit then
  execute (free-range) 0= if exit then
  (pick-load-base)                      ( addr )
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
