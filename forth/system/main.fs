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
        execute
        r> active-package!
      else
        drop
      then
    else
      drop
    then
  repeat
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
    install-console
    banner
  then

  DIAG-list begin list-get while @ execute repeat

  s" (security-init)" $find if execute else 2drop then

  device-end

  auto-boot? if
    false
    \ Check for Esc/F12 boot-menu hotkey (brief 150ms poll on graphical console)
    (stdout-display?) if d# 15 else 1 then 0 ?do
      key? if
        key h# 1b = if
          \ Drain any trailing CSI sequence bytes (e.g. F12 ESC [ 2 4 ~)
          d# 4 0 do
            key? if key drop else d# 5 ms then
          loop
          drop true leave
        then
      then
      (stdout-display?) if d# 10 ms then
    loop
    \ An error must not get past this point, there is nothing to catch it
    if
      ['] interactive-boot catch
    else
      boot-command ['] evaluate catch dup if nip nip then
    then
    ?dup if print-status then
  then

  outer-interpreter
;
