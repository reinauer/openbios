\ tag: Other FCode functions
\ 
\ this code implements IEEE 1275-1994 ch. 5.3.7
\ 
\ Copyright (C) 2003-2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ The current diagnostic setting
defer _diag-switch?


\ 
\ 5.3.7 Other FCode functions
\ 

hex

\ 5.3.7.1 Peek/poke 

defer (peek)
:noname
  execute true
; to (peek)

: cpeek    ( addr -- false | byte true )
  ['] c@ (peek)
  ;

: wpeek    ( waddr -- false | w true )
  ['] w@ (peek)
  ;

: lpeek    ( qaddr -- false | quad true )
  ['] l@ (peek)
  ;
  
defer (poke)
:noname
  execute true
; to (poke)

: cpoke    ( byte addr -- okay? )
  ['] c! (poke)
  ;
  
: wpoke    ( w waddr -- okay? )
  ['] w! (poke)
  ;
  
: lpoke    ( quad qaddr -- okay? )
  ['] l! (poke)
  ;

64bit? [IF]
: xpeek    ( oaddr -- false | o true )
  ['] x@ (peek)
  ;

: xpoke    ( o oaddr -- okay? )
  ['] x! (poke)
  ;
[THEN]

defer (arch-peek)    ( addr size -- false | val true )
defer (arch-poke)    ( val addr size -- okay? )

64bit? [IF]
: (arch-peek-dispatch)    ( addr xt -- false | val true )
  dup ['] c@ = if drop 1 (arch-peek) exit then
  dup ['] w@ = if drop 2 (arch-peek) exit then
  dup ['] l@ = if drop 4 (arch-peek) exit then
  dup ['] @  = if drop /n (arch-peek) exit then
  dup ['] x@ = if drop 8 (arch-peek) exit then
  execute true
  ;

: (arch-poke-dispatch)    ( val addr xt -- okay? )
  dup ['] c! = if drop 1 (arch-poke) exit then
  dup ['] w! = if drop 2 (arch-poke) exit then
  dup ['] l! = if drop 4 (arch-poke) exit then
  dup ['] !  = if drop /n (arch-poke) exit then
  dup ['] x! = if drop 8 (arch-poke) exit then
  execute true
  ;
[ELSE]
: (arch-peek-dispatch)    ( addr xt -- false | val true )
  dup ['] c@ = if drop 1 (arch-peek) exit then
  dup ['] w@ = if drop 2 (arch-peek) exit then
  dup ['] l@ = if drop 4 (arch-peek) exit then
  dup ['] @  = if drop /n (arch-peek) exit then
  execute true
  ;

: (arch-poke-dispatch)    ( val addr xt -- okay? )
  dup ['] c! = if drop 1 (arch-poke) exit then
  dup ['] w! = if drop 2 (arch-poke) exit then
  dup ['] l! = if drop 4 (arch-poke) exit then
  dup ['] !  = if drop /n (arch-poke) exit then
  execute true
  ;
[THEN]


\ 5.3.7.2 Device-register access

defer rb@    ( addr -- byte )
defer rw@    ( waddr -- w )
defer rl@    ( qaddr -- quad )
defer rb!    ( byte addr -- )
defer rw!    ( w waddr -- )
defer rl!    ( quad qaddr -- )

['] c@ to rb@
['] w@ to rw@
['] l@ to rl@
['] c! to rb!
['] w! to rw!
['] l! to rl!

: rx@ ( oaddr -- o )
  state @ if
    h# 22e get-token if execute else compile, then
  else
    h# 22e get-token drop execute
  then
  ; immediate

: rx! ( o oaddr -- )
  state @ if
    h# 22f get-token if execute else compile, then
  else
    h# 22f get-token drop execute
  then
  ; immediate
 
\ 5.3.7.3 Time

\ Pointer to OBP tick value updated by timer interrupt
variable obp-ticks

defer (get-msecs)
:noname
  obp-ticks @
; to (get-msecs)

: get-msecs    ( -- n )
  (get-msecs)
  ;

8 constant #alarm-slots
\ Each slot: 3 cells [ xt, interval-ms, next-fire-ms ]
create alarm-table #alarm-slots 3 * cells allot
alarm-table #alarm-slots 3 * cells erase
0 value (in-poll-alarms?)
0 value (poll-now)

: (poll-alarms)    ( -- )
  (in-poll-alarms?) if exit then
  true to (in-poll-alarms?)
  get-msecs to (poll-now)
  #alarm-slots 0 do
    alarm-table i 3 * cells +
    dup @ ?dup if
      ( slot xt )
      over cell+ @ ( slot xt interval )
      2 pick 2 cells + @ ( slot xt interval next-fire )
      (poll-now) swap - 0>= if
        ( slot xt interval )
        (poll-now) + ( slot xt new-next )
        rot 2 cells + ! ( xt )
        catch ?dup if
          false to (in-poll-alarms?)
          throw
        then
      else
        3drop
      then
    else
      drop
    then
  loop
  false to (in-poll-alarms?)
  ;

: ms    ( n -- )
  dup 0<= if drop exit then
  get-msecs
  begin
    (poll-alarms)
    get-msecs over - 2 pick u<
  while
  repeat
  2drop
  ;

: alarm    ( xt n -- )
  over 0= if 2drop exit then
  dup 0< if 2drop exit then
  dup 0= if
    drop
    #alarm-slots 0 do
      alarm-table i 3 * cells +
      dup @ 2 pick = if
        0 over !
        0 over cell+ !
        0 swap 2 cells + !
        drop unloop exit
      then
      drop
    loop
    drop exit
  then
  \ n > 0: update existing slot if xt is already registered
  #alarm-slots 0 do
    alarm-table i 3 * cells +
    dup @ 3 pick = if
      over over cell+ !
      get-msecs rot + swap 2 cells + !
      drop unloop exit
    then
    drop
  loop
  \ Otherwise allocate first free slot
  #alarm-slots 0 do
    alarm-table i 3 * cells +
    dup @ 0= if
      2 pick over !
      over over cell+ !
      get-msecs rot + swap 2 cells + !
      drop unloop exit
    then
    drop
  loop
  2drop
  ;

: user-abort    ( ... -- )  ( R: ... -- )
  (poll-alarms)
  abort
  ;


\ 5.3.7.4 System information
00030000 value fcode-revision    ( -- n )

create (default-mac-addr) 6 allot
(default-mac-addr) 6 erase

: (find-mac-in-tree) ( phandle -- mac-str mac-len true | false )
  recursive
  ?dup 0= if false exit then
  >r
  " local-mac-address" r@ get-package-property 0= if
    dup 6 = if r> drop true exit then
    2drop
  then
  " mac-address" r@ get-package-property 0= if
    dup 6 = if r> drop true exit then
    2drop
  then
  r@ child (find-mac-in-tree) if r> drop true exit then
  r> peer (find-mac-in-tree)
  ;

: mac-address    ( -- mac-str mac-len )
  my-self if
    " local-mac-address" get-my-property 0= if exit then
    " mac-address" get-my-property 0= if exit then
  then
  device-tree @ if
    " idprom" device-tree @ get-package-property 0= if
      8 >= if 2 + 6 exit else drop then
    then
    device-tree @ (find-mac-in-tree) if exit then
  then
  (default-mac-addr) 6
  ;


\ 5.3.7.5 FCode self-test
: diagnostic-mode?     ( -- diag? )
  \ Return the NVRAM diag-switch? setting
  _diag-switch?
  ;

: display-status    ( n -- )
  diagnostic-mode? if
    ." Status: " . cr
  else
    drop
  then
  ;

variable (test-mask)
-1 (test-mask) !

: mask    ( -- a-addr )
  (test-mask)
  ;

64bit? [IF]
5555555555555555 constant (memtest-pat1)
aaaaaaaaaaaaaaaa constant (memtest-pat2)
[ELSE]
55555555 constant (memtest-pat1)
aaaaaaaa constant (memtest-pat2)
[THEN]

: (memtest-cell) ( addr -- fail? )
  dup @
  0 2 pick !
  over @ mask @ and if swap ! true exit then
  -1 2 pick !
  over @ invert mask @ and if swap ! true exit then
  (memtest-pat1) 2 pick !
  over @ (memtest-pat1) xor mask @ and if swap ! true exit then
  (memtest-pat2) 2 pick !
  over @ (memtest-pat2) xor mask @ and if swap ! true exit then
  swap ! false
  ;

: (memtest-byte) ( addr -- fail? )
  mask @ ff and 0= if drop false exit then
  dup c@
  0 2 pick c!
  over c@ mask @ ff and and if swap c! true exit then
  ff 2 pick c!
  over c@ ff xor mask @ ff and and if swap c! true exit then
  55 2 pick c!
  over c@ 55 xor mask @ ff and and if swap c! true exit then
  aa 2 pick c!
  over c@ aa xor mask @ ff and and if swap c! true exit then
  swap c! false
  ;

: memory-test-suite ( addr len -- fail? )
  dup 0<= if 2drop false exit then
  mask @ 0= if 2drop false exit then
  over cpeek 0= if 2drop true exit then
  2 pick cpoke 0= if 2drop true exit then
  2dup + 1- dup cpeek 0= if 3drop true exit then
  swap cpoke 0= if 2drop true exit then
  bounds
  \ Leading unaligned bytes
  begin
    2dup u>
    over /n 1- and 0<> and
  while
    dup (memtest-byte) if
      2drop true exit
    then
    1+
  repeat
  \ Cell-aligned words
  begin
    2dup - /n u>=
  while
    dup (memtest-cell) if
      2drop true exit
    then
    /n +
  repeat
  \ Trailing bytes
  begin
    2dup u>
  while
    dup (memtest-byte) if
      2drop true exit
    then
    1+
  repeat
  2drop false
  ;
  
\ 5.3.7.6 Start and end.

\ The byte with the start code has been read with a spread of 1. The next one
\ is the new spread behind it.
: set-fcode-spread ( spread -- )
  fcode-stream fcode-spread - over + to fcode-stream
  to fcode-spread
  ;

\ Begin program with spread 0 followed by FCode-header.
: start0 ( -- )
  0 set-fcode-spread
  offset16
  fcode-header 
  ;

\ Begin program with spread 1 followed by FCode-header.  
: start1 ( -- )
  1 set-fcode-spread
  offset16
  fcode-header 
  ;
  
\ Begin program with spread 2 followed by FCode-header.
: start2 ( -- )
  2 set-fcode-spread
  offset16
  fcode-header 
  ;

\ Begin program with spread 4 followed by FCode-header.
: start4 ( -- )
  4 set-fcode-spread
  offset16
  fcode-header 
  ;
 
\ Begin program with spread 1 followed by FCode-header. 
: version1 ( -- )
  1 set-fcode-spread
  false to ?fcode-offset16
  fcode-header 
  ;

\ Cease evaluating this FCode program.
: end0 ( -- )
  true fcode-end !  
  ; immediate

\ Cease evaluating this FCode program.
: end1 ( -- )
  end0 
  ;

\ Standard FCode number for undefined FCode functions.
: ferror ( -- )
  ." undefined fcode# encountered." cr 
  true fcode-end !
  ;

\ Pause FCode evaluation if desired; can resume later.
defer (suspend-fcode)
['] noop to (suspend-fcode)

: suspend-fcode ( -- )
  (suspend-fcode)
  ;


\ Evaluate FCode beginning at location addr.

\ : byte-load ( addr xt -- )
\   \ this word is implemented in feval.fs
\   ;

\ Set address and arguments of new device node.
: set-args ( arg-str arg-len unit-str unit-len -- ) 
  ?my-self drop

  depth 1- >r
  " decode-unit" ['] $call-parent catch if
    2drop 2drop
  then
  
  my-self ihandle>phandle >dn.probe-addr \ offset
  begin depth r@ > while
    dup la1+ >r l! r>
  repeat
  r> 2drop

  my-self >in.arguments 2@ free-mem
  strdup my-self >in.arguments 2!
;

defer (dma-alloc)
defer (dma-free)
defer (dma-map-in)
defer (dma-map-out)
defer (dma-sync)

\ Has the firmware that started us assigned the PCI buses and addresses, and
\ shall we use them as they are? Otherwise the PCI driver assigns its own.
false value keep-pci-allocation?
