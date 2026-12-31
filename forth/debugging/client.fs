\ tag: Client program debugging
\
\ this code implements IEEE 1275-1994 ch. 7.6
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ 7.6 Client Program Debugging command group

\ Saved program state context
variable __context
0 __context !

: saved-context __context @ @ ;


\ Architecture hooks (wired by arch/<arch>/cpu.fs or ppc.fs)
defer (arch-pc@)
:noname 0 ; to (arch-pc@)

defer (arch-pc!)
:noname drop ; to (arch-pc!)

defer (arch-ra@)
:noname 0 ; to (arch-ra@)

defer (arch-.registers)
:noname
  saved-context 0= if
    ." No saved context" cr
  then
  ; to (arch-.registers)

defer (arch-.fregisters)
:noname
  ." No floating-point registers available" cr
  ; to (arch-.fregisters)

defer (arch-ctrace)
:noname
  saved-context 0= if
    ." No saved context" cr
  then
  ; to (arch-ctrace)

defer (bp-patch) ( addr -- saved ok? )
:noname
  dup cpeek if
    h# cc 2 pick cpoke if
      nip true exit
    then
    drop
  then
  drop 0 false
  ; to (bp-patch)

defer (bp-unpatch) ( saved addr -- )
:noname
  tuck cpoke drop drop
  ; to (bp-unpatch)

defer (dis1) ( addr -- next-addr )
:noname
  base @ >r hex
  dup 8 u.r ." : "
  dup lpeek if
    8 u.r
  else
    ." ????????"
  then
  cr
  4 +
  r> base !
  ; to (dis1)

defer (dis-step-target) ( addr -- next-pc call? )
:noname
  4 + false
  ; to (dis-step-target)


\ 7.6.1    Registers display

: ctrace    ( -- )
  (arch-ctrace)
  ;

: .registers    ( -- )
  (arch-.registers)
  ;

: .fregisters    ( -- )
  (arch-.fregisters)
  ;

\ to    ( param [old-name< >] -- )


\ 7.6.2    Program download and execute

struct ( load-state )
  /n field >ls.entry
  /n field >ls.file-size
  /n field >ls.file-type
  /n field >ls.param
constant load-state.size
create load-state load-state.size allot

variable state-valid
0 state-valid !

\ A program has called the firmware and waits for "go"
false value client-waits?

\ A kernel has ended and does not come back. It has changed the page tables, the
\ DMA and the devices, so another program needs a reset.
false value client-ended?

: (client-ended?) ( -- flag )
  client-ended? dup if
    ." Type reset-all before you start another program" cr
  then
;

variable file-size

: !load-size file-size ! ;

: load-size file-size @ ;


\ File types identified by (load-state)
0  constant elf-boot
1  constant elf
2  constant bootinfo
3  constant xcoff
4  constant pe
5  constant aout
10 constant fcode
11 constant forth
12 constant bootcode
13 constant prep
14 constant bzimage


\ Registered FCode program loader package list (linked list: [phandle|next])
variable loader-list
0 loader-list !

\ Append active-package to loader-list in registration order
: register-loader ( -- )
  active-package
  here swap , 0 ,
  loader-list
  begin dup @ while @ cell+ repeat
  !
;

\ Probe registered FCode loaders against load-base and invoke init-program
: (init-program) ( -- )
  loader-list @
  begin dup while
    dup @                               \ ( node ph )
    s" probe-image" 2 pick find-method if
      " load-base" evaluate swap execute if
        s" init-program" rot find-method if
          execute
        then
        drop exit
      then
    then
    drop
    cell+ @
  repeat
  drop
;

\ Try registered FCode loaders on raw device ihandle ( addr dev-ih -- size )
: (load-dev) ( addr dev-ih -- size )
  loader-list @
  begin dup while
    dup @                               \ ( addr dev-ih node ph )
    s" load" rot find-method if
      >r 2 pick 2 pick r> execute       \ ( addr dev-ih node size )
      ?dup if
        >r drop 2drop r> exit
      then
    then
    cell+ @
  repeat
  drop 2drop 0
;

: init-program    ( -- )
  (init-program)
  ;

: (client-trim) ( str len -- str' len' )
  begin dup 0> if over c@ bl <= else false then while 1 /string repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while 1- repeat
;

: (boot-nv-default) ( diag-name len norm-name len -- val-str val-len )
  diagnostic-mode? if
    2swap $find if
      execute dup 0> if 2swap 2drop exit then
      2drop
    else
      2drop
    then
  else
    2swap 2drop
  then
  $find if execute else 2drop 0 0 then
;

: (find-bootdevice) ( param-str param-len -- bootpath-str bootpath-len)
  \ Parse the <param> string which is a space-separated list of one or
  \ more potential boot devices, and return the first one that can be
  \ successfully opened.
  (client-trim)

  \ Space-separated bootpath string
  bl left-split 	\ bootpathstr bootpathstr-len bootdevstr bootdevstr-len
  dup 0= if

    \ None specified. Search diag-device (when diag-switch? is true) or
    \ boot-device and use the first that returns a valid ihandle on open.

    2drop		\ drop the empty device string as we're going to use our own

    s" diag-device" s" boot-device" (boot-nv-default)
    begin dup 0> if over c@ bl <= else false then while 1 /string repeat
    bl left-split
    begin 
      dup 
    while
      2dup s" Trying " type type s" ..." type cr
      2dup open-dev ?dup if
        close-dev
	2swap drop 0	\ Fake end of string so we exit loop
      else
        2drop
        begin dup 0> if over c@ bl <= else false then while 1 /string repeat
        bl left-split
      then
    repeat
    2drop
  then

  \ bootargs
  2swap (client-trim) dup 0= if
    \ None specified, use diag-file (when diag-switch?) or boot-file
    2drop s" diag-file" s" boot-file" (boot-nv-default)
  then

  \ Set the bootargs property
  encode-string
  " /chosen" (find-dev) if
    " bootargs" rot (property)
  then
;

\ Locate the boot-device opened by this ihandle (currently taken as being
\ the first non-interposed package in the instance chain)

: ihandle>boot-device-handle ( ihandle -- 0 | device-ihandle -1 )
  >r 0
  begin r> dup >in.my-parent @ dup >r while
    ( result ihandle R: ihandle.parent )
    dup >in.interposed @ 0= if
      \ Find the first non-interposed package
      over 0= if
        swap drop
      else
        drop
      then
    else
      drop
    then
  repeat
  r> drop drop

  dup 0<> if
    -1
  then
;

\ The first sector of a disk with Sun's label, opened without a slice
: (sun-label) ( ihandle -- buf true | false )
  dup ihandle>boot-device-handle 0= if drop false exit then
  >in.arguments 2@ nip if drop false exit then
  h# 200 alloc-mem                     ( ihandle buf )
  0 0 " seek" 5 pick ['] $call-method catch if 3drop 2drop else drop then
  dup h# 200 " read" 5 pick ['] $call-method catch if 3drop 2drop 0 then
  h# 200 =                             ( ihandle buf read? )
  over h# 1fc + c@ h# da = and
  over h# 1fd + c@ h# be = and         ( ihandle buf flag )
  rot drop                             ( buf flag )
  dup 0= if swap h# 200 free-mem then
;

: sun-disk? ( ihandle -- flag )
  (sun-label) dup if swap h# 200 free-mem then
;

: (zero4?) ( addr -- flag )  0 4 0 do over i + c@ or loop nip 0= ;

\ Slice a can begin with the first sector of the disk. A boot block is then
\ found without a slice, too, but the kernel needs to know the slice.
: sun-slice-a? ( ihandle -- flag )
  (sun-label) 0= if false exit then    ( buf )
  dup h# 1bc + (zero4?)                ( buf first? )
  over h# 1c0 + (zero4?) 0= and        ( buf flag )
  swap h# 200 free-mem
;

: ($load) ( devstr len )
  0 state-valid !
  false to client-waits?
  dup 0= if
    2drop
    exit
  then
  open-dev ( ihandle )
  dup 0= if
    drop
    ." Can't open boot device" cr
    exit
  then
  dup >r
  0 load-state >ls.file-size !
  -1 load-state >ls.file-type !
  " load-base" evaluate swap ( load-base ihandle )
  dup ihandle>phandle " load" rot find-method ( xt 0|1 )
  if
    \ A device reports with throw that there is nothing to load. Whatever is
    \ in memory from an earlier program must not be started then.
    swap ['] call-package catch if
      3drop r> close-dev ." Load failed" cr exit
    then
    !load-size
  else cr ." Cannot find load for this package" 2drop then

  \ If the boot device path doesn't contain an explicit partition id, e.g. cd:,\\:tbxi
  \ then the interposed partition package may have auto-probed a suitable partition. If
  \ this is the case then it will have set the " selected-partition-args" property in
  \ the partition package to contain the new device arguments.
  \
  \ In order to ensure that bootpath contains the partition argument, we use the contents
  \ of this property if it exists to override the boot device arguments when generating
  \ the full bootpath using get-instance-path.

  my-self
  r@ to my-self
  " selected-partition-args" get-inherited-property 0= if
    decode-string 2swap 2drop true
  else
    r@ sun-slice-a? if " a" true else false then
  then
  if
    ( myself-save partargs-str partargs-len )
    r@ ihandle>boot-device-handle if
      ( myself-save partargs-str partargs-len block-ihandle )
      \ Override the arguments before get-instance-path
      dup >in.arguments 2@ >r >r dup >r    ( R: block-ihandle arg-len arg-str )
      >in.arguments 2!    ( myself-save )
      r@ " get-instance-path" $find if
        execute   ( myself-save bootpathstr bootpathlen )
      then
      \ Now write the original arguments back
      r> r> r> rot >in.arguments 2!   ( myself-save bootpathstr bootpathlen  R: )
      rot    ( bootpathstr bootpathlen myself-save )
    then
  else
    my-self " get-instance-path" $find if
      execute  ( myself-save bootpathstr pathlen )
      rot    ( bootpathstr bootpathlen myself-save )
    then
  then
  to my-self

  \ Set bootpath property in /chosen
  encode-string " /chosen" (find-dev) if
    " bootpath" rot (property)
  then

  r> close-dev
  init-program
  ;

\ The device itself comes first. If it has no program, but Sun's label, then
\ take slice a, like the firmware of a Sun does it.
: $load ( devstr len )
  (client-ended?) if 2drop exit then
  dup 2 + alloc-mem                    ( devstr len buf )
  2dup swap 2 + 2>r                    ( devstr len buf  R: buf size )
  swap 2dup 2>r move                   ( R: buf size buf len )
  2r@ ($load)
  state-valid @ 0= 2r@ nip 0<> and if
    2r@ open-dev ?dup if
      dup sun-disk? swap close-dev if
        " :a" 2r@ + swap move
        2r@ 2 + ($load)
      then
    then
  then
  2r> 2drop 2r> free-mem
;

: load    ( "{params}<cr>" -- )
  linefeed parse
  (find-bootdevice)
  $load
;

0 value dir-str
0 value dir-len
0 value dir-pos
0 value dir-dev
0 value dir-dev-len

: (dir-scan) ( char -- )
  begin
    dir-pos dir-len u< if dir-str dir-pos + c@ over <> else false then
  while
    dir-pos 1+ to dir-pos
  repeat
  drop
;

: (dir-dev,) ( char -- )
  dir-dev dir-dev-len + c!
  dir-dev-len 1+ to dir-dev-len
;

\ Split a device-specifier into the device and the path on its filesystem.
\ The "," behind the device arguments tells disk-label to look for a
\ filesystem; "hd:,\dir", "hd:\dir", "hd:" and "hd" are all accepted. A ","
\ in front of the ":" belongs to a unit address, as in "sd@3,0:a,\dir".
: (dir-split) ( str len -- )
  to dir-len to dir-str
  dir-len 2 + alloc-mem to dir-dev
  0 to dir-pos ascii : (dir-scan) ascii , (dir-scan)
  dir-pos dir-len u< if
    dir-pos dup 1+ to dir-pos          ( dev-len )
    dir-str dir-dev 2 pick move to dir-dev-len
  else
    0 to dir-pos ascii : (dir-scan)
    dir-pos dir-len u< 0=              ( no-args? )
    ascii \ (dir-scan)
    dir-str dir-dev dir-pos move dir-pos to dir-dev-len
    if ascii : (dir-dev,) then
  then
  ascii , (dir-dev,)
;

: dir ( "{paths}<cr>" -- )
  linefeed parse (client-trim)
  dup 0= if 2drop ." Usage: dir <device-specifier>" cr exit then
  (dir-split)
  dir-dev dir-dev-len open-dev         ( ihandle | 0 )
  dir-dev dir-len 2 + free-mem
  ?dup 0= if
    cr ." Unable to locate device " dir-str dir-len type cr
    exit
  then
  >r
  dir-str dir-len dir-pos /string
  " dir" r@ ['] $call-method catch if
    3drop 2drop
    cr ." Cannot find dir for this package" cr
  then
  r> close-dev
;

: go    ( -- )
  \ Leave the prompt of enter-prompt, that returns to the program
  client-waits? if true to terminate? exit then
  (client-ended?) if exit then

  state-valid @ 0= if
    s" No valid state has been set by load or init-program" type cr
    exit 
  then

  \ Only UEFI programs have signatures. They are checked when they are loaded.
  s" (efi-secure?)" $find if execute else 2drop false then
  load-state >ls.file-type @ pe <> and if
    ." Secure Boot: only signed UEFI programs can start" cr exit
  then

  \ IEEE 1275-1994 7.6.2: evaluate FCode and Forth payloads directly on the
  \ Open Firmware interpreter without switching into a client CPU context.
  load-state >ls.file-type @ fcode = if
    ." Evaluating FCode..." cr
    \ A boot block can load a program and call init-program for it. It expects
    \ that we start that program when it returns.
    0 state-valid !
    " load-base" evaluate 1 byte-load
    state-valid @ if recurse else true state-valid ! then
    exit
  then
  load-state >ls.file-type @ forth = if
    ." Evaluating Forth..." cr
    " load-base" evaluate load-state >ls.file-size @ evaluate
    exit
  then

  \ The TPM shall not take the program for the firmware
  s" (tpm-lock)" $find if execute else 2drop then
  \ UEFI programs can change the flash until they leave the boot services
  load-state >ls.file-type @ pe <> if
    s" (flash-lock)" $find if execute else 2drop then
  then

  \ Call any architecture-specific code
  s" (arch-go)" $find if
    execute
  else
    2drop
  then  

  \ go
  s" (go)" $find if
    execute
  then  
  ;

: ?go    ( -- )
  state-valid @ 0<> if
    go
  else
    ." There is no program to start" cr
  then
  ;


\ 7.6.3    Abort and resume

\ already defined !?
\ : go    ( -- )
\   ;


\ 7.6.6    Symbolic debugging

0 value (v2s-best-xt)
0 value (v2s-best-lfa)

: (v2s-scan-wordlist) ( target wid -- )
  begin @ ?dup while
    dup hdr-xt + @ ( target lfa xt )
    dup 3 pick u<= if
      dup (v2s-best-xt) u> if
        over lfa2name nip 0> if
          dup to (v2s-best-xt)
          over to (v2s-best-lfa)
        then
      then
    then
    drop
  repeat
  drop
  ;

\ Look for a word of our own
: (addr>name) ( n1 -- n1 false | n2 addr len true )
  dup here u< if
    0 to (v2s-best-xt)
    0 to (v2s-best-lfa)
    dup last (v2s-scan-wordlist)
    last @ forth-last @ <> if
      dup forth-last (v2s-scan-wordlist)
    then
    (v2s-best-lfa) 0<> if
      dup (v2s-best-xt) - h# 4000 u< if
        (v2s-best-xt) -
        (v2s-best-lfa) lfa2name
        true exit
      then
    then
  then
  false
  ;

: sym    ( "name< >" -- n )
  parse-word dup 0= if 2drop 0 exit then
  sym>value 0= if
    type ."  not found" cr -1 throw
  then
  ;

: .adr    ( addr -- )
  base @ >r hex
  value>sym dup 0= if drop (addr>name) then if
    rot >r type r> ?dup if
      ." +" (u.) type
    then
  else
    (u.) type
  then
  r> base !
  ;


\ 7.6.4    Disassembler

variable (dis-addr)
0 (dis-addr) !

: dis    ( addr -- )
  cr (dis1) (dis-addr) !
  ;

: +dis    ( -- )
  cr (dis-addr) @ (dis1) (dis-addr) !
  ;

: .instruction    ( -- )
  (arch-pc@) (dis1) drop
  ;


\ 7.6.5    Breakpoints

8 constant #breakpoints
\ Each entry: 3 cells [ addr, saved, active? ]
create bp-table #breakpoints 3 * cells allot
bp-table #breakpoints 3 * cells erase
variable (bp-last)
-1 (bp-last) !

: (bp-slot) ( idx -- ptr )
  3 * cells bp-table +
  ;

: (bp-find) ( addr -- idx | -1 )
  #breakpoints 0 ?do
    i (bp-slot)
    dup 2 cells + @ if
      @ over = if
        drop i unloop exit
      then
    else
      drop
    then
  loop
  drop -1
  ;

: (bp-remove-slot) ( idx -- )
  (bp-slot)
  dup 2 cells + @ if
    dup cell+ @ over @ (bp-unpatch)
    0 over !
    0 over cell+ !
    0 over 2 cells + !
  then
  drop
  ;

: .bp    ( -- )
  base @ >r hex
  0
  #breakpoints 0 ?do
    i (bp-slot) dup 2 cells + @ if
      swap 1+ swap
      i . ." : "
      dup @ .adr
      ."  (saved " cell+ @ u. ." )" cr
    else
      drop
    then
  loop
  0= if
    ." No breakpoints set" cr
  then
  r> base !
  ;

: +bp    ( addr -- )
  ?dup 0= if exit then
  dup (bp-find) -1 <> if drop exit then
  #breakpoints 0 ?do
    i (bp-slot) 2 cells + @ 0= if
      dup (bp-patch) if
        i (bp-slot)
        tuck cell+ !
        tuck !
        -1 swap 2 cells + !
        i (bp-last) !
      else
        drop ." Unable to set breakpoint at " u. cr
      then
      unloop exit
    then
  loop
  drop ." Breakpoint table full" cr
  ;

: -bp    ( addr -- )
  (bp-find) dup -1 = if drop exit then
  (bp-remove-slot)
  ;

: --bp    ( -- )
  (bp-last) @ dup 0 #breakpoints within if
    dup (bp-slot) 2 cells + @ if
      (bp-remove-slot)
      -1 (bp-last) !
      exit
    then
  then
  drop
  #breakpoints 0 ?do
    #breakpoints 1- i -
    dup (bp-slot) 2 cells + @ if
      (bp-remove-slot)
      unloop exit
    then
    drop
  loop
  ;

: bpoff    ( -- )
  #breakpoints 0 ?do
    i (bp-remove-slot)
  loop
  -1 (bp-last) !
  ;

: .breakpoint    ( -- )
  (arch-pc@) dup (bp-find) -1 <> if
    ." Breakpoint at " .adr cr
  else
    ." PC: " .adr cr
  then
  .instruction
  ;

: .step    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  .instruction .registers
  ;

: till    ( addr -- )
  state-valid @ 0= if
    drop ." No valid client program state" cr exit
  then
  dup (bp-find) -1 = >r
  dup +bp
  go
  r> if -bp else drop then
  ;

: return    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  (arch-ra@) ?dup if till then
  ;

: (arch-leaf-ra@)    ( -- addr )
  s" %lr" $find if execute exit else 2drop then
  (arch-ra@)
  ;

: returnl    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  (arch-leaf-ra@) ?dup if till then
  ;

: skip    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  (arch-pc@) (dis1) (arch-pc!)
  .instruction
  ;

: (ppc-loop-exit)    ( pc btarget-xt -- exit-addr | 0 )
  >r d# 64 0 do
    dup lpeek 0= if drop 0 unloop r> drop exit then
    dup d# 26 rshift h# 3f and
    dup d# 16 = if
      drop
      dup 1 and 0= over h# 8000 and 0<> and if
        drop 4 + unloop r> drop exit
      then
    else
      d# 18 = if
        dup 1 and 0= if
          2dup r@ execute 2 pick u< if
            drop 4 + unloop r> drop exit
          then
        then
      then
    then
    drop 4 +
  loop
  drop 0 r> drop
  ;

: (sparc-back-branch?)    ( insn -- flag )
  dup d# 30 rshift 3 and 0<> if drop false exit then
  dup d# 22 rshift 7 and
  case
    1 of h# 40000 and 0<> endof
    2 of h# 200000 and 0<> endof
    3 of h# 200000 and 0<> endof
    5 of h# 40000 and 0<> endof
    6 of h# 200000 and 0<> endof
    drop false swap
  endcase
  ;

: (sparc-loop-exit)    ( pc -- exit-addr | 0 )
  d# 64 0 do
    dup lpeek 0= if drop 0 unloop exit then
    (sparc-back-branch?) if
      8 + unloop exit
    then
    4 +
  loop
  drop 0
  ;

: (x86-back-at?)    ( addr -- exit-addr | 0 )
  dup cpeek 0= if drop 0 exit then
  dup h# 70 h# 7f between
  over h# e0 h# e3 between or
  over h# eb = or if
    drop dup 1+ cpeek if
      h# 80 and if 2 + exit then
    then
    drop 0 exit
  then
  dup h# e9 = if
    drop dup 1+ lpeek if
      h# 80000000 and if 5 + exit then
    then
    drop 0 exit
  then
  h# 0f = if
    dup 1+ cpeek if
      h# 80 h# 8f between if
        dup 2 + lpeek if
          h# 80000000 and if 6 + exit then
        then
      then
    then
  then
  drop 0
  ;

: (x86-loop-exit)    ( pc -- exit-addr | 0 )
  dup (x86-back-at?) ?dup if nip exit then
  drop 0
  ;

: (find-loop-exit)    ( pc -- exit-addr | 0 )
  s" (ppc-b-target)" $find if (ppc-loop-exit) exit else 2drop then
  s" (dis-sparc)" $find if drop (sparc-loop-exit) exit else 2drop then
  s" (dis-x86)" $find if drop (x86-loop-exit) exit else 2drop then
  drop 0
  ;

: finish-loop    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  (arch-pc@) (find-loop-exit) ?dup if
    till
  else
    ." No enclosing loop branch found" cr
  then
  ;

: gos    ( n -- )
  state-valid @ 0= if
    drop ." No valid client program state" cr exit
  then
  0 max 0 ?do go loop
  ;

: step    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  (arch-pc@) (dis-step-target) drop till
  ;

: steps    ( n -- )
  state-valid @ 0= if
    drop ." No valid client program state" cr exit
  then
  0 max 0 ?do step loop
  ;

: hop    ( -- )
  state-valid @ 0= if
    ." No valid client program state" cr exit
  then
  (arch-pc@) (dis-step-target) nip till
  ;

: hops    ( n -- )
  state-valid @ 0= if
    drop ." No valid client program state" cr exit
  then
  0 max 0 ?do hop loop
  ;
