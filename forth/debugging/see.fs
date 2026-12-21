\ tag: Forth Decompiler
\
\ this code implements IEEE 1275-1994 ch. 7.5.3.2
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

1 value (see-indent)

: (see-cr)
  cr (see-indent) 0 max spaces
  ;

: indent+
  (see-indent) 2+ to (see-indent)
  ;

: indent-
  (see-indent) 2- 1 max to (see-indent)
  ;

: (see-name) ( xt -- addr len )
  dup 0= if drop s" (null)" exit then
  cell - lfa2name
  dup 0= if 2drop s" (noname)" then
  ;

\ Annotation table for Pass 1 control-flow recovery
64 constant (see-max-ann)
0 value (see-ann)
0 value (see-#ann)
0 value (see-end)

1 constant (ann-if)
2 constant (ann-else)
3 constant (ann-then)
4 constant (ann-of)
5 constant (ann-endof)
6 constant (ann-endcase)
7 constant (ann-case)

: (ann-add) ( addr kind -- )
  (see-#ann) (see-max-ann) >= if 2drop exit then
  (see-#ann) 2* cells (see-ann) +
  tuck cell+ ! !
  (see-#ann) 1+ to (see-#ann)
  ;

: (ann-find) ( addr -- kind | 0 )
  (see-#ann) 0 ?do
    (see-ann) i 2* cells +
    dup @ 2 pick = if
      cell+ @ dup (ann-then) <> over (ann-case) <> and if
        nip unloop exit
      then
    then
    drop
  loop
  drop 0
  ;

: (ann-has?) ( addr kind -- flag )
  (see-#ann) 0 ?do
    (see-ann) i 2* cells +
    dup @ 3 pick = if
      cell+ @ over = if
        2drop true unloop exit
      then
    else
      drop
    then
  loop
  2drop false
  ;

: (see-find-end) ( body -- end-addr )
  begin
    dup here u< if dup @ ['] (semis) <> else false then
  while
    (colon-next-cell)
  repeat
  ;

0 value (see-prev)

: (see-scan-case) ( body -- )
  dup to (see-prev)
  begin
    dup (see-end) <
  while
    dup @ ['] over = if
      dup cell+ @ ['] = =
      over 2 cells + @ ['] do?branch = and
      over 4 cells + @ ['] drop = and if
        dup 3 cells + @ over 4 cells + + ( p T )
        dup 2 cells - 2 pick 4 cells + > over (see-end) <= and if
          dup 2 cells - @ ['] dobranch = if
            dup 2 cells - ( p T endof-addr )
            over dup cell - @ + ( p T endof-addr ec-tgt )
            dup cell - @ ['] drop = over (see-end) <= and if
              cell - ( p T endof-addr ec-drop )
              dup (ann-endcase) (ann-has?) 0= if
                (see-prev) 3 pick <> (see-prev) @ ['] (lit) = and if
                  (see-prev)
                else
                  3 pick
                then
                (ann-case) (ann-add)
                dup (ann-endcase) (ann-add)
              then
              drop
              (ann-endof) (ann-add)
              drop
              dup (ann-of) (ann-add)
              4 cells +
            else
              2drop drop
            then
          else
            drop
          then
        else
          drop
        then
      then
    then
    dup to (see-prev)
    (colon-next-cell)
  repeat
  drop
  ;

: (see-scan-if) ( body -- )
  0 to (see-prev)
  begin
    dup (see-end) <
  while
    dup @ ['] do?branch = if
      (see-prev) ['] (until) <> (see-prev) ['] (while) <> and
      over (ann-of) (ann-has?) 0= and
      over 2 cells - (ann-of) (ann-has?) 0= and if
        dup cell+ @ over 2 cells + + ( p T )
        dup 2 cells - dup 3 pick u<= if
          false
        else
          dup @ ['] dobranch =
        then
        if
          ( p T e )
          dup cell - @ dup ['] (again) <> swap ['] (repeat) <> and
          over cell - @ ['] unloop <> and
          over (ann-endof) (ann-has?) 0= and
          over (ann-else) (ann-has?) 0= and if
            dup cell+ @ over 2 cells + + ( p T e T2 )
            dup 3 pick >= over (see-end) <= and if
              3 pick (ann-if) (ann-add)
              over (ann-else) (ann-add)
              (ann-then) (ann-add)
              2drop
            else
              2drop
              over (ann-if) (ann-add)
              (ann-then) (ann-add)
            then
          else
            drop
            over (ann-if) (ann-add)
            (ann-then) (ann-add)
          then
        else
          drop
          over (ann-if) (ann-add)
          (ann-then) (ann-add)
        then
      then
    then
    dup @ to (see-prev)
    (colon-next-cell)
  repeat
  drop
  ;

: (see-emit-thens) ( addr -- )
  (see-#ann) 0 ?do
    (see-ann) i 2* cells +
    dup @ 2 pick = if
      cell+ @
      dup (ann-then) = if drop indent- (see-cr) ." then" (see-cr) else
        (ann-case) = if ." case" indent+ (see-cr) then
      then
    else
      drop
    then
  loop
  drop
  ;

: (see-body) ( body -- )
  1 to (see-indent)
  0 to (see-#ann)
  (see-max-ann) 2* cells alloc-mem to (see-ann)
  dup (see-find-end) to (see-end)
  dup (see-scan-case)
  dup (see-scan-if)
  (see-cr)
  begin
    dup (see-emit-thens)
    dup (see-end) <
  while
    dup (ann-find) case
      (ann-of) of
        ." of" indent+ (see-cr)
        4 cells +
      endof
      (ann-endof) of
        indent- (see-cr) ." endof" (see-cr)
        cell+
      endof
      (ann-endcase) of
        indent- (see-cr) ." endcase" (see-cr)
      endof
      (ann-if) of
        ." if" indent+ (see-cr)
        cell+
      endof
      (ann-else) of
        indent- (see-cr) ." else" indent+ (see-cr)
        cell+
      endof
      >r
      dup @ case
        ['] (begin) of
          ." begin" indent+ (see-cr)
        endof
        ['] (again) of
          indent- (see-cr) ." again" (see-cr)
          2 cells +
        endof
        ['] (until) of
          indent- (see-cr) ." until" (see-cr)
          2 cells +
        endof
        ['] (while) of
          indent- (see-cr) ." while" indent+ (see-cr)
          2 cells +
        endof
        ['] (repeat) of
          indent- (see-cr) ." repeat" (see-cr)
          2 cells +
        endof
        ['] (do) of
          ." do" indent+ (see-cr)
        endof
        ['] (?do) of
          ." ?do" indent+ (see-cr)
          cell+
        endof
        ['] (loop) of
          indent- (see-cr) ." loop" (see-cr)
          cell+
        endof
        ['] (+loop) of
          indent- (see-cr) ." +loop" (see-cr)
          cell+
        endof
        ['] unloop of
          dup cell+ @ ['] dobranch = if
            ." leave "
            2 cells +
          else
            ." unloop "
          then
        endof
        ['] (does>) of
          ." does> "
          cell+
        endof
        ['] (lit) of
          ." ( lit ) h# "
          cell+ dup @
          base @ >r hex u. r> base !
        endof
        ['] (") of
          22 emit space dup cell+ @
          2dup swap 2 cells + swap type
          22 emit space
          + aligned cell+
        endof
        dup (see-name) type space
      endcase
      r>
    endcase
    cell+
  repeat
  drop
  (see-ann) (see-max-ann) 2* cells free-mem
  0 to (see-ann)
  cr ."   ;"
  ;

: (see-colon) ( xt -- )
  dup ." : " (see-name) type
  cell+ (see-body)
  ;

: (see) ( xt -- )
  cr
  dup @ case
    1 of
      (see-colon)
    endof
    3 of
      ." constant " dup (see-name) type ."  =  " execute .
    endof
    4 of
      ." variable " dup (see-name) type ."  =  " execute @ .
    endof
    5 of
      ." defer " dup (see-name) type cr
      ." is " cell+ @ (see-name) type cr
    endof
    6 of
      ." create " dup (see-name) type
      ."  ( data: " dup 2 cells + u. ." )"
      cell+ @ dup @ 1 = if
        cr ." does>"
        cell+ (see-body)
      else
        drop
      then
    endof
    0b of
      ." instance value " dup (see-name) type ."  =  " execute .
    endof
    0c of
      ." instance variable " dup (see-name) type ."  =  " execute @ .
    endof
    0d of
      ." instance defer " dup (see-name) type cr
      ." is " 3 cells + @ (see-name) type cr
    endof
    ." primword " swap (see-name) type
  endcase
  cr
  ;

: see ' (see) ;
