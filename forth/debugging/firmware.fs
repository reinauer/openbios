\ 7.5 Firmware Debugging command group


\ 7.5.1    Automatic stack display

: (.s
  depth 0 ?do
    depth i - 1- pick .
  loop
  depth 0<> if ascii < emit space then
  ;

: showstack    ( -- )
  ['] (.s to status
  ;
  
: noshowstack    ( -- )
  ['] noop to status
  ;

\ 7.5.2    Serial download

: dl    ( -- )
  ;

  
\ 7.5.3    Dictionary

\ 7.5.3.1    Dictionary search
: .calls    ( xt -- )
  ;
  
: (substr-at?) ( addr1 addr2 len -- match? )
  0 ?do
    over i + c@ upc
    over i + c@ upc <> if
      2drop false unloop exit
    then
  loop
  2drop true
  ;

: substr? ( str1 len1 sub len2 -- flag )
  dup 0= if 2drop 2drop true exit then
  2 pick over < if 2drop 2drop false exit then
  2swap
  2 pick - 1+ 0 ?do
    dup i + 3 pick 3 pick (substr-at?) if
      3drop true unloop exit
    then
  loop
  3drop false
  ;

: $sift    ( text-addr text-len -- )
  cr
  last
  begin @ ?dup while
    dup lfa2name dup if
      2dup 6 pick 6 pick substr? if
        type space
      else
        2drop
      then
    else
      2drop
    then
  repeat
  2drop cr
  ;
  
: sifting    ( "text< >" -- )
  parse-word $sift
  ;

\ : words    ( -- )
\   \ Implemented in forth bootstrap.
\   ;

  
\ 7.5.3.2    Decompiler

\ implemented in see.fs

\ : see    ( "old-name< >" -- )
\   ;
  
\ : (see)    ( xt -- )
\   ;

  
\ 7.5.3.3    Patch

: patch ( "new-name< >old-name< >word-to-patch< >" -- )
  ;

: (patch)    ( new-n1 num1? old-n2 num2? xt -- )
  ;


\ 7.5.3.4    Forth source-level debugger
 
: debug    ( "old-name< >" -- )
  parse-word            \ Look up word CFA in dictionary
  $find
  0 = if
    ." could not locate word for debugging"
    2drop
  else
    (debug
  then
  ;
  
: stepping    ( -- )
  ;
  
: tracing    ( -- )
  ;
  
: debug-off    ( -- )
  (debug-off)
  ;
  
: resume    ( -- )
  \ Set interpreter termination flag
  1 to terminate?
  ;
