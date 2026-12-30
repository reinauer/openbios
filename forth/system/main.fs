\ tag: misc useful functions
\ 
\ Open Firmware Startup
\ 
\ Copyright (C) 2026 Stefan Reinauer
\ Copyright (C) 2003 Samuel Rydh
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

variable PREPOST-list
variable POST-list
variable SYSTEM-list
variable DIAG-list
variable QUIESCE-list

: PREPOST-initializer ( xt -- )
  PREPOST-list list-add ,
;

: POST-initializer ( xt -- )
  POST-list list-add ,
;

: SYSTEM-initializer ( xt -- )
  SYSTEM-list list-add ,
;

: DIAG-initializer ( xt -- )
  DIAG-list list-add ,
;

: QUIESCE-add ( phandle -- )
  QUIESCE-list list-add ,
;

: quiesce ( -- )
  QUIESCE-list begin list-get while
    @ dup if
      " quiesce" 2 pick find-method if
        swap active-package >r active-package!
        \ An error of one device must not leave the others running
        catch drop
        r> active-package!
      else
        drop
      then
    else
      drop
    then
  repeat
;


\ Is the boot menu, or a system, the first thing to be seen? Then there are no
\ messages on the screen, and it has the color of the menu.
: (quiet-start?) ( -- flag )
  auto-boot? 0= if false exit then
  boot-command s" start-os" $=
  boot-command s" boot-menu" $= or
;

: (run-diag) ( -- )
  DIAG-list begin list-get while @ execute repeat
;

\ The empty screen gets the messages that are there after a start
: (greeting) ( -- )
  0 to line# 0 to column#
  banner
  (run-diag)
;

\ The boot menu and the password screen have cleared the screen. If they were
\ the first thing to be seen, (show-prompt) does the rest.
: (after-gui) ( -- )
  boot-colors? 0= if (greeting) then
;

\ The prompt has its own color, and the messages that were left out before
: (show-prompt) ( -- )
  false to unattended?
  boot-colors? 0= if exit then
  false to boot-colors?
  (stdout-display?) 0= if exit then
  prompt-bg-color to default-bg-color
  default-bg-color to background-color
  default-fg-color to foreground-color
  erase-screen
  (greeting)
;

\ boot-command, unless a key is pressed. The words for a quiet start look at
\ the keyboard on their own.
: (auto-boot) ( -- )
  (quiet-start?) 0= if
    (stdout-display?) if d# 15 else 1 then 0 ?do
      (boot-choice) case
        boot-key-prompt of unloop exit endof
        boot-key-menu of interactive-boot unloop exit endof
        boot-key-start of leave endof
      endcase
      (stdout-display?) if d# 10 ms then
    loop
  then
  true to unattended?
  boot-command evaluate
;

\ OpenFirmware entrypoint
: initialize-of ( -- )
  initialize-forth

  PREPOST-list begin list-get while @ execute repeat
  POST-list begin list-get while @ execute repeat
  SYSTEM-list begin list-get while @ execute repeat
  s" (install-memory-selftest)" $find if execute else 2drop then

  \ evaluate nvramrc script
  use-nvramrc? if
    nvramrc ['] evaluate catch ?dup if
      0 state !
      ." Warning: nvramrc evaluation failed (exception " . ." )" cr
      2drop
    then
  then

  \ probe-all etc.
  suppress-banner? 0= if
    probe-all
    (default-disk)
    s" (wifi-net-alias)" $find if execute else 2drop then
    (quiet-start?) to boot-colors?
    install-console
    s" (restore-levels)" $find if execute else 2drop then
    s" (start-auto-turn)" $find if execute else 2drop then
    boot-colors? (stdout-display?) and if
      erase-screen                     \ this removes the cursor
    else
      banner
    then
  then

  boot-colors? (stdout-display?) and 0= if
    s" (nvram-note)" $find if execute else 2drop then
    (run-diag)
  then

  s" (secure-restore)" $find if execute else 2drop then
  s" (security-init)" $find if execute else 2drop then

  device-end

  \ An error must not get past this point, there is nothing to catch it
  auto-boot? if ['] (auto-boot) catch else 0 then
  (security-prompt)
  (show-prompt)
  ?dup if print-status then

  outer-interpreter
;
