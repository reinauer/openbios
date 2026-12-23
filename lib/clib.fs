\ tag: C helpers
\
\ Misc C helpers on VTForth
\
\ Copyright (C) 2003-2026 Stefan Reinauer, Samuel Rydh
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

: set-property ( buf len propname propname-len phandle -- )
  >r 2swap encode-bytes 2swap r> encode-property ;

\ is-cfunc and is-noname-cfunc are provided natively by openbios_boot.fs.

\ is-xt-cfunc installs a function which does the following:
\   - xt is executed (if non-zero)
\   - funcarg is pushed
\   - funcaddr is called via CALL-C
: is-xt-cfunc ( xt|0 funcarg funcaddr word word-len -- )
  is-func-begin
  rot ?dup if compile, then
  swap postpone literal
  postpone literal
  ['] call-c compile,
  is-func-end ;
