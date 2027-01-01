\ tag: FCode evaluator
\ 
\ this code implements an fcode evaluator 
\ as described in IEEE 1275-1994
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

hex

defer init-fcode-table

h# 800 cells h# 800 + constant /fcode-local-table

: alloc-fcode-table
  /fcode-local-table alloc-mem to fcode-table
  ?fcode-verbose if
    ." fcode-table at 0x" fcode-table . cr
  then
  init-fcode-table
  ;
 
: free-fcode-table
  fcode-table /fcode-local-table free-mem
  0 to fcode-table
  ;

: (debug-feval) ( fcode# -- fcode# )
  \ Address
  fcode-stream 1 - . ." : "

  \ Indicate if word is compiled
  state @ 0<> if
    ." (compile) "
  then
  dup fcode>xt xt>hdr ?dup if lfa2name type then
  dup ."  [ 0x" . ." ]" cr
  ;

: (feval) ( -- ?? )
  begin
    fcode#
    ?fcode-verbose if
      (debug-feval)
    then
    state @ fc-def-active @ and if
      dup fc-def-num @ = if
        drop 0 cur-hdr @ op-recurse emit-ir
        false
      else
        true
      then
    else
      true
    then
    if
      get-token
      state @ 0= or if
        execute
      else
        compile,
      then
    then
  fcode-end @ until

  \ Reset any incomplete temporary compilation from malformed FCode
  fc-reset-cf
;

: byte-load ( addr xt -- )
  ?fcode-verbose if
    cr ." byte-load: evaluating fcode at 0x" over . cr
  then

  \ save state
  >r >r fcode-push-state r> r>

  \ set fcode-c@ defer (IEEE 1275-1994 5.3.7.6: xt=1 selects rb@)
  dup 1 = if drop ['] rb@ then
  to fcode-c@
  dup to fcode-stream-start
  to fcode-stream
  1 to fcode-spread
  false to ?fcode-offset16 
  alloc-fcode-table
  false fcode-end !
  
  \ protect against stack overflow/underflow
  0 0 0 0 0 0 depth >r

[IFDEF] CONFIG_SMALL_FORTH
  \ "see" will not know the words of this program
  keep-ir @ >r keep-ir off
[THEN]
  ['] (feval) catch ?dup if
    cr ." byte-load: exception " (.) type ."  caught!" cr
  then
[IFDEF] CONFIG_SMALL_FORTH
  r> keep-ir !
[THEN]

  s" fcode-debug?" evaluate if
    depth r@ <> if
      cr ." byte-load: warning stack overflow, diff " depth r@ - . cr
    then
  then

  r> depth! 3drop 3drop

  free-fcode-table

  \ restore state
  fcode-pop-state
;

\ Obsolete: a new child of the active package, from FCode in memory
: probe-virtual ( arg-addr arg-len reg-addr reg-len fcode-addr -- )
[IFDEF] CONFIG_MRCOFFEE
  non-implemented
[ELSE]
  >r new-device set-args r> 1 byte-load finish-device
[THEN]
;

\ -------------------------------------------------------------------------
\ ROM FCode module registry (.rodata)
\ -------------------------------------------------------------------------

: (no-fcode-module-at) ( idx -- false ) drop false ;
defer (fcode-module-at)
['] (no-fcode-module-at) to (fcode-module-at)

\ Give the memory of a module back, which find-fcode-module has unpacked
defer release-fcode-module ( addr -- )
['] drop to release-fcode-module

: $eval-fcode-module ( name-str name-len -- found? )
  find-fcode-module if
    drop dup 1 byte-load release-fcode-module true
  else
    false
  then
;

: eval-fcode-module ( name-str name-len -- )
  2dup $eval-fcode-module 0= if
    ." eval-fcode-module: not found: " type cr
  else
    2drop
  then
;

: .fcode-modules ( -- )
  0 begin
    dup (fcode-module-at)
  while
    2swap type ."  (" .d ." bytes)" cr
    release-fcode-module
    1+
  repeat
  drop
;
