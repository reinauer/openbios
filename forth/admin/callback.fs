\ tag: client program callback
\ 
\ this code implements IEEE 1275-1994 ch. 7.4.9
\ 
\ Copyright (C) 2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ 7.4.9    Client program callback

defer ($callback)

:noname ( argn ... arg1 nargs addr len fn -- -1 )
  drop 2drop 0 max 0 ?do drop loop -1
; to ($callback)

: (callback@) ( -- func )
  s" /openprom/client-services" find-package if
    s" (callback@)" rot find-method if
      execute exit
    then
  then
  0
;

: $callback ( argn ... arg1 nargs addr len -- retn ... ret2 Nreturns-1 )
  (callback@) dup 0= if
    drop 2drop 0 max 0 ?do drop loop -1 exit
  then
  ($callback)
;

: callback ( "service-name< >" "arguments<cr>" -- )
  parse-word dup 0= if 2drop exit then
  >r >r
  linefeed parse
  begin dup 0> if over c@ bl = else false then while
    1 /string
  repeat
  dup 0> if
    pocket tmpstrcpy 0 swap c! drop 1
  else
    2drop 0
  then
  r> r> $callback
  0 max 0 ?do drop loop
;

: sync ( -- )
  0 s" sync" $callback
  0 max 0 ?do drop loop
;
