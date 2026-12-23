\ tag: OpenBIOS Forth decompiler wrapper on VTForth native SEE
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ VTForth provides native IR decompilation via SEE (preserve OpenBIOS BASE).
: (see-name) ( name len -- )
  base @ >r
  pocket >r
  s" see " r@ swap move
  dup >r r@ 4 + -rot move
  r> 4 + r> swap ['] evaluate catch
  r> base ! throw ;

: (see) ( xt -- )
  xt>hdr ?dup 0= if
    ." (unknown xt)" cr exit
  then
  lfa2name (see-name) ;
