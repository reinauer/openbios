\ tag: firmware security
\ 
\ this code implements IEEE 1275-1994 ch. 7.4.6
\ 
\ Copyright (C) 2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

\ 7.4.6    Security

d# 64 constant pw-max
create pw-buf1 pw-max allot
create pw-buf2 pw-max allot
create pw-tmp pw-max allot
0 value security-verified?

: (security-reset) ( -- )
  false to security-verified?
;

: (sec-trim) ( str len -- str' len' )
  begin dup 0> if over c@ bl <= else false then while
    1 /string
  repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while
    1-
  repeat
;

: (sec-eq?) ( str1 len1 str2 len2 -- flag )
  rot over <> if 3drop false exit then
  dup 0= if 3drop true exit then
  comp-nocase
;

: (read-password) ( buf maxlen -- len )
  0 >r
  begin
    key
    dup 0d = over 0a = or if
      drop cr 2drop r> exit
    then
    dup 08 = over 7f = or if
      drop
      r@ 0> if
        r> 1- >r
        8 emit bl emit 8 emit
      then
    else
      dup 20 7e between if
        r@ 2 pick < if
          2 pick r@ + c!
          r> 1+ >r
          ascii * emit
        else
          drop
        then
      else
        drop
      then
    then
  again
;

: password    ( -- )
  ." New password: "
  pw-buf1 pw-max (read-password)
  ." Retype new password: "
  pw-buf2 pw-max (read-password)
  2dup <> if
    2drop
    ." Passwords do not match." cr
  else
    pw-buf1 over pw-buf2 over strcmp 0= if
      nip pw-buf1 swap s" security-password" $setenv
    else
      2drop
      ." Passwords do not match." cr
    then
  then
  pw-buf1 pw-max 0 fill
  pw-buf2 pw-max 0 fill
;

: (inc-badlogins) ( -- )
  security-#badlogins 1+
  pocket todecstr
  s" security-#badlogins" $setenv
;

: (no-gui-verify-pw) ( -- false ) false ;
defer (gui-verify-password)
' (no-gui-verify-pw) to (gui-verify-password)

: (no-password-screen) ( -- )
  ." Graphical password screen is not available." cr
;
defer (password-screen-xt)
' (no-password-screen) to (password-screen-xt)

: password-screen ( -- )
  (password-screen-xt)
;

: (verify-password) ( -- )
  security-verified? if exit then
  security-password dup 0= if
    2drop true to security-verified? exit
  then
  2drop
  (gui-verify-password) if exit then
  begin
    ." Password: "
    pw-tmp pw-max (read-password)
    pw-tmp swap security-password strcmp 0= if
      pw-tmp pw-max 0 fill
      true to security-verified?
      exit
    then
    pw-tmp pw-max 0 fill
    (inc-badlogins)
    ." Incorrect password." cr
  again
;

: (security-init) ( -- )
  security-mode 2 = if
    (verify-password)
  then
;

: (security-check-boot) ( -- )
  security-mode 2 = if
    (verify-password)
  then
;

: (check-command-security) ( str len -- allowed? )
  security-mode 1 <> if 2drop true exit then
  security-verified? if 2drop true exit then
  (sec-trim)
  dup 0= if 2drop true exit then
  2dup s" boot" (sec-eq?) if 2drop true exit then
  2dup s" go"   (sec-eq?) if 2drop true exit then
  2drop
  (verify-password)
  true
;
