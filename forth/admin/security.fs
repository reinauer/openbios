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

\ Esc alone. Other keys send sequences that start with it.
: (escape?) ( -- flag )
  true begin d# 20 ms key? while key 2drop false repeat
;

false value (pw-esc?)

\ The length is -1 after Esc, where that is allowed
: (read-password) ( buf maxlen -- len )
  0 >r
  begin
    key
    dup 1b = if
      drop (escape?) (pw-esc?) and if cr 2drop r> drop -1 exit then
      0
    then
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

\ 0: there is no screen, 1: the password was right, 2: Esc
: (no-gui-verify-pw) ( esc? -- 0 ) drop 0 ;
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

\ Ask for the password. The result is false after Esc.
: (ask-password) ( esc? -- ok? )
  security-verified? if drop true exit then
  security-password nip 0= if
    drop true to security-verified? true exit
  then
  dup (gui-verify-password) ?dup if nip 1 = exit then
  begin
    ." Password: "
    dup to (pw-esc?)
    pw-tmp pw-max (read-password)
    false to (pw-esc?)
    dup 0< if
      2drop pw-tmp pw-max 0 fill false exit
    then
    pw-tmp swap security-password strcmp 0= if
      drop pw-tmp pw-max 0 fill
      true to security-verified?
      true exit
    then
    pw-tmp pw-max 0 fill
    (inc-badlogins)
    ." Incorrect password." cr
  again
;

: (verify-password) ( -- ) false (ask-password) drop ;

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
  true (ask-password)
;
