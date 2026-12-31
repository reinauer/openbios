\ tag: Open Firmware command line editor (IEEE 1275-1994 Annex A)
\
\ Interactive Forth user-interface line editor with 256-character line
\ buffer, 16-entry command history ring, kill/yank ring, and Emacs /
\ ANSI terminal editing bindings.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS implementation:
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" cmdline" device-name

d# 256 constant max-col
d# 16  constant max-hist
d# 15  constant hist-mask

\ Resolve core interpreter hooks once at module load time
: find-xt ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" print-prompt" find-xt value print-prompt-xt
" prompt-key"   find-xt value prompt-key-xt
" print-status" find-xt value print-status-xt
" (check-command-security)" find-xt value check-sec-xt
" terminate?"   find-xt value terminate-xt
" my-self"      find-xt value my-self-xt
" (to)"         find-xt value to-xt
" last"         find-xt value last-xt
" forth-last"   find-xt value forth-last-xt
" get-order"    find-xt value get-order-xt
" lfa2name"     find-xt value lfa2name-xt
" comp-nocase"  find-xt value comp-nocase-xt
" hdr-flags"    find-xt value hdr-flags-xt
" flg-smudge"   find-xt value flg-smudge-xt
" active-package" find-xt value active-pkg-xt
" find-dev"     find-xt value find-dev-xt
" pnodename"    find-xt value pnodename-xt

d# 16 constant max-wids

\ Per-instance editor state (isolated for nested/subordinate interpreters)
0 instance value line-buf
0 instance value kill-buf
0 instance value kill-len
0 instance value saved-buf
0 instance value saved-len
0 instance value hist-buf
0 instance value hist-lens
0 instance value hist-head
0 instance value hist-count
0 instance value hist-pos
0 instance value cur-pos
0 instance value line-len
0 instance value user-self
0 instance value need-prompt?
0 instance value done?
0 instance value tab-pending?
0 instance value comp-buf
0 instance value comp-len
0 instance value comp-cnt
0 instance value comp-trail
0 instance value comp-cur-trail
0 instance value comp-allow-list?
0 instance value comp-col
0 instance value comp-list?
0 instance value comp-wids
0 instance value comp-nwids
0 instance value comp-np
0 instance value comp-nl

: do-print-prompt ( -- )
  print-prompt-xt ?dup if execute then
;

: do-print-status ( exc -- )
  print-status-xt ?dup if execute else drop then
;

: terminated? ( -- flag )
  terminate-xt ?dup if execute 0<> else false then
;

: clear-terminate ( -- )
  terminate-xt ?dup if
    0 swap to-xt ?dup if execute else 2drop then
  then
;

: set-my-self ( ih -- )
  my-self-xt ?dup if
    to-xt ?dup if execute else 2drop drop then
  else
    drop
  then
;

: move-cursor ( n -- )
  dup 0> if
    0 do h# 0c emit loop
  else
    negate 0 ?do 8 emit loop
  then
;

: emit-spaces ( n -- )
  dup 0 ?do bl emit loop
  negate move-cursor
;

: clear-line ( -- )
  cur-pos negate move-cursor
  line-len emit-spaces
;

: hist-slot-addr ( slot -- addr )
  max-col * hist-buf +
;

: hist-slot-len ( slot -- addr )
  cells hist-lens +
;

: hist-push ( addr len -- )
  dup 0<= if 2drop exit then
  max-col min
  dup hist-head hist-slot-len !
  hist-head hist-slot-addr swap move
  hist-head 1+ hist-mask and to hist-head
  hist-count 1+ max-hist min to hist-count
;

: load-buffer ( addr len -- )
  clear-line
  max-col min
  dup to line-len
  dup to cur-pos
  line-buf swap move
  line-buf line-len type
;

: hist-up ( -- )
  hist-pos hist-count >= if exit then
  hist-pos 0= if
    line-buf saved-buf line-len move
    line-len to saved-len
  then
  hist-pos 1+ to hist-pos
  hist-head hist-pos - hist-mask and
  dup hist-slot-addr swap hist-slot-len @
  load-buffer
;

: hist-down ( -- )
  hist-pos 0<= if exit then
  hist-pos 1- to hist-pos
  hist-pos 0= if
    saved-buf saved-len load-buffer
  else
    hist-head hist-pos - hist-mask and
    dup hist-slot-addr swap hist-slot-len @
    load-buffer
  then
;

: insert-char ( ch -- )
  line-len max-col >= if drop exit then
  \ Shift tail right by 1
  line-buf cur-pos + dup 1+ line-len cur-pos - move
  line-buf cur-pos + c!
  line-len 1+ to line-len
  \ Redraw from cur-pos to end, then move cursor back to cur-pos+1
  line-buf cur-pos + line-len cur-pos - type
  cur-pos 1+ to cur-pos
  cur-pos line-len - move-cursor
;

: do-backspace ( -- )
  cur-pos 0<= if exit then
  -1 move-cursor
  line-buf cur-pos + dup 1- line-len cur-pos - move
  line-len 1- to line-len
  cur-pos 1- to cur-pos
  line-buf cur-pos + line-len cur-pos - type
  bl emit
  cur-pos line-len - 1- move-cursor
;

: do-delete ( -- )
  cur-pos line-len >= if exit then
  line-buf cur-pos + c@ emit
  cur-pos 1+ to cur-pos
  do-backspace
;

: do-home ( -- )
  cur-pos negate move-cursor
  0 to cur-pos
;

: do-end ( -- )
  line-buf cur-pos + line-len cur-pos - type
  line-len to cur-pos
;

: do-left ( -- )
  cur-pos 0> if
    -1 move-cursor
    cur-pos 1- to cur-pos
  then
;

: do-right ( -- )
  cur-pos line-len < if
    line-buf cur-pos + c@ emit
    cur-pos 1+ to cur-pos
  then
;

: do-word-fwd ( -- )
  begin
    cur-pos line-len < dup if
      drop line-buf cur-pos + c@ bl =
    then
  while
    do-right
  repeat
  begin
    cur-pos line-len < dup if
      drop line-buf cur-pos + c@ bl <>
    then
  while
    do-right
  repeat
;

: do-word-back ( -- )
  begin
    cur-pos 0> dup if
      drop line-buf cur-pos + 1- c@ bl =
    then
  while
    do-left
  repeat
  begin
    cur-pos 0> dup if
      drop line-buf cur-pos + 1- c@ bl <>
    then
  while
    do-left
  repeat
;

: do-kill-eol ( -- )
  line-len cur-pos - dup to kill-len
  line-buf cur-pos + kill-buf rot move
  line-len cur-pos - emit-spaces
  cur-pos to line-len
;

: do-kill-line ( -- )
  line-buf kill-buf line-len move
  line-len to kill-len
  clear-line
  0 to cur-pos
  0 to line-len
;

: (do-kill-range) ( start end -- )
  over - dup 0<= if 2drop exit then
  over to cur-pos
  dup to kill-len
  line-buf cur-pos + kill-buf 2 pick move
  dup >r
  line-buf cur-pos + r@ + line-buf cur-pos + line-len cur-pos - r@ - move
  line-len r@ - to line-len
  line-buf cur-pos + line-len cur-pos - type
  r@ 0 ?do bl emit loop
  cur-pos line-len - r> - move-cursor
;

: do-kill-word ( -- )
  cur-pos >r
  do-word-back
  cur-pos r> (do-kill-range)
;

: do-kill-word-fwd ( -- )
  cur-pos >r
  do-word-fwd
  r@ cur-pos - move-cursor
  r> cur-pos (do-kill-range)
;

: do-yank ( -- )
  kill-len 0 ?do
    kill-buf i + c@ insert-char
  loop
;

: do-redraw ( -- )
  cr do-print-prompt
  line-buf line-len type
  cur-pos line-len - move-cursor
;

: to-up ( c -- c' )
  dup h# 61 >= over h# 7a <= and if h# 20 - then
;

: word-prefix ( -- addr len )
  cur-pos
  begin dup 0> dup if drop line-buf over 1- + c@ bl <> then while
    1-
  repeat
  dup line-buf + swap cur-pos swap -
;

: prev-word ( tok-addr -- addr len )
  line-buf -
  begin dup 0> dup if drop line-buf over 1- + c@ bl = then while
    1-
  repeat
  dup
  begin dup 0> dup if drop line-buf over 1- + c@ bl <> then while
    1-
  repeat
  ( end start )
  dup line-buf + -rot -
;

: str-ieq? ( a1 l1 a2 l2 -- flag )
  rot over <> if 3drop false exit then
  comp-nocase-xt execute 0=
;

: dev-cmd? ( addr len -- flag )
  dup 0<= if 2drop false exit then
  2dup " dev"          str-ieq? if 2drop true exit then
  2dup " cd"           str-ieq? if 2drop true exit then
  2dup " find-dev"     str-ieq? if 2drop true exit then
  2dup " find-device"  str-ieq? if 2drop true exit then
  2dup " show-devs"    str-ieq? if 2drop true exit then
  2dup " select-dev"   str-ieq? if 2drop true exit then
  2dup " open-dev"     str-ieq? if 2drop true exit then
  2dup " devalias"     str-ieq? if 2drop true exit then
  2dup " boot"         str-ieq? if 2drop true exit then
  2dup " load"         str-ieq? if 2drop true exit then
  2dup " dir"          str-ieq? if 2drop true exit then
  2dup " probe-scsi"   str-ieq? if 2drop true exit then
  2drop false
;

: last-slash ( addr len -- idx | -1 )
  begin dup 0> while
    1- 2dup + c@ h# 2f = if nip exit then
  repeat
  2drop -1
;

: dev-mode? ( tok-addr tok-len -- flag )
  2dup last-slash 0>= if 2drop true exit then
  drop prev-word dev-cmd?
;

: match-prefix? ( pfx pfx-len name name-len -- flag )
  dup 0<= if 2drop 2drop false exit then
  >r swap r>
  ( pfx name pfx-len name-len )
  over 0<= if 2drop 2drop true exit then
  over < if drop 2drop false exit then
  comp-nocase-xt execute 0=
;

: common-len ( s1 l1 s2 l2 -- len )
  rot min 0
  begin
    2dup > dup if
      drop
      3 pick over + c@ to-up
      3 pick 2 pick + c@ to-up =
    then
  while
    1+
  repeat
  nip nip nip
;

: comp-consider ( pfx pfx-len name name-len trail-ch -- )
  to comp-cur-trail
  2dup to comp-nl to comp-np
  match-prefix? if
    comp-cnt 0= if
      comp-np comp-nl max-col min dup to comp-len
      comp-buf swap move
      comp-cur-trail to comp-trail
      1 to comp-cnt
    else
      \ Ignore shadowed duplicate with identical name
      comp-cnt 1 = comp-nl comp-len = and if
        comp-buf comp-np comp-len comp-nocase-xt execute 0= if
          exit
        then
      then
      comp-buf comp-len comp-np comp-nl common-len to comp-len
      comp-cnt 1+ to comp-cnt
    then
  then
;

: list-consider ( pfx pfx-len name name-len trail-ch -- )
  to comp-cur-trail
  2dup to comp-nl to comp-np
  match-prefix? if
    comp-nl comp-cur-trail h# 2f = if 1+ then
    dup 2 + comp-col + d# 78 > if
      cr 0 to comp-col
    then
    comp-np comp-nl type
    comp-cur-trail h# 2f = if h# 2f emit then
    bl emit bl emit
    2 + comp-col + to comp-col
    comp-cnt 1+ to comp-cnt
  then
;

: wid-add-unique ( wid -- )
  ?dup 0= if exit then
  comp-nwids max-wids >= if drop exit then
  comp-nwids 0 ?do
    comp-wids i cells + @ over = if drop unloop exit then
  loop
  comp-wids comp-nwids cells + !
  comp-nwids 1+ to comp-nwids
;

: collect-wids ( -- )
  0 to comp-nwids
  get-order-xt ?dup if
    execute
    0 ?do wid-add-unique loop
  then
  last-xt ?dup if execute wid-add-unique then
  forth-last-xt ?dup if execute wid-add-unique then
;

: hdr-smudged? ( hdr -- flag )
  hdr-flags-xt 0= flg-smudge-xt 0= or if drop false exit then
  hdr-flags-xt execute + @ flg-smudge-xt execute and 0<>
;

: consider-cand ( pfx pfx-len name name-len trail-ch -- )
  comp-list? if list-consider else comp-consider then
;

: scan-wid ( pfx pfx-len wid -- )
  ?dup 0= if 2drop exit then
  @ begin ?dup while
    dup hdr-smudged? 0= if
      >r 2dup
      r@ lfa2name-xt execute bl consider-cand
      r>
    then
    @
  repeat
  2drop
;

: scan-words ( pfx pfx-len -- )
  collect-wids
  comp-nwids 0 ?do
    2dup comp-wids i cells + @ scan-wid
  loop
  2drop
;

: find-dev-safe ( addr len -- phandle | 0 )
  find-dev-xt ?dup 0= if 2drop 0 exit then
  execute 0= if 0 then
;

: resolve-dev-dir ( tok-addr tok-len -- leaf-addr leaf-len phandle aliases? )
  2dup last-slash dup 0>= if
    >r
    over r@ + 1+ over r@ - 1-
    2swap drop r@
    r> 0= if 2drop " /" then
    find-dev-safe false
  else
    drop
    active-pkg-xt ?dup if execute else 0 then
    ?dup 0= if " /" find-dev-safe then
    true
  then
;

: scan-dev-children ( leaf leaf-len phandle -- )
  ?dup 0= if 2drop exit then
  pnodename-xt 0= if drop 2drop exit then
  child begin ?dup while
    >r 2dup
    r@ pnodename-xt execute
    r@ child if h# 2f else bl then
    consider-cand
    r> peer
  repeat
  2drop
;

: scan-dev-aliases ( leaf leaf-len -- )
  " /aliases" find-dev-safe ?dup 0= if 2drop exit then
  >r 0 0
  begin r@ next-property while
    2dup " name" str-ieq? 0= if
      2over 2over bl consider-cand
    then
  repeat
  r> drop 2drop
;

: run-scan ( tok-addr tok-len dev? list? -- leaf-len )
  to comp-list?
  0 to comp-cnt
  0 to comp-len
  0 to comp-col
  bl to comp-trail
  if
    resolve-dev-dir >r >r
    2dup r> scan-dev-children
    r> if 2dup scan-dev-aliases then
    nip
  else
    dup >r scan-words r>
  then
;

: do-list-matches ( -- )
  comp-nocase-xt 0= lfa2name-xt 0= or if h# 07 emit exit then
  word-prefix 2dup dev-mode?
  dup 0= if
    over 0<= if drop 2drop h# 07 emit exit then
  then
  cr true run-scan drop
  comp-cnt 0= if h# 07 emit then
  do-redraw
  false to tab-pending?
;

: maybe-insert-trail ( -- )
  cur-pos line-len = dup 0= if
    drop line-buf cur-pos + c@ comp-trail <>
  then
  if comp-trail insert-char then
;

: do-complete-core ( allow-list? -- )
  to comp-allow-list?
  comp-nocase-xt 0= lfa2name-xt 0= or if h# 07 emit exit then
  word-prefix 2dup dev-mode?
  dup 0= if
    over 0<= if drop 2drop h# 07 emit exit then
  then
  max-col alloc-mem dup 0= if drop 2drop drop exit then
  to comp-buf
  false run-scan
  comp-cnt 0= if
    drop
    false to tab-pending?
    h# 07 emit
  else
    comp-len over > if
      comp-len over ?do
        comp-buf i + c@ insert-char
      loop
      drop
      comp-cnt 1 = if
        maybe-insert-trail
        false to tab-pending?
      else
        true to tab-pending?
      then
    else
      drop
      comp-cnt 1 = if
        maybe-insert-trail
        false to tab-pending?
      else
        comp-allow-list? tab-pending? and if
          comp-buf max-col free-mem 0 to comp-buf
          do-list-matches
          exit
        else
          true to tab-pending?
          comp-allow-list? 0= if h# 07 emit then
        then
      then
    then
  then
  comp-buf max-col free-mem
  0 to comp-buf
;

: do-complete ( -- )
  false do-complete-core
;

: do-tab ( -- )
  true do-complete-core
;

: handle-csi ( -- )
  key case
    h# 41 of hist-up endof             \ 'A' Up
    h# 42 of hist-down endof           \ 'B' Down
    h# 43 of do-right endof            \ 'C' Right
    h# 44 of do-left endof             \ 'D' Left
    h# 48 of do-home endof             \ 'H' Home
    h# 46 of do-end endof              \ 'F' End
    h# 31 of key drop do-home endof    \ '1~' Home
    h# 33 of key drop do-delete endof  \ '3~' Delete
    h# 34 of key drop do-end endof     \ '4~' End
  endcase
;

: handle-ss3 ( -- )
  key case
    h# 48 of do-home endof             \ 'H' Home
    h# 46 of do-end endof              \ 'F' End
  endcase
;

: handle-esc ( -- )
  key case
    h# 46 of do-word-fwd endof         \ ESC F
    h# 66 of do-word-fwd endof         \ ESC f
    h# 42 of do-word-back endof        \ ESC B
    h# 62 of do-word-back endof        \ ESC b
    h# 44 of do-kill-word-fwd endof    \ ESC D
    h# 64 of do-kill-word-fwd endof    \ ESC d
    h# 48 of do-kill-word endof        \ ESC H
    h# 68 of do-kill-word endof        \ ESC h
    h# 08 of do-kill-word endof        \ ESC BS
    h# 7f of do-kill-word endof        \ ESC DEL
    h# 5b of handle-csi endof          \ ESC [
    h# 4f of handle-ss3 endof          \ ESC O
  endcase
;

: do-enter ( -- )
  line-buf line-len hist-push
  do-end
  bl emit

  check-sec-xt ?dup if
    line-buf line-len rot execute 0= if
      true to need-prompt?
      exit
    then
  then

  \ Evaluate line with user's my-self, preserving cmdline instance on rstack
  line-buf line-len
  my-self >r
  user-self set-my-self
  ['] evaluate catch
  dup if nip nip then
  do-print-status
  my-self
  r> set-my-self
  to user-self

  terminated? if
    true to done?
  then
  true to need-prompt?
;

: handle-key ( ch -- )
  dup h# 09 <> if false to tab-pending? then
  case
    h# 00 of do-complete endof         \ ^Space
    h# 1b of handle-esc endof          \ ESC
    h# 0a of do-enter endof            \ LF
    h# 0d of do-enter endof            \ CR
    h# 03 of cr true to need-prompt? endof \ ^C
    h# 04 of do-delete endof           \ ^D
    h# 08 of do-backspace endof        \ ^H
    h# 7f of do-backspace endof        \ DEL
    h# 01 of do-home endof             \ ^A
    h# 05 of do-end endof              \ ^E
    h# 02 of do-left endof             \ ^B
    h# 06 of do-right endof            \ ^F
    h# 0b of do-kill-eol endof         \ ^K
    h# 11 of key insert-char endof     \ ^Q
    h# 12 of do-redraw endof           \ ^R
    h# 15 of do-kill-line endof        \ ^U
    h# 17 of do-kill-word endof        \ ^W
    h# 19 of do-yank endof             \ ^Y
    h# 1f of do-list-matches endof     \ ^/
    h# 09 of do-tab endof              \ TAB
    h# 0c of do-redraw endof           \ ^L
    h# 0e of hist-down endof           \ ^N
    h# 10 of hist-up endof             \ ^P
    dup h# 20 >= over h# 7f < and if
      dup insert-char
    then
  endcase
;

: next-key ( -- )
  prompt-key-xt ?dup if execute else key then handle-key
;

\ A break on a serial line, or ^C on a keyboard, can come at any time while
\ this waits for a key. It ends the line, and maybe in another instance.
: do-next-key ( -- )
  my-self >r
  ['] next-key catch
  r> set-my-self
  ?dup if
    do-print-status
    true to need-prompt?
  then
;

external

: open ( -- flag )
  max-col alloc-mem dup 0= if exit then to line-buf
  max-col alloc-mem dup 0= if
    line-buf max-col free-mem 0 to line-buf exit
  then to kill-buf
  max-col alloc-mem dup 0= if
    line-buf max-col free-mem 0 to line-buf
    kill-buf max-col free-mem 0 to kill-buf
    exit
  then to saved-buf
  max-hist max-col * alloc-mem dup 0= if
    line-buf max-col free-mem 0 to line-buf
    kill-buf max-col free-mem 0 to kill-buf
    saved-buf max-col free-mem 0 to saved-buf
    exit
  then to hist-buf
  max-hist cells alloc-mem dup 0= if
    line-buf max-col free-mem 0 to line-buf
    kill-buf max-col free-mem 0 to kill-buf
    saved-buf max-col free-mem 0 to saved-buf
    hist-buf max-hist max-col * free-mem 0 to hist-buf
    exit
  then to hist-lens
  max-wids cells alloc-mem dup 0= if
    line-buf max-col free-mem 0 to line-buf
    kill-buf max-col free-mem 0 to kill-buf
    saved-buf max-col free-mem 0 to saved-buf
    hist-buf max-hist max-col * free-mem 0 to hist-buf
    hist-lens max-hist cells free-mem 0 to hist-lens
    exit
  then to comp-wids

  0 to kill-len
  0 to saved-len
  0 to hist-head
  0 to hist-count
  0 to hist-pos
  0 to cur-pos
  0 to line-len
  0 to user-self
  false to tab-pending?
  true
;

: close ( -- )
  line-buf  ?dup if max-col free-mem 0 to line-buf then
  kill-buf  ?dup if max-col free-mem 0 to kill-buf then
  saved-buf ?dup if max-col free-mem 0 to saved-buf then
  hist-buf  ?dup if max-hist max-col * free-mem 0 to hist-buf then
  hist-lens ?dup if max-hist cells free-mem 0 to hist-lens then
  comp-wids ?dup if max-wids cells free-mem 0 to comp-wids then
;

: cmdline ( -- )
  false to done?
  true to need-prompt?
  cr
  begin
    need-prompt? if
      do-print-prompt
      false to need-prompt?
      0 to cur-pos
      0 to line-len
      0 to hist-pos
    then
    do-next-key
    done?
  until
  clear-terminate
;

headerless

\ Install cmdline as the system outer-interpreter
: (cmdline-outer) ( -- )
  " " " cmdline" find-package if
    open-package ?dup if
      dup >r " cmdline" rot $call-method
      r> close-package
    else
      ." cmdline: open failed" cr
    then
  else
    2drop ." cmdline is missing!" cr
  then
;

['] (cmdline-outer) " outer-interpreter" find-xt ?dup if
  " (to)" find-xt ?dup if execute else 2drop then
else
  drop
then

end0
