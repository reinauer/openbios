\ tag: nvram config handling
\ 
\ this code implements IEEE 1275-1994 ch. 7.4.4
\ 
\ Copyright (C) 2026 Stefan Reinauer
\ Copyright (C) 2003, 2004 Samuel Rydh
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

struct ( config )
  2 cells field >cf.name
  2 cells field >cf.default            \ 0 -1 if no default
  /n field >cf.check-xt
  /n field >cf.exec-xt
  /n field >cf.next
  /n field >cf.flags                   \ bit 0: raw binary bytes (no trailing NUL)
                                       \ bit 1: not changed by set-defaults
                                       \ bit 2: default found by the firmware
  /n field >cf.maxlen                  \ maximum byte length for nodefault-bytes
constant config-info.size

0 value config-root
0 value nvram-loading?

: (flush-nvram) ( -- )
  nvram-loading? if exit then
  s" (update-nvram)" $find if
    execute
  else
    2drop
  then
;

\ --------------------------------------------------------
\ config handling
\ --------------------------------------------------------

\ These are not shown
: (secret-config?) ( name-str len -- flag )
  2dup s" security-password" strcmp 0= -rot s" wifi-key" strcmp 0= or
;

: find-config ( name-str len -- 0|configptr )
  config-root
  begin ?dup while
    -rot
    2dup 4 pick >cf.name 2@
    strcmp 0= if
      2drop exit
    then
    rot >cf.next @
  repeat
  2drop 0
;

: is-config-word ( configp -- )
  dup >cf.name 2@ $create ,
  does> @
    dup >cf.name 2@
    s" /options" find-dev if
      get-package-property if 0 -1 then
      ( configp prop-str prop-len )
      \ drop trailing zero for string-encoded configs (not raw bytes)
      2 pick >cf.flags @ 1 and 0= if
        dup 0> if 1- then
      then
    else
      2drop 0 -1
    then
    \ use default value if property is missing
    dup 0< if 2drop dup >cf.default 2@ then
    \ no default value, use empty string
    dup 0< if 2drop 0 0 then
    
    rot >cf.exec-xt @ execute
;

: new-config ( name-str name-len -- configp )
  2dup find-config ?dup if
    nip nip
    0 -1 2 pick >cf.default 2!
    0 2 pick >cf.flags !
    0 2 pick >cf.maxlen !
  else
    dict-strdup
    here config-info.size allot
    dup config-info.size 0 fill
    config-root over >cf.next !
    dup to config-root
    dup >r >cf.name 2! r>
    dup is-config-word
  then
  ( configp )
;

: config-default ( str len configp --  )
  -rot
  dup 0> if dict-strdup then
  rot >cf.default 2!
;

: no-conf-def ( configp --  )
  0 -1
;

\ --------------------------------------------------------
\ config types
\ --------------------------------------------------------

: exec-str-conf ( str len -- str len )
  \ trivial
;
: check-str-conf ( str len -- str len valid? )
  \ nothing
  true
;

: str-config ( def-str len name len -- )
  new-config >r
  ['] exec-str-conf r@ >cf.exec-xt !
  ['] check-str-conf r@ >cf.check-xt !
  r> config-default
;

\ ------------------------------------------------------------

: (parse-digits) ( str len base -- n true | false )
  base @ >r base !
  dup 0<= if 2drop r> base ! false exit then
  0 -rot bounds ?do
    i c@ base @ digit 0= if
      2drop unloop r> base ! false exit
    then
    swap base @ * +
  loop
  r> base ! true
;

\ Parse signed decimal integer (or 0x.../h#... hex)
: (parse-int) ( str len -- n true | false )
  dup 0<= if 2drop false exit then
  0 >r
  over c@ ascii - = if
    r> drop -1 >r
    1 /string
    dup 0<= if r> drop 2drop false exit then
  else
    over c@ ascii + = if
      1 /string
      dup 0<= if r> drop 2drop false exit then
    then
  then
  dup 2 > if
    over c@ ascii 0 = if
      over 1+ c@ upc ascii X = if
        2 /string d# 16 (parse-digits)
        if r> if negate then true else r> drop false then
        exit
      then
    then
  then
  dup 2 > if
    over c@ upc ascii H = if
      over 1+ c@ ascii # = if
        2 /string
        begin dup 0> if over c@ bl = else false then while 1 /string repeat
        d# 16 (parse-digits)
        if r> if negate then true else r> drop false then
        exit
      then
    then
  then
  d# 10 (parse-digits)
  if r> if negate then true else r> drop false then
;

\ Parse signed hexadecimal integer (supporting -1 and optional 0x)
: (parse-hex-int) ( str len -- n true | false )
  dup 0<= if 2drop false exit then
  0 >r
  over c@ ascii - = if
    r> drop -1 >r
    1 /string
    dup 0<= if r> drop 2drop false exit then
  then
  dup 2 > if
    over c@ ascii 0 = if
      over 1+ c@ upc ascii X = if
        2 /string
      then
    then
  then
  d# 16 (parse-digits)
  if r> if negate then true else r> drop false then
;

: exec-int-conf ( str len -- value )
  (parse-int) 0= if 0 then
;
: check-int-conf ( str len -- str len valid? )
  2dup (parse-int) if drop true else false then
;

: int-config ( def-str len name len -- )
  new-config >r
  ['] exec-int-conf r@ >cf.exec-xt !
  ['] check-int-conf r@ >cf.check-xt !
  r> config-default
;

: exec-hex-conf ( str len -- value )
  (parse-hex-int) 0= if 0 then
;
: check-hex-conf ( str len -- str len valid? )
  2dup (parse-hex-int) if drop true else false then
;

: hex-config ( def-str len name len -- )
  new-config >r
  ['] exec-hex-conf r@ >cf.exec-xt !
  ['] check-hex-conf r@ >cf.check-xt !
  r> config-default
;

\ ------------------------------------------------------------

: exec-secmode-conf ( str len -- n )
  2dup s" command" strcmp 0= if 2drop 1 exit then
  2dup s" full" strcmp 0= if 2drop 2 exit then
  2drop 0
;
: check-secmode-conf ( str len -- str len valid? )
  2dup s" none" strcmp 0= if true exit then
  2dup s" command" strcmp 0= if true exit then
  2dup s" full" strcmp 0= if true exit then
  false
;

: secmode-config ( def-str len name len -- )
  new-config >r
  ['] exec-secmode-conf r@ >cf.exec-xt !
  ['] check-secmode-conf r@ >cf.check-xt !
  r> config-default
;

\ ------------------------------------------------------------

: exec-bool-conf ( str len -- value )
  2dup s" true" strcmp 0= if 2drop true exit then
  2dup s" false" strcmp 0= if 2drop false exit then
  2dup s" TRUE" strcmp 0= if 2drop true exit then
  2dup s" FALSE" strcmp 0= if 2drop false exit then
  parse-hex 0<>
;

: check-bool-conf ( name len -- str len valid? )
  2dup s" true" strcmp 0= if true exit then
  2dup s" false" strcmp 0= if true exit then
  2dup s" TRUE" strcmp 0= if 2drop s" true" true exit then
  2dup s" FALSE" strcmp 0= if 2drop s" false" true exit then
  false
;

: bool-config ( def-str len name len -- )
  new-config >r
  ['] exec-bool-conf r@ >cf.exec-xt !
  ['] check-bool-conf r@ >cf.check-xt !
  r> config-default
;


\ --------------------------------------------------------
\ 7.4.4    Nonvolatile memory
\ --------------------------------------------------------

: ($setenv)    ( data-addr data-len name-str name-len -- )
  2dup find-config ?dup if
    >r 2swap r>
    ( name len data len configptr )
    dup >cf.flags @ 1 and if
      >cf.maxlen @ over u< abort" Value exceeds maximum length."
      encode-bytes 2swap
      s" /options" find-package drop
      encode-property exit
    then
    >cf.check-xt @ execute
    0= abort" Invalid value."
    2swap
  else
    \ create string config type
    2dup no-conf-def 2swap str-config
  then

  2swap encode-string 2swap
  s" /options" find-package drop
  encode-property
;

: $setenv    ( data-addr data-len name-str name-len -- )
  2dup s" security-mode" strcmp 0= if
    s" (security-reset)" $find if execute else 2drop then
  then
  ($setenv)
  (flush-nvram)
;

\ A running system changes a setting, for example with the program eeprom
: $set-option    ( data-addr data-len name-str name-len -- ok? )
  2dup find-config ?dup 0= if 2drop 2drop false exit then
  >cf.flags @ 1 and 0= if
    \ A string comes with the 0 at its end
    2swap dup if 2dup + 1- c@ 0= if 1- then then 2swap
  then
  ['] $setenv catch if 2drop 2drop false else true then
;

\ Set what the firmware found out itself, such as the console of this machine.
\ It becomes the default, and is not stored unless the user changes it.
: $set-detected    ( data-addr data-len name-str name-len -- )
  2dup find-config ?dup if
    >r 2over r@ config-default
    r@ >cf.flags @ 4 or r> >cf.flags !
  then
  $setenv
;

: (nvram-trim) ( str len -- str' len' )
  begin dup 0> if over c@ bl <= else false then while 1 /string repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while 1- repeat
;

: setenv    ( "nv-param< >new-value<eol>" -- )
  parse-word dup 0= abort" Missing parameter name."
  linefeed parse (nvram-trim)
  2swap $setenv
;
  
: (printenv-one) ( configptr -- )
  dup >cf.name 2@
  2dup type
  dup d# 24 swap - 1 max spaces
  2dup (secret-config?) if
    2drop
    s" ********"
  else
    s" /options" find-dev if
      get-package-property if
        0 0
      else
        2 pick >cf.flags @ 1 and if
          2drop s" <binary>"
        else
          dup 0> if 2dup + 1- c@ 0= if 1- then then
        then
      then
    else
      2drop 0 0
    then
  then
  dup >r type
  d# 30 r> - 1 max spaces
  dup >cf.flags @ 1 and if
    drop s" <binary>" type
  else
    >cf.default 2@ dup 0>= if
      type
    else
      2drop
    then
  then
  cr
;

: (printenv-all) ( configptr -- )
  ?dup if
    dup >cf.next @ recurse
    (printenv-one)
  then
;

: printenv    ( "{param-name}<eol>" -- )
  parse-word dup if
    2dup (secret-config?) if
      " /options" find-dev if
        2 pick 2 pick rot get-package-property 0= if
          2drop type ."  = ********" cr
        else
          type ." : no such parameter." cr
        then
      else
        2drop
      then
      exit
    then
    " /options" find-dev if
      2 pick 2 pick rot get-package-property 0= if
        2swap type ."  = "
        dup if
          2dup + 1- c@ 0= if 1- then
        then
        type cr
      else
        type ." : no such parameter." cr
      then
    else
      2drop
    then
    exit
  then
  2drop

  cr
  ." Variable Name           Value                          Default Value" cr
  config-root (printenv-all)
;

: (set-default) ( configptr -- )
    dup >cf.flags @ 2 and if drop exit then
    dup >cf.default 2@ dup 0>= if
      rot >cf.name 2@ ($setenv)
    else
      \ no default value: remove any stored /options property
      2drop >cf.name 2@
      s" /options" find-dev if
        (delete-property)
      else
        2drop
      then
    then
;

: set-default    ( "param-name<eol>" -- )
  linefeed parse (nvram-trim)
  find-config ?dup if
    dup >cf.name 2@ s" security-mode" strcmp 0= if
      s" (security-reset)" $find if execute else 2drop then
    then
    (set-default)
    (flush-nvram)
  else
    ." No such parameter." -2 throw
  then
;
  
: set-defaults    ( -- )
  s" (security-reset)" $find if execute else 2drop then
  config-root
  begin ?dup while
    dup (set-default)
    >cf.next @
  repeat
  (flush-nvram)
;

: nodefault-bytes    ( maxlen "new-name< >" -- )
  parse-word dup 0= abort" Missing parameter name."
  new-config >r
  no-conf-def r@ config-default
  ['] exec-str-conf r@ >cf.exec-xt !
  ['] check-str-conf r@ >cf.check-xt !
  1 r@ >cf.flags !
  r> >cf.maxlen !
;


\ --------------------------------------------------------
\ initialize config from nvram
\ --------------------------------------------------------

\ CHRP format (array of null-terminated strings, "variable=value")
: nvram-load-configs ( data len -- )
  dup 0<= if 2drop exit then
  over 0= if 2drop exit then
  true to nvram-loading?
  begin dup 0> while
    over c@ 0= if
      2drop
      false to nvram-loading?
      exit
    then
    2dup 0 strchr ?dup 0= if
      \ Non-NUL-terminated or truncated buffer: stop safely
      2drop
      false to nvram-loading?
      exit
    then
    ( data rem nul-ptr )
    2 pick -                            ( data rem entry-len )
    >r
    over r@                             ( data rem data entry-len R: entry-len )
    2dup ascii = strchr if
      ascii = left-split
      ['] ($setenv) catch if
        2drop 2drop
      then
    else
      2drop
    then
    r> 1+                               ( data rem advance )
    /string
  repeat
  2drop
  false to nvram-loading?
;

: (nvram-store-one) ( buf len str len -- buf len success? )
  swap >r
  2dup < if r> 2drop false exit then
  ( buf len strlen R: str )
  swap over - r> swap >r -rot
  ( str buf strlen R: res_len )
  2dup + >r move r> r> true
;

: (detected?) ( configptr ph -- flag )
  over >cf.flags @ 4 and 0= if 2drop false exit then
  >r dup >cf.default 2@ rot >cf.name 2@ r>
  get-package-property if 2drop false exit then
  dup if 1- then
  strcmp 0=
;

: (make-configstr) ( configptr ph -- str len )
  2dup (detected?) if 2drop 0 0 exit then
  >r
  dup >cf.flags @ 1 and if
    r> 2drop 0 0 exit
  then
  >cf.name 2@
  2dup r> get-package-property if
    2drop 0 0 exit
  else
    dup if 1- then
  then
  ( name len value-str len )
  2swap s" =" 2swap
  pocket tmpstrcat tmpstrcat drop
  2dup + 0 swap c!
  1+
;

: nvram-store-configs ( data len -- )
  2 - \ make room for two trailing zeros

  s" /options" find-dev 0= if 2drop exit then
  >r
  config-root
  ( data len configptr R: phandle )
  begin ?dup while
    r@ over >r (make-configstr)
    ( buf len val len R: configptr phandle )
    dup 0> if
      (nvram-store-one) drop
    else
      2drop
    then
    r> >cf.next @
  repeat
  \ null terminate
  2 + 0 fill
  r> drop
;


: no-reset-config ( name-str name-len -- )
  find-config ?dup if
    dup >cf.flags @ 2 or swap >cf.flags !
  then
;

\ --------------------------------------------------------
\ NVRAM variables
\ --------------------------------------------------------
\ fcode-debug? input-device output-device
s" true"     s" auto-boot?"           bool-config   \ 7.4.3.5
s" 2000"     s" auto-boot-timeout"     int-config    \ milliseconds, for start-os
[IFDEF] CONFIG_PPC
s" boot"     s" boot-command"         str-config    \ 7.4.3.5
[ELSE]
[IFDEF] CONFIG_SPARC32
s" boot"     s" boot-command"         str-config
[ELSE]
[IFDEF] CONFIG_SPARC64
s" boot"     s" boot-command"         str-config
[ELSE]
s" start-os" s" boot-command"         str-config
[THEN]
[THEN]
[THEN]
s" "         s" boot-file"            str-config    \ 7.4.3.5
s" false"    s" diag-switch?"         bool-config   \ 7.4.3.5
no-conf-def  s" diag-device"          str-config    \ 7.4.3.5
no-conf-def  s" diag-file"            str-config    \ 7.4.3.5
s" false"    s" fcode-debug?"         bool-config   \ 7.7
s" "         s" nvramrc"              str-config    \ 7.4.4.2
s" false"    s" oem-banner?"          bool-config
s" "         s" oem-banner"           str-config  
s" false"    s" oem-logo?"            bool-config
d# 512 nodefault-bytes oem-logo
s" false"    s" use-nvramrc?"         bool-config   \ 7.4.4.2
s" keyboard" s" input-device"         str-config    \ 7.4.5
s" screen"   s" output-device"        str-config    \ 7.4.5
s" 80"       s" screen-#columns"      int-config    \ 7.4.5
s" 24"       s" screen-#rows"         int-config    \ 7.4.5
s" 1"        s" selftest-#megs"       int-config
s" none"     s" security-mode"        secmode-config \ 7.4.6
s" "         s" security-password"    str-config     \ 7.4.6
s" 0"        s" security-#badlogins"   int-config     \ 7.4.6
s" security-mode"       no-reset-config
s" security-password"   no-reset-config
s" security-#badlogins" no-reset-config
[IFDEF] CONFIG_EFI
s" false"    s" secure-boot?"         bool-config    \ for UEFI programs
s" secure-boot?"        no-reset-config
s" "         s" android-key"          str-config     \ see packages/android.fs
s" android-key"         no-reset-config
[THEN]

\ --- devices ---
s" -1"       s" pci-probe-mask"       hex-config
s" 0,1,2,3,4,5,6,7,8,9,a,b,c,d,e,f,10,11,12,13,14,15,16,17,18,19,1a,1b,1c,1d,1e,1f" s" pci-probe-list" str-config
s" false"    s" default-mac-address"  bool-config
s" false"    s" local-mac-address?"   bool-config
s" false"    s" skip-netboot?"        bool-config
s" "         s" netboot-file"         str-config    \ [server,]file
[IFDEF] CONFIG_EFI
\ A program from the internet for the boot menu. HTTP does not protect it, see
\ forth/packages/http.fs for how to give its hash.
[IFDEF] CONFIG_AMD64
s" http://boot.netboot.xyz/ipxe/netboot.xyz-snp.efi" s" netboot-url" str-config
[ELSE] [IFDEF] CONFIG_ARM64
s" http://boot.netboot.xyz/ipxe/netboot.xyz-arm64-snp.efi" s" netboot-url" str-config
[ELSE]
s" "         s" netboot-url"          str-config
[THEN] [THEN]
[THEN]
s" true"     s" scroll-lock"          bool-config

[IFDEF] CONFIG_PPC
\ ---- PPC ----
\ Mac OS X reads and writes the addresses as well, and takes a number
\ without 0x for decimal
s" false"    s" little-endian?"       bool-config
s" false"    s" real-mode?"           bool-config
s" -1"       s" real-base"            int-config
s" -1"       s" real-size"            int-config
s" 0x4000000" s" load-base"           int-config
s" -1"       s" virt-base"            int-config
s" -1"       s" virt-size"            int-config
s" true"     s" vga-ndrv?"            bool-config
[THEN]

[IFDEF] CONFIG_X86
\ ---- X86 ----
s" true"     s" little-endian?"       bool-config
s" 400000"   s" load-base"            hex-config
[THEN]

[IFDEF] CONFIG_SPARC32
\ ---- SPARC32 ----
s" 4000"     s" load-base"            hex-config
s" 0123"     s" sbus-probe-list"      str-config
s" true"     s" tpe-link-test?"        bool-config
s" 9600,8,n,1,-" s" ttya-mode"         str-config
s" true"     s" ttya-ignore-cd"        bool-config
s" false"    s" ttya-rts-dtr-off"      bool-config
s" 9600,8,n,1,-" s" ttyb-mode"         str-config
s" true"     s" ttyb-ignore-cd"        bool-config
s" false"    s" ttyb-rts-dtr-off"      bool-config
[THEN]

[IFDEF] CONFIG_SPARC64
\ ---- SPARC64 ----
s" 4000"     s" load-base"            hex-config
s" false"    s" little-endian?"       bool-config
[THEN]

\ --- ??? ---
s" "         s" boot-screen"          str-config
s" "         s" boot-script"          str-config
s" false"    s" use-generic?"         bool-config
s" disk"     s" boot-device"          str-config    \ 7.4.3.5
s" "         s" boot-args"            str-config    \ ???

\ defers
['] fcode-debug? to _fcode-debug?
['] diag-switch? to _diag-switch?

\ Hack for load-base: it seems that some Sun bootloaders try
\ and execute "<value> to load-base" which will only work if
\ load-base is value. Hence we redefine load-base here as a
\ value using its normal default.
[IFDEF] CONFIG_SPARC64
load-base value load-base
[THEN]
[IFDEF] CONFIG_X86
load-base value load-base
[THEN]

: release-load-area
    drop
;
