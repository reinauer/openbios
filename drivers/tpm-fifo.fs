\ tag: commands for a TPM with the FIFO interface
\
\ The transport defines before
\
\   tpm-read    ( addr len reg -- ok? )
\   tpm-write   ( addr len reg -- ok? )
\   REG-ACCESS REG-STS REG-FIFO        the registers of locality 0
\   first-chunk ( burst -- n )         bytes to read of an answer at first
\   max-chunk                          the most bytes to write at once
\
\ and gets
\
\   (tpm-command) ( cmd clen answer max -- len | 0 )
\
\ which opens the device, sends a command and waits for the answer, and
\
\   (tpm-log)     ( -- addr len )
\
\ with the log of what the firmware has measured. The length is that of the
\ area for it, or 0 without a log. The OS finds another one after
\
\   (tpm-log!)    ( phys len -- )
\
\ Before a program starts,
\
\   (tpm-lock)    ( -- )
\
\ gives up the rights of the firmware until the next reset.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

h# 80 constant ACC-VALID
h# 20 constant ACC-ACTIVE              \ writing it gives the locality back
h# 02 constant ACC-REQUEST

h# 80 constant STS-VALID
h# 40 constant STS-READY
h# 20 constant STS-GO
h# 10 constant STS-DATA
h# 08 constant STS-EXPECT

4 buffer: tpm-reg
0 value tpm-end
0 value tpm-burst

0 value c-addr                         \ what is left to send
0 value c-len
0 value a-addr                         \ the answer
0 value a-max
0 value a-len

: access@ ( -- n )
  tpm-reg 1 REG-ACCESS tpm-read if tpm-reg c@ else 0 then
;
: access! ( n -- ) tpm-reg c! tpm-reg 1 REG-ACCESS tpm-write drop ;

: tpm-ours? ( -- flag )
  access@ ACC-VALID ACC-ACTIVE or tuck and =
;

\ The number of bytes for the FIFO is behind the status
: sts@ ( -- n )
  tpm-reg 4 REG-STS tpm-read 0= if 0 to tpm-burst 0 exit then
  tpm-reg 1+ c@ tpm-reg 2+ c@ bwjoin to tpm-burst
  tpm-reg c@
;
: sts! ( n -- )
  tpm-reg 4 0 fill tpm-reg c! tpm-reg 4 REG-STS tpm-write drop
;

: tpm-timer ( ms -- ) get-msecs + to tpm-end ;
: tpm-late? ( -- flag ) get-msecs tpm-end - 0> ;

: wait-sts ( mask value ms -- ok? )
  tpm-timer
  begin
    over sts@ and over = if 2drop true exit then
    tpm-late? 0=
  while
    1 ms
  repeat
  2drop false
;

\ The same, and there has to be room or data in the FIFO
: wait-burst ( mask ms -- ok? )
  tpm-timer
  begin
    dup sts@ over and = tpm-burst 0<> and if drop true exit then
    tpm-late? 0=
  while
    1 ms
  repeat
  drop false
;

: tpm-claim ( -- ok? )
  ACC-REQUEST access!
  d# 1000 tpm-timer
  begin
    tpm-ours? if true exit then
    tpm-late? 0=
  while
    1 ms
  repeat
  false
;

\ If the firmware has left a finished command there, the first request only
\ ends that, and takes another one to be ready for the next command
: tpm-get-ready ( -- ok? )
  d# 100 0 do
    sts@ STS-READY and if true unloop exit then
    STS-READY sts!
    STS-READY STS-READY d# 20 wait-sts if true unloop exit then
  loop
  false
;

: tpm-send ( -- ok? )
  tpm-get-ready 0= if false exit then
  0                                    \ not valid before the first byte
  begin c-len while                    ( mask )
    d# 2000 wait-burst 0= if false exit then
    tpm-burst max-chunk min c-len min  ( n )
    c-addr over REG-FIFO tpm-write 0= if drop false exit then
    c-len over - to c-len c-addr + to c-addr
    STS-VALID
  repeat
  drop
  STS-VALID STS-EXPECT or STS-VALID d# 2000 wait-sts 0= if false exit then
  STS-GO sts! true
;

: tpm-chunk ( n -- ok? )
  dup a-len + a-max > if drop false exit then
  a-addr a-len + over REG-FIFO tpm-read  ( n ok? )
  swap a-len + to a-len
;

: answer-size ( -- n )
  a-addr 2+ dup c@ swap 1+ dup c@ swap 1+ dup c@ swap 1+ c@
  swap rot 3 roll bljoin
;

\ Some commands take a long time, such as those that make a key
: tpm-receive ( -- ok? )
  STS-VALID STS-DATA or d# 90000 wait-burst 0= if false exit then
  tpm-burst first-chunk tpm-chunk 0= if false exit then
  begin a-len d# 10 < while
    STS-VALID STS-DATA or d# 2000 wait-burst 0= if false exit then
    tpm-burst d# 10 a-len - min tpm-chunk 0= if false exit then
  repeat
  answer-size d# 10 a-max between 0= if false exit then
  begin a-len answer-size < while
    STS-VALID STS-DATA or d# 2000 wait-burst 0= if false exit then
    tpm-burst answer-size a-len - min tpm-chunk 0= if false exit then
  repeat
  true
;

external
: command ( cmd clen answer max -- len | 0 )
  to a-max to a-addr to c-len to c-addr 0 to a-len
  tpm-ours? dup 0= if tpm-claim 0= if drop 0 exit then then  ( ours? )
  tpm-send if tpm-receive else false then
  if answer-size else 0 then
  STS-READY sts!                       \ done with the answer, or give up
  swap 0= if ACC-ACTIVE access! then
;
: open ( -- flag ) true ;
: close ( -- ) ;
headerless

\ The parent can only be called while the device is open
d# 128 constant /tpm-path
/tpm-path buffer: tpm-path
0 value tpm-plen

: tpm-command ( cmd clen answer max -- len | 0 )
  tpm-path tpm-plen " open-dev" (find-xt) execute
  ?dup 0= if 2drop 2drop 0 exit then
  >r " command" r@ $call-method
  r> " close-dev" (find-xt) execute
;

\ TPM2_HierarchyControl: turn the platform hierarchy off, which has no password
create lock-cmd
  h# 80 c, h# 02 c, 0 c, 0 c, 0 c, d# 32 c, 0 c, 0 c, h# 01 c, h# 21 c,
  h# 40 c, 0 c, 0 c, h# 0c c,          \ by the platform
  0 c, 0 c, 0 c, 9 c, h# 40 c, 0 c, 0 c, 9 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  h# 40 c, 0 c, 0 c, h# 0c c, 0 c,     \ the platform, off
d# 64 buffer: lock-answer
false value locked?

: tpm-lock ( -- )
  locked? if exit then
  lock-cmd d# 32 lock-answer d# 64 tpm-command 0<> to locked?
;

\ The ACPI table TPM2 knows where the log is
: log-word@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: log-long@ ( addr -- u32 ) dup log-word@ swap 2+ log-word@ wljoin ;

: log-map ( phys len -- virt )
  0 swap " (pci-map-io)" (find-xt) ?dup if execute else 2drop then
;

h# 4c constant /tpm2-table            \ with the place of the log

: tpm2-table ( -- table | 0 )
  " (acpi-rsdp)" (find-xt) ?dup 0= if 0 exit then
  execute ?dup 0= if 0 exit then
  h# 10 + log-long@ ?dup 0= if 0 exit then
  dup h# 24 log-map 4 + log-long@      ( phys len )
  tuck log-map swap                    ( rsdt len )
  h# 24 ?do
    dup i + log-long@ /tpm2-table log-map  ( rsdt table )
    dup " TPM2" comp 0= over 4 + log-long@ /tpm2-table >= and if
      nip unloop exit
    then
    drop
  4 +loop
  drop 0
;

: tpm-log ( -- addr len )
  tpm2-table ?dup 0= if 0 0 exit then
  dup d# 68 + log-long@ swap d# 64 + log-long@  ( phys len )
  over 0= over 0= or if 2drop 0 0 exit then
  tuck log-map swap
;

: log-long! ( n addr -- )
  4 0 do 2dup i + c! swap 8 rshift swap loop
  2drop
;

\ The sum of all bytes of a table is 0
: tpm-log! ( phys len -- )
  tpm2-table ?dup 0= if 2drop exit then
  tuck d# 64 + log-long!               ( phys table )
  2dup d# 68 + log-long!
  nip 0 over d# 72 + log-long!
  0 over 9 + c!
  0 over dup 4 + log-long@ bounds ?do i c@ + loop
  negate swap 9 + c!
;

: tpm-init ( -- )
  " (tpm-command)" (find-xt) if exit then
  " active-package" (find-xt) execute
  " get-package-path" (find-xt) execute
  /tpm-path min dup to tpm-plen tpm-path swap move
  " (tpm-log)" ['] tpm-log (is-user-word)
  " (tpm-log!)" ['] tpm-log! (is-user-word)
  " (tpm-lock)" ['] tpm-lock (is-user-word)
  " (tpm-command)" ['] tpm-command (is-user-word)
;
