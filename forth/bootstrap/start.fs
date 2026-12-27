\ tag: forth bootstrap starter
\
\ Copyright (C) 2003-2026 Patrick Mauritz, Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

include bootstrap.fs
include memory.fs
include control.fs

: init-pockets ( -- )
  pocketsize numpockets * alloc-mem pockets !
  0 whichpocket ! ;

include interpreter.fs
include builtin.fs

: bye ( -- )
  s" Farewell!" cr type cr cr
  true to terminate? ;

: quit ( -- )
  outer-interpreter ;

variable init-chain

: initializer ( xt -- )
  here swap , 0 ,
  init-chain
  begin dup @ while @ na1+ repeat
  ! ;

: initialize-forth ( -- )
  init-pockets
  init-tmp-comp
  init-builtin-terminal

  init-chain @
  begin dup while
    dup @ execute
    na1+ @
  repeat
  drop ;
