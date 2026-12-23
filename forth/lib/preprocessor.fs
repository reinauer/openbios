\ tag: Forth preprocessor
\
\ Copyright (C) 2003-2026 Stefan Reinauer, Samuel Rydh
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

0 value prep-wid

: ([IF])
  begin
    begin parse-word dup 0= while
      2drop fe-refill? 0= if 3 throw then
    repeat

    2dup s" [IF]"    $= if 2drop 1 throw then
    2dup s" [IFDEF]" $= if 2drop 1 throw then
    2dup s" [ELSE]"  $= if 2drop 2 throw then
    2dup s" [THEN]"  $= if 2drop 3 throw then
    s" \" $= if linefeed parse 2drop then
  again ;

: [IF] ( flag -- )
  if exit then
  1 begin
    ['] ([IF]) catch case
      1 of 1+ endof
      2 of dup 1 = if 1- then endof
      3 of 1- endof
    endcase
    dup 0 <=
  until drop ; immediate

: [ELSE] 0 postpone [IF] ; immediate
: [THEN] ; immediate

: [IFDEF] ( <word> -- )
  prep-wid if
    parse-word prep-wid search-wordlist dup if nip then
  else
    parse-word 2drop 0
  then
  postpone [IF] ; immediate

: [DEFINE] ( <word> -- )
  parse-word get-current >r
  prep-wid 0= if
    wordlist to prep-wid
  then
  prep-wid set-current
  $create
  r> set-current ; immediate

: [0] 0 ; immediate
: [1] 1 ; immediate
