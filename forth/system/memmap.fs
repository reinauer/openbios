\ tag: physical memory map
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ Each entry is ( base-lo base-hi size-lo size-hi type ) with 32-bit halves.
: memmap@ ( index -- base-lo base-hi size-lo size-hi type true | false )
  " (memmap@)" $find if execute else 2drop drop false then
;

: (.memmap-type) ( type -- )
  case
    1 of ." RAM" endof
    2 of ." firmware" endof
    3 of ." ACPI tables" endof
    4 of ." ACPI NVS" endof
    5 of ." reserved" endof
    6 of ." device" endof
    7 of ." unusable" endof
    dup .
  endcase
;

: (.hex64) ( lo hi -- )
  base @ >r hex
  2 0 do <# 8 0 do u# loop u#> type loop
  r> base !
;

: .memmap ( -- )
  ." Base             Size             Type" cr
  0 begin dup memmap@ while
    >r 2>r (.hex64) space 2r> (.hex64) space r> (.memmap-type) cr
    1+
  repeat
  drop
;
