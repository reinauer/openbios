\ tag: PowerPC CPU context and debugger hooks
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

include config.fs

\ -------------------------------------------------------------------------
\ registers
\ -------------------------------------------------------------------------

: (ppc-ctx@) ( offset-cells -- val )
  saved-context ?dup 0= if drop 0 exit then
  swap cells + @
  ;

: %pc  h# 3 (ppc-ctx@) ;
: %lr  h# 1 (ppc-ctx@) ;
: %ctr h# 8 (ppc-ctx@) ;
: %cr  h# 9 (ppc-ctx@) ;
: %xer h# a (ppc-ctx@) ;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 3 cells + !
  ;

: %r0  h# 5 (ppc-ctx@) ;
: %r1  h# 2 (ppc-ctx@) ;
: %r2  h# 6 (ppc-ctx@) ;
: %r3  h# 7 (ppc-ctx@) ;
: %r4  h# b (ppc-ctx@) ;
: %r5  h# c (ppc-ctx@) ;
: %r6  h# d (ppc-ctx@) ;
: %r7  h# e (ppc-ctx@) ;
: %r8  h# f (ppc-ctx@) ;
: %r9  h# 10 (ppc-ctx@) ;
: %r10 h# 11 (ppc-ctx@) ;
: %r11 h# 12 (ppc-ctx@) ;
: %r12 h# 13 (ppc-ctx@) ;
: %r13 h# 14 (ppc-ctx@) ;
: %r14 h# 15 (ppc-ctx@) ;
: %r15 h# 16 (ppc-ctx@) ;
: %r16 h# 17 (ppc-ctx@) ;
: %r17 h# 18 (ppc-ctx@) ;
: %r18 h# 19 (ppc-ctx@) ;
: %r19 h# 1a (ppc-ctx@) ;
: %r20 h# 1b (ppc-ctx@) ;
: %r21 h# 1c (ppc-ctx@) ;
: %r22 h# 1d (ppc-ctx@) ;
: %r23 h# 1e (ppc-ctx@) ;
: %r24 h# 1f (ppc-ctx@) ;
: %r25 h# 20 (ppc-ctx@) ;
: %r26 h# 21 (ppc-ctx@) ;
: %r27 h# 22 (ppc-ctx@) ;
: %r28 h# 23 (ppc-ctx@) ;
: %r29 h# 24 (ppc-ctx@) ;
: %r30 h# 25 (ppc-ctx@) ;
: %r31 h# 26 (ppc-ctx@) ;

: (ppc-.registers) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  cr
  s" %pc:  " type %pc  u. s" %lr:  " type %lr  u. cr
  s" %cr:  " type %cr  u. s" %ctr: " type %ctr u. s" %xer: " type %xer u. cr
  s" %r0:  " type %r0  u. s" %r1:  " type %r1  u. s" %r2:  " type %r2  u. s" %r3:  " type %r3  u. cr
  s" %r4:  " type %r4  u. s" %r5:  " type %r5  u. s" %r6:  " type %r6  u. s" %r7:  " type %r7  u. cr
  s" %r8:  " type %r8  u. s" %r9:  " type %r9  u. s" %r10: " type %r10 u. s" %r11: " type %r11 u. cr
  s" %r12: " type %r12 u. s" %r13: " type %r13 u. s" %r14: " type %r14 u. s" %r15: " type %r15 u. cr
  s" %r16: " type %r16 u. s" %r17: " type %r17 u. s" %r18: " type %r18 u. s" %r19: " type %r19 u. cr
  s" %r20: " type %r20 u. s" %r21: " type %r21 u. s" %r22: " type %r22 u. s" %r23: " type %r23 u. cr
  s" %r24: " type %r24 u. s" %r25: " type %r25 u. s" %r26: " type %r26 u. s" %r27: " type %r27 u. cr
  s" %r28: " type %r28 u. s" %r29: " type %r29 u. s" %r30: " type %r30 u. s" %r31: " type %r31 u. cr
  r> base !
  ;

: (ppc-.fregisters) ( -- )
  ." FPU context not saved on PowerPC" cr
  ;

: (ppc-ra@) ( -- addr )
  %r1 ?dup if
    4 + lpeek if exit then
  then
  %pc
  ;

: (ppc-ctrace) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  ." PC: " %pc .adr cr
  %r1 d# 16 0 do
    dup 0= if leave then
    dup 3 and 0<> if leave then
    dup lpeek 0= if leave then
    ( sp next-sp )
    dup 0= if drop leave then
    dup 2 pick u<= if drop leave then
    dup 4 + lpeek if
      ."   " .adr cr
    then
    nip
  loop
  drop
  r> base !
  ;

: (ppc-flush-icache) ( addr len -- )
  s" (flush-icache-range)" $find if
    execute
  else
    2drop 2drop
  then
  ;

: (ppc-bp-patch) ( addr -- saved ok? )
  dup lpeek 0= if drop 0 false exit then
  h# 7fe00008 2 pick lpoke 0= if 2drop 0 false exit then
  swap 4 (ppc-flush-icache)
  true
  ;

: (ppc-bp-unpatch) ( saved addr -- )
  tuck lpoke drop
  4 (ppc-flush-icache)
  ;

['] %pc to (arch-pc@)
['] set-pc to (arch-pc!)
['] (ppc-ra@) to (arch-ra@)
['] (ppc-.registers) to (arch-.registers)
['] (ppc-.fregisters) to (arch-.fregisters)
['] (ppc-ctrace) to (arch-ctrace)
['] (ppc-bp-patch) to (bp-patch)
['] (ppc-bp-unpatch) to (bp-unpatch)

\ -------------------------------------------------------------------------
\ other
\ -------------------------------------------------------------------------

\ Fill bytes at addr with 32-bit quad value (IEEE 1275 / BootX)
: filll ( addr bytes quad -- )
  swap -4 and dup 0<= if
    2drop drop exit
  then
  over dup 8 rshift xor h# ffffff and 0= if
    swap h# ff and fill
    exit
  then
  swap 2 pick l!
  4 - 4
  begin
    over 0>
  while
    2dup min >r
    2 pick dup 2 pick + r@ move
    swap r@ -
    swap r> +
  repeat
  3drop
  ;

\ Set by BootX when booting Mac OS X
defer spin
