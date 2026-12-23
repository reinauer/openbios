\ tag: ARM64 CPU Forth support words
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

: (arm64-get-msecs) ( -- msecs )
  " (arm64-msecs)" $find if execute else 2drop 0 then
;

:noname
  ['] (arm64-get-msecs) to (get-msecs)
; POST-initializer
