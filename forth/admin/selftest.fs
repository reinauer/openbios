\ tag: self-test
\ 
\ this code implements IEEE 1275-1994 ch. 7.4.8
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ 
\ 7.4.8    Self-test
\ 

: $test ( devname-addr devname-len -- )
  2dup ." Testing device " type ." : "
  2dup find-dev if
    s" selftest" rot find-method if
      drop
      s" selftest" execute-device-method if
        if
          ." failed."
        else
          ." ok."
        then
      else
        ." failed to open."
      then
    else
      2drop ." no selftest method."
    then
  else
    2drop ." no such device."
  then
  cr
;

: (selftest-trim) ( str len -- str' len' )
  begin dup 0> if over c@ bl <= else false then while 1 /string repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while 1- repeat
;

: test    ( "device-specifier<cr>"-- )
  linefeed parse (selftest-trim) cr $test
  ;
  
: test-sub-devs
  >dn.child @
  begin dup while
    dup get-package-path $test
    dup recurse
    >dn.peer @
  repeat
  drop
;
  
: test-all    ( "{device-specifier}<cr>" -- )
  linefeed parse (selftest-trim)
  active-package >r
  cr " /" find-device
  dup if
    ['] find-device catch ?dup if
      r> active-package!
      throw
    then
  else
    2drop
  then
  ?active-package test-sub-devs
  r> active-package!
  ;

: (watch-clock-sec) ( ih -- sec )
  >r s" get-time" r> ['] $call-method catch if
    2drop 2drop get-msecs d# 1000 / d# 60 mod
  else
    >r 2drop 2drop r> drop
  then
;

: watch-clock ( -- )
  s" rtc" open-dev
  dup 0= if
    drop 0 " rtc" iterate-device-type ?dup if
      get-package-path open-dev
    else
      0
    then
  then
  dup 0= if
    drop ." No RTC device found." cr exit
  then
  dup ihandle>phandle s" get-time" rot find-method 0= if
    close-dev ." RTC device has no get-time method." cr exit
  then
  drop
  ." Watching the 'seconds' register of the real time clock chip." cr
  ." Press any key to stop." cr
  -1 ( ih prev-sec )
  begin
    key? 0=
  while
    over (watch-clock-sec)
    2dup <> if
      nip dup base @ >r decimal 2 0.r r> base ! space
    else
      drop
    then
    d# 50 ms
  repeat
  key drop
  drop close-dev cr
;

: (memory-selftest) ( -- fail? )
  s" selftest-#megs" $find if execute else 2drop 1 then
  0 max
  dup 0= if exit then
  diagnostic-mode? if
    cr ."   Testing " dup . ." MB memory" cr
  then
  0 swap 0 ?do
    drop
    h# 10000 dup ['] alloc-mem catch if
      2drop
      h# 1000 dup ['] alloc-mem catch if
        2drop true leave
      then
    then
    swap 2dup memory-test-suite
    >r free-mem r>
    dup if leave then
  loop
;

: (install-memory-selftest) ( -- )
  s" /memory" find-dev if
    active-package >r
    active-package!
    s" open" active-package find-method 0= if
      s" : open true ; : close ;" evaluate
    else
      drop
    then
    s" selftest" active-package find-method 0= if
      s" : selftest (memory-selftest) ;" evaluate
    else
      drop
    then
    r> active-package!
  then
;

