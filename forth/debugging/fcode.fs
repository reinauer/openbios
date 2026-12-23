\ tag: FCode Debugging command group (IEEE 1275-1994 ch. 7.7)
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\
\ 7.7 FCode Debugging command group

\ The user interface versions of these FCode functions allow
\ the user to debug FCode programs by providing named commands 
\ corresponding to FCode functions.

: headerless    ( -- )
  private
  ;

: headers    ( -- )
  _fcode-debug? if
    external
  else
    private
  then
  ;

: apply    ( ... "method-name< >device-specifier< >" -- ??? )
  parse-word
  parse-word
  2swap
  execute-device-method 0= abort" apply failed"
  ;
