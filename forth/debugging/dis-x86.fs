\ tag: x86/x86-64 disassembler
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

hex

0 value (x86-start)
0 value (x86-cur)
0 value (x86-66?)
0 value (x86-67?)
0 value (x86-rex)
0 value (x86-fail?)
0 value (x86-mod)
0 value (x86-rm)

: (x86-u8) ( -- b )
  (x86-cur) cpeek if
    (x86-cur) 1+ to (x86-cur)
  else
    true to (x86-fail?) 0
  then
  ;

: (x86-u) ( nbytes -- u )
  0 swap 0 ?do (x86-u8) i 3 lshift lshift or loop
  ;

: (x86-s8) ( -- s )
  (x86-u8) dup h# 80 and if h# 100 - then
  ;

: (x86-s32) ( -- s )
  4 (x86-u) dup h# 80000000 and if
    h# 100000000 swap - negate
  then
  ;

: (x86-opbytes) ( -- n )
  (x86-rex) 8 and if 8 exit then
  (x86-66?) if 2 exit then
  4
  ;

: (.x86-reg) ( idx size -- )
  over h# 0f and swap
  dup 1 = if
    drop
    (x86-rex) 0= if
      7 and 2 * s" alcldlblahchdhbh" drop + 2 type
    else
      4 * s" al  cl  dl  bl  spl bpl sil dil r8b r9b r10br11br12br13br14br15b"
      drop + 4 -trailing type
    then
    drop exit
  then
  dup 2 = if
    drop 4 * s" ax  cx  dx  bx  sp  bp  si  di  r8w r9w r10wr11wr12wr13wr14wr15w"
    drop + 4 -trailing type
  else
    8 = if
      3 * s" raxrcxrdxrbxrsprbprsirdir8 r9 r10r11r12r13r14r15"
      drop + 3 -trailing type
    else
      4 * s" eax ecx edx ebx esp ebp esi edi r8d r9d r10dr11dr12dr13dr14dr15d"
      drop + 4 -trailing type
    then
  then
  drop
  ;

: (.x86-areg) ( idx -- )
  64bit? (x86-67?) 0= and if 8 else 4 then (.x86-reg)
  ;

: (.x86-sdisp) ( d -- )
  dup 0< if ." -0x" negate (u.) type else ." +0x" (u.) type then
  ;

: (.x86-modrm-rm) ( modrm size -- )
  over 6 rshift 3 and to (x86-mod)
  over 7 and (x86-rex) 1 and if 8 or then to (x86-rm)
  (x86-mod) 3 = if nip (x86-rm) swap (.x86-reg) exit then
  2drop ." ["
  (x86-mod) 0= (x86-rm) 7 and 5 = and if
    64bit? if ." rip" (x86-s32) (.x86-sdisp) else ." 0x" 4 (x86-u) (u.) type then
    ." ]" exit
  then
  (x86-rm) 7 and 4 = if
    (x86-u8)
    dup 7 and (x86-rex) 1 and if 8 or then
    over 3 rshift 7 and (x86-rex) 2 and if 8 or then
    rot 6 rshift 3 and
    rot dup 7 and 5 = (x86-mod) 0= and if
      drop
      over 7 and 4 <> if
        over (.x86-areg) dup ?dup if ." *" 1 swap lshift (u.) type then
      then
      2drop (x86-s32) (.x86-sdisp) ." ]" exit
    then
    (.x86-areg)
    over 7 and 4 <> if
      ." +" over (.x86-areg) ?dup if ." *" 1 swap lshift (u.) type then
    else drop then
    drop
  else
    (x86-rm) (.x86-areg)
  then
  (x86-mod) dup 1 = if drop (x86-s8) (.x86-sdisp) else
    2 = if (x86-s32) (.x86-sdisp) then
  then
  ." ]"
  ;

: (x86-mreg) ( modrm -- reg )
  3 rshift 7 and (x86-rex) 4 and if 8 or then
  ;

: (.x86-alu-m) ( idx -- )
  7 and 3 * s" addor adcsbbandsubxorcmp" drop + 3 -trailing type
  ;

: (.x86-jcc-m) ( cc -- )
  h# 0f and 3 * s" o  no b  ae z  nz be a  s  ns p  np l  ge le g  "
  drop + 3 -trailing ." j" type
  ;

: (.x86-alu-op) ( op -- matched? )
  dup h# c6 and h# 00 = if
    dup 3 rshift (.x86-alu-m) space
    dup 4 and if
      dup 1 and if
        0 (x86-opbytes) (.x86-reg) ." , 0x"
        (x86-66?) if 2 else 4 then (x86-u) (u.) type
      else
        0 1 (.x86-reg) ." , 0x" (x86-u8) (u.) type
      then
      drop true exit
    then
    (x86-u8) swap
    dup 1 and if (x86-opbytes) else 1 then
    over 2 and if
      2 pick (x86-mreg) over (.x86-reg) ." , " nip (.x86-modrm-rm)
    else
      2 pick over (.x86-modrm-rm) ." , " nip swap (x86-mreg) swap (.x86-reg)
    then
    true exit
  then
  drop false
  ;

create (x86-simple-tab)
  90 c, 3 c, char n c, char o c, char p c,
  9c c, 5 c, char p c, char u c, char s c, char h c, char f c,
  9d c, 4 c, char p c, char o c, char p c, char f c,
  c3 c, 3 c, char r c, char e c, char t c,
  cb c, 4 c, char r c, char e c, char t c, char f c,
  cc c, 4 c, char i c, char n c, char t c, char 3 c,
  cf c, 4 c, char i c, char r c, char e c, char t c,
  ec c, 9 c, char i c, char n c, bl c, char a c, char l c, 2c c, bl c, char d c, char x c,
  ed c, a c, char i c, char n c, bl c, char e c, char a c, char x c, 2c c, bl c, char d c, char x c,
  ee c, a c, char o c, char u c, char t c, bl c, char d c, char x c, 2c c, bl c, char a c, char l c,
  ef c, b c, char o c, char u c, char t c, bl c, char d c, char x c, 2c c, bl c, char e c, char a c, char x c,
  f4 c, 3 c, char h c, char l c, char t c,
  fa c, 3 c, char c c, char l c, char i c,
  fb c, 3 c, char s c, char t c, char i c,
  fc c, 3 c, char c c, char l c, char d c,
  fd c, 3 c, char s c, char t c, char d c,
  0 c,

: (.x86-0f) ( -- ok? )
  (x86-u8)
  dup h# f0 and h# 80 = if (.x86-jcc-m) space (x86-s32) (x86-cur) + .adr true exit then
  dup 05 = if drop ." syscall" true exit then
  dup 31 = if drop ." rdtsc" true exit then
  dup a2 = if drop ." cpuid" true exit then
  dup af = if
    drop ." imul " (x86-u8) dup (x86-mreg) (x86-opbytes) (.x86-reg)
    ." , " (x86-opbytes) (.x86-modrm-rm) true exit
  then
  dup h# f6 and h# b6 = if
    dup 8 and if ." movsx " else ." movzx " then
    (x86-u8) dup (x86-mreg) (x86-opbytes) (.x86-reg) ." , "
    swap 1 and 1+ (.x86-modrm-rm) true exit
  then
  drop false
  ;

: (.x86-decode) ( -- ok? )
  (x86-u8)
  (x86-fail?) if drop false exit then
  dup (.x86-alu-op) if true exit then
  (x86-simple-tab) begin dup c@ ?dup while
    2 pick = if 1+ dup 1+ swap c@ type drop true exit then
    1+ dup c@ + 1+
  repeat drop
  dup h# f0 and h# 40 = 64bit? 0= and if
    dup 8 and if ." dec " else ." inc " then
    7 and (x86-opbytes) (.x86-reg) true exit
  then
  dup h# f0 and h# 50 = if
    dup 8 and if ." pop " else ." push " then
    7 and (x86-rex) 1 and if 8 or then
    64bit? (x86-66?) 0= and if 8 else (x86-opbytes) then (.x86-reg) true exit
  then
  dup h# f0 and h# 70 = if (.x86-jcc-m) space (x86-s8) (x86-cur) + .adr true exit then
  dup h# f8 and h# b0 = if
    ." mov " 7 and (x86-rex) 1 and if 8 or then 1 (.x86-reg)
    ." , 0x" (x86-u8) (u.) type true exit
  then
  dup h# f8 and h# b8 = if
    ." mov " 7 and (x86-rex) 1 and if 8 or then (x86-opbytes) (.x86-reg)
    ." , 0x"
    (x86-rex) 8 and if 8 else (x86-66?) if 2 else 4 then then (x86-u)
    (u.) type true exit
  then
  dup 0f = if drop (.x86-0f) exit then
  dup 68 = if drop ." push 0x" (x86-66?) if 2 else 4 then (x86-u) (u.) type true exit then
  dup 6a = if drop ." push 0x" (x86-u8) (u.) type true exit then
  dup 80 = over 81 = or over 83 = or if
    (x86-u8) dup (x86-mreg) (.x86-alu-m) space
    over 80 = if 1 else (x86-opbytes) then (.x86-modrm-rm) ." , "
    dup 83 = if
      drop (x86-s8) dup 0< if ." -0x" negate (u.) type else ." 0x" (u.) type then
    else
      80 = if 1 else (x86-66?) if 2 else 4 then then ." 0x" (x86-u) (u.) type
    then
    true exit
  then
  dup h# fe and 84 = if
    ." test " 1 and if (x86-opbytes) else 1 then
    >r (x86-u8) dup r@ (.x86-modrm-rm) ." , " (x86-mreg) r> (.x86-reg) true exit
  then
  dup h# fc and 88 = if
    ." mov " (x86-u8) swap
    dup 1 and if (x86-opbytes) else 1 then
    over 2 and if
      2 pick (x86-mreg) over (.x86-reg) ." , " nip (.x86-modrm-rm)
    else
      2 pick over (.x86-modrm-rm) ." , " nip swap (x86-mreg) swap (.x86-reg)
    then
    true exit
  then
  dup 8d = if
    drop ." lea " (x86-u8) dup (x86-mreg) (x86-opbytes) (.x86-reg)
    ." , " (x86-opbytes) (.x86-modrm-rm) true exit
  then
  dup h# fe and c0 = if
    (x86-u8) dup (x86-mreg) 7 and 3 *
    s" rolrorrclrcrshlshrsalsar" drop + 3 -trailing type space
    swap 1 and if (x86-opbytes) else 1 then (.x86-modrm-rm)
    ." , 0x" (x86-u8) (u.) type true exit
  then
  dup h# f7 and c2 = if
    8 and if ." retf 0x" else ." ret 0x" then 2 (x86-u) (u.) type true exit
  then
  dup h# fe and c6 = if
    (x86-u8) dup (x86-mreg) 0= if
      ." mov " over 1 and if (x86-opbytes) else 1 then (.x86-modrm-rm) ." , 0x"
      1 and if (x86-66?) if 2 else 4 then else 1 then (x86-u) (u.) type true exit
    then
    2drop false exit
  then
  dup cd = if drop ." int 0x" (x86-u8) (u.) type true exit then
  dup h# fc and e4 = if
    dup 2 and if ." out 0x" (x86-u8) (u.) type ." , " 1 and if ." eax" else ." al" then
    else ." in " 1 and if ." eax" else ." al" then ." , 0x" (x86-u8) (u.) type then
    true exit
  then
  dup h# fe and e8 = if
    1 and if ." jmp " else ." call " then (x86-s32) (x86-cur) + .adr true exit
  then
  dup eb = if drop ." jmp " (x86-s8) (x86-cur) + .adr true exit then
  dup fe = if
    drop (x86-u8) dup (x86-mreg)
    dup 0= if drop ." inc " 1 (.x86-modrm-rm) true exit then
    1 = if ." dec " 1 (.x86-modrm-rm) true exit then
    drop false exit
  then
  dup ff = if
    drop (x86-u8) dup (x86-mreg)
    dup 0= if drop ." inc "  (x86-opbytes) (.x86-modrm-rm) true exit then
    dup 1 = if drop ." dec "  (x86-opbytes) (.x86-modrm-rm) true exit then
    dup 2 = if drop ." call " 64bit? if 8 else 4 then (.x86-modrm-rm) true exit then
    dup 4 = if drop ." jmp "  64bit? if 8 else 4 then (.x86-modrm-rm) true exit then
    6 = if ." push " 64bit? if 8 else (x86-opbytes) then (.x86-modrm-rm) true exit then
    drop false exit
  then
  drop false
  ;

: (dis-x86) ( addr -- next-addr )
  base @ >r hex
  dup to (x86-start) dup to (x86-cur)
  false to (x86-66?) false to (x86-67?) 0 to (x86-rex) false to (x86-fail?)
  dup 8 u.r ." : "
  dup cpeek 0= if ." <unreadable>" cr 1+ r> base ! exit then
  2drop
  begin
    (x86-cur) cpeek if
      dup 66 = if drop true to (x86-66?) (x86-cur) 1+ to (x86-cur) false else
      dup 67 = if drop true to (x86-67?) (x86-cur) 1+ to (x86-cur) false else
      dup f2 = over f3 = or if drop (x86-cur) 1+ to (x86-cur) false else
      dup h# f0 and h# 40 = 64bit? and if to (x86-rex) (x86-cur) 1+ to (x86-cur) false
      else drop true then then then then
    else true then
  until
  (.x86-decode) (x86-fail?) 0= and if
    (x86-cur)
  else
    ." db 0x" (x86-start) cpeek drop 2 u.r
    (x86-start) 1+
  then
  cr r> base !
  ;

['] (dis-x86) to (dis1)

: (x86-step-target) ( addr -- step-pc hop-pc )
  dup cpeek 0= if 1+ dup exit then
  h# e8 = if
    dup 1+ to (x86-cur) false to (x86-fail?)
    (x86-s32) (x86-fail?) 0= if over 5 + + swap 5 + exit then
    drop
  then
  1+ dup
  ;

['] (x86-step-target) to (dis-step-target)
