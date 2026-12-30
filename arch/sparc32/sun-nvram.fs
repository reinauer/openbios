\ The settings of Sun's firmware in the NVRAM of a SPARCstation 4 or 5
\
\ They are read, but they stay as they are, so that the machine can go back to
\ Sun's firmware. New settings are kept in RAM only until replace-sun-nvram.
\
\ Every setting has a fixed place. The places are those of the versions 2.15,
\ 2.20 and 2.29, other versions and machines have other ones.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

h# 1fd0 constant /sun-nvram
0 value sun-nvram                      \ a copy
false value sun-nvram?                 \ is it still in the NVRAM?

: sun@ ( offset -- byte ) sun-nvram + c@ ;

\ A string has its length in front and a 0 behind it
: sun-string? ( offset size -- flag )
  over sun@ 2+ < if drop false exit then
  sun-nvram + count 2dup + c@ if 2drop false exit then
  true -rot bounds ?do
    i c@ bl h# 7f within 0= if drop false leave then
  loop
;

: sun-name? ( offset size -- flag )
  over sun@ 0<> -rot sun-string? and
;

: sun-flag? ( offset -- flag ) sun@ dup 0= swap h# ff = or ;

\ There is no signature
: sun-settings? ( -- flag )
  h# 5bc h# 12 sun-name?               \ ttya-mode
  h# 5ce h# 12 sun-name? and           \ ttyb-mode
  h# 769 h# 22 sun-name? and           \ input-device
  h# 78b h# 22 sun-name? and           \ output-device
  h# 2a8 h# 102 sun-string? and        \ boot-device
  h# 3aa h# 82 sun-string? and         \ boot-file
  h# 5b1 sun-flag? and                 \ auto-boot?
  h# 001 sun-flag? and                 \ diag-switch?
;

: sun-set ( data-addr data-len name-addr name-len -- )
  ['] ($setenv) catch if 2drop 2drop then
;

: sun-string ( offset size name-addr name-len -- )
  2over sun-string? 0= if 2drop 2drop exit then
  rot drop rot sun-nvram + count 2swap sun-set
;

: sun-flag ( offset name-addr name-len -- )
  rot sun@ if " true" else " false" then 2swap sun-set
;

: sun-byte ( offset name-addr name-len -- )
  rot sun@ base @ >r decimal 0 <# #s #> r> base ! 2swap sun-set
;

\ -------------------------------------------------------------------------
\ Settings that need a look before we use them
\ -------------------------------------------------------------------------

create sun-speeds
  d# 300 , d# 600 , d# 1200 , d# 2400 , d# 4800 , d# 9600 , d# 19200 , d# 38400 ,
here sun-speeds - constant /sun-speeds

\ As in 9600,8,n,1,-
: sun-mode? ( offset -- flag )
  dup h# 12 sun-name? 0= if drop false exit then
  sun-nvram + count [char] , left-parse-string 2swap 2drop
  base @ >r decimal ['] $number catch r> base !
  if 2drop false exit then             ( speed false | true )
  if false exit then
  false swap /sun-speeds 0 do
    dup sun-speeds i + @ = if nip true swap leave then
  /n +loop
  drop
;

: sun-slots? ( -- flag )
  h# 29e h# a sun-name? 0= if false exit then
  true h# 29e sun-nvram + count bounds ?do
    i c@ [char] 0 [char] 5 between 0= if drop false leave then
  loop
;

\ The text of nvramrc ends at 1dd6, and its length is there once more
: sun-half@ ( offset -- n ) dup sun@ 8 lshift swap 1+ sun@ or ;
: sun-nvramrc ( -- addr len )
  h# 29b sun-half@ dup h# 1dd6 sun-half@ = over h# 1dd6 h# 7ad - <= and
  0= if drop 0 then
  h# 1dd6 over - sun-nvram + swap
;

: sun-options ( -- )
  h# 001 " diag-switch?" sun-flag
  h# 050 " oem-banner?" sun-flag
  h# 051 h# 46 " oem-banner" sun-string
  h# 2a8 h# 102 " boot-device" sun-string
  h# 3aa h# 82 " boot-file" sun-string
  h# 42c h# 102 " diag-device" sun-string
  h# 52e h# 82 " diag-file" sun-string
  h# 5b1 " auto-boot?" sun-flag
  h# 5b8 " screen-#rows" sun-byte
  h# 5b9 " screen-#columns" sun-byte
  h# 5ba " local-mac-address?" sun-flag
  h# 5bb " fcode-debug?" sun-flag
  h# 769 h# 22 " input-device" sun-string
  h# 78b h# 22 " output-device" sun-string
  h# 5b7 " selftest-#megs" sun-byte
  h# 5bc sun-mode? if h# 5bc h# 12 " ttya-mode" sun-string then
  h# 5ce sun-mode? if h# 5ce h# 12 " ttyb-mode" sun-string then
  h# 5e0 " ttya-ignore-cd" sun-flag
  h# 5e1 " ttya-rts-dtr-off" sun-flag
  h# 5e2 " ttyb-ignore-cd" sun-flag
  h# 5e3 " ttyb-rts-dtr-off" sun-flag
  sun-slots? if h# 29e h# a " sbus-probe-list" sun-string then
  \ It was written for other firmware, so use-nvramrc? stays false
  sun-nvramrc dup if " nvramrc" sun-set else 2drop then
;

\ -------------------------------------------------------------------------
\ What we do not take over. The keyboard map is not here: a machine that never
\ had one has the rest of a memory test in its place.
\ -------------------------------------------------------------------------

0 value #sun-lost

: sun-lost ( name-addr name-len -- )
  #sun-lost 0= if ." OpenBIOS does not use these settings of Sun's firmware:" cr then
  #sun-lost 1+ to #sun-lost
  2 spaces tuck type d# 20 swap - spaces
;

: sun-lost-flag ( offset name-addr name-len -- )
  rot sun@ if sun-lost ." true" cr else 2drop then
;

: sun-lost-list ( -- )
  0 to #sun-lost
  h# 4e sun@ ?dup if
    " security-mode" sun-lost
    1 = if ." command" else ." full" then ."  (there will be no password)" cr
  then
  h# 97 " oem-logo?" sun-lost-flag
  h# 29a " sunmon-compat?" sun-lost-flag
  h# 5b0 " watchdog-reboot?" sun-lost-flag
  h# 5b2 " silent-mode?" sun-lost-flag
  h# 768 " keyboard-click?" sun-lost-flag
  h# 5b3 sun@ dup 7 = if drop else " scsi-initiator-id" sun-lost .d cr then
  h# 5bc sun-mode? 0= if " ttya-mode" sun-lost ." not valid" cr then
  h# 5ce sun-mode? 0= if " ttyb-mode" sun-lost ." not valid" cr then
  sun-slots? 0= if " sbus-probe-list" sun-lost ." not valid" cr then
  h# 29d sun@ if " use-nvramrc?" sun-lost ." true" cr then
  h# 29b sun-half@ if
    sun-nvramrc dup if
      ." nvramrc, which does not run unless you set use-nvramrc?:" cr
      bounds ?do i c@ dup h# a = if drop cr else emit then loop cr
    else
      2drop " nvramrc" sun-lost ." not valid" cr
    then
  then
  #sun-lost 0= if ." OpenBIOS uses all settings of Sun's firmware." cr then
;

\ -------------------------------------------------------------------------
\ Used by packages/nvram.fs
\ -------------------------------------------------------------------------

: sun-forget ( -- )
  sun-nvram ?dup if /sun-nvram free-mem 0 to sun-nvram then
;

: (foreign-nvram) ( buf len -- flag )
  sun-forget false to sun-nvram?
  /sun-nvram < if drop false exit then
  /sun-nvram alloc-mem to sun-nvram
  sun-nvram /sun-nvram move
  sun-settings? dup to sun-nvram?
  dup 0= if sun-forget then
;

: (import-nvram) ( -- ) sun-nvram? if sun-options then ;

: (keep-nvram?) ( -- flag )
  sun-nvram? dup stdin @ 0<> and if
    cr
    ." The NVRAM has the settings of Sun's firmware, this one is not stored." cr
    ." Type replace-sun-nvram to replace them all." cr
  then
;

\ -------------------------------------------------------------------------
\ Commands
\ -------------------------------------------------------------------------

\ After the banner
: (nvram-note) ( -- )
  sun-nvram? 0= if exit then
  ." Using the settings of Sun's firmware, see .sun-nvram" cr
  h# 29d sun@ if ." Its nvramrc did not run." cr then
;

: no-sun-nvram? ( -- flag )
  sun-nvram? 0= dup if ." The NVRAM has no settings of Sun's firmware." cr then
;

: .sun-nvram ( -- )
  cr no-sun-nvram? if exit then
  sun-lost-list
;

: replace-sun-nvram ( -- )
  cr no-sun-nvram? if exit then
  sun-lost-list
  ." Replace the settings of Sun's firmware in the NVRAM [y/n]? "
  key dup emit cr upc [char] Y <> if ." Nothing was changed." cr exit then
  false to sun-nvram? sun-forget
  " (update-nvram)" $find if execute else 2drop then
;
