\ tag: terminal emulation
\ 
\ this code implements IEEE 1275-1994 ANNEX B
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

0 value (escseq)
10 buffer: (sequence)

\ Convert ANSI/ISO 6429 color index (0..7: K,R,G,Y,B,M,C,W) to
\ IEEE 1275 16-Color Text Extension index (0..7: K,B,G,C,R,M,Y,W).
\ Without that extension color 0 is white. Black is always the default for text.
: (ansi>iso) ( ansi-c -- iso-c )
  dup 0= if drop default-fg-color exit then
  dup 1 and 2 lshift
  over 2 and or
  swap 4 and 2 rshift or
  ;

0 value (esc-cnt)

\ Parse optional semicolon-separated decimal CSI parameters.
\ Leaves ( [p1 [p2 ...]] count ) and resets (escseq) to 0.
: (esc-params) ( -- ... count )
  0 to (esc-cnt)
  (escseq) 3 - dup 0> if
    (sequence) 2+ swap
    0 -rot
    1 to (esc-cnt)
    bounds ?do
      i c@ dup ascii ; = if
        drop 0
        (esc-cnt) 1+ to (esc-cnt)
      else
        d# 10 digit if
          swap d# 10 * +
        else
          drop
        then
      then
    loop
  else
    drop
  then
  0 to (escseq)
  (esc-cnt)
  ;

\ Parse single CSI parameter defaulting to 1 (and clamped >= 1).
: (esc-num1) ( -- n )
  (esc-params) dup 0= if
    drop 1 exit
  then
  begin dup 1 > while
    nip 1-
  repeat
  drop 1 max
  ;

false value (sgr-bold?)

: (sgr-apply) ( attr -- )
  case
    0 of
      false to (sgr-bold?)
      false to inverse?
      default-fg-color to foreground-color
      default-bg-color to background-color
    endof
    1 of
      true to (sgr-bold?)
      foreground-color d# 16 < if
        foreground-color 8 or to foreground-color
      then
    endof
    2 of
      false to (sgr-bold?)
      foreground-color d# 16 < if
        foreground-color 7 and to foreground-color
      then
    endof
    7 of
      true to inverse?
    endof
    d# 22 of
      false to (sgr-bold?)
      foreground-color d# 16 < if
        foreground-color 7 and to foreground-color
      then
    endof
    d# 27 of
      false to inverse?
    endof
    dup d# 30 d# 37 between if
      dup d# 30 - (ansi>iso)
      (sgr-bold?) if 8 or then
      to foreground-color
    else
      dup d# 40 d# 47 between if
        dup d# 40 - (ansi>iso) to background-color
      then
    then
  endcase
  ;

: (match-seq)
  (escseq) 1- (sequence) + c@  \ get last character in sequence
  \ Ignore intermediate/parameter bytes (0x20..0x3f) until final byte arrives
  dup 40 7e between 0= if drop exit then
  case
    ascii A of \ CUU - cursor up
      (esc-num1) negate line# + 0 max to line#
    endof
    ascii B of \ CUD - cursor down
      (esc-num1) line# + #lines 1- min to line#
    endof
    ascii C of \ CUF - cursor forward
      (esc-num1) column# + #columns 1- min to column#
    endof
    ascii D of \ CUB - cursor backward
      (esc-num1) negate column# + 0 max to column#
    endof
    ascii E of \ CNL - cursor next line
      (esc-num1) line# + #lines 1- min to line#
      0 to column#
    endof
    ascii f of \ HVP - horizontal and vertical position
      (esc-params)
      case
        0 of
          0 to line#
          0 to column#
        endof
        1 of
          1- 0 max #lines 1- min to line#
          0 to column#
        endof
        2 of
          1- 0 max #columns 1- min to column#
          1- 0 max #lines 1- min to line#
        endof
        dup 0 ?do nip loop
      endcase
    endof
    ascii H of \ CUP - cursor position
      (esc-params)
      case
        0 of
          0 to line#
          0 to column#
        endof
        1 of
          1- 0 max #lines 1- min to line#
          0 to column#
        endof
        2 of
          1- 0 max #columns 1- min to column#
          1- 0 max #lines 1- min to line#
        endof
        dup 0 ?do nip loop
      endcase
    endof
    ascii J of \ ED - erase in display
      (esc-params)
      dup 0= if
        drop 0
      else
        begin dup 1 > while nip 1- repeat drop
      then
      2 = if
        erase-screen
      else
        #columns column# - delete-characters
        line# 1+ #lines < if
          line# dup 1+ to line#
          #lines line# - delete-lines
          to line#
        then
      then
    endof
    ascii K of \ EL - erase in line
      (esc-params) 0 ?do drop loop
      #columns column# - delete-characters
    endof
    ascii L of \ IL - insert lines
      (esc-num1) insert-lines
    endof
    ascii M of \ DL - delete lines
      (esc-num1) delete-lines
    endof
    ascii @ of \ ICH - insert characters
      (esc-num1) insert-characters
    endof
    ascii P of \ DCH - delete characters
      (esc-num1) delete-characters
    endof
    ascii m of \ SGR - select graphic rendition (apply left-to-right)
      (esc-params) dup 0= if
        drop 0 (sgr-apply)
      else
        dup 0 ?do dup i - roll (sgr-apply) loop drop
      then
    endof
    ascii p of \ normal text colors
      0 to (escseq)
      inverse-screen? if
        false to inverse-screen?
        inverse? 0= to inverse?
        invert-screen
      then
    endof
    ascii q of \ inverse text colors
      0 to (escseq)
      inverse-screen? not if
        true to inverse-screen?
        inverse? 0= to inverse?
        invert-screen
      then
    endof
    ascii s of \ reset display
      0 to (escseq)
      false to (sgr-bold?)
      reset-screen
    endof
    \ Unrecognized final byte: reset sequence parser
    0 to (escseq)
  endcase
  ;

: (term-emit) ( char -- )
  toggle-cursor
  
  (escseq) 0> if
    (escseq) 10 >= if
      0 to (escseq)
      drop
      toggle-cursor exit
    then
    (escseq) 1 = if 
      dup ascii [ = if    \ not a [
        (sequence) 1+ c!
	2 to (escseq)
      else
        0 to (escseq)      \ break out of ESC sequence
	." out of ESC" cr
	drop               \ don't print breakout character
      then
      toggle-cursor exit
    else
      (sequence) (escseq) + c! 
      (escseq) 1+ to (escseq)
      (match-seq)
      toggle-cursor exit
    then  
  then
  
  case
  0 of \ NULL
    toggle-cursor exit
  endof
  7 of \ BEL
    blink-screen
    s" /screen" s" ring-bell" 
    execute-device-method drop
  endof
  8 of \ BS
    column# 0<> if
      column# 1- to column#
      toggle-cursor exit
    then
  endof
  9 of \ TAB
    column# dup #columns = if 
      drop
    else
      8 + -8 and ff and to column#
    then
    toggle-cursor exit
  endof
  a of \ LF
    line# 1+ to line#
    0 to column#
    line# #lines >= if
      0 to line#
      1 delete-lines
      #lines 1- to line#
      toggle-cursor exit
    then
  endof
  b of \ VT
    line# 0<> if
      line# 1- to line#
    then
    toggle-cursor exit
  endof
  c of \ FF
    0 to column# 0 to line#
    erase-screen
  endof
  d of \ CR
    0 to column#
    toggle-cursor exit
  endof
  1b of \ ESC
    1b (sequence) c!
    1 to (escseq)
  endof

  \ draw character and advance position
  column# #columns >= if
    0 to column#
    line# 1+ to line#
    line# #lines >= if
      0 to line#
      1 delete-lines
      #lines 1- to line#
    then
  then

  dup draw-character
  column# 1+ to column#

  endcase
  toggle-cursor
  ;

['] (term-emit) to fb-emit
