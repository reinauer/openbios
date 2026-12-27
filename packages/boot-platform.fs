\ tag: options of coreboot in the setup screen
\
\ coreboot describes its options in a table of nested records: forms, and in
\ them options with a name, a text, the possible values and the default. The
\ values are in the flash, see drivers/flash/option-store.fs. coreboot reads them
\ when the machine starts.
\
\ This is a part of boot-setup.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ Tags of the records
1 constant CF-FORM
2 constant CF-VALUE
3 constant CF-ENUM
4 constant CF-NUMBER
5 constant CF-BOOL
6 constant CF-STRING
7 constant CF-OPTION-NAME
8 constant CF-NAME
9 constant CF-HELP
d# 10 constant CF-DEFAULT
d# 11 constant CF-COMMENT
d# 12 constant CF-DEPENDS

\ Flags of an option
1 constant CFF-READ-ONLY
2 constant CFF-INACTIVE
4 constant CFF-SUPPRESS
8 constant CFF-VOLATILE

0 value cf-root                        \ the table, or 0
0 value #pf                            \ options, headings and comments
0 value pf-rows                        \ for each: record, form, old, new value
0 value #pf-max
false value pf-writable?
false value pf-restart?                \ does a restart change something?
false value pf-failed?

: le-w@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: le-l@ ( addr -- u32 ) dup le-w@ swap 2+ le-w@ wljoin ;

: cf-tag ( rec -- n ) le-l@ ;
: cf-size ( rec -- n ) 4 + le-l@ ;
: cf-flags ( rec -- n ) d# 24 + le-l@ ;
: cf-initial ( rec -- n ) d# 28 + le-l@ ;
: cf-min ( rec -- n ) d# 32 + le-l@ ;
: cf-max ( rec -- n ) d# 36 + le-l@ ;
: cf-step ( rec -- n ) d# 40 + le-l@ 1 max ;
: cf-hex? ( rec -- flag ) d# 44 + le-l@ 1 and 0<> ;

\ Size of a record without the ones that are in it
: cf-head ( rec -- n )
  cf-tag case
    CF-FORM    of d# 28 exit endof
    CF-STRING  of d# 28 exit endof
    CF-COMMENT of d# 28 exit endof
    CF-VALUE   of d# 12 exit endof
    CF-ENUM    of d# 48 exit endof
    CF-NUMBER  of d# 48 exit endof
    CF-BOOL    of d# 48 exit endof
  endcase
  d# 12
;

\ The records in a record. Wrong sizes end the walk.
: cf-first ( rec -- end child )
  dup dup cf-size + swap dup cf-head +
;
: cf-valid? ( end child -- end child flag )
  2dup 8 + u< if false exit then
  dup cf-size 8 < if false exit then
  2dup dup cf-size + u>=
;
: cf-next ( child -- child' ) dup cf-size + ;

0 value cf-want
: cf-find ( rec tag -- child true | false )
  to cf-want cf-first
  begin cf-valid? while
    dup cf-tag cf-want = if nip true exit then
    cf-next
  repeat
  2drop false
;

\ Strings have their length, and a zero at the end
: cf-text ( rec tag -- str len )
  cf-find 0= if 0 0 exit then
  dup d# 12 + swap                     ( str rec )
  dup 8 + le-l@ swap cf-size d# 12 - 0 max min  ( str max )
  0 begin 2dup > while                 ( str max len )
    2 pick over + c@ 0= if nip exit then
    1+
  repeat
  nip
;

\ --- Rows ---

: pf@ ( row field -- n ) swap 4 * + cells pf-rows + @ ;
: pf! ( n row field -- ) swap 4 * + cells pf-rows + ! ;
: pf-rec ( row -- rec ) 0 pf@ ;
: pf-form ( row -- rec ) 1 pf@ ;
: pf-old ( row -- n ) 2 pf@ ;
: pf-value ( row -- n ) 3 pf@ ;
: pf-tag ( row -- tag ) pf-rec cf-tag ;
: pf-value! ( n row -- ) 3 pf! ;

: pf-numeric? ( row -- flag ) pf-tag CF-ENUM CF-BOOL between ;

: pf-stored ( rec -- n )
  dup cf-flags CFF-VOLATILE and 0= if
    dup CF-OPTION-NAME cf-text
    " (option@)" find-xt ?dup if
      execute if nip exit then
    else
      2drop
    then
  then
  cf-initial
;

: pf-add ( rec form -- )
  #pf #pf-max < if
    #pf 1 pf! dup #pf 0 pf!            ( rec )
    #pf pf-numeric? if pf-stored else drop 0 then
    dup #pf 2 pf! #pf 3 pf!
  else
    2drop
  then
  #pf 1+ to #pf
;

defer (pf-walk)
0 value #pf-forms                      \ on the first level
false value pf-heads?                  \ more than one, so show their names

: pf-option? ( tag -- flag )
  dup CF-ENUM CF-STRING between swap CF-COMMENT = or
;

\ Add what is in a form. With no room for rows, this only counts them.
: pf-walk ( form -- )
  dup cf-first begin cf-valid? while   ( form end child )
    dup cf-flags CFF-SUPPRESS and 0= if
      dup cf-tag CF-FORM = if
        dup 3 pick pf-add dup (pf-walk)
      else
        dup cf-tag pf-option? if dup 3 pick pf-add then
      then
    then
    cf-next
  repeat
  3drop
;
' pf-walk to (pf-walk)

: pf-table ( -- )                      \ the forms of the whole table
  0 to #pf 0 to #pf-forms
  cf-root dup cf-size + cf-root d# 16 +
  begin cf-valid? while                ( end form )
    dup cf-tag CF-FORM = over cf-flags CFF-SUPPRESS and 0= and if
      #pf-forms 1+ to #pf-forms
      pf-heads? if dup dup pf-add then
      dup pf-walk
    then
    cf-next
  repeat
  2drop
;

: pf-free ( -- )
  pf-rows if pf-rows #pf-max 4 * cells free-mem then
  0 to pf-rows 0 to #pf-max 0 to #pf
;

: pf-look ( -- )
  cf-root 0= if exit then
  false to pf-heads?
  pf-free pf-table
  #pf-forms 1 > to pf-heads? pf-table
  #pf 0= if exit then
  #pf dup 4 * cells alloc-mem to pf-rows
  pf-rows 0= if drop 0 to #pf exit then
  to #pf-max
  pf-table
  " (options?)" find-xt dup if execute then to pf-writable?
  false to pf-failed?
;

: platform-there? ( -- flag )
  " options" " /firmware/coreboot" find-dev-xt execute if
    get-package-property if 0 else decode-int nip nip then
  else
    2drop 0
  then
  to cf-root
  cf-root if pf-table #pf 0 to #pf else 0 then 0<>
;

\ --- Which options have an effect? ---

: pf-id? ( rec1 rec2 -- flag )         \ is the second one meant by the first?
  8 + swap d# 16 + 8 comp 0=
;

: pf-in-list? ( n list -- flag )
  dup 8 + le-l@ over cf-size d# 12 - 0 max min swap d# 12 + swap
  bounds ?do                           ( n )
    dup i le-l@ = if drop true unloop exit then
  4 +loop
  drop false
;

\ Without a list of values, the other option must not be zero
: pf-depends? ( rec -- flag )
  dup d# 16 + dup le-l@ swap 4 + le-l@ or 0= if drop true exit then
  #pf 0 ?do                            ( rec )
    dup i pf-rec pf-id? if
      i pf-numeric? if
        i pf-value swap CF-DEPENDS cf-find if pf-in-list? else 0<> then
      else
        drop true
      then
      unloop exit
    then
  loop
  drop true
;

\ With this one, only SMM can write to the flash. If we don't use SMM for it,
\ all settings are read-only from then on, and this one as well.
: pf-lock? ( row -- flag )
  dup pf-value if drop false exit then
  " (efi-append)" find-xt if drop false exit then
  pf-rec CF-OPTION-NAME cf-text " bios_lock" $=
;

: pf-on? ( row -- flag )
  pf-writable? 0= if drop false exit then
  dup pf-numeric? 0= if drop false exit then
  dup pf-rec cf-flags CFF-READ-ONLY CFF-INACTIVE or CFF-VOLATILE or and if
    drop false exit
  then
  dup pf-lock? if drop false exit then
  dup pf-form pf-depends? swap pf-rec pf-depends? and
;

\ --- Values ---

0 value pf-n
: pf-enum ( rec n -- value-rec true | false )
  to pf-n cf-first
  begin cf-valid? while
    dup cf-tag CF-VALUE = if
      dup 8 + le-l@ pf-n = if nip true exit then
    then
    cf-next
  repeat
  2drop false
;

\ The value after the current one, or the first one
: pf-next-enum ( rec n -- n' )
  over swap pf-enum if                 ( rec value )
    over dup cf-size + swap cf-next    ( rec end child )
    begin cf-valid? while
      dup cf-tag CF-VALUE = if nip nip 8 + le-l@ exit then
      cf-next
    repeat
    2drop
  then
  CF-VALUE cf-find if 8 + le-l@ else pf-n then
;

: pf-next-number ( rec n -- n' )
  over cf-max over u<= if drop cf-min exit then
  over cf-step +                       ( rec n' )
  over cf-max min swap cf-min max
;

: pf-next ( row -- )
  dup pf-tag case
    CF-BOOL   of dup pf-value 0= 1 and endof
    CF-ENUM   of dup pf-rec over pf-value pf-next-enum endof
    CF-NUMBER of dup pf-rec over pf-value pf-next-number endof
    2drop exit
  endcase
  swap pf-value!
;

\ --- Description of a row ---

: pf-number ( rec n -- str len )
  probe-reset
  swap cf-hex? if
    " 0x" probe-cat
    base @ >r hex <# u# u#s u#> r> base !
  else
    base @ >r decimal <# u#s u#> r> base !
  then
  probe-cat probe-buf probe-len
;

: pf-text ( row -- str len )
  dup pf-tag case
    CF-BOOL of pf-value if " On" else " Off" then exit endof
    CF-ENUM of
      dup pf-rec swap pf-value pf-enum if CF-NAME cf-text else " ?" then exit
    endof
    CF-NUMBER of dup pf-rec swap pf-value pf-number exit endof
    CF-STRING of pf-rec CF-DEFAULT cf-text exit endof
  endcase
  drop 0 0
;

: pf-kind ( row -- kind )
  dup pf-tag case
    CF-FORM of drop ROW-HEAD exit endof
    CF-COMMENT of drop ROW-HEAD exit endof
    CF-STRING of drop ROW-INFO exit endof
    CF-BOOL of drop ROW-SWITCH exit endof
  endcase
  \ What can never be changed is only information
  pf-rec cf-flags CFF-READ-ONLY and if ROW-INFO else ROW-CHOICE then
;

: pf-changed? ( -- flag )              \ is anything not stored yet?
  #pf 0 ?do
    i pf-old i pf-value <> if true unloop exit then
  loop
  false
;

\ After the options there are two actions
: #platform ( -- n ) #pf dup if 2+ then ;

: platform-row ( row -- )
  dup #pf < if
    >r r@ pf-value 0<> to row-true?
    r@ pf-rec CF-NAME cf-text r@ pf-text r@ pf-kind
    dup ROW-INFO = if true else r@ pf-on? then
    r> drop row!
    exit
  then
  #pf = if
    " Restore the defaults of these options"
    su-confirm? if " Press again to confirm" else 0 0 then
    ROW-ACTION pf-writable? row!
  else
    " Restart now" 0 0 ROW-ACTION pf-restart? pf-changed? or row!
  then
;

: platform-help ( row -- str len )
  pf-failed? if drop " The options could not be written to the flash." exit then
  dup #pf < if
    pf-writable? 0= if
      drop " This machine does not let us change its options." exit
    then
    dup pf-lock? if
      drop " OpenBIOS could not store its settings any more with this." exit
    then
    pf-rec CF-HELP cf-text exit
  then
  #pf = if
    " The ones that coreboot was built with."
  else
    " Changes take effect when the machine starts again."
  then
;

: pf-store ( -- )
  #pf 0 ?do
    i pf-old i pf-value <> if
      i pf-value i pf-rec CF-OPTION-NAME cf-text
      " (option!)" find-xt ?dup if execute else 3drop false then
      if
        i pf-value i 2 pf! true to pf-restart?
      else
        i pf-old i pf-value! true to pf-failed?
      then
    then
  loop
;

: pf-defaults ( -- )
  #pf 0 ?do
    i pf-numeric? if
      i pf-rec cf-flags CFF-READ-ONLY and 0= if
        i pf-rec cf-initial i pf-value!
      then
    then
  loop
;

: platform-change ( row -- )
  false to pf-failed?
  dup #pf < if pf-next false to su-confirm? exit then
  #pf = if
    su-confirm? 0= if true to su-confirm? exit then
    pf-defaults
  else
    pf-store
    pf-failed? 0= if " reset-all" find-xt ?dup if execute then then
  then
  false to su-confirm?
;

\ --- Numbers can be entered ---

false value pf-typing?

: pf-digit ( key rec -- digit true | false )
  cf-hex? if d# 16 else d# 10 then digit dup 0= if nip then
;

: pf-key? ( key row -- key false | true )
  dup #pf < 0= if drop false exit then
  dup pf-tag CF-NUMBER = over pf-on? and 0= if drop false exit then
  >r                                   ( key  R: row )
  dup KEY-BS = if
    drop r@ pf-value r@ pf-rec cf-hex? if d# 16 else d# 10 then u/mod nip
    r> pf-value! true to pf-typing? true exit
  then
  dup bl h# 7e between 0= if r> drop false exit then
  dup r@ pf-rec pf-digit 0= if r> drop false exit then
  nip                                  ( digit )
  pf-typing? if
    r@ pf-value r@ pf-rec cf-hex? if d# 16 else d# 10 then *
    dup r@ pf-value u< if drop r@ pf-value then +
  then
  dup r@ pf-rec cf-max u> if drop else r@ pf-value! then
  r> drop true to pf-typing? true
;

\ What was entered can be too small, or between two steps
: pf-typed ( row -- )
  pf-typing? 0= if drop exit then
  false to pf-typing?
  dup #pf < 0= if drop exit then
  dup pf-tag CF-NUMBER <> if drop exit then
  dup pf-rec >r dup pf-value r@ cf-min max
  r@ cf-min - r@ cf-step u/mod nip r@ cf-step * r> cf-min +
  swap pf-value!
;
