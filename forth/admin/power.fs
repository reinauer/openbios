\ Power

defer power-off    ( -- )

: no-power-off
  s" power-off is not available on this platform." type cr
  ;

' no-power-off to power-off

\ The command line reads its keys with this. A program uses "key".
false value at-prompt?

: prompt-key    ( -- char )
  true to at-prompt?
  ['] key catch
  false to at-prompt?
  throw
  ;

\ Keyboard drivers call this for a power key. It only works at the prompt, a
\ program that has been started can be in the middle of something.
: power-key    ( -- )
  at-prompt? if cr power-off then
  ;
