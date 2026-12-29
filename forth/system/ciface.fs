
\ tag: client interface
\
\ this code implements IEEE 1275-1994 ch. 6.3.2
\
\ Copyright (C) 2026 Stefan Reinauer
\ Copyright (C) 2003, 2004 Samuel Rydh
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

0 value ciface-ph

dev /openprom/
new-device
" client-services" device-name

active-package to ciface-ph

\ -------------------------------------------------------------
\ private stuff
\ -------------------------------------------------------------

private

variable callback-function

: ?phandle ( phandle -- phandle )
  dup 0= if ." NULL phandle" -1 throw then
;
: ?ihandle ( ihandle -- ihandle )
  dup 0= if ." NULL ihandle" -2 throw then
;

\ Clients may try a method to see whether a device has it. GRUB sets its
\ colors this way, also on a serial port. That is no error to report.
: no-method? ( ihandle method -- flag )
  dup cstrlen rot ihandle>phandle find-method if drop false else true then
;

\ copy and null terminate return string
: ci-strcpy ( buf buflen str len -- len|-1 )
  2 pick 0< if 2drop 2drop -1 exit then
  2 pick 0> 4 pick 0= and if 2drop 2drop -1 exit then
  >r -rot dup 0= if
    2drop drop r> exit
  then
  dup r@ min swap
  ( str buf n buflen R: len )
  over > if
    ( str buf n )
    2dup + 0 swap c!
  then
  move r>
;

0 value memory-ih
0 value mmu-ih

:noname ( -- )
  " /chosen" find-device

  " mmu" active-package get-package-property 0= if
    decode-int nip nip to mmu-ih
  then

  " memory" active-package get-package-property 0= if
    decode-int nip nip to memory-ih
  then
  device-end
; SYSTEM-initializer

: safetype
  ." <" dup cstrlen dup 20 < if type else 2drop ." BAD" then ." >"
;

: phandle-exists?  ( phandle -- found? )
  false swap 0
  begin iterate-tree ?dup while
    ( found? find-ph current-ph )
    over over = if
      rot drop true -rot
    then
  repeat
  drop
;

\ -------------------------------------------------------------
\ public interface
\ -------------------------------------------------------------

external

\ -------------------------------------------------------------
\ 6.3.2.1 Client interface
\ -------------------------------------------------------------

\ returns -1 if missing
: test ( name -- 0|-1 )
  dup cstrlen ciface-ph find-method
  if drop 0 else -1 then
;

\ -------------------------------------------------------------
\ 6.3.2.2 Device tree
\ -------------------------------------------------------------

: peer peer ;
: child child ;
: parent parent ;

: getproplen ( name phandle -- len|-1 )
  dup 0= over phandle-exists? 0= or if 2drop -1 exit then
  over 0= if 2drop -1 exit then
  over cstrlen swap
  get-package-property
  if -1 else nip then
;

: getprop ( buflen buf name phandle -- size|-1 )
  \ detect phandle == -1
  dup -1 = if
    2drop 2drop -1 exit
  then

  \ return -1 if phandle is 0 (MacOS actually does this) or invalid
  dup 0= if 2drop 2drop -1 exit then
  dup phandle-exists? 0= if 2drop 2drop -1 exit then
  over 0= if 2drop 2drop -1 exit then
  3 pick 0< if 2drop 2drop -1 exit then
  3 pick 0> 3 pick 0= and if 2drop 2drop -1 exit then

  over cstrlen swap
  get-package-property if 2drop -1 exit then
  ( buflen buf prop proplen )
  >r swap rot r>
  ( prop buf buflen proplen )
  dup >r min move r>
;

\ 1 OK, 0 no more prop, -1 prev invalid
: nextprop ( buf prev phandle -- 1|0|-1 )
  >r
  dup 0= if 0 else dup cstrlen then

  ( buf prev prev_len )
  
  \ verify that prev exists (overkill...)
  dup if
    2dup r@ get-package-property if
      r> 2drop drop
      0 swap c!
      -1 exit
    else
      2drop
    then
  then
  
  ( buf prev prev_len )

  r> next-property if
    ( buf name name_len )
    dup 1+ -rot ci-strcpy drop 1
  else
    ( buf )
    0 swap c!
    0
  then
;

: setprop ( len buf name phandle -- size )
  dup 0= over phandle-exists? 0= or if 2drop 2drop -1 exit then
  over 0= if 2drop 2drop -1 exit then
  3 pick 0< if 2drop 2drop -1 exit then
  3 pick >r
  >r >r swap encode-bytes  \ ( prop-addr prop-len  R: phandle name )
  r> dup cstrlen r>
  (property)
  r>
;

: finddevice ( dev_spec -- phandle|-1 )
  dup 0= if drop -1 exit then
  dup cstrlen
  \ ." FIND-DEVICE " 2dup type
  find-dev 0= if -1 then
  \ ." -- " dup . cr
;

: instance-to-package ( ihandle -- phandle )
  ?ihandle instance-to-package
;

: package-to-path ( buflen buf phandle -- length )
  dup 0= if 3drop -1 exit then
  dup phandle-exists? 0= if 3drop -1 exit then
  >r swap r>
  get-package-path
  ( buf buflen str len )
  ci-strcpy
;

: canon ( buflen buf dev_specifier -- len )
  dup 0= if 3drop -1 exit then
  dup cstrlen find-dev if
    ( buflen buf phandle )
    package-to-path
  else
    2drop -1
  then
;

: instance-to-path ( buflen buf ihandle -- length )
  dup 0= if 3drop -1 exit then
  dup ihandle>phandle phandle-exists? 0= if 3drop -1 exit then
  >r swap r>
  get-instance-path
  \ ." INSTANCE: " 2dup type cr dup .
  ( buf buflen str len )
  ci-strcpy
;

: instance-to-interposed-path ( buflen buf ihandle -- length )
  dup 0= if 3drop -1 exit then
  dup ihandle>phandle phandle-exists? 0= if 3drop -1 exit then
  >r swap r>
  get-instance-interposed-path
  ( buf buflen str len )
  ci-strcpy
;

: call-method ( ihandle method -- xxxx catch-result )
  dup 0= if ." call of null method" -1 exit then
  2dup 2>r
  dup cstrlen
  \ ." call-method " 2dup type cr
  rot ?ihandle ['] $call-method catch dup if
    \ not necessary an error but very useful for debugging...
    dup -21 = if 2r@ no-method? else false then 0= if
      ." call-method " r@ dup cstrlen type ." : exception " dup . cr
    then
  then
  2r> 2drop
;


\ -------------------------------------------------------------
\ 6.3.2.3 Device I/O
\ -------------------------------------------------------------

: open ( dev_spec -- ihandle|0 )
  dup 0= if exit then
  dup cstrlen open-dev
;

: close ( ihandle -- )
  close-dev
;

: read ( len addr ihandle -- actual )
  >r swap r>
  dup ihandle>phandle " read" rot find-method
  if swap call-package else 3drop -1 then
;

: write ( len addr ihandle -- actual )
  >r swap r>
  dup ihandle>phandle " write" rot find-method
  if swap call-package else 3drop -1 then
;

: seek ( pos_lo pos_hi ihandle -- status )
  dup ihandle>phandle " seek" rot find-method
  if swap call-package else 3drop -1 then
;


\ -------------------------------------------------------------
\ 6.3.2.4 Memory
\ -------------------------------------------------------------

: claim ( align size virt -- baseaddr|-1 )
  -rot swap
  ciface-ph " cif-claim" rot find-method
  if execute else 3drop -1 then
;

: release ( size virt -- )
  over 0<= if 2drop exit then
  swap
  ciface-ph " cif-release" rot find-method
  if execute else 2drop then
;

\ -------------------------------------------------------------
\ 6.3.2.5 Control transfer
\ -------------------------------------------------------------

\ This does not return. The system that calls it to restart has changed the
\ memory, the MMU and the devices, so start over, unless it names a program.
: boot ( bootspec -- )
  dup if dup cstrlen else 0 then       ( str len )
  dup if $boot else 2drop then
  \ This can take a moment. Not every machine can do it.
  reset-all d# 2000 ms
  s" " $boot
;

: enter ( -- )
  outer-interpreter
;

\ exit ( -- ) is defined later (clashes with builtin exit)

: chain ( len args entry size virt -- )
  over 0<> if
    release
  else
    2drop
  then

  ( len args entry )
  load-state >ls.entry !
  -1 state-valid !

  \ Record bootargs in /chosen when args/len are provided
  2dup 0<> swap 0> and if
    2dup swap " /chosen" find-dev if
      >r encode-string " bootargs" r> (property)
    else
      2drop
    then
  then

  ( len args )
  s" (arch-init-program)" $find if
    execute
  else
    2drop
  then

  \ Pass args/len to architecture context (e.g. r6/r7 on PPC)
  s" (chain-args)" $find if
    >r swap r> execute
  else
    2drop 2drop
  then

  s" (arch-go)" $find if
    execute
  else
    2drop
  then

  s" (go)" $find if
    execute
  else
    2drop
  then

  outer-interpreter
;

\ -------------------------------------------------------------
\ 6.3.2.6 User interface
\ -------------------------------------------------------------

: interpret ( xxx cmdstring -- ??? catch-reult )
  dup 0= if drop -1 exit then
  dup cstrlen
  \ ." INTERPRETE: --- " 2dup type
  ['] evaluate catch dup if
    \ this is not necessary an error...
    ." interpret: exception " dup . ." caught" cr

    \ Force back to interpret state on error, otherwise the next call to
    \ interpret gets confused if the error occurred in compile mode
    0 state !
  then
  \ ." --- " cr
;

: set-callback ( newfunc -- oldfunc )
  callback-function @
  swap
  callback-function !
;

: (callback@) ( -- func )
  callback-function @
;

\ Call the client with one argument, and leave its first two results
: symbol-callback ( arg name len fn -- ret2 ret1 true | false )
  >r 1 -rot r>
  ['] ($callback) catch if 3drop 2drop false exit then
  dup 2 < if 0 ?do drop loop false exit then
  -rot 2>r                              ( ret.n .. ret3 n R: ret2 ret1 )
  2 ?do drop loop
  2r> true
;

0 value sym-to-value-cb
0 value value-to-sym-cb

: client-sym>value ( addr len -- addr len false | n true )
  dup 1+ dup alloc-mem swap over -rot 2>r       ( addr len buf R: buf size )
  >r 2dup r@ swap move
  0 over r@ + c!
  r> " sym-to-value" sym-to-value-cb symbol-callback if
    0= if nip nip true else drop false then
  else
    false
  then
  2r> free-mem
;

: client-value>sym ( n1 -- n1 false | n2 addr len true )
  dup " value-to-sym" value-to-sym-cb symbol-callback if
    ( n1 symname offset )
    dup 0< 2 pick 0= or if 2drop false exit then
    rot drop swap dup cstrlen true
  else
    false
  then
;

: set-symbol-lookup ( value-to-sym sym-to-value -- )
  dup to sym-to-value-cb
  if ['] client-sym>value else ['] false then to sym>value
  dup to value-to-sym-cb
  if ['] client-value>sym else ['] false then to value>sym
;


\ -------------------------------------------------------------
\ 6.3.2.7 Time
\ -------------------------------------------------------------

: milliseconds ( -- ms )
  get-msecs
;

\ -------------------------------------------------------------
\ Multiprocessing (CHRP binding)
\ -------------------------------------------------------------

\ A platform that can start another processor sets (start-cpu). The new
\ processor begins at entry, with arg in its first argument register.
: no-start-cpu ( phandle entry arg -- started? ) 3drop false ;
defer (start-cpu) ' no-start-cpu to (start-cpu)

: start-cpu ( arg entry phandle -- )
  swap rot                             ( phandle entry arg )
  2 pick dup phandle-exists? if
    " device_type" rot get-package-property if
      false
    else
      decode-string 2swap 2drop " cpu" $=
    then
  else
    drop false
  then
  0= if -21 throw then
  \ The caller gets an error when this throws
  (start-cpu) 0= if -21 throw then
;

[IFDEF] CONFIG_SPARC64
\ The name of Sun's firmware for it
: SUNW,start-cpu ( arg entry phandle -- ) start-cpu ;
[THEN]

\ -------------------------------------------------------------
\ special
\ -------------------------------------------------------------

: exit ( -- )
  ." EXIT"
  
  \ Execute (exit) hook if one exists
  s" (exit)" $find if
    execute
  else
    2drop
  then
  
  outer-interpreter
;

: test-method    ( cstring-method phandle -- missing? )
  swap dup cstrlen rot
  
  \ Check for incorrect phandle
  dup phandle-exists? false = if
    -1 throw
  then
  
  find-method 0= if -1 else drop 0 then
;

[IFDEF] CONFIG_SPARC64

: SUNW,power-off ( -- )
  power-off
;

\ The list of parts that are disabled after a failure. We do not have one.
: SUNW,asr-list-keys-len ( -- len|-1 )  -1 ;
: SUNW,asr-export-len ( -- len|-1 )  -1 ;

[THEN]

finish-device
device-end


\ -------------------------------------------------------------
\ entry point
\ -------------------------------------------------------------

: client-iface ( [args] name len -- [args] -1 | [rets] 0 )
  ciface-ph find-method 0= if -1 exit then
  catch ?dup if
    cr ." Unexpected client interface exception: " . -2 cr exit
  then
  0
;

: client-call-iface ( [args] name len -- [args] -1 | [rets] 0 )
  ciface-ph find-method 0= if -1 exit then
  execute
  0
;
