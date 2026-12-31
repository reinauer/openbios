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

:noname ( argn ... arg1 nargs addr len fn -- retn ... ret2 ret1 Nreturns )
  drop 2drop 0 max 0 ?do drop loop -1 1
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
    drop 2drop 0 max 0 ?do drop loop -1 throw
  then
  ($callback)
  dup 0> if
    swap throw 1-
  else
    drop -1 throw
  then
;

: callback ( "service-name< >" "arguments<cr>" -- )
  parse-word dup 0= if 2drop exit then
  >r >r
  linefeed parse
  begin dup 0> if over c@ bl <= else false then while
    1 /string
  repeat
  begin dup 0> if 2dup + 1- c@ bl < else false then while
    1-
  repeat
  pocket tmpstrcpy 0 swap c! drop 1
  r> r> $callback
  0 max 0 ?do drop loop
;

\ For programs that have another interface than IEEE 1275
defer (sync) ( -- done? )
' false to (sync)

: sync ( -- )
  (sync) if exit then
  0 s" sync" $callback
  0 max 0 ?do drop loop
;
