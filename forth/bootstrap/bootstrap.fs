\ tag: bootstrap of IEEE 1275 / OpenBIOS words on top of VTForth
\
\ Copyright (C) 2003-2026 Stefan Reinauer, Patrick Mauritz
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ VTForth starts in decimal; define basic constants before switching to hex.
0 constant 0
1 constant 1
2 constant 2
3 constant 3
-1 constant -1

1 constant /c
2 constant /w
4 constant /l
8 constant /x
1 cells constant /n
/n constant cell

\ 64-bit / 32-bit cell size predicate
/n 8 = constant 64bit?

\ Numeric base control (IEEE 1275 §7.3.5.1)
: octal 8 base ! ;
hex

\ Vocabulary compatibility aliases on VTForth's search order
: forth-last ( -- wid ) forth-wordlist ;
: last ( -- wid ) current @ ;
: latest ( -- a-addr ) last-hdr ;
: here! ( addr -- ) dp ! ;

0 value my-self

\ An error can come from a method of another instance. That is not the current
\ one any more afterwards, and may even be closed.
: catch ( ... xt -- ... error )
  my-self >r
  catch
  dup if r@ to my-self then
  r> drop ;
0 value active-package
true value vocabularies?

defer locals-end
' noop is locals-end
0 value locals-dict
variable locals-dict-buf

\ Header / flags helpers on VTForth's 11-cell HDR layout
200 constant flg-instance
400 constant flg-compile-only

: lfa2name ( hdr -- name len )
  dup hdr-nameptr + @ swap hdr-nlen + @ ;

: flags? ( xt -- flags )
  xt>hdr ?dup if hdr-flags + @ else 0 then ;

: immediate? ( xt -- flag )
  flags? flg-immed and 0<> ;

: compile-only ( -- )
  last-hdr @ hdr-flags + dup @ flg-compile-only or swap ! ;

: compile-only? ( xt -- flag )
  flags? flg-compile-only and 0<> ;

: reveal ( -- )
  last-hdr @ hdr-flags + dup @ flg-smudge invert and swap ! ;

: recursive reveal ; immediate

: body> ( body-addr -- xt )
  >r
  forth-wordlist @
  begin ?dup while
    dup hdr-body + @ r@ = if r> drop hdr-xt + @ exit then
    hdr-link + @
  repeat
  voc-link @
  begin ?dup while
    dup @
    begin ?dup while
      dup hdr-body + @ r@ = if r> drop nip hdr-xt + @ exit then
      hdr-link + @
    repeat
    cell+ @
  repeat
  r> drop 0 ;

\ Data space helpers (IEEE 1275 §7.3.9.2.1)
: null-align ( -- )
  here dup align here swap - 0 fill ;

\ The W, of the VTForth kernel always puts the low byte first. IEEE 1275
\ wants the byte order of w! here.
: w, ( w -- )
  here 1 and allot
  here 2 allot w! ;

: l, ( quad -- )
  here 3 and ?dup if 4 swap - allot then
  here 4 allot l! ;

\ Stack & arithmetic helpers (IEEE 1275 §7.3.1 - §7.3.7)
: clear ( ... -- )
  begin depth 0> while drop repeat ;

: depth! ( n -- )
  begin depth 1- over > while nip repeat
  begin depth 1- over < while 0 swap repeat
  drop ;

: 3dup ( x1 x2 x3 -- x1 x2 x3 x1 x2 x3 )
  2 pick 2 pick 2 pick ;

: 2rot ( d1 d2 d3 -- d2 d3 d1 )
  2>r 2swap 2r> 2swap ;

: u* ( u1 u2 -- uprod ) * ;
: 2+ ( n -- n+2 ) 2 + ;
: 2- ( n -- n-2 ) 2 - ;
: 4+ ( n -- n+4 ) 4 + ;
: even ( n -- n' ) dup 1 and + ;
: bounds ( addr len -- addr+len addr ) over + swap ;
: between ( n min max -- flag ) 1+ within ;
: u<= ( u1 u2 -- flag ) u> 0= ;
: u>= ( u1 u2 -- flag ) u< 0= ;
: << ( x1 u -- x2 ) lshift ;
: >> ( x1 u -- x2 ) rshift ;
: >>a ( n1 u -- n2 ) 0 ?do 2/ loop ;
: u2/ ( u1 -- u2 ) 1 rshift ;
: not ( x -- ~x ) invert ;

: dnegate ( d -- -d )
  invert swap negate dup 0= if swap 1+ swap then swap ;

: d- ( d1 d2 -- d3 )
  dnegate d+ ;

: dabs ( d -- |d| )
  dup 0< if dnegate then ;

: off ( addr -- ) false swap ! ;
: on  ( addr -- ) true  swap ! ;

\ Size multipliers & address arithmetic
: /c* ( n -- n ) ;
: /w* ( n -- 2*n ) 1 lshift ;
: /l* ( n -- 4*n ) 2 lshift ;
: /n* ( n -- n*cell ) cells ;
: ca+ ( addr n -- addr+n ) + ;
: wa+ ( addr n -- addr+2n ) /w* + ;
: la+ ( addr n -- addr+4n ) /l* + ;
: na+ ( addr n -- addr+n*cell ) cells + ;
: ca1+ ( addr -- addr+1 ) 1+ ;
: wa1+ ( addr -- addr+2 ) 2 + ;
: la1+ ( addr -- addr+4 ) 4 + ;
: na1+ ( addr -- addr+cell ) cell+ ;

\ Byte/word/long split, join & flip (IEEE 1275 §5.3.7.1)
: wbsplit ( w -- b.lo b.hi )
  dup ff and swap 8 rshift ff and ;

: lwsplit ( l -- w.lo w.hi )
  dup ffff and swap 10 rshift ffff and ;

: lbsplit ( l -- b.lo b.2 b.3 b.hi )
  lwsplit swap wbsplit rot wbsplit ;

: bwjoin ( b.lo b.hi -- w )
  ff and 8 lshift swap ff and or ;

: wljoin ( w.lo w.hi -- l )
  ffff and 10 lshift swap ffff and or ;

: bljoin ( b.lo b.2 b.3 b.hi -- l )
  bwjoin -rot bwjoin swap wljoin ;

: wbflip ( w1 -- w2 ) wbsplit swap bwjoin ;
: lwflip ( l1 -- l2 ) lwsplit swap wljoin ;
: lbflip ( l1 -- l2 ) lwsplit wbflip swap wbflip wljoin ;

: wbflips ( addr len -- )
  bounds ?do i w@ wbflip i w! /w +loop ;

: lwflips ( addr len -- )
  bounds ?do i l@ lwflip i l! /l +loop ;

: lbflips ( addr len -- )
  bounds ?do i l@ lbflip i l! /l +loop ;

\ Character & string helpers
07 constant bell
08 constant bs
0d constant carret
0a constant linefeed

: lcc ( c1 -- c2 ) dup 41 5a between if 20 + then ;
: upc ( c1 -- c2 ) dup 61 7a between if 20 - then ;

: comp ( addr1 addr2 len -- -1|0|1 )
  tuck compare ;

: comp-nocase ( addr1 addr2 len -- -1|0|1 )
  0 ?do
    over i + c@ lcc over i + c@ lcc -
    ?dup if 0< if -1 else 1 then >r 2drop r> unloop exit then
  loop
  2drop 0 ;

: $= ( addr1 len1 addr2 len2 -- flag )
  compare 0= ;

: -trailing ( str len1 -- str len2 )
  begin
    dup 0> if 2dup 1- + c@ bl = else false then
  while
    1-
  repeat ;

: pack ( str len addr -- pstr )
  2dup c!
  1+ swap 0 ?do
    over i + c@ over i + c!
  loop nip 1- ;

\ Temporary string pockets (ring of 16 * 256-byte buffers)
100 constant pocketsize
10  constant numpockets
variable pockets
variable whichpocket

\ Static early pockets buffer before init-pockets runs
create (early-pockets) pocketsize numpockets * allot
(early-pockets) pockets !
0 whichpocket !

: pocket ( -- addr )
  whichpocket @ 1+ numpockets mod dup whichpocket !
  pocketsize * pockets @ + ;

\ Input buffer aliases unified with VTForth's SOURCE (SRC-ADDR / SRC-LEN)
variable #ib
variable span
0 value source-id

: ib ( -- addr ) src-addr @ ;
: set-ib ( addr -- ) src-addr ! ;

: findchar ( str len char -- offs true | false )
  >r 0 begin
    2dup >
  while
    2 pick over + c@ r@ = if
      r> drop nip nip true exit
    then
    1+
  repeat
  r> drop 3drop false ;

: skipws ( -- )
  source >in @ /string
  begin
    dup 0> if over c@ bl <= else false then
  while
    1 /string 1 >in +!
  repeat
  2drop ;

: parse-word ( -- str len )
  parse-name ;

\ String literals (IEEE 1275 §7.3.4.7)
: ", ( str len -- )
  bounds ?do i c@ c, loop ;

: handle-text ( src len -- dst len )
  state @ if
    op-slit kc-emit-str-op
  else
    pocket swap dup >r over >r cmove r> r>
  then ;

: .( \ text<)> --
  29 parse handle-text
  state @ if ['] type compile, else type then ; immediate

\ Console output formatting (IEEE 1275 §7.3.4.5)
variable #line
variable #out

: debug-emit ( c -- ) ob-emit ;
: debug-type ( addr len -- ) ob-type ;
: debug-cr ( -- ) linefeed ob-emit ;
: (cr ( -- ) carret emit ;

\ Keep track of the position
: (emit-count) ( c -- )
  dup 0a = if drop 1 #line +! 0 #out ! exit then
  0d = if 0 #out ! else 1 #out +! then ;

\ Low-level console hooks used by builtin.fs / iocontrol.fs
: (emit) ( c -- ) dup (emit-count) ob-emit ;
: (key)  ( -- c ) ob-key ;
: (key?) ( -- flag ) ob-key? ;

\ Output number formatting
false value capital-hex?

: todigit ( n -- char )
  dup a < if
    30 +
  else
    a - capital-hex? if 41 else 61 then +
  then ;

: u#  ( u1 -- u2 ) base @ u/mod swap todigit hold ;
: u#s ( u -- 0 ) begin u# dup 0= until ;
: u#> ( u -- addr len ) drop hld @ num-buf 80 + over - ;

: (u.) ( u -- str len ) <# u#s u#> ;
: (.)  ( n -- str len ) dup abs <# u#s swap sign u#> ;
: s.   ( n -- ) . ;
: u.r  ( u width -- ) swap (u.) rot 2dup < if over - spaces else drop then type ;
: .d   ( n -- ) base @ swap decimal . base ! ;
: .h   ( n -- ) base @ swap hex . base ! ;

: ? ( a-addr -- ) @ . ;

: .s ( -- )
  3c emit depth dup (.) type 3e emit space
  0 ?do depth i - 1- pick . loop cr ;

\ Numeric input (IEEE 1275 §7.3.5.2)
: digit ( char base -- n true | char false )
  swap dup upc dup
  41 5a between if
    7 -
  else
    dup 39 > if -rot 2drop false exit then
  then
  30 - rot over swap 0 swap within if
    nip true
  else
    drop false
  then ;

: numdelim? ( c -- flag )
  dup 2e = swap 2c = or ;

: $dnumber? ( str len -- 0 | n 1 | d 2 )
  0 0 2swap dup 0= if
    2drop 2drop 0 exit
  then
  over c@ 2d = dup >r negate /string
  begin
    >number dup 1 >
  while
    over c@ numdelim? 0= if
      2drop 2drop r> drop 0 exit
    then
    1 /string
  repeat
  if
    c@ 2e = if
      true
    else
      2drop r> drop 0 exit
    then
  else
    drop false
  then
  over or if
    r> if dnegate then 2
  else
    drop r> if negate then 1
  then ;

: $number ( str len -- n false | true )
  $dnumber? case
    0 of true endof
    1 of false endof
    2 of drop false endof
  endcase ;

: handle-lit ( x1 [x2] cnt -- )
  state @ if
    case
      1 of postpone literal endof
      2 of swap postpone literal postpone literal endof
    endcase
  else
    drop
  then ;

: d# ( text< > -- n )
  parse-word base @ >r decimal
  $number if s" illegal number" type cr 0 then
  r> base ! 1 handle-lit ; immediate

: h# ( text< > -- n )
  parse-word base @ >r hex
  $number if s" illegal number" type cr 0 then
  r> base ! 1 handle-lit ; immediate

: o# ( text< > -- n )
  parse-word base @ >r octal
  $number if s" illegal number" type cr 0 then
  r> base ! 1 handle-lit ; immediate

: b# ( text< > -- n )
  parse-word base @ >r 2 base !
  $number if s" illegal number" type cr 0 then
  r> base ! 1 handle-lit ; immediate

: ascii ( text< > -- char )
  parse-word drop c@ 1 handle-lit ; immediate

: control ( text< > -- char )
  parse-word drop c@ 1f and 1 handle-lit ; immediate

\ IEEE 1275 double-quote string literal with optional "( hh hh )" hex escapes
: " ( text<"> -- str len )
  pocket dup
  begin
    source nip >in @ > if
      22 parse >r
      over r@ move
      r> +
      source nip >in @ > if
        source drop >in @ + c@
        dup 28 = if
          drop 1 >in +! true
        else
          drop false
        then
      else
        false
      then
    else
      false
    then
  while
    29 parse
    bounds ?do
      i c@ 10 digit if
        i 1+ c@ 10 digit if
          swap 4 lshift or
        else
          drop
        then
        over c! 1+
        2
      else
        drop 1
      then
    +loop
  repeat
  over -
  handle-text ; immediate

\ Hex dump (IEEE 1275 §7.3.3.1)
: dump ( addr len -- )
  over + swap
  cr
  ?do
    i u. space
    10 0 do
      j i + c@
      dup 10 / todigit emit
      10 mod todigit emit
      space
      i 7 = if space then
    loop
    3 spaces
    10 0 do
      j i + c@
      dup 20 < if drop 2e then
      emit
    loop
    cr
  10 +loop ;

\ Dictionary lookup & compilation helpers
: $find ( str len -- xt true | str len false )
  2dup find-hdr ?dup if
    nip nip hdr-xt + @ true
  else
    false
  then ;

: ['] ( <name> -- xt )
  ' state @ if postpone literal then ; immediate

: [char] ( <name> -- c )
  char state @ if postpone literal then ; immediate

: compile ( -- )
  parse-word $find 0= if
    s" compile: undefined word " type type cr abort
  then
  postpone literal ['] compile, compile, ; immediate

: [compile] ( -- )
  parse-word $find 0= if
    s" [compile]: undefined word " type type cr abort
  then
  compile, ; immediate

: ?leave ( exit? -- )
  postpone if postpone leave postpone then ; immediate

\ Instance-specific defining words (IEEE 1275 §5.3.3.1)
variable #instance
variable #overload

: instance ( -- ) true #instance ! ;
: overload ( -- ) true #overload ! ;

: instance? ( -- flag )
  #instance @ dup if false #instance ! then ;

: overload? ( -- flag )
  #overload @ dup if false #overload ! then ;

: instance, ( size -- )
  active-package @ dup , over + active-package ! , ;

: (mark-instance) ( -- )
  last-hdr @ hdr-flags + dup @ flg-instance or swap ! ;

: instance-xt? ( xt -- flag )
  xt>hdr ?dup if hdr-flags + @ flg-instance and 0<> else false then ;

: (ival-addr) ( body -- addr )
  my-self dup if @ then ?dup if swap @ + else 2 cells + then ;

: (ival@)   ( body -- x ) (ival-addr) @ ;
: (idefer@) ( body -- )   (ival-addr) @ execute ;

: (undefined-defer) ( -- )
  s" undefined defer word" type cr ;

: (undefined-idefer) ( -- )
  s" undefined idefer word" type cr ;

\ String-named defining words on top of VTForth's AOT-resident emitter wrappers
: $create ( str len -- )
  ob-mk-create drop ;

: $constant ( x str len -- )
  ob-mk-const drop ;

: $value ( x str len -- )
  instance? if
    $create (mark-instance)
    /n instance, ,
    ['] (ival@) (does>)
  else
    ob-mk-value drop
  then ;

: $variable ( str len -- )
  instance? if
    $create (mark-instance)
    /n instance, 0 ,
    ['] (ival-addr) (does>)
  else
    $create 0 ,
  then ;

: $buffer: ( size str len -- addr )
  instance? if
    $create (mark-instance)
    aligned dup instance,
    here swap 2dup 0 fill allot
    ['] (ival-addr) (does>)
  else
    $create
    here swap 2dup 0 fill allot
  then ;

: $defer ( str len -- )
  instance? if
    $create (mark-instance)
    /n instance,
    ['] (undefined-idefer) ,
    ['] (idefer@) (does>)
  else
    ['] (undefined-defer) -rot ob-mk-defer drop
  then ;

\ Redefine value/variable/buffer:/defer to support `instance`
: value ( x <name> -- ) parse-word $value ;
: variable ( <name> -- ) parse-word $variable ;
: buffer: ( size <name> -- ) parse-word $buffer: drop ;
: defer ( <name> -- ) parse-word $defer ;

\ Value / defer assignment & inspection (instance-aware)
: (to) ( x xt -- )
  xt>hdr hdr-body + @ ! ;

: (ito) ( x xt -- )
  xt>hdr hdr-body + @ (ival-addr) ! ;

: (to-xt) ( xt -- )
  state @ if
    dup instance-xt? swap postpone literal
    if ['] (ito) else ['] (to) then compile,
  else
    dup instance-xt? if (ito) else (to) then
  then ;

: to ( x <name> -- )
  parse-word $find 0= if
    s" to: undefined word " type type cr abort
  then
  (to-xt) ; immediate

: is ( xt <name> -- )
  parse-word $find 0= if
    s" is: undefined word " type type cr abort
  then
  (to-xt) ; immediate

: behavior ( defer-xt -- xt )
  dup instance-xt? if
    xt>hdr hdr-body + @ (ival-addr) @
  else
    xt>hdr hdr-body + @ @
  then ;

\ Anonymous colon definition (:noname) & alias
variable (in-noname)

: :noname ( -- )
  s" " flg-smudge mk-hdr cur-hdr !
  0 cur-irlen !
  true (in-noname) !
  1 state ! ;

: ; ( -- [xt] )
  locals-dict if locals-end then
  ob-finish-word
  0 state !
  (in-noname) @ if
    false (in-noname) !
  else
    drop
  then ; immediate

\ The new name shares everything else with the old word, also its xt
: alias ( <new> <old> -- )
  parse-word parse-word 2dup find-hdr ?dup 0= if
    s" undefined word " type type cr 2drop exit
  then
  nip nip >r
  r@ hdr-flags + @ flg-alias or mk-hdr r>       ( new old )
  hdr-nlen hdr-xt do
    2dup i + @ swap i + !
  /n +loop
  dup hdr-body + @ rot hdr-body + ! drop ;

\ Words from before the first prompt stay
0 value (fence)

: forget ( "old-name< >" -- )
  parse-word 2dup find-hdr ?dup 0= if
    type s" : undefined word" type cr -1 throw
  then
  dup (fence) u< if
    drop type s"  is a part of the firmware" type cr -1 throw
  then
  nip nip ob-forget ;

\ Machine code (IEEE 1275 7.3.9.2.2). There is no assembler: the code has to
\ be entered with c, w, l, and so on. The cell in front of it has the word
\ that c; continues with.
: code ( "new-name< >" -- code-sys )
  parse-word flg-smudge 2 or mk-hdr             \ 2: a primitive, without IR
  align here ['] noop ,
  here rot hdr-xt + ! ;

: label ( "new-name< >" -- code-sys )
  align here ['] noop ,
  parse-word $create                            \ the code follows the header
;

: end-code ( code-sys -- )
  cell+ here over - ob-jit-flush reveal ;

: c; ( code-sys -- )
  dup ob-code-jump, end-code ;

\ Struct & field (IEEE 1275 §5.3.3.1 / OpenBIOS)
0 constant struct

: field ( offset size <name> -- offset+size )
  create over , +
  does> @ + ;

\ Control flow in interpretation state (IEEE 1275 7.3.8)
\ The first of these words starts a temporary, nameless definition. The word
\ that ends the outermost structure also ends the definition, and runs it.
0 value tmp-hdr                 \ header of the temporary definition
0 value tmp-depth               \ number of structures still open

: init-tmp-comp ( -- ) 0 to tmp-hdr ;

: tmp-comp? ( -- flag )
  state @ 0<> tmp-hdr 0<> and tmp-hdr cur-hdr @ = and ;

: tmp-open ( -- )
  state @ 0= if
    :noname
    cur-hdr @ to tmp-hdr
    0 to tmp-depth
  then
  tmp-comp? if tmp-depth 1+ to tmp-depth then ;

: tmp-close ( n -- )
  tmp-comp? 0= if drop exit then
  tmp-depth swap - to tmp-depth
  tmp-depth 0> if exit then
  0 to tmp-hdr
  ['] ; execute execute ;

: if     tmp-open [compile] if ; immediate
: then   [compile] then   1 tmp-close ; immediate
: begin  tmp-open [compile] begin ; immediate
: while  tmp-comp? if tmp-open then [compile] while ; immediate
: until  [compile] until  1 tmp-close ; immediate
: again  [compile] again  1 tmp-close ; immediate
: repeat [compile] repeat 2 tmp-close ; immediate
: do     tmp-open [compile] do ; immediate
: ?do    tmp-open [compile] ?do ; immediate
: loop   [compile] loop   1 tmp-close ; immediate
: +loop  [compile] +loop  1 tmp-close ; immediate
: case   tmp-open [compile] case ; immediate
: endcase [compile] endcase 1 tmp-close ; immediate

\ Line input (simple fallback until packages/cmdline.fc loads)
: expect ( addr max -- )
  0 >r
  begin
    dup r@ >
  while
    key
    dup carret = over linefeed = or if
      drop 2drop r> span ! exit
    then
    dup bs = over 7f = or if
      drop r@ 0> if
        r> 1- >r bs emit bl emit bs emit
      then
    else
      dup emit
      2 pick r@ + c!
      r> 1+ >r
    then
  repeat
  2drop r> span ! ;
