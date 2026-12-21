\ tag: SPARC v8/v9 disassembler
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

hex

: (.sparc-reg) ( r -- )
  h# 1f and
  dup 8 < if ." %g" (u.) type exit then
  dup 10 < if ." %o" 8 - (u.) type exit then
  dup 18 < if ." %l" 10 - (u.) type exit then
  ." %i" 18 - (u.) type
  ;

: (.sparc-simm13) ( insn -- )
  h# 1fff and dup h# 1000 and if
    ." -0x" h# 2000 swap - (u.) type
  else
    ." 0x" (u.) type
  then
  ;

: (.sparc-src2) ( insn -- )
  dup h# 2000 and if
    (.sparc-simm13)
  else
    h# 1f and (.sparc-reg)
  then
  ;

: (.sparc-cond) ( cond ch -- )
  emit h# 0f and 3 *
  s" n  e  le l  leucs negvs a  ne g  ge gu cc posvc "
  drop + 3 -trailing type
  ;

: (.sparc-disp) ( addr disp mask sign-bit -- target )
  >r and dup r@ and if
    r> 2* swap - 2 lshift -
  else
    r> drop 2 lshift +
  then
  ;

: (.sparc-op0) ( addr insn -- )
  dup d# 22 rshift 7 and
  case
    1 of
      dup d# 25 rshift 62 (.sparc-cond)
      dup h# 20000000 and if ." ,a" then space
      h# 7ffff h# 40000 (.sparc-disp) .adr
    endof
    2 of
      dup d# 25 rshift 62 (.sparc-cond)
      dup h# 20000000 and if ." ,a" then space
      h# 3fffff h# 200000 (.sparc-disp) .adr
    endof
    3 of
      dup d# 25 rshift 7 and
      dup 3 * s"    z  lezlz     nz gz gez" drop + 3 -trailing ." br" type
      dup h# 20000000 and if ." ,a" then space
      dup d# 14 rshift h# 1f and (.sparc-reg) ." , "
      dup d# 20 rshift 3 and d# 14 lshift
      swap h# 3fff and or
      h# ffff h# 8000 (.sparc-disp) .adr
    endof
    4 of
      nip
      dup h# 01000000 = if
        drop ." nop"
      else
        ." sethi %hi(0x" dup h# 3fffff and d# 10 lshift (u.) type
        ." ), " d# 25 rshift (.sparc-reg)
      then
    endof
    6 of
      ." f" dup d# 25 rshift 62 (.sparc-cond)
      dup h# 20000000 and if ." ,a" then space
      h# 3fffff h# 200000 (.sparc-disp) .adr
    endof
    ." .word 0x" over (u.) type nip nip
  endcase
  ;

: (.sparc-alu-name) ( op3 -- str len true | false )
  dup h# 10 < if
    6 * s" add   and   or    xor   sub   andn  orn   xnor  addx  mulx  umul  smul  subx  udivx udiv  sdiv  "
    drop + 6 -trailing dup 0> if true else 2drop false then exit
  then
  dup h# 19 < if
    h# 10 - 6 * s" addcc andcc orcc  xorcc subcc andnccorncc xnorccaddxcc"
    drop + 6 -trailing dup 0> if true else 2drop false then exit
  then
  case
    1c of s" subxcc" true endof
    20 of s" taddcc" true endof
    21 of s" tsubcc" true endof
    false swap
  endcase
  ;

: (.sparc-3op) ( insn str len -- )
  type space
  dup d# 14 rshift (.sparc-reg) ." , "
  dup (.sparc-src2) ." , "
  d# 25 rshift (.sparc-reg)
  ;

: (.sparc-shift) ( insn str len -- )
  type over h# 1000 and if ." x " else space then
  dup d# 14 rshift (.sparc-reg) ." , "
  dup h# 2000 and if
    dup h# 3f and ." 0x" (u.) type
  else
    dup h# 1f and (.sparc-reg)
  then
  ." , " d# 25 rshift (.sparc-reg)
  ;

: (.sparc-op2) ( insn -- )
  dup d# 19 rshift h# 3f and
  case
    02 of
      dup d# 14 rshift h# 1f and 0= if
        dup h# 2000 and over h# 1fff and 0= and if
          ." clr " d# 25 rshift (.sparc-reg)
        else
          ." mov " dup (.sparc-src2) ." , " d# 25 rshift (.sparc-reg)
        then
      else
        s" or" (.sparc-3op)
      then
    endof
    14 of
      dup d# 25 rshift h# 1f and 0= if
        ." cmp " dup d# 14 rshift (.sparc-reg) ." , " (.sparc-src2)
      else
        s" subcc" (.sparc-3op)
      then
    endof
    25 of s" sll" (.sparc-shift) endof
    26 of s" srl" (.sparc-shift) endof
    27 of s" sra" (.sparc-shift) endof
    28 of
      ." rd "
      dup d# 14 rshift h# 1f and
      dup 6 <= if
        4 * s" %y  ?   %ccr%asi%tck%pc %fp " drop + 4 -trailing type
      else
        ." %asr" (u.) type
      then
      ." , " d# 25 rshift (.sparc-reg)
    endof
    30 of
      ." wr "
      dup d# 14 rshift (.sparc-reg) ." , "
      dup (.sparc-src2) ." , "
      d# 25 rshift h# 1f and
      dup 6 <= if
        4 * s" %y  ?   %ccr%asi?   ?   %fp " drop + 4 -trailing type
      else
        ." %asr" (u.) type
      then
    endof
    38 of
      dup h# 81c3e008 = if
        drop ." retl"
      else
        dup h# 81c7e008 = if
          drop ." ret"
        else
          ." jmpl "
          dup d# 14 rshift (.sparc-reg)
          dup h# 2000 and if
            dup h# 1fff and ?dup if drop ." +" dup (.sparc-simm13) then
          else
            dup h# 1f and ?dup if ." +" (.sparc-reg) then
          then
          ." , " d# 25 rshift (.sparc-reg)
        then
      then
    endof
    39 of
      ." return " dup d# 14 rshift (.sparc-reg) ." +" (.sparc-src2)
    endof
    3a of
      dup d# 25 rshift 74 (.sparc-cond) space
      dup d# 14 rshift h# 1f and ?dup if (.sparc-reg) ." +" then
      dup h# 2000 and if h# 7f and ." 0x" (u.) type else h# 1f and (.sparc-reg) then
    endof
    3b of
      ." flush " dup d# 14 rshift (.sparc-reg) ." +" (.sparc-src2)
    endof
    3c of s" save" (.sparc-3op) endof
    3d of s" restore" (.sparc-3op) endof
    3e of
      d# 25 rshift h# 1f and 1 = if ." retry" else ." done" then
    endof
    (.sparc-alu-name) if
      (.sparc-3op)
    else
      ." .word 0x" (u.) type
    then
    0
  endcase
  ;

: (.sparc-ldst-name) ( op3 -- str len true | false )
  dup h# 10 < if
    6 * s" ld    ldub  lduh  ldd   st    stb   sth   std   ldsw  ldsb  ldsh  ldx         ldstubstx   swap  "
    drop + 6 -trailing dup 0> if true else 2drop false then exit
  then
  dup h# 20 < if
    h# 10 - 6 * s" lda   ldubalduhaldda  sta   stba  stha  stda                    ldxa              stxa  "
    drop + 6 -trailing dup 0> if true else 2drop false then exit
  then
  drop false
  ;

: (.sparc-op3) ( insn -- )
  dup d# 19 rshift h# 3f and
  dup (.sparc-ldst-name) if
    type space
    over h# 40000 and if
      \ Store: rs3/rd first
      over d# 25 rshift (.sparc-reg) ." , ["
      over d# 14 rshift (.sparc-reg)
      over h# 2000 and if
        over h# 1fff and if ." +" over (.sparc-simm13) then
      else
        over h# 1f and ?dup if ." +" (.sparc-reg) then
      then
      ." ]"
    else
      \ Load
      ." [" over d# 14 rshift (.sparc-reg)
      over h# 2000 and if
        over h# 1fff and if ." +" over (.sparc-simm13) then
      else
        over h# 1f and ?dup if ." +" (.sparc-reg) then
      then
      ." ], " over d# 25 rshift (.sparc-reg)
    then
    2drop
  else
    ." .word 0x" swap (u.) type drop
  then
  ;

: (dis-sparc) ( addr -- next-addr )
  base @ >r hex
  dup 8 u.r ." : "
  dup lpeek 0= if
    ." <unreadable>" cr
    4 + r> base ! exit
  then
  dup 8 u.r 2 spaces
  dup d# 30 rshift 3 and
  case
    0 of over swap (.sparc-op0) endof
    1 of
      ." call "
      h# 3fffffff and dup h# 20000000 and if
        h# 40000000 swap - 2 lshift over swap -
      else
        2 lshift over +
      then
      .adr
    endof
    2 of (.sparc-op2) endof
    3 of (.sparc-op3) endof
  endcase
  cr
  4 +
  r> base !
  ;

['] (dis-sparc) to (dis1)

: (sparc-step-target) ( addr -- step-pc hop-pc )
  dup lpeek 0= if 4 + dup exit then
  dup d# 30 rshift 3 and 1 = if
    \ call: target in disp30, hop past delay slot (addr+8)
    h# 3fffffff and dup h# 20000000 and if
      h# 40000000 swap - 2 lshift over swap -
    else
      2 lshift over +
    then
    swap 8 +
    exit
  then
  drop 4 + dup
  ;

['] (sparc-step-target) to (dis-step-target)
