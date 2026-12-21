\ 7.7 FCode Debugging command group

\ The user interface versions of these FCode functions allow
\ the user to debug FCode programs by providing named commands 
\ corresponding to FCode functions.

: headerless    ( -- )
  private
  ;

: headers    ( -- )
  private
  ;

: apply    ( ... "method-name< >device-specifier< >" -- ??? )
  parse-word
  parse-word
  2swap
  execute-device-method 0= abort" apply failed"
  ;
