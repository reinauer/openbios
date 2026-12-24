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

0 value mem-acells
0 value mem-scells

: (root-cells) ( default name-str name-len -- n )
  " /" find-dev 0= if 2drop exit then
  get-package-property 0= if decode-int nip nip nip then
;

\ Append a number given as 32-bit halves; saturate if only one cell is there
: (encode-64+) ( prop-addr prop-len lo hi cells -- prop-addr prop-len )
  1 > if
    swap >r encode-int encode+ r>
  else
    if drop h# ffffffff then
  then
  encode-int encode+
;

: (ram-range) ( index -- base-lo base-hi size-lo size-hi true | false )
  " (ram-range@)" $find if execute else 2drop drop false then
;

\ IEEE 1275 3.7.6: describe the installed RAM in the /memory node
: set-memory-reg ( -- )
  2 " #address-cells" (root-cells) to mem-acells
  1 " #size-cells" (root-cells) to mem-scells
  " /memory" find-device
  0 0 encode-bytes
  0 begin dup >r (ram-range) while      ( prop base-lo base-hi size-lo size-hi )
    2>r mem-acells (encode-64+)
    2r> mem-scells (encode-64+)
    r> 1+
  repeat
  r> drop
  " reg" property
  device-end
;
