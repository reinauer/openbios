\ tag: AMD64 CPU context and debugger hooks
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

include config.fs

: (amd64-ctx@) ( offset -- val )
  saved-context ?dup 0= if drop 0 exit then
  + l@
  ;

: %edi    h# 10 (amd64-ctx@) ;
: %esi    h# 14 (amd64-ctx@) ;
: %ebp    h# 18 (amd64-ctx@) ;
: %esp    h# 1c (amd64-ctx@) ;
: %ebx    h# 20 (amd64-ctx@) ;
: %edx    h# 24 (amd64-ctx@) ;
: %ecx    h# 28 (amd64-ctx@) ;
: %eax    h# 2c (amd64-ctx@) ;
: %eflags h# 40 (amd64-ctx@) ;
: %rip    h# 44 (amd64-ctx@) ;
: %pc     %rip ;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 44 + l!
  ;

: (amd64-.registers) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  cr
  s" %rip: " type %rip u. s" %eflags: " type %eflags u. cr
  s" %rax: " type %eax u. s" %rbx: " type %ebx u. s" %rcx: " type %ecx u. s" %rdx: " type %edx u. cr
  s" %rsi: " type %esi u. s" %rdi: " type %edi u. s" %rbp: " type %ebp u. s" %rsp: " type %esp u. cr
  r> base !
  ;

: (amd64-.fregisters) ( -- )
  ." x87/SSE context not saved on AMD64" cr
  ;

: (amd64-ra@) ( -- addr )
  %esp ?dup if
    xpeek if exit then
  then
  %pc
  ;

: (amd64-ctrace) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  ." RIP: " %pc .adr cr
  %ebp d# 16 0 do
    dup 0= if leave then
    dup 7 and 0<> if leave then
    dup 8 + xpeek 0= if leave then
    ?dup if ."   " .adr cr then
    dup xpeek 0= if leave then
    dup 0= if drop leave then
    dup 2 pick u<= if drop leave then
    nip
  loop
  drop
  r> base !
  ;

: (amd64-bp-patch) ( addr -- saved ok? )
  dup cpeek 0= if drop 0 false exit then
  h# cc 2 pick cpoke 0= if 2drop 0 false exit then
  nip true
  ;

: (amd64-bp-unpatch) ( saved addr -- )
  tuck cpoke drop drop
  ;

['] %pc to (arch-pc@)
['] set-pc to (arch-pc!)
['] (amd64-ra@) to (arch-ra@)
['] (amd64-.registers) to (arch-.registers)
['] (amd64-.fregisters) to (arch-.fregisters)
['] (amd64-ctrace) to (arch-ctrace)
['] (amd64-bp-patch) to (bp-patch)
['] (amd64-bp-unpatch) to (bp-unpatch)
