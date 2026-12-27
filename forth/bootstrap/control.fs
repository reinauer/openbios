\ tag: control flow outside of definitions
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ Control flow in interpretation state (IEEE 1275 7.3.8)
\ The first of these words starts a temporary, nameless definition. The word
\ that ends the outermost structure also ends the definition, and runs it.
\
\ The header and the strings of the definition are in a block of their own.
\ A program may add to the dictionary before and after, and may give back
\ what is behind an address it has remembered.
2000 constant tmp-size
0 value tmp-block               \ the definition that is being compiled
0 value tmp-here                \ the end of the dictionary meanwhile
0 value tmp-depth               \ number of structures still open

\ The definition may leave the address of a string. As with strings that are
\ interpreted, the last few stay valid.
4 constant #tmp-used
create tmp-used  #tmp-used cells allot  tmp-used #tmp-used cells erase
0 value tmp-next

: tmp-release ( block -- )
  tmp-used tmp-next cells +             ( block slot )
  dup @ ?dup if tmp-size free-mem then
  !
  tmp-next 1+ #tmp-used mod to tmp-next ;

: init-tmp-comp ( -- ) 0 to tmp-block ;

: tmp-comp? ( -- flag )
  state @ 0<> tmp-block 0<> and tmp-block cur-hdr @ = and ;

\ An error has ended the definition
: tmp-cancel ( -- )
  tmp-block 0= if exit then
  tmp-here dp !
  tmp-block tmp-size free-mem
  0 to tmp-block ;

: tmp-start ( -- )
  tmp-cancel
  tmp-size alloc-mem to tmp-block
  tmp-block hdr-size erase
  tmp-block cur-hdr !
  0 cur-irlen !
  here to tmp-here
  tmp-block hdr-size + dp !
  0 to tmp-depth
  1 state ! ;

: tmp-open ( -- )
  state @ 0= if tmp-start then
  tmp-comp? if tmp-depth 1+ to tmp-depth then ;

: tmp-close ( n -- )
  tmp-comp? 0= if drop exit then
  tmp-depth swap - to tmp-depth
  tmp-depth 0> if exit then
  locals-dict if locals-end then
  ob-finish-word                        ( xt )
  0 state !
  tmp-here dp !
  tmp-block >r 0 to tmp-block
  catch
  r> tmp-release
  throw ;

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
