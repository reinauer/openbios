\ A cooperative serial console for a domain with its own Forth interpreter.
include config.fs
0 value guest-id
: guest-status ( -- ) ." [guest " guest-id (u.) type ." ] " ;
: guest-key ( -- ch )
  begin io-key? 0= while " (wait-key)" evaluate repeat io-key
;
:noname
  " false" " auto-boot?" $set-detected
; SYSTEM-initializer
:noname
  ['] guest-key to key
  ['] guest-status to status
; DIAG-initializer
