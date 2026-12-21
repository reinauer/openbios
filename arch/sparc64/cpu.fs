include config.fs

\ SPARC64 trap registers

: (sparc64-ctx@) ( offset -- val )
  saved-context ?dup 0= if drop 0 exit then
  + @
  ;

: %tl-c h# c8 (sparc64-ctx@) ;
: %tba h# 4e0 (sparc64-ctx@) ;

: tl-offset ( level -- offset )
  h# 20 * h# 4f0 h# 60 + swap -
;

: %tpc ( level -- n ) tl-offset (sparc64-ctx@) ;
: %tnpc ( level -- n ) tl-offset h# 8 + (sparc64-ctx@) ;
: %tstate ( level -- n ) tl-offset h# 10 + (sparc64-ctx@) ;
: %tt ( level -- n ) tl-offset h# 18 + (sparc64-ctx@) ;

: .trap-registers
  cr
  s" %tba: " type %tba u. cr
  s" %tl-c: " type %tl-c u. cr
  s" %tpc: " type %tl-c %tpc u. cr
  s" %tnpc: " type %tl-c %tnpc u. cr
  s" %tstate: " type %tl-c %tstate u. cr
  s" %tt: " type %tl-c %tt u. cr
;

: trap? %tl-c 0 > if true else false then ;

\ SPARC64 cpu registers

: %g0 0 ;
: %g1 h# 30 (sparc64-ctx@) ;
: %g2 h# 38 (sparc64-ctx@) ;
: %g3 h# 40 (sparc64-ctx@) ;
: %g4 h# 48 (sparc64-ctx@) ;
: %g5 h# 50 (sparc64-ctx@) ;
: %g6 h# 58 (sparc64-ctx@) ;
: %g7 h# 60 (sparc64-ctx@) ;

: %pc
  trap? if
    %tl-c %tpc
  else
    h# 4d0 (sparc64-ctx@)
  then
;

: %npc
  trap? if
    %tl-c %tnpc
  else
    h# 4d8 (sparc64-ctx@)
  then
;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 4d0 + !
;

: set-npc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 4d8 + !
;

: %pstate h# b0 (sparc64-ctx@) ;
: %y h# b8 (sparc64-ctx@) ;

: %cwp h# 0 (sparc64-ctx@) ;
: %cansave h# 8 (sparc64-ctx@) ;
: %canrestore h# 10 (sparc64-ctx@) ;
: %otherwin h# 18 (sparc64-ctx@) ;
: %wstate h# 20 (sparc64-ctx@) ;
: %cleanwin h# 28 (sparc64-ctx@) ;

: (.sparc64-rgrp) ( base-off ch start count -- )
  0 ?do
    dup i + >r
    ." %" over emit r@ base @ >r decimal (.) type r> base ! ." : "
    2 pick r> 8 * + (sparc64-ctx@) u. cr
  loop
  3drop
  ;

: .globals
  cr
  s" %pstate: " type %pstate u. cr
  s" %y: " type %y u. cr
  s" %pc: " type %pc u. cr
  s" %npc: " type %npc u. cr
  s" %cwp: " type %cwp u. cr
  s" %cansave: " type %cansave u. cr
  s" %canrestore: " type %canrestore u. cr
  s" %otherwin: " type %otherwin u. cr
  s" %wstate: " type %wstate u. cr
  s" %cleanwin: " type %cleanwin u. cr
  s" %g0: " type %g0 u. cr
  h# 28 67 1 7 (.sparc64-rgrp)
;

\ Local registers
\ WARNING: currently only window 0 (current window) supported

: %o0 h# 70 (sparc64-ctx@) ;
: %o1 h# 78 (sparc64-ctx@) ;
: %o2 h# 80 (sparc64-ctx@) ;
: %o3 h# 88 (sparc64-ctx@) ;
: %o4 h# 90 (sparc64-ctx@) ;
: %o5 h# 98 (sparc64-ctx@) ;
: %o6 h# a0 (sparc64-ctx@) ;
: %o7 h# a8 (sparc64-ctx@) ;

: %l0 h# d0 (sparc64-ctx@) ;
: %l1 h# d8 (sparc64-ctx@) ;
: %l2 h# e0 (sparc64-ctx@) ;
: %l3 h# e8 (sparc64-ctx@) ;
: %l4 h# f0 (sparc64-ctx@) ;
: %l5 h# f8 (sparc64-ctx@) ;
: %l6 h# 100 (sparc64-ctx@) ;
: %l7 h# 108 (sparc64-ctx@) ;

: %i0 h# 110 (sparc64-ctx@) ;
: %i1 h# 118 (sparc64-ctx@) ;
: %i2 h# 120 (sparc64-ctx@) ;
: %i3 h# 128 (sparc64-ctx@) ;
: %i4 h# 130 (sparc64-ctx@) ;
: %i5 h# 138 (sparc64-ctx@) ;
: %i6 h# 140 (sparc64-ctx@) ;
: %i7 h# 148 (sparc64-ctx@) ;

: .locals
  cr h# 70 6f 0 8 (.sparc64-rgrp)
  cr h# d0 6c 0 8 (.sparc64-rgrp)
  cr h# 110 69 0 8 (.sparc64-rgrp)
;

: (sparc64-.registers) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  .globals .locals
  r> base !
;

: (sparc64-.fregisters) ( -- )
  ." FPU context not saved on SPARC64" cr
;

: (sparc64-ra@) ( -- addr )
  %o7 ?dup if 8 + else %pc then
;

: (sparc64-ctrace) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  ." PC: " %pc .adr cr
  %o7 ?dup if ."   " 8 + .adr cr then
  %i6 d# 16 0 do
    dup 0= if leave then
    dup 1 and if
      h# 7ff +
      dup 7 and 0<> if leave then
      dup h# 78 + xpeek 0= if leave then
      ?dup if ."   " 8 + .adr cr then
      dup h# 70 + xpeek 0= if leave then
    else
      dup 7 and 0<> if leave then
      dup h# 3c + lpeek 0= if leave then
      ?dup if ."   " 8 + .adr cr then
      dup h# 38 + lpeek 0= if leave then
    then
    dup 0= if drop leave then
    dup 2 pick u<= if drop leave then
    nip
  loop
  drop
  r> base !
;

: (sparc64-bp-patch) ( addr -- saved ok? )
  dup lpeek 0= if drop 0 false exit then
  h# 91d0207e 2 pick lpoke 0= if 2drop 0 false exit then
  nip true
;

: (sparc64-bp-unpatch) ( saved addr -- )
  tuck lpoke drop drop
;

['] %pc to (arch-pc@)
['] set-pc to (arch-pc!)
['] (sparc64-ra@) to (arch-ra@)
['] (sparc64-.registers) to (arch-.registers)
['] (sparc64-.fregisters) to (arch-.fregisters)
['] (sparc64-ctrace) to (arch-ctrace)
['] (sparc64-bp-patch) to (bp-patch)
['] (sparc64-bp-unpatch) to (bp-unpatch)

\ Debugger support
defer debugger-hook

: init-debugger-hook ( xt )
  dup to debugger-hook
;

\ Used by Milax
variable warning
