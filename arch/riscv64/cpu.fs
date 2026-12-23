\ tag: RISC-V 64-bit CPU Forth support words
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

: (riscv-get-msecs) ( -- msecs )
  " (riscv-msecs)" $find if execute else 2drop 0 then
;

:noname
  ['] (riscv-get-msecs) to (get-msecs)
; POST-initializer
