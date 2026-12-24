\ 7.4.3.5 User commands for booting
\ Copyright (C) 2003-2026 Stefan Reinauer

create (boot-cmd-buf) d# 256 allot
0 value (bh-len)
0 value (bh-halt?)

: (boot-append-tok) ( tok-str tok-len -- )
  dup 0<= if 2drop exit then
  (bh-len) 0> if
    (bh-len) d# 255 < if
      bl (boot-cmd-buf) (bh-len) + c!
      (bh-len) 1+ to (bh-len)
    then
  then
  d# 255 (bh-len) - min dup >r
  (boot-cmd-buf) (bh-len) + swap move
  (bh-len) r> + to (bh-len)
;

: (boot-parse-args) ( str len -- str' len' halt? )
  0 to (bh-len)
  false to (bh-halt?)
  begin
    (client-trim) dup 0>
  while
    bl left-split
    2dup s" -h" strcmp 0= if
      2drop
      true to (bh-halt?)
    else
      (boot-append-tok)
    then
  repeat
  2drop
  (boot-cmd-buf) (bh-len) (bh-halt?)
;

\ Boot with the text that would follow the boot command
: $boot		( str len -- )
  (boot-parse-args) >r

  s" (security-check-boot)" $find if execute else 2drop then

  \ Copy NVRAM boot-file/diag-file default to bootargs before platform-boot
  s" diag-file" s" boot-file" (boot-nv-default)
  encode-string
  " /chosen" (find-dev) if
    " bootargs" rot (property)
  then

  \ Execute platform-specific boot code, e.g. kernel
  s" platform-boot" $find if
    execute
  else
    2drop
  then

  (find-bootdevice)	\ Setup bootargs
  $load			\ load program
  r> 0= if
    ?go
  then
;

: boot		( "{param-text}<cr>" -- )
  linefeed parse $boot
;

: (no-boot-menu) ( -- )
  ." Boot menu is not enabled in this build." cr
;

defer (boot-menu-xt)
' (no-boot-menu) to (boot-menu-xt)

: interactive-boot ( -- )
  s" (security-check-boot)" $find if execute else 2drop then
  (boot-menu-xt)
;

: graphics-boot ( -- ) interactive-boot ;
: boot-menu     ( -- ) interactive-boot ;
: multi-boot    ( -- ) interactive-boot ;

\ Mac OS X puts this into boot-command. Apple's firmware boots with it.
: mac-boot      ( -- ) s" " $boot ;
