\
\ OpenBIOS raw bootcode loader (CHRP/Apple %BOOT)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2013 Mark Cave-Ayland
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" bootcode-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" state-valid" find-xt value state-valid-xt
" load-state" find-xt value load-state-xt
" >ls.entry" find-xt value ls-entry-xt
" >ls.file-size" find-xt value ls-size-xt
" >ls.file-type" find-xt value ls-type-xt
" bootcode" find-xt value type-bootcode-xt
" (arch-init-program)" find-xt value arch-init-xt
" (is-apple?)" find-xt value is-apple-xt
" (flush-icache-range)" find-xt value flush-icache-xt

: get-load-base ( -- addr )
  " load-base" $find if execute else 2drop 0 then
;

: set-state-valid ( flag -- )
  state-valid-xt execute !
;

: set-ls-entry ( val -- )
  load-state-xt execute ls-entry-xt execute !
;

: set-ls-size ( val -- )
  load-state-xt execute ls-size-xt execute !
;

: set-ls-type ( val -- )
  load-state-xt execute ls-type-xt execute !
;

: get-ls-type ( -- val )
  load-state-xt execute ls-type-xt execute @
;

: type-bootcode ( -- n )
  type-bootcode-xt execute
;

0 value bc-dev
0 value bc-info-xt
0 value bc-seek-xt
0 value bc-read-xt
0 value bc-loadbase
0 value bc-entry
0 value bc-size
0 value bc-offs
0 value bc-done

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Bootcode has no magic and is executed directly; match only if load detected %BOOT
: probe-image ( addr -- flag )
  drop
  get-ls-type type-bootcode =
;

\ Load raw %BOOT bootcode from a partition supporting get-bootcode-info
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip
  0 set-state-valid

  dup to bc-dev
  dup ihandle>phandle " get-bootcode-info" rot find-method 0= if
    drop 0 exit
  then
  to bc-info-xt
  dup ihandle>phandle " seek" rot find-method 0= if
    drop 0 exit
  then
  to bc-seek-xt
  ihandle>phandle " read" rot find-method 0= if
    0 exit
  then
  to bc-read-xt

  \ Default to loading at load-base
  get-load-base dup to bc-loadbase to bc-entry
  0 to bc-size

  \ Apple OF does not honor load-base and instead uses pmBootLoad
  \ from the Apple Partition Map boot partition descriptor.
  is-apple-xt ?dup if execute else false then if
    bc-info-xt bc-dev call-package      \ ( size entry loadbase )
    to bc-loadbase
    to bc-entry
    to bc-size
  then

  0 to bc-offs
  false to bc-done
  begin
    bc-done 0=
    bc-size 0> if bc-offs bc-size u< and then
  while
    bc-offs 0 bc-seek-xt bc-dev call-package 0>= if
      bc-loadbase bc-offs + h# 200 bc-read-xt bc-dev call-package
      dup 0> if
        bc-offs + to bc-offs
      else
        drop
        true to bc-done
      then
    else
      true to bc-done
    then
  repeat

  bc-offs 0= if 0 exit then

  bc-size 0= if bc-offs to bc-size then

  flush-icache-xt ?dup if
    bc-loadbase bc-size rot execute
  then

  bc-entry set-ls-entry
  bc-size set-ls-size
  type-bootcode set-ls-type
  bc-size
;

: init-program ( -- )
  \ Entry point is already set by load; configure CPU context
  arch-init-xt ?dup if execute then
  -1 set-state-valid
;

headerless

" register-loader" $find if
  execute
else
  2drop
then

end0
