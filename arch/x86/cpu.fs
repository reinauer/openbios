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
: (amd64-ctx@) ( offset -- val )
  saved-context ?dup 0= if drop 0 exit then
  + x@
  ;

\ Offsets in struct context, see context.h
: %r15     h# 00 (amd64-ctx@) ;
: %r14     h# 08 (amd64-ctx@) ;
: %r13     h# 10 (amd64-ctx@) ;
: %r12     h# 18 (amd64-ctx@) ;
: %r11     h# 20 (amd64-ctx@) ;
: %r10     h# 28 (amd64-ctx@) ;
: %r9      h# 30 (amd64-ctx@) ;
: %r8      h# 38 (amd64-ctx@) ;
: %rdi     h# 40 (amd64-ctx@) ;
: %rsi     h# 48 (amd64-ctx@) ;
: %rbp     h# 50 (amd64-ctx@) ;
: %rbx     h# 58 (amd64-ctx@) ;
: %rdx     h# 60 (amd64-ctx@) ;
: %rcx     h# 68 (amd64-ctx@) ;
: %rax     h# 70 (amd64-ctx@) ;
: %rflags  h# 78 (amd64-ctx@) ;
: %rip     h# 80 (amd64-ctx@) ;
: %rsp     saved-context dup if h# 88 + then ;
: %pc      %rip ;

: set-pc ( addr -- )
  saved-context ?dup 0= if drop exit then
  h# 80 + x!
  ;

: (x86-.registers) ( -- )
  saved-context 0= if
    ." No saved context" cr exit
  then
  base @ >r hex
  cr
  s" %rip: " type %rip u. s" %rflags: " type %rflags u. cr
  s" %rax: " type %rax u. s" %rbx: " type %rbx u. s" %rcx: " type %rcx u. s" %rdx: " type %rdx u. cr
  s" %rsi: " type %rsi u. s" %rdi: " type %rdi u. s" %rbp: " type %rbp u. s" %rsp: " type %rsp u. cr
  s" %r8: " type %r8 u. s" %r9: " type %r9 u. s" %r10: " type %r10 u. s" %r11: " type %r11 u. cr
  s" %r12: " type %r12 u. s" %r13: " type %r13 u. s" %r14: " type %r14 u. s" %r15: " type %r15 u. cr
  r> base !
  ;

: (x86-.fregisters) ( -- )
  ." x87/SSE context not saved on AMD64" cr
  ;

: (x86-ra@) ( -- addr )
  %rsp ?dup if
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
  %rbp d# 16 0 do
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
