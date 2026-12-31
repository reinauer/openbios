\ tag: device tree administration
\ 
\ this code implements IEEE 1275-1994 
\ 
\ Copyright (C) 2003-2026 Stefan Reinauer
\ Copyright (C) 2003 Samuel Rydh
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 


\ 7.4.11.1 Device alias

: (.alias) ( name-str name-len data len -- )
  2over s" name" strcmp 0= if
    2drop 2drop exit
  then
  2swap dup >r type
  d# 20 r> - 1 max spaces
  dup if 1- then type cr
;

: (.aliases) ( -- )
  " /aliases" find-dev 0= if exit then
  >r 0 0
  begin r@ next-property while
    2dup 2dup r@ get-package-property 0= if
      (.alias)
    else
      2drop
    then
  repeat
  r> drop
;

: $devalias ( name-str name-len dev-str dev-len -- )
  " /aliases" find-dev 0= if
    2drop 2drop exit
  then
  >r
  encode-string 2swap r> (property)
;

: devalias    ( "{alias-name}< >{device-specifier}<cr>" -- )
  parse-word dup 0= if
    2drop cr (.aliases) exit
  then
  linefeed parse
  begin dup 0> if over c@ bl = else false then while
    1 /string
  repeat
  dup 0= if
    2drop
    " /aliases" find-dev if
      2 pick 2 pick rot get-package-property 0= if
        (.alias)
      else
        type ." : no such alias" cr
      then
    else
      2drop
    then
  else
    $devalias
  then
;

: ($devalias-rm)    ( name-str name-len -- )
  " /aliases" find-dev if
    (delete-property)
  else
    2drop
  then
;

h# 800 constant ($nv-max)
0 value ($nv-out)
0 value ($nv-olen)
0 value ($nv-np)
0 value ($nv-nl)

: ($nv-ws?)    ( c -- flag )
  dup bl = swap h# 9 = or
;

: ($nv-trim-left)    ( str len -- str' len' )
  begin dup 0> if over c@ ($nv-ws?) else false then while
    1 /string
  repeat
;

: ($nv-skip-devalias)    ( line len -- rest rlen true | false )
  ($nv-trim-left)
  dup d# 9 < if 2drop false exit then
  over s" devalias" comp if 2drop false exit then
  8 /string
  dup 0= if 2drop false exit then
  over c@ ($nv-ws?) 0= if 2drop false exit then
  ($nv-trim-left) true
;

: ($nv-match-devalias?)    ( line len name nlen -- match? )
  2swap ($nv-skip-devalias) 0= if 2drop false exit then
  dup 3 pick u< if 2drop 2drop false exit then
  2swap >r >r
  over r> r@ comp if
    r> drop 2drop false exit
  then
  r> /string
  dup 0= if 2drop true exit then
  drop c@ ($nv-ws?)
;

: ($nv-next-line)    ( str len -- rem rlen line llen )
  dup 0 ?do
    over i + c@ linefeed = if
      over i + 1+
      over i - 1-
      rot drop
      rot i
      unloop exit
    then
  loop
  2dup + 0 2swap
;

: ($nv-append)    ( src len -- )
  dup ($nv-olen) + ($nv-max) > if
    drop ($nv-max) ($nv-olen) - 0 max
  then
  dup 0> if
    2dup ($nv-out) ($nv-olen) + swap move
    dup ($nv-olen) + to ($nv-olen)
  then
  2drop
;

: ($nv-append-c)    ( c -- )
  ($nv-olen) ($nv-max) < if
    ($nv-out) ($nv-olen) + c!
    ($nv-olen) 1+ to ($nv-olen)
  else
    drop
  then
;

: ($nvramrc-rewrite)    ( name nlen dev dlen -- )
  ($nv-max) alloc-mem dup 0= if
    drop 2drop 2drop exit
  then
  to ($nv-out)
  0 to ($nv-olen)
  2swap to ($nv-nl) to ($nv-np)
  s" nvramrc" $find if execute else 2drop s" " then
  begin dup 0> while
    ($nv-next-line)
    2dup ($nv-np) ($nv-nl) ($nv-match-devalias?) 0= if
      dup 0> if 2dup + 1- c@ h# 0d = if 1- then then
      dup 0> if
        ($nv-append)
        linefeed ($nv-append-c)
      else
        2drop
      then
    else
      2drop
    then
  repeat
  2drop
  dup 0> dup >r if
    s" devalias " ($nv-append)
    ($nv-np) ($nv-nl) ($nv-append)
    bl ($nv-append-c)
    ($nv-append)
    linefeed ($nv-append-c)
  else
    2drop
  then
  s" $setenv" $find if
    >r ($nv-out) ($nv-olen) s" nvramrc" r> execute
  else
    2drop
  then
  r> if
    s" $setenv" $find if
      >r s" true" s" use-nvramrc?" r> execute
    else
      2drop
    then
  then
  ($nv-out) ($nv-max) free-mem
;

: $nvalias    ( name-str name-len dev-str dev-len -- )
  2over 2over $devalias
  ($nvramrc-rewrite)
;

: nvalias    ( "alias-name< >device-specifier<cr>" -- )
  parse-word dup 0= abort" Missing alias name."
  linefeed parse
  begin dup 0> if over c@ bl <= else false then while
    1 /string
  repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while
    1-
  repeat
  dup 0= abort" Missing device specifier."
  $nvalias
;

: $nvunalias    ( name-str name-len -- )
  2dup ($devalias-rm)
  0 0 ($nvramrc-rewrite)
;

: nvunalias    ( "alias-name< >" -- )
  parse-word dup if
    $nvunalias
  else
    2drop
  then
;

: unalias      ( "alias-name< >" -- )
  parse-word dup if
    ($devalias-rm)
  else
    2drop
  then
;


\ 7.4.11.2 Device tree browsing

: dev    ( "<spaces>device-specifier" -- )
  parse-word
  find-device
;

: cd
  dev
;
  
\ find-device    ( dev-str dev-len -- )
\ implemented in pathres.fs

: device-end    ( -- )
  0 active-package!
  ;

\ Open selected device node and make it the current instance
\   section H.8 errata: pre OpenFirmware, but Sun OBP compatible
: select-dev    ( -- )
  open-dev dup 0= abort" failed opening parent."
  dup to my-self
  ihandle>phandle active-package!
;

\ Close current node, deselect active package and current instance,
\ leaving no instance selected
\   section H.8 errata: pre OpenFirmware, but Sun OBP compatible
: unselect-dev ( -- )
  my-self close-dev
  device-end
  0 to my-self
;

: begin-package ( arg-str arg-len reg-str reg-len dev-str dev-len -- )
  select-dev
  new-device
  set-args
;

: end-package   ( -- )
  finish-device
  unselect-dev
;
 
: ?active-package ( -- phandle )
  active-package dup 0= abort" no active device"
;

\ -------------------------------------------------------
\  path handling
\ -------------------------------------------------------

\ used if parent lacks an encode-unit method
: def-encode-unit ( unitaddr ... )
    pocket tohexstr
;

: get-encode-unit-xt ( phandle.parent -- xt )
  >dn.parent @
  " encode-unit" rot find-method
  0= if ['] def-encode-unit then
;

: get-nodename ( phandle -- str len )
  " name" rot get-package-property if " <noname>" else 1- then  
;

\ Cells below a unit address, for an encode-unit that takes too many
: unit-pad ( -- 8*0 ) 0 0 0 0 0 0 0 0 ;

\ helper, return the node name in the format 'cpus@addr'
: pnodename ( phandle -- str len )
  dup get-nodename rot
  dup " reg" rot get-package-property if drop exit then rot

  \ set active-package and clear my-self (decode-phys needs this)
  my-self >r 0 to my-self
  active-package >r
  dup active-package!

  ( name len prop len phandle )
  get-encode-unit-xt

  ( name len prop len xt )
  depth >r >r
  2>r unit-pad 2r>
  decode-phys r> execute
  r> -rot >r >r depth! 3drop

  ( name len R: len str )
  r> r> " @"
  here 20 +              \ abuse dictionary for temporary storage
  tmpstrcat >r
  2swap r> tmpstrcat drop
  pocket tmpstrcpy drop
  
  r> active-package!
  r> to my-self
;

: inodename ( ihandle -- str len )
  my-self over to my-self >r
  ihandle>phandle get-nodename
  
  \ nonzero unit number?
  false >r
  depth >r my-unit r> 1+
  begin depth over > while
    swap 0<> if r> drop true >r then
  repeat
  drop

  \ if not... check for presence of "reg" property
  r> ?dup 0= if
    " reg" my-self ihandle>phandle get-package-property
    if false else 2drop true then
  then
  
  ( name len print-unit-flag )
  if
    my-self ihandle>phandle get-encode-unit-xt

    ( name len xt )
    depth >r >r
    unit-pad my-unit r> execute
    r> -rot >r >r depth! drop
    r> r>
    ( name len str len )
    here 20 + tmpstrcpy 
    " @" rot tmpstrcat drop
    2swap pocket tmpstrcat drop
  then

  \ add :arguments
  my-args dup if
    " :" pocket tmpstrcat drop
    2swap pocket tmpstrcat drop
  else
    2drop
  then
  
  r> to my-self
;

\ helper, also used by client interface (package-to-path)
: get-package-path ( phandle -- str len )
  ?dup 0= if 0 0 exit then

  dup >dn.parent @ 0= if drop " /" exit then
  \ dictionary abused for temporary storage
  >r 0 0 here 40 + 
  begin r> dup >dn.parent @ dup >r while
    ( path len tempbuf phandle R: phandle.parent )
    pnodename rot tmpstrcat
    " /" rot tmpstrcat
  repeat
  r> 3drop
  pocket tmpstrcpy drop
;

\ used by client interface (instance-to-path)
: get-instance-path ( ihandle -- str len )
  ?dup 0= if 0 0 exit then

  dup ihandle>phandle >dn.parent @ 0= if drop " /" exit then
    
  \ dictionary abused for temporary storage
  >r 0 0 here 40 + 
  begin r> dup >in.my-parent @ dup >r while
    ( path len tempbuf ihandle R: ihandle.parent )
    dup >in.interposed @ 0= if
      inodename rot tmpstrcat
      " /" rot tmpstrcat
    else
      drop
    then
  repeat
  r> 3drop
  pocket tmpstrcpy drop
;

\ used by client interface (instance-to-interposed-path)
: get-instance-interposed-path ( ihandle -- str len )
  ?dup 0= if 0 0 exit then

  dup ihandle>phandle >dn.parent @ 0= if drop " /" exit then
    
  \ dictionary abused for temporary storage
  >r 0 0 here 40 + 
  begin r> dup >in.my-parent @ dup >r while
    ( path len tempbuf ihandle R: ihandle.parent )
    dup >r inodename rot tmpstrcat
    r> >in.interposed @ if " /%" else " /" then
    rot tmpstrcat
  repeat
  r> 3drop
  pocket tmpstrcpy drop
;

: pwd    ( -- )
  ?active-package get-package-path type
;
  
: ls    ( -- )
  cr
  ?active-package >dn.child @
  begin dup while
    dup u. dup pnodename type cr
    >dn.peer @
  repeat
  drop
;

: show-children ( -- )
  ?active-package
  " show-children" 2 pick find-method if
    drop get-package-path " show-children" execute-device-method drop exit
  then
  drop
  ls
;
  

\ -------------------------------------------
\  property printing
\ -------------------------------------------

: .p-string? ( data len -- true | data len false )
  \ no trailing zero?
  2dup + 1- c@ if 0 exit then

  swap >r 0 
  \ count zeros and detect unprintable characters?
  over 1- begin 1- dup 0>= while
    dup r@ + c@
    ( len zerocnt n ch )

    ?dup 0= if
      swap 1+ swap
    else
      dup 1b <= swap 80 >= or
      if 2drop r> swap 0 exit then
    then
  repeat drop r> -rot
  ( data len zerocnt )
  
  \ simple string
  0= if
    ascii " emit 1- type ascii " emit true exit
  then

  \ make sure there are no double zeros (except possibly at the end)
  2dup over + swap
  ( data len end ptr )
  begin 2dup <> while
    dup c@ 0= if
      2dup 1+ <> if 2drop false exit then
    then
    dup cstrlen 1+ +
  repeat
  2drop
  
  ." {"
  0 -rot over + swap
  \ multistring ( cnt end ptr )
  begin 2dup <> while
    rot dup if ." , " then 1+ -rot
    dup cstrlen 2dup
    ascii " emit type ascii " emit
    1+ +
  repeat
  ." }"
  3drop true
;

: .p-int? ( data len -- 1 | data len 0 )
  dup 4 <> if false exit then
  decode-int -rot 2drop true swap
  dup 0>= if . exit then
  dup -ff < if u. exit then
  .
;

\ Print a number zero-padded
: 0.r ( u minlen -- )
  0 swap <# 1 ?do # loop #s #> type
;

: .p-bytes? ( data len -- 1 | data len 0 )
  ." -- " dup . ." : "
  swap >r dup 100 min 0
  begin 2dup > while
    dup r@ + c@
    ( len n ch )

    2 0.r space
    1+
  repeat
  drop > if ." ..." then
  r> drop 1
;

\ this function tries to heuristically determine the data format
: (.property) ( data len -- )
  dup 0= if 2drop ." <empty>" exit then

  .p-string? if exit then
  .p-int? if exit then
  .p-bytes? if exit then
  2drop ." <unimplemented type>"
;

\ Print the value of a property in "reg" format
: .p-reg ( #acells #scells data len -- )
  2dup + -rot ( #acells #scells data+len data len )
  >r >r -rot ( data+len #acells #scells  R: len data )
  4 * swap 4 * dup r> r> ( data+len #sbytes #abytes #abytes data len )
  bounds ( data+len #sbytes #abytes #abytes data+len data ) ?do
    dup 0= if 2 spaces then			\ start of "size" part
    2dup <> if						\ non-first byte in row
      dup 3 and 0= if space then	\ make numbers more readable
    then
    i c@ 2 0.r						\ print byte
    1- 3dup nip + 0= if				\ end of row
      3 pick i 1+ > if				\ non-last byte
        cr							\ start new line
        d# 26 spaces				\ indentation
      then
      drop dup						\ update counter
    then
  loop
  3drop drop
;

\ Return the number of cells per physical address
: .p-translations-#pacells ( -- #cells )
  " /" find-package if
    " #address-cells" rot get-package-property if
      1
    else
      decode-int nip nip 1 max
    then
  else
    1
  then
;

\ Return the number of cells per translation entry
: .p-translations-#cells ( -- #cells )
  [IFDEF] CONFIG_PPC
    my-#acells 3 *
    .p-translations-#pacells +
  [ELSE]
    my-#acells 3 *
  [THEN]
;

\ Set up column offsets
: .p-translations-cols ( -- col1 ... coln #cols )
  .p-translations-#cells 4 *
  [IFDEF] CONFIG_PPC
    4 -
    dup 4 -
    dup .p-translations-#pacells 4 * -
    3
  [ELSE]
    my-#acells 4 * -
    dup my-#scells 4 * -
    2
  [THEN]
;

\ Print the value of the MMU translations property
: .p-translations ( data len -- )
  >r >r .p-translations-cols r> r> ( col1 ... coln #cols data len )
  2dup + -rot ( col1 ... coln #cols data+len data len )
  >r >r .p-translations-#cells 4 * dup r> r>
  ( col1 ... coln #cols data+len #bytes #bytes len data )
  bounds ( col1 ... coln #cols data+len #bytes #bytes data+len data ) ?do
    3 pick 4 + 4 ?do				\ check all defined columns
      i pick over = if
        2 spaces					\ start new column
      then
    loop
    2dup <> if						\ non-first byte in row
      dup 3 and 0= if space then	\ make numbers more readable
    then
    i c@ 2 0.r						\ print byte
    1- dup 0= if					\ end of row
      2 pick i 1+ > if				\ non-last byte
        cr							\ start new line
        d# 26 spaces				\ indentation
      then
      drop dup						\ update counter
    then
  loop
  2drop drop 0 ?do drop loop
;

\ This function hardwires data formats to particular node properties
: (.property-by-name) ( name-str name-len data len -- )
  active-package get-nodename " options" strcmp 0= if
    2over 2dup " security-password" strcmp 0= -rot " wifi-key" strcmp 0= or if
      2drop 2drop ." ********" exit
    then
  then

  2over 2dup " reg" strcmp 0= -rot " assigned-addresses" strcmp 0= or if
    my-#acells my-#scells 2swap .p-reg
    2drop exit
  then

  active-package get-nodename " memory" strcmp 0= if
    2over " available" strcmp 0= if
      my-#acells my-#scells 2swap .p-reg
      2drop exit
    then
  then
  " /chosen" find-dev if
    " mmu" rot get-package-property 0= if
      decode-int nip nip ihandle>phandle active-package = if
        2over " available" strcmp 0= if
          my-#acells my-#scells 1 max 2swap .p-reg
          2drop exit
        then
        2over " translations" strcmp 0= if
          .p-translations
          2drop exit
        then
      then
    then
  then

  2swap 2drop ( data len )
  (.property)
;

: .properties    ( -- )
  ?active-package dup >r if
    0 0
    begin
      r@ next-property
    while
      cr 2dup dup -rot type
      begin ."  " 1+ dup d# 26 >= until drop
      2dup
      2dup active-package get-package-property drop
      ( name-str name-len data len )
      (.property-by-name)
    repeat
  then
  r> drop
  cr
;

: .attributes    ( -- )
  .properties
;


\ 7.4.11    Device tree

: print-dev ( phandle -- phandle )
  dup u. 
  dup get-package-path type
  dup " device_type" rot get-package-property if
    cr 
  else
    ."  (" decode-string type ." )" cr 2drop
  then
  ;

: show-sub-devs ( subtree-phandle -- )
  print-dev
  >dn.child @
    begin dup while
      dup recurse
      >dn.peer @
    repeat
    drop
  ;

: show-all-devs    ( -- )
  active-package
  cr " /" find-device
  ?active-package show-sub-devs
  active-package!
  ;


: show-devs    ( "{device-specifier}<cr>" -- )
  parse-word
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
  ?active-package show-sub-devs
  r> active-package!
  ;



\ 7.4.11.3 Device probing

\ Set to true if the last probe-self was successful
0 value probe-fcode?

variable PROBE-list

: PROBE-initializer ( xt -- )
  PROBE-list list-add ,
;

defer (probe-all)
:noname ( -- )
  PROBE-list begin list-get while @ execute repeat
; to (probe-all)

: probe-all    ( -- )
  (probe-all)
;

: (.scsi-child) ( phandle -- )
  >r
  r@ get-nodename ."   " type
  " reg" r@ get-package-property 0= if
    dup d# 4 >= if
      decode-int ."  Target " base @ >r decimal . r> base !
    then
    dup d# 4 >= if
      decode-int ." Unit " base @ >r decimal . r> base !
    then
    2drop
  then
  " device_type" r> get-package-property 0= if
    dup 0> if
      2dup + 1- c@ 0= if 1- then
      ." (" type ." )"
    else
      2drop
    then
  then
  cr
;

\ A disk may need longer to get ready than the firmware needs to start. Hosts
\ that can look for more targets have the method "scan-late".
: (scan-late-disks) ( -- )
  0 begin " scsi" iterate-device-type ?dup while
    " scan-late" 2 pick find-method if
      drop
      dup get-package-path " scan-late" execute-device-method drop
    then
  repeat
;

: probe-scsi    ( -- )
  (scan-late-disks)
  0 >r
  0 begin " scsi" iterate-device-type ?dup while
    r> 1+ >r
    dup get-package-path ." SCSI host: " type cr
    dup " show-children" rot find-method if
      drop
      dup get-package-path " show-children" execute-device-method drop
    else
      dup >dn.child @
      begin ?dup while
        dup (.scsi-child)
        >dn.peer @
      repeat
    then
  repeat
  r> 0= if ." No SCSI host adapters found." cr then
;

: probe-scsi-all    ( -- )
  probe-scsi
;

: (eject-dev) ( dev-str dev-len -- )
  2dup find-dev 0= if
    ." Unable to locate device " type cr exit
  then
  drop
  2dup open-dev ?dup 0= if
    ." Unable to open device " type cr exit
  then
  -rot 2drop
  dup ihandle>phandle " eject" rot find-method if
    drop
    dup " eject" rot ['] $call-method catch if
      2drop 2drop ." eject failed." cr
    then
  else
    ." Eject not supported on this device." cr
  then
  close-dev
;

: eject    ( "{device-specifier}<cr>" -- )
  linefeed parse
  begin dup 0> if over c@ bl <= else false then while 1 /string repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while 1- repeat
  dup 0= if
    2drop
    " floppy" find-dev if
      drop " floppy"
    else
      " cdrom"
    then
  then
  (eject-dev)
;

\ Aliases for devices of which there can be several. Drivers look these words
\ up, so that all kinds of disks and network cards share the numbers.

create (alias-buf) d# 32 allot

: (alias?) ( name-str name-len -- flag )
  " /aliases" find-dev 0= if 2drop false exit then
  get-package-property if false else 2drop true then
;

: (numbered) ( str len n -- str' len' )
  base @ >r decimal
  <# u#s u#>                           ( str len n-str n-len )
  r> base !
  2swap d# 20 min                      ( n-str n-len str len )
  dup >r (alias-buf) swap move
  tuck (alias-buf) r@ + swap move      ( n-len )
  (alias-buf) swap r> +
;

\ Add the name with the first number that is free: ide0, ide1, ...
: number-alias ( phandle str len -- )
  0 begin 3dup (numbered) (alias?) while 1+ repeat
  (numbered) rot get-package-path $devalias
;

\ The same, but the first device has the name without a number, too
: device-alias ( phandle str len -- )
  2dup (alias?) 0= if 2dup 4 pick get-package-path $devalias then
  number-alias
;

\ Aliases for a disk or CD drive. The string is the name for this kind of
\ disk, like "sata", or empty.
: disk-aliases ( phandle str len cdrom? -- )
  >r
  dup if 2 pick -rot number-alias else 2drop then
  r> if
    dup " cdrom" device-alias " cd" device-alias
  else
    dup " disk" device-alias " hd" device-alias
  then
;

\ A USB disk is only "disk" if there is no other one. With a password, it never
\ is, as "disk" may start without it, and everybody can plug in a USB disk.
: (default-disk) ( -- )
  s" security-mode" $find if execute else 2drop 0 then if exit then
  " disk" (alias?) if exit then
  " /aliases" find-dev 0= if exit then
  " usb-disk" rot get-package-property if exit then
  decode-string 2swap 2drop            ( path-str path-len )
  2dup " disk" 2swap $devalias
  " hd" 2swap $devalias
;
