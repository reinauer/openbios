\ tag: stdin/stdout handling
\ 
\ Copyright (C) 2003 Samuel Rydh
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ 7.4.5    I/O control

variable stdout
variable stdin

\ The settings may name more than one device, as in "screen,ttya". The first
\ is stdin or stdout. What it shows is also shown on the others, and what is
\ typed on any of them is read.
4 constant #more-consoles
create more-stdin  #more-consoles cells allot
create more-stdout #more-consoles cells allot
more-stdin  #more-consoles cells erase
more-stdout #more-consoles cells erase

\ Many device names and arguments have commas of their own
: (console-name?) ( str len -- flag )
  [char] , left-parse-string 2swap 2drop
  dup 0= if 2drop false exit then
  find-dev dup if nip then
;

: (split-consoles) ( str len -- rest-str rest-len dev-str dev-len )
  2dup bounds ?do
    i c@ [char] , = if
      2dup + i 1+ tuck -               ( str len rest-str rest-len )
      2dup (console-name?) if
        2swap drop i over - unloop exit
      then
      2drop
    then
  loop
  0 0 2swap
;

: (open-stdin) ( dev-str dev-len -- ihandle | 0 )
  2dup find-dev 0= if
    ." Input device " type ."  not found." cr 0 exit
  then

  " read" rot find-method 0= if
    type ."  has no read method." cr 0 exit
  then
  drop

  2dup open-dev ?dup 0= if
    ." Opening " type ."  failed." cr 0 exit
  then
  -rot 2drop

  \ call install-abort if present
  dup " install-abort" rot ['] $call-method catch if 3drop then
;

: (close-stdin) ( ihandle -- )
  dup " remove-abort" rot ['] $call-method catch if 3drop then
  close-dev
;

\ The driver of a display turns off its picture when it is closed. A kernel that
\ uses a serial console, but has a desktop on the display, does not turn it on
\ again. So keep the display open if the output goes somewhere else, and use the
\ same instance if it comes back.
0 value kept-display

: (display?) ( ihandle -- flag )
  ihandle>phandle " device_type" rot get-package-property if false exit then
  decode-string 2swap 2drop " display" strcmp 0=
;

: (close-stdout) ( new-ihandle old-ihandle -- )
  dup (display?) 0= if nip close-dev exit then
  tuck ihandle>phandle swap ?dup if ihandle>phandle then
  = if close-dev exit then             \ another instance is in use
  kept-display swap to kept-display
  ?dup if close-dev then
;

: (open-stdout) ( dev-str dev-len -- ihandle | 0 )
  2dup find-dev 0= if
    ." Output device " type ."  not found." cr 0 exit
  then

  kept-display if
    dup kept-display ihandle>phandle = if
      3drop kept-display 0 to kept-display exit
    then
  then

  " write" rot find-method 0= if
    type ."  has no write method." cr 0 exit
  then
  drop

  2dup open-dev ?dup 0= if
    ." Opening " type ."  failed." cr 0 exit
  then
  -rot 2drop
;

\ Close the devices of a table, and open those of the list
: (more-consoles) ( str len table open-xt close-xt -- )
  2 pick #more-consoles cells bounds do
    i @ ?dup if 0 i ! over execute then
  /n +loop
  drop                                 ( str len table open-xt )
  2swap                                ( table open-xt str len )
  #more-consoles 0 do
    dup 0= if leave then
    (split-consoles) 4 pick execute    ( table open-xt str len ihandle )
    4 pick i cells + !
  loop
  2drop 2drop
;

\ The first device of the list that can be opened, and what comes after it
: (first-console) ( str len open-xt -- rest-str rest-len ihandle | 0 )
  >r
  begin dup while
    (split-consoles) r@ execute ?dup if r> drop exit then
  repeat
  2drop r> drop 0
;

: input    ( dev-str dev-len -- )
  ['] (open-stdin) (first-console) ?dup 0= if exit then

  \ close old stdin
  stdin @ ?dup if (close-stdin) then
  stdin !
  more-stdin ['] (open-stdin) ['] (close-stdin) (more-consoles)

  \ update /chosen
  " /chosen" find-package if
    >r stdin @ encode-int " stdin" r> (property)
  then

[IFDEF] CONFIG_SPARC32
  \ update stdin-path properties
  \ (this isn't part of the IEEE1275 spec but needed by older Solaris)
  " /" find-package if
    >r stdin @ get-instance-path encode-string " stdin-path" r> (property)
  then
[THEN]
;

: output    ( dev-str dev-len -- )
  ['] (open-stdout) (first-console) ?dup 0= if exit then

  \ close old stdout
  dup stdout @ ?dup if (close-stdout) else drop then
  stdout !
  more-stdout ['] (open-stdout) ['] close-dev (more-consoles)

  \ update /chosen
  " /chosen" find-package if
    >r stdout @ encode-int " stdout" r> (property)
  then

[IFDEF] CONFIG_SPARC32
  \ update stdout-path properties
  \ (this isn't part of the IEEE1275 spec but needed by older Solaris)
  " /" find-package if
    >r stdout @ get-instance-path encode-string " stdout-path" r> (property)
  then
[THEN]
;

: io    ( dev-str dev-len -- )
  2dup input output
;

\ key?, key and emit implementation
variable io-char
-1 io-char !
variable io-out-char

: (read-key) ( ihandle -- flag )
  >r 0 io-char !
  io-char 1 " read" r> $call-method
  1 = dup 0= if -1 io-char ! then
;

: io-key? ( -- available? )
  (poll-alarms)
  io-char @ -1 <> if true exit then
  stdin @ 0= if false exit then
  stdin @ (read-key) if true exit then
  more-stdin #more-consoles cells bounds do
    i @ ?dup if (read-key) if true unloop exit then then
  /n +loop
  false
;

: io-key ( -- key )
  \ poll for key
  begin io-key? until
  io-char c@ -1 io-char !
;

: io-emit ( char -- )
  dup (emit-count)
  stdout @ if
    io-out-char c!
    io-out-char 1 " write" stdout @ $call-method
    more-stdout #more-consoles cells bounds do
      i @ ?dup if io-out-char 1 " write" 4 roll $call-method drop then
    /n +loop
  then
  drop
;

: (restart-line) ( ihandle|0 -- )
  ?dup if " restart-line" rot ['] $call-method catch if 3drop then then
;

:noname ( -- )
  stdout @ (restart-line)  stdin @ (restart-line)
  #more-consoles 0 do
    more-stdout i cells + @ (restart-line)
    more-stdin i cells + @ (restart-line)
  loop
  -1 io-char !
; to restart-console

variable CONSOLE-IN-list
variable CONSOLE-OUT-list

: CONSOLE-IN-initializer ( xt -- )
  CONSOLE-IN-list list-add , 
;
: CONSOLE-OUT-initializer ( xt -- )
  CONSOLE-OUT-list list-add , 
;

: install-console    ( -- )
  
  \ create screen alias
  " /aliases" find-package if
    >r
    " screen" find-package if drop else
      \ bad (or missing) screen alias
      0 " display" iterate-device-type ?dup if
        ( display-ph R: alias-ph )
        get-package-path encode-string " screen" r@ (property)
      then
    then
    r> drop
  then

  output-device output
  input-device input

  \ let arch determine a useful output device
  CONSOLE-OUT-list begin list-get while
    stdout @ if drop else @ execute then
  repeat

  \ let arch determine a useful input device
  CONSOLE-IN-list begin list-get while
    stdin @ if drop else @ execute then
  repeat

  \ activate console
  stdout @ if
    ['] io-emit to emit
  then

  stdin @ if
    -1 io-char !
    ['] io-key? to key?
    ['] io-key to key  
  then
;

:noname
  " screen" output
; CONSOLE-OUT-initializer
