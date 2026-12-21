\ tag: 8x8 and 8x16 bitmap fonts
\ 
\ Terminus font 
\ 
\ The Terminus Font is developed by and is a property 
\ of Dimitar Toshkov Zhekov <jimmy@is-vn.bg>
\ 
\ Copyright (C) 2003-2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

: (no-fcode-module) ( name-str name-len -- false ) 2drop false ;
defer find-fcode-module
['] (no-fcode-module) to find-fcode-module

: (romfont-8x8) ( -- addr )
  " romfont-8x8" find-fcode-module if drop else 0 then
  ;

: (romfont-8x16) ( -- addr )
  " romfont-8x16" find-fcode-module if drop else 0 then
  ;

0 value (romfont)
0 value (romfont-width)
0 value (romfont-height)

[IFDEF] CONFIG_FONT_8X16
  d# 8 to (romfont-width)
  d# 16 to (romfont-height)
[ELSE]
  d# 8 to (romfont-width)
  d# 8 to (romfont-height)
[THEN]
