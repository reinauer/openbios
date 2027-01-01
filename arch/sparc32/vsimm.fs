\ tag: look for displays in the memory slots of an SS-10SX or SS-20
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ An empty slot has no answer, or always the same one
: vsimm? ( addr -- flag )
  0 h# 1000 " (ofmem-map-io)" evaluate  ( virt )
  dup cpeek if
    drop
    h# 155 over h# 18 + w!  h# aa over h# 1a + w!
    dup h# 18 + w@ h# 155 =  over h# 1a + w@ h# aa = and
  else false then                      ( virt flag )
  swap h# 1000 " ofmem-release-io" evaluate
;

: probe-vsimm ( space addr mbus-khz -- )
  over vsimm? 0= if 3drop exit then
  \ The memory controller has a bit for each slot of 64 MB
  swap d# 26 rshift h# f and 2 + 1 swap lshift   ( space mbus-khz bit )
  base @ >r hex
  swap <# u#s drop [char] , hold u#s u#> strdup  ( space args len )
  rot <# u#s u#> strdup                          ( args len unit len )
  r> base !
  " /obio" begin-package
  " cgfourteen" eval-fcode-module
  end-package
;

: sparc32-probe-vsimms ( mach-id -- )
  case
    d# 64 of
      1 h# 90000000 d# 40000 probe-vsimm
      2 h# 94000000 d# 40000 probe-vsimm
    endof
    d# 65 of
      1 h# 90000000 d# 50000 probe-vsimm
      2 h# 9c000000 d# 50000 probe-vsimm
    endof
  endcase
;
