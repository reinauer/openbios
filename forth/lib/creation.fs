\ tag: misc useful functions
\
\ C bindings and dynamic word creation on VTForth
\
\ Copyright (C) 2003-2026 Stefan Reinauer, Samuel Rydh
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ return xt of the word just defined
: last-xt ( -- xt )
  last-hdr @ hdr-xt + @ ;

\ -------------------------------------------------------------------------
\ word creation
\ -------------------------------------------------------------------------

: $is-ibuf ( size name name-len -- xt )
  instance $buffer: drop
  last-xt ;

: is-ibuf ( size -- xt )
  0 0 $is-ibuf ;

: is-ivariable ( size name len -- xt )
  4 -rot instance $buffer: drop
  last-xt ;

: is-xt-func ( xt|0 wordstr len -- )
  flg-smudge mk-hdr cur-hdr !
  0 cur-irlen !
  ?dup if compile, then
  ob-finish-word drop ;

: is-2xt-func ( xt1 xt2 wordstr len -- )
  flg-smudge mk-hdr cur-hdr !
  0 cur-irlen !
  swap compile, compile,
  ob-finish-word drop ;

: is-func-begin ( wordstr len -- )
  flg-smudge mk-hdr cur-hdr !
  0 cur-irlen ! ;

: is-func-end ( -- )
  ob-finish-word drop ;
