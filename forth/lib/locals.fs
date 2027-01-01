\ tag: local variables
\
\ Copyright (C) 2012 Mark Cave-Ayland
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

[IFDEF] CONFIG_LOCALS

\ Runtime local variable stack
\ Frame layout:
\ ... (prev-sp) local1 ... localm (prev-sp)  <-- locals-var-sp

variable locals-var-stack
here 200 cells allot locals-var-stack !

locals-var-stack @ to locals-var-sp
locals-var-sp locals-var-stack @ !

8 constant #locals

\ There has to be room for another frame
: locals-check ( -- )
  locals-var-sp locals-var-stack @ -
  200 #locals 2+ - cells > if -5 throw then
;

: (local1) locals-var-sp @ /n + ;
: (local2) locals-var-sp @ 2 cells + ;
: (local3) locals-var-sp @ 3 cells + ;
: (local4) locals-var-sp @ 4 cells + ;
: (local5) locals-var-sp @ 5 cells + ;
: (local6) locals-var-sp @ 6 cells + ;
: (local7) locals-var-sp @ 7 cells + ;
: (local8) locals-var-sp @ 8 cells + ;

: local1@ (local1) @ ;
: local2@ (local2) @ ;
: local3@ (local3) @ ;
: local4@ (local4) @ ;
: local5@ (local5) @ ;
: local6@ (local6) @ ;
: local7@ (local7) @ ;
: local8@ (local8) @ ;

: local1! (local1) ! ;
: local2! (local2) ! ;
: local3! (local3) ! ;
: local4! (local4) ! ;
: local5! (local5) ! ;
: local6! (local6) ! ;
: local7! (local7) ! ;
: local8! (local8) ! ;

\ Pre-compiled immediate readers (compiled into current definition when referenced)
: local1-imm ['] local1@ compile, ; immediate
: local2-imm ['] local2@ compile, ; immediate
: local3-imm ['] local3@ compile, ; immediate
: local4-imm ['] local4@ compile, ; immediate
: local5-imm ['] local5@ compile, ; immediate
: local6-imm ['] local6@ compile, ; immediate
: local7-imm ['] local7@ compile, ; immediate
: local8-imm ['] local8@ compile, ; immediate

create locals-imm-table
' local1-imm ,
' local2-imm ,
' local3-imm ,
' local4-imm ,
' local5-imm ,
' local6-imm ,
' local7-imm ,
' local8-imm ,

create locals-write-table
' local1! ,
' local2! ,
' local3! ,
' local4! ,
' local5! ,
' local6! ,
' local7! ,
' local8! ,

: locals-push ( n -- )
  locals-var-sp /n + to locals-var-sp
  locals-var-sp !
;

: locals-0-push ( -- )
  0 locals-push
;

: locals-drop ( -- )
  locals-var-sp @ to locals-var-sp
;

\ Static wordlist and storage for up to 8 active locals (never touches HERE)
wordlist constant locals-wl
create locals-hdr-buf  #locals hdr-size * allot
create locals-name-buf #locals d# 64 * allot
create locals-nopop    #locals cells allot
0 value locals-var-count
0 value locals-flags
0 value locals-ignore?

: (locals-forget) ( -- )
  locals-dict 0= if exit then
  get-order dup 0> if
    over locals-wl = if nip 1- then
  then
  set-order
  0 locals-wl !
  0 to locals-dict
;

' (locals-forget) to locals-cancel

: (locals-finish) ( -- )
  ['] locals-drop compile,
  (locals-forget)
;

' (locals-finish) to locals-end

\ These end the word as well
: exit ( -- )
  locals-dict if ['] locals-drop compile, then
  [compile] exit
; immediate

: does> ( -- )
  locals-dict if locals-end then
  [compile] does>
; immediate

: (local-record) ( str len -- )
  locals-ignore? if 2drop exit then
  locals-var-count #locals >= if
    s" maximum locals used ignoring " type type cr exit
  then
  d# 63 min                            ( str len )
  locals-name-buf locals-var-count d# 64 * +
  2 pick over 3 pick move              ( str len namebuf )
  locals-hdr-buf locals-var-count hdr-size * + >r
  r@ hdr-size 0 fill
  r@ hdr-nameptr + !                   ( str len )
  r@ hdr-nlen + !                      ( str )
  drop
  flg-immed r@ hdr-flags + !
  r> drop
  locals-flags locals-nopop locals-var-count cells + !
  locals-var-count 1+ to locals-var-count
;

0 value loc-hdr

: (locals-emit-prologue) ( -- )
  0 locals-wl !
  ['] locals-check compile,
  ['] locals-var-sp compile,
  ['] >r compile,

  \ Bind in reverse declaration order so { a b } pops b into local1, a into local2
  locals-var-count 0 ?do
    locals-var-count 1- i -            ( decl-idx )
    dup locals-hdr-buf swap hdr-size * + to loc-hdr
    locals-wl @ loc-hdr hdr-link + !
    locals-imm-table i cells + @ loc-hdr hdr-xt + !
    locals-write-table i cells + @ loc-hdr hdr-body + !
    loc-hdr locals-wl !
    locals-nopop swap cells + @ if
      ['] locals-0-push compile,
    else
      ['] locals-push compile,
    then
  loop

  ['] r> compile,
  ['] locals-push compile,

  locals-var-count 0> if
    get-order locals-wl swap 1+ set-order
    locals-wl to locals-dict
  then
;

: { ( -- )
  state @ 0= if
    s" { } belongs in a definition" type cr -1 throw
  then
  locals-dict if
    s" only one { } in a word" type cr -1 throw
  then
  0 to locals-flags
  0 to locals-var-count
  0 to locals-ignore?

  begin
    parse-word
    dup 0= if
      s" missing } in this line" type cr -1 throw
    then
    2dup s" }" strcmp 0= if
      2drop
      (locals-emit-prologue)
      true
    else
      2dup s" ;" strcmp 0= if
        2drop 1 to locals-flags false
      else
        2dup s" |" strcmp 0= if
          2drop 1 to locals-flags false
        else
          2dup s" --" strcmp 0= if
            2drop 1 to locals-ignore? false
          else
            (local-record) false
          then
        then
      then
    then
  until
; immediate

: (find-local-hdr) ( str len -- hdr | 0 )
  locals-wl @
  begin ?dup while
    >r 2dup r@ hdr-nameptr + @ r@ hdr-nlen + @ strcmp 0= if
      2drop r> exit
    then
    r> hdr-link + @
  repeat
  2drop 0
;

: -> ( <name> -- )
  parse-word 2dup (find-local-hdr) ?dup if
    nip nip hdr-body + @ compile,
  else
    s" unable to find local " type type cr -13 throw
  then
; immediate

[THEN]
