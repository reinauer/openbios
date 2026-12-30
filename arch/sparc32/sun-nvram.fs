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
0 value sun-nvram                      \ a copy, while the settings are read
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
;

\ -------------------------------------------------------------------------
\ Used by packages/nvram.fs
\ -------------------------------------------------------------------------

: (foreign-nvram) ( buf len -- flag )
  /sun-nvram < if drop false exit then
  to sun-nvram
  sun-settings? dup to sun-nvram? if
    /sun-nvram alloc-mem sun-nvram over /sun-nvram move to sun-nvram
  else
    0 to sun-nvram
  then
  sun-nvram?
;

: (import-nvram) ( -- )
  sun-nvram 0= if exit then
  sun-options
  sun-nvram /sun-nvram free-mem 0 to sun-nvram
;

: (keep-nvram?) ( -- flag )
  sun-nvram? dup stdin @ 0<> and if
    cr
    ." The NVRAM has the settings of Sun's firmware, this one is not stored." cr
    ." Type replace-sun-nvram to replace them all." cr
  then
;

: replace-sun-nvram ( -- )
  sun-nvram? 0= if ." The NVRAM has no settings of Sun's firmware." cr exit then
  false to sun-nvram?
  " (update-nvram)" $find if execute else 2drop then
;
