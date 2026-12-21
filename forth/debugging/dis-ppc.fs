\ tag: PowerPC disassembler
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

hex

: (.ppc-reg) ( r -- )
  ." r" base @ >r decimal (.) type r> base !
  ;

: (.ppc-u16) ( u -- )
  ." 0x" h# ffff and (u.) type
  ;

: (.ppc-s16) ( u -- )
  h# ffff and dup h# 8000 and if
    ." -0x" h# 10000 swap - (u.) type
  else
    ." 0x" (u.) type
  then
  ;

: (.ppc-3r) ( insn str len -- )
  type space
  dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
  dup d# 16 rshift h# 1f and (.ppc-reg) ." , "
  d# 11 rshift h# 1f and (.ppc-reg)
  ;

: (.ppc-3r-ra) ( insn str len -- )
  type space
  dup d# 16 rshift h# 1f and (.ppc-reg) ." , "
  dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
  d# 11 rshift h# 1f and (.ppc-reg)
  ;

: (.ppc-ldst) ( insn str len -- )
  type space
  dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
  dup (.ppc-s16) ." ("
  d# 16 rshift h# 1f and (.ppc-reg) ." )"
  ;

: (.ppc-ri-ra) ( insn str len -- )
  type space
  dup d# 16 rshift h# 1f and (.ppc-reg) ." , "
  dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
  (.ppc-u16)
  ;

: (.ppc-spr-name) ( spr -- )
  case
    1 of ." xer" endof
    8 of ." lr" endof
    9 of ." ctr" endof
    ." spr" base @ >r decimal dup (.) type r> base !
  endcase
  ;

: (.ppc-op31) ( insn -- )
  dup 1 rshift h# 3ff and
  case
    000 of s" cmp" (.ppc-3r) endof
    004 of
      dup h# ffffffff and h# 7fe00008 = if
        drop ." trap"
      else
        s" tw" (.ppc-3r)
      then
    endof
    013 of ." mfcr " d# 21 rshift h# 1f and (.ppc-reg) endof
    018 of s" slw" (.ppc-3r-ra) endof
    01c of s" and" (.ppc-3r-ra) endof
    020 of s" cmpl" (.ppc-3r) endof
    028 of s" subf" (.ppc-3r) endof
    036 of ." dcbst " dup d# 16 rshift h# 1f and (.ppc-reg) ." , " d# 11 rshift h# 1f and (.ppc-reg) endof
    03c of s" andc" (.ppc-3r-ra) endof
    053 of ." mfmsr " d# 21 rshift h# 1f and (.ppc-reg) endof
    056 of ." dcbf " dup d# 16 rshift h# 1f and (.ppc-reg) ." , " d# 11 rshift h# 1f and (.ppc-reg) endof
    068 of ." neg " dup d# 21 rshift h# 1f and (.ppc-reg) ." , " d# 16 rshift h# 1f and (.ppc-reg) endof
    07c of s" nor" (.ppc-3r-ra) endof
    090 of ." mtcrf " dup d# 12 rshift h# ff and (.ppc-u16) ." , " d# 21 rshift h# 1f and (.ppc-reg) endof
    092 of ." mtmsr " d# 21 rshift h# 1f and (.ppc-reg) endof
    10a of s" add" (.ppc-3r) endof
    13c of s" xor" (.ppc-3r-ra) endof
    153 of
      dup d# 16 rshift h# 1f and
      over d# 11 rshift h# 1f and 5 lshift or
      dup case
        8 of drop ." mflr " d# 21 rshift h# 1f and (.ppc-reg) endof
        9 of drop ." mfctr " d# 21 rshift h# 1f and (.ppc-reg) endof
        1 of drop ." mfxer " d# 21 rshift h# 1f and (.ppc-reg) endof
        ." mfspr " swap d# 21 rshift h# 1f and (.ppc-reg) ." , " (.ppc-spr-name)
      endcase
    endof
    19c of s" orc" (.ppc-3r-ra) endof
    1bc of
      dup d# 21 rshift h# 1f and over d# 11 rshift h# 1f and = if
        ." mr " dup d# 16 rshift h# 1f and (.ppc-reg) ." , " d# 21 rshift h# 1f and (.ppc-reg)
      else
        s" or" (.ppc-3r-ra)
      then
    endof
    1d3 of
      dup d# 16 rshift h# 1f and
      over d# 11 rshift h# 1f and 5 lshift or
      dup case
        8 of drop ." mtlr " d# 21 rshift h# 1f and (.ppc-reg) endof
        9 of drop ." mtctr " d# 21 rshift h# 1f and (.ppc-reg) endof
        1 of drop ." mtxer " d# 21 rshift h# 1f and (.ppc-reg) endof
        ." mtspr " (.ppc-spr-name) ." , " d# 21 rshift h# 1f and (.ppc-reg)
      endcase
    endof
    1dc of s" nand" (.ppc-3r-ra) endof
    218 of s" srw" (.ppc-3r-ra) endof
    256 of drop ." sync" endof
    318 of s" sraw" (.ppc-3r-ra) endof
    356 of drop ." eieio" endof
    3d6 of ." icbi " dup d# 16 rshift h# 1f and (.ppc-reg) ." , " d# 11 rshift h# 1f and (.ppc-reg) endof
    ." .long 0x" over (u.) type nip
  endcase
  ;

: (.ppc-op19) ( insn -- )
  dup 1 rshift h# 3ff and
  case
    010 of
      dup d# 21 rshift h# 1f and h# 14 =
      over d# 16 rshift h# 1f and 0= and if
        1 and if ." blrl" else ." blr" then
      else
        ." bclr " dup d# 21 rshift h# 1f and . d# 16 rshift h# 1f and .
      then
    endof
    032 of drop ." rfi" endof
    096 of drop ." isync" endof
    210 of
      dup d# 21 rshift h# 1f and h# 14 =
      over d# 16 rshift h# 1f and 0= and if
        1 and if ." bctrl" else ." bctr" then
      else
        ." bcctr " dup d# 21 rshift h# 1f and . d# 16 rshift h# 1f and .
      then
    endof
    ." .long 0x" over (u.) type nip
  endcase
  ;

: (.ppc-branch) ( addr insn -- )
  ." b"
  dup 1 and if ." l" then
  dup 2 and if ." a" then
  space
  dup h# 03fffffc and
  over 2 and if
    nip
    dup h# 02000000 and if h# 04000000 swap - negate then
  else
    dup h# 02000000 and if
      h# 04000000 swap - -
    else
      +
    then
  then
  .adr
  ;

: (.ppc-bc) ( addr insn -- )
  ." bc"
  dup 1 and if ." l" then
  dup 2 and if ." a" then
  space
  dup d# 21 rshift h# 1f and (.ppc-u16) ." , "
  dup d# 16 rshift h# 1f and (.ppc-u16) ." , "
  dup h# fffc and
  over 2 and if
    nip
    dup h# 8000 and if h# 10000 swap - negate then
  else
    dup h# 8000 and if
      h# 10000 swap - -
    else
      +
    then
  then
  .adr
  ;

: (dis-ppc) ( addr -- next-addr )
  base @ >r hex
  dup 8 u.r ." : "
  dup lpeek 0= if
    ." <unreadable>" cr
    4 + r> base ! exit
  then
  dup 8 u.r 2 spaces
  dup d# 26 rshift h# 3f and
  case
    0a of ." cmpli " dup d# 23 rshift 7 and (.ppc-u16) ." , " dup d# 16 rshift h# 1f and (.ppc-reg) ." , " (.ppc-u16) endof
    0b of ." cmpi " dup d# 23 rshift 7 and (.ppc-u16) ." , " dup d# 16 rshift h# 1f and (.ppc-reg) ." , " (.ppc-s16) endof
    0e of
      dup d# 16 rshift h# 1f and 0= if
        ." li " dup d# 21 rshift h# 1f and (.ppc-reg) ." , " (.ppc-s16)
      else
        ." addi " dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
        dup d# 16 rshift h# 1f and (.ppc-reg) ." , " (.ppc-s16)
      then
    endof
    0f of
      dup d# 16 rshift h# 1f and 0= if
        ." lis " dup d# 21 rshift h# 1f and (.ppc-reg) ." , " (.ppc-s16)
      else
        ." addis " dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
        dup d# 16 rshift h# 1f and (.ppc-reg) ." , " (.ppc-s16)
      then
    endof
    10 of over swap (.ppc-bc) endof
    11 of drop ." sc" endof
    12 of over swap (.ppc-branch) endof
    13 of (.ppc-op19) endof
    15 of
      ." rlwinm" dup 1 and if ." ." then space
      dup d# 16 rshift h# 1f and (.ppc-reg) ." , "
      dup d# 21 rshift h# 1f and (.ppc-reg) ." , "
      dup d# 11 rshift h# 1f and base @ >r decimal (.) type ." , "
      dup 6 rshift h# 1f and (.) type ." , "
      1 rshift h# 1f and (.) type r> base !
    endof
    18 of
      dup h# ffffffff and h# 60000000 = if
        drop ." nop"
      else
        s" ori" (.ppc-ri-ra)
      then
    endof
    19 of s" oris" (.ppc-ri-ra) endof
    1a of s" xori" (.ppc-ri-ra) endof
    1b of s" xoris" (.ppc-ri-ra) endof
    1c of s" andi." (.ppc-ri-ra) endof
    1d of s" andis." (.ppc-ri-ra) endof
    1f of (.ppc-op31) endof
    20 of s" lwz" (.ppc-ldst) endof
    21 of s" lwzu" (.ppc-ldst) endof
    22 of s" lbz" (.ppc-ldst) endof
    23 of s" lbzu" (.ppc-ldst) endof
    24 of s" stw" (.ppc-ldst) endof
    25 of s" stwu" (.ppc-ldst) endof
    26 of s" stb" (.ppc-ldst) endof
    27 of s" stbu" (.ppc-ldst) endof
    28 of s" lhz" (.ppc-ldst) endof
    2c of s" sth" (.ppc-ldst) endof
    2e of s" lmw" (.ppc-ldst) endof
    2f of s" stmw" (.ppc-ldst) endof
    ." .long 0x" over (u.) type nip
  endcase
  cr
  4 +
  r> base !
  ;

['] (dis-ppc) to (dis1)

: (ppc-b-target) ( addr insn -- target )
  dup h# 03fffffc and
  swap 2 and if
    nip
    dup h# 02000000 and if h# 04000000 swap - negate then
  else
    dup h# 02000000 and if
      h# 04000000 swap - -
    else
      +
    then
  then
  ;

: (ppc-step-target) ( addr -- step-pc hop-pc )
  dup lpeek 0= if 4 + dup exit then
  dup d# 26 rshift h# 3f and
  12 = if
    dup 1 and if
      over swap (ppc-b-target) swap 4 +
    else
      (ppc-b-target) dup
    then
    exit
  then
  drop 4 + dup
  ;

['] (ppc-step-target) to (dis-step-target)
