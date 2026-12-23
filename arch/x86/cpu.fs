\ tag: x86 / AMD64 CPU context and debugger hooks
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

include config.fs

: (x86-ctx@) ( offset -- val )
  saved-context ?dup 0= if drop 0 exit then
  + l@
  ;

[IFDEF] CONFIG_AMD64
: %edi    h# 10 (x86-ctx@) ;
: %esi    h# 14 (x86-ctx@) ;
: %ebp    h# 18 (x86-ctx@) ;
: %esp    h# 1c (x86-ctx@) ;
: %ebx    h# 20 (x86-ctx@) ;
: %edx    h# 24 (x86-ctx@) ;
: %ecx    h# 28 (x86-ctx@) ;
: %eax    h# 2c (x86-ctx@) ;
: %eflags h# 40 (x86-ctx@) ;
: %rip    h# 44 (x86-ctx@) ;
: %pc     %rip ;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 44 + l!
  ;

: (x86-.registers) ( -- )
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

: (x86-.fregisters) ( -- )
  ." x87/SSE context not saved on AMD64" cr
  ;

: (x86-ra@) ( -- addr )
  %esp ?dup if
    xpeek if exit then
  then
  %pc
  ;

: (x86-ctrace) ( -- )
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
[ELSE]
: %edi    h# 08 (x86-ctx@) ;
: %esi    h# 0c (x86-ctx@) ;
: %ebp    h# 10 (x86-ctx@) ;
: %esp    h# 14 (x86-ctx@) ;
: %ebx    h# 18 (x86-ctx@) ;
: %edx    h# 1c (x86-ctx@) ;
: %ecx    h# 20 (x86-ctx@) ;
: %eax    h# 24 (x86-ctx@) ;
: %eflags h# 38 (x86-ctx@) ;
: %eip    h# 3c (x86-ctx@) ;
: %cs     h# 40 (x86-ctx@) ;
: %pc     %eip ;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 3c + l!
  ;

: (x86-.registers) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  cr
  s" %eip:    " type %eip    u. s" %cs:     " type %cs     u. s" %eflags: " type %eflags u. cr
  s" %eax:    " type %eax    u. s" %ebx:    " type %ebx    u. s" %ecx:    " type %ecx    u. s" %edx:    " type %edx u. cr
  s" %esi:    " type %esi    u. s" %edi:    " type %edi    u. s" %ebp:    " type %ebp    u. s" %esp:    " type %esp u. cr
  r> base !
  ;

: (x86-.fregisters) ( -- )
  ." x87/SSE context not saved on x86" cr
  ;

: (x86-ra@) ( -- addr )
  %esp ?dup if
    lpeek if exit then
  then
  %pc
  ;

: (x86-ctrace) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  ." EIP: " %pc .adr cr
  %ebp d# 16 0 do
    dup 0= if leave then
    dup 3 and 0<> if leave then
    dup 4 + lpeek 0= if leave then
    ?dup if ."   " .adr cr then
    dup lpeek 0= if leave then
    dup 0= if drop leave then
    dup 2 pick u<= if drop leave then
    nip
  loop
  drop
  r> base !
  ;
[THEN]

: (x86-bp-patch) ( addr -- saved ok? )
  dup cpeek 0= if drop 0 false exit then
  h# cc 2 pick cpoke 0= if 2drop 0 false exit then
  nip true
  ;

: (x86-bp-unpatch) ( saved addr -- )
  tuck cpoke drop drop
  ;

['] %pc to (arch-pc@)
['] set-pc to (arch-pc!)
['] (x86-ra@) to (arch-ra@)
['] (x86-.registers) to (arch-.registers)
['] (x86-.fregisters) to (arch-.fregisters)
['] (x86-ctrace) to (arch-ctrace)
['] (x86-bp-patch) to (bp-patch)
['] (x86-bp-unpatch) to (bp-unpatch)
