\ tag: initialize builtin functionality
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

: (emit-type) ( addr len -- )
  bounds ?do i c@ emit loop ;

: init-builtin-terminal ( -- )
  ['] (emit) is emit
  ['] (emit-type) is type
  ['] (key) is key
  ['] (key?) is key?

  100 #ib !
  #ib @ cell+ alloc-mem
  dup #ib @ 0 fill
  set-ib
  0 to source-id ;
