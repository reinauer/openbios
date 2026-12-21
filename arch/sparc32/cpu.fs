include config.fs

\ SPARC32 cpu registers

: (sparc32-ctx@) ( offset -- val )
  saved-context ?dup 0= if drop 0 exit then
  + @
  ;

: %g0 0 ;
: %g1 h# 14 (sparc32-ctx@) ;
: %g2 h# 18 (sparc32-ctx@) ;
: %g3 h# 1c (sparc32-ctx@) ;
: %g4 h# 20 (sparc32-ctx@) ;
: %g5 h# 24 (sparc32-ctx@) ;
: %g6 h# 28 (sparc32-ctx@) ;
: %g7 h# 2c (sparc32-ctx@) ;

: %psr h# 0 (sparc32-ctx@) ;
: %wim h# 4 (sparc32-ctx@) ;
: %pc  h# 250 (sparc32-ctx@) ;
: %npc h# 254 (sparc32-ctx@) ;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 250 + !
  ;

: set-npc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 254 + !
  ;

: (.sparc32-rgrp) ( base-off ch start count -- )
  0 ?do
    dup i + >r
    ." %" over emit r@ base @ >r decimal (.) type r> base ! ." : "
    2 pick r> 4 * + (sparc32-ctx@) u. cr
  loop
  3drop
  ;

: .globals
  cr
  s" %psr: " type %psr u. cr
  s" %wim: " type %wim u. cr
  s" %pc:  " type %pc  u. cr
  s" %npc: " type %npc u. cr
  s" %g0:  " type %g0  u. cr
  h# 10 67 1 7 (.sparc32-rgrp)
;

\ Local registers
\ WARNING: currently only window 0 (current window) supported

: %o0 h# 30 (sparc32-ctx@) ;
: %o1 h# 34 (sparc32-ctx@) ;
: %o2 h# 38 (sparc32-ctx@) ;
: %o3 h# 3c (sparc32-ctx@) ;
: %o4 h# 40 (sparc32-ctx@) ;
: %o5 h# 44 (sparc32-ctx@) ;
: %o6 h# 48 (sparc32-ctx@) ;
: %o7 h# 4c (sparc32-ctx@) ;

: %l0 h# 50 (sparc32-ctx@) ;
: %l1 h# 54 (sparc32-ctx@) ;
: %l2 h# 58 (sparc32-ctx@) ;
: %l3 h# 5c (sparc32-ctx@) ;
: %l4 h# 60 (sparc32-ctx@) ;
: %l5 h# 64 (sparc32-ctx@) ;
: %l6 h# 68 (sparc32-ctx@) ;
: %l7 h# 6c (sparc32-ctx@) ;

: %i0 h# 70 (sparc32-ctx@) ;
: %i1 h# 74 (sparc32-ctx@) ;
: %i2 h# 78 (sparc32-ctx@) ;
: %i3 h# 7c (sparc32-ctx@) ;
: %i4 h# 80 (sparc32-ctx@) ;
: %i5 h# 84 (sparc32-ctx@) ;
: %i6 h# 88 (sparc32-ctx@) ;
: %i7 h# 8c (sparc32-ctx@) ;

: .locals
  cr h# 30 6f 0 8 (.sparc32-rgrp)
  cr h# 50 6c 0 8 (.sparc32-rgrp)
  cr h# 70 69 0 8 (.sparc32-rgrp)
;

: (sparc32-.registers) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  .globals .locals
  r> base !
;

: (sparc32-.fregisters) ( -- )
  ." FPU context not saved on SPARC32" cr
;

: (sparc32-ra@) ( -- addr )
  %o7 ?dup if 8 + else %pc then
;

: (sparc32-ctrace) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  ." PC: " %pc .adr cr
  %o7 ?dup if ."   " 8 + .adr cr then
  %i6 d# 16 0 do
    dup 0= if leave then
    dup 7 and 0<> if leave then
    dup d# 15 cells + lpeek 0= if leave then
    ?dup if ."   " 8 + .adr cr then
    dup d# 14 cells + lpeek 0= if leave then
    dup 0= if drop leave then
    dup 2 pick u<= if drop leave then
    nip
  loop
  drop
  r> base !
;

: (sparc32-bp-patch) ( addr -- saved ok? )
  dup lpeek 0= if drop 0 false exit then
  h# 91d0207e 2 pick lpoke 0= if 2drop 0 false exit then
  nip true
;

: (sparc32-bp-unpatch) ( saved addr -- )
  tuck lpoke drop drop
;

['] %pc to (arch-pc@)
['] set-pc to (arch-pc!)
['] (sparc32-ra@) to (arch-ra@)
['] (sparc32-.registers) to (arch-.registers)
['] (sparc32-.fregisters) to (arch-.fregisters)
['] (sparc32-ctrace) to (arch-ctrace)
['] (sparc32-bp-patch) to (bp-patch)
['] (sparc32-bp-unpatch) to (bp-unpatch)
