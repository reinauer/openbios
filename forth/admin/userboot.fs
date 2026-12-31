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

\ UEFI systems have their boot loader in a file of their own, so load finds
\ nothing on the disk. Look for one, unless the user has named a file.
: (boot-efi) ( dev-str dev-len -- )
  state-valid @ if 2drop exit then
  [char] : left-split 2swap nip if 2drop exit then
  dup 0= if 2drop exit then
  s" (efi-boot)" $find if execute else 2drop 2drop then
;

\ Boot with the text that would follow the boot command
: $boot		( str len -- )
  (client-ended?) if 2drop exit then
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

  (scan-late-disks)
  (find-bootdevice)	\ Setup bootargs
  d# 255 min dup >r
  (boot-cmd-buf) swap move		\ keep the name, bootargs is a copy
  (boot-cmd-buf) r@ $load		\ load program
  r> r> if
    drop
  else
    (boot-cmd-buf) swap (boot-efi)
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

\ Before the first prompt. IEEE 1275 only protects the commands in this mode,
\ but a prompt that is there without the password looks unprotected. Who does
\ not know it can still start the system from the menu.
: (security-prompt) ( -- )
  begin
    security-mode 1 = if true (ask-password) else true then 0=
  while
    (boot-menu-xt)
  repeat
;

: graphics-boot ( -- ) interactive-boot ;
: boot-menu     ( -- ) interactive-boot ;
: multi-boot    ( -- ) interactive-boot ;

defer (setup-xt)
' (no-boot-menu) to (setup-xt)

\ The settings of the firmware, on the screen or as a list
: setup ( -- ) (setup-xt) ;

\ ---------------------------------------------------------------------------
\ Keys while the machine starts by itself. On a keyboard, Esc is for the
\ prompt and F4 for the boot menu. A serial console sends F4 as a sequence
\ that starts with Esc, so there are also the letters O and C.
\ ---------------------------------------------------------------------------

0 constant boot-key-none
1 constant boot-key-prompt
2 constant boot-key-menu
3 constant boot-key-start              \ do not wait any longer

: (key-soon?) ( -- flag )
  d# 6 0 do
    key? if true unloop exit then
    d# 4 ms
  loop
  false
;

\ The number and the last character of a sequence like ESC [ 1 4 ~
: (key-sequence) ( -- n char )
  0 0
  begin (key-soon?) while              ( n char )
    drop key
    dup [char] 0 [char] 9 between if
      [char] 0 - swap d# 10 * + 0
    else
      dup h# 40 h# 7e between if exit then
    then
  repeat
;

: (escape-key) ( -- choice )
  (key-soon?) 0= if boot-key-prompt exit then
  key h# 1b = if boot-key-prompt exit then
  (key-sequence) case
    [char] S of drop boot-key-menu exit endof    \ F4 as ESC O S
    [char] ~ of
      dup d# 14 = swap d# 24 = or if boot-key-menu exit then
      boot-key-none exit
    endof
  endcase
  drop boot-key-none
;

\ Is nobody there who could answer a question?
false value unattended?
: (attended) ( -- ) false to unattended? ;

: (boot-choice) ( -- choice )
  key? 0= if boot-key-none exit then
  key case
    h# 1b of (escape-key) exit endof
    [char] O of boot-key-prompt exit endof
    [char] o of boot-key-prompt exit endof
    [char] C of boot-key-menu exit endof
    [char] c of boot-key-menu exit endof
    h# 0d of boot-key-start exit endof
    h# 0a of boot-key-start exit endof
    bl of boot-key-start exit endof
  endcase
  boot-key-none
;

: (boot-default) ( -- ) s" " $boot ;

\ Without a boot menu, there is nothing that knows the installed systems
: (no-start-os) ( -- menu? ) (boot-default) false ;

defer (start-os-xt)
' (no-start-os) to (start-os-xt)

\ Start the system on the disk after auto-boot-timeout, unless a key is
\ pressed. This is the default of boot-command on machines without a
\ firmware tradition of their own.
: start-os ( -- )
  s" (security-check-boot)" $find if execute else 2drop then
  (start-os-xt) if (boot-menu-xt) then
;

\ Mac OS X puts this into boot-command. Apple's firmware boots with it.
: mac-boot      ( -- ) s" " $boot ;
