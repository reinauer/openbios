\ 7.4.10    Banner
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

defer builtin-logo
defer builtin-banner
0 value suppress-banner?

:noname
  (romlogo-64x64) h# 200
; to builtin-logo

create (builtin-banner-buf) d# 128 allot

: (bn-append) ( src slen dst -- dst+slen )
  2dup + >r
  swap move
  r>
;

:noname
  (builtin-banner-buf)
  s" OpenBIOS v" rot (bn-append)
  version rot (bn-append)
  s"  (" rot (bn-append)
  builddate rot (bn-append)
  s" )" rot (bn-append)
  (builtin-banner-buf) tuck -
; to builtin-banner

: suppress-banner ( -- )
  1 to suppress-banner?
;

: (.bn-dec) ( u -- )
  base @ >r decimal (u.) type r> base !
;

: (.bn-hex2) ( u -- )
  base @ >r hex h# ff and 0 <# # # #> type r> base !
;

: (.bn-hex8) ( u -- )
  base @ >r hex h# ffffffff and 0 <# # # # # # # # # #> type r> base !
;

: (.bn-mac) ( addr -- )
  d# 6 0 do
    dup i + c@ (.bn-hex2)
    i d# 5 < if ." :" then
  loop
  drop
;

0 value (bn-start-line)
0 value (bn-scrolls)

: (bn-cr) ( -- )
  line# #lines 1- >= if
    (bn-scrolls) 1+ to (bn-scrolls)
  then
  cr
;

: (banner-machine) ( -- str len )
  " /" find-dev 0= if 0 0 exit then
  >r
  " banner-name" r@ get-package-property 0= if
    decode-string 2swap 2drop
    dup 0> if r> drop exit then 2drop
  then
  " model" r@ get-package-property 0= if
    decode-string 2swap 2drop
    dup 0> if r> drop exit then 2drop
  then
  " name" r@ get-package-property 0= if
    decode-string 2swap 2drop
    dup 0> if
      2dup " /" strcmp 0<> if r> drop exit then
    then
    2drop
  then
  " compatible" r> get-package-property 0= if
    decode-string 2swap 2drop
    dup 0> if exit then 2drop
  then
  0 0
;

0 value (bn-cpu-cnt)
0 value (bn-cpu-name)
0 value (bn-cpu-nlen)
0 value (bn-cpu-freq)
0 value (bn-cpu-mhz)

: (banner-cpu-info) ( -- )
  0 to (bn-cpu-cnt)
  0 to (bn-cpu-name)
  0 to (bn-cpu-nlen)
  0 to (bn-cpu-freq)
  0 begin " cpu" iterate-device-type ?dup while
    (bn-cpu-cnt) 1+ to (bn-cpu-cnt)
    (bn-cpu-cnt) 1 = if
      dup " model" rot get-package-property 0= if
        decode-string 2swap 2drop to (bn-cpu-nlen) to (bn-cpu-name)
      else
        dup " name" rot get-package-property 0= if
          decode-string 2swap 2drop to (bn-cpu-nlen) to (bn-cpu-name)
        then
      then
      dup " clock-frequency" rot get-package-property 0= if
        decode-int nip nip to (bn-cpu-freq)
      then
    then
  repeat
  (bn-cpu-freq) 0= if
    " /" find-dev if
      " clock-frequency" rot get-package-property 0= if
        decode-int nip nip to (bn-cpu-freq)
      then
    then
  then
  (bn-cpu-freq) ?dup if
    0 d# 500000 0 d+ d# 1000000 um/mod nip
  else
    0
  then to (bn-cpu-mhz)
;

: (banner-keyboard?) ( -- flag )
  0 " keyboard" iterate-device-type ?dup if
    drop true exit
  then
  " /aliases" find-dev if
    " keyboard" rot get-package-property 0= if
      2drop true exit
    then
  then
  stdin @ ?dup if
    ihandle>phandle ?dup if
      " device_type" rot get-package-property 0= if
        decode-string 2swap 2drop
        " keyboard" strcmp 0= if true exit then
      then
    then
  then
  false
;

\ What is in the sockets, if the firmware can tell. Some of it is not in "reg".
: (memory-property) ( str len -- addr len true | false )
  " /memory" find-dev 0= if 2drop false exit then
  get-package-property 0=
;

0 value (bn-acells)
0 value (bn-scells)
0 value (bn-mem-mib)

: (banner-memory-mib) ( -- mib )
  " installed-size" (memory-property) if decode-int nip nip exit then
  " /" find-dev 0= if 0 exit then
  dup " #address-cells" rot get-package-property 0= if
    decode-int nip nip
  else
    d# 2
  then to (bn-acells)
  " #size-cells" rot get-package-property 0= if
    decode-int nip nip
  else
    d# 1
  then to (bn-scells)
  (bn-scells) 0<= if 0 exit then
  " /memory" find-dev 0= if 0 exit then
  " reg" rot get-package-property if 0 exit then
  0 to (bn-mem-mib)
  begin dup (bn-acells) (bn-scells) + d# 4 * >= while
    (bn-acells) 0 ?do decode-int drop loop
    (bn-scells) d# 1 = if
      decode-int d# 20 rshift
    else
      (bn-scells) d# 2 > if
        (bn-scells) d# 2 - 0 ?do decode-int drop loop
      then
      decode-int d# 12 lshift
      >r decode-int d# 20 rshift r> or
    then
    (bn-mem-mib) + to (bn-mem-mib)
  repeat
  2drop
  (bn-mem-mib)
;

: (banner-memory) ( mib -- )
  dup h# 3ff and if (.bn-dec) ." MB" else d# 10 rshift (.bn-dec) ." GB" then
  " memory-type" (memory-property) if
    decode-string 2swap 2drop ."  (" type ." )"
  then
  ."  memory installed"
;

: (bn-idprom) ( -- addr true | false )
  " /" find-dev 0= if false exit then
  " idprom" rot get-package-property if false exit then
  dup d# 16 >= if
    over c@ d# 1 = if
      drop true exit
    then
  then
  2drop false
;

\ The name of a processor may end with its speed, as in "CPU @ 1.20GHz"
: (bn-has-speed?) ( str len -- flag )
  dup 3 < if 2drop false exit then
  2 - bounds ?do
    i 3 " GHz" strcmp 0= if true unloop exit then
  loop
  false
;

: (net-property) ( phandle -- addr true | false )
  >r
  " local-mac-address" r@ get-package-property if
    " mac-address" r@ get-package-property if r> drop false exit then
  then
  r> drop
  6 = if true else drop false then
;

create (net-path) d# 128 allot

\ Some cards have to run before they can tell their address
: (net-address) ( phandle -- addr true | false )
  dup (net-property) if nip true exit then
  dup " address-from-card" rot get-package-property if drop false exit then
  2drop
  dup get-package-path d# 100 min (net-path) (bn-append)
  s" :address" rot (bn-append)
  (net-path) tuck - open-dev ?dup if close-dev then
  (net-property)
;

: (banner-net-and-id) ( indent -- )
  (bn-idprom) if
    (bn-cr) swap spaces
    ." Ethernet address " dup d# 2 + (.bn-mac)
    ." , Host ID: "
    dup 1+ c@ d# 24 lshift
    over d# 12 + c@ d# 16 lshift or
    over d# 13 + c@ d# 8 lshift or
    swap d# 14 + c@ or (.bn-hex8) ." ."
    exit
  then

  0 begin " network" iterate-device-type ?dup while
    dup (net-address) if
      (bn-cr) 2 pick spaces ." Ethernet address " (.bn-mac) ." ."
      2drop exit
    then
  repeat
  drop
;

: .version ( -- )
  builtin-banner type cr
;

: .enet-addr ( -- )
  0 begin " network" iterate-device-type ?dup while
    dup (net-address) if (.bn-mac) cr drop exit then
  repeat
  (bn-idprom) if
    d# 2 + (.bn-mac) cr exit
  then
  ." No network device found." cr
;

: (stdout-display?) ( -- flag )
  stdout @ ?dup 0= if false exit then
  ihandle>phandle " device_type" rot get-package-property if
    false exit
  then
  decode-string 2swap 2drop
  " display" strcmp 0=
;

: (banner-logo) ( -- addr len )
  oem-logo? if oem-logo exit then
  builtin-logo (card-logo?) if 2drop (sign-logo) h# 200 then
;

: (can-color-logo?) ( ih -- w h true | false )
  oem-logo? (card-logo?) or if drop false exit then
  depth-bits d# 8 < if drop false exit then
  >r
  (color-logo-info) 0= if r> drop false exit then
  2drop 2swap 2drop
  (logo-scale) * swap (logo-scale) * swap
  screen-width 0> if
    over screen-width > over screen-height > or if
      r> drop 2drop false exit
    then
  then
  s" draw-rectangle" r@ ihandle>phandle find-method 0= if
    r> drop 2drop false exit
  then drop
  depth-bits d# 8 = if
    s" set-colors" r@ ihandle>phandle find-method 0= if
      r> drop 2drop false exit
    then drop
  then
  r> drop true
;

\ Chromebooks have their serial number in the vital product data
: (banner-serial) ( indent -- )
  " serial_number" " vpd-find" $find 0= if 2drop 3drop exit then
  execute 0= if drop exit then         ( indent str len )
  rot >r
  (stdout-display?) if
    dup d# 11 + column# + #columns > if
      ." ," (bn-cr) r@ spaces
    else
      ." , "
    then
  else
    ." , "
  then
  r> drop
  ." Serial #" type ." ."
;

0 value (bn-line1?)
0 value (bn-cpu-shown?)

\ Render 3-line Sun OpenBoot style banner aligned to (bn-start-line)
: (banner-lines) ( indent -- )
  0 to (bn-line1?)
  0 to (bn-cpu-shown?)

  \ Line 1: <machine> (<cpu> <MHz> MHz), Keyboard Present | No Keyboard
  dup spaces
  (banner-machine) dup 0> if
    type
    true to (bn-line1?)
  else
    2drop
  then

  (banner-cpu-info)
  (bn-cpu-nlen) 0> (bn-cpu-mhz) 0> or if
    (bn-line1?) if space then
    ." ("
    (bn-cpu-cnt) 1 > if
      (bn-cpu-cnt) (.bn-dec) ."  x "
      true to (bn-cpu-shown?)
    then
    (bn-cpu-nlen) 0> if
      (bn-cpu-name) (bn-cpu-nlen) type
      true to (bn-cpu-shown?)
    then
    (bn-cpu-mhz) 0>
    (bn-cpu-name) (bn-cpu-nlen) (bn-has-speed?) 0= and if
      (bn-cpu-shown?) if space then
      (bn-cpu-mhz) (.bn-dec) ."  MHz"
    then
    ." )"
    true to (bn-line1?)
  then

  (bn-line1?) if ." , " then
  (banner-keyboard?) if
    ." Keyboard Present"
  else
    ." No Keyboard"
  then

  \ Line 2: <oem-banner | OpenBIOS v<ver> (<date>)>, <N>GB (<type>) memory installed[, Serial #<n>.]
  (bn-cr) dup spaces
  oem-banner? if oem-banner else builtin-banner then
  type
  (banner-memory-mib) ?dup if
    ." , " (banner-memory)
  then
  (bn-idprom) if
    ." , Serial #"
    dup d# 12 + c@ d# 16 lshift
    over d# 13 + c@ d# 8 lshift or
    swap d# 14 + c@ or (.bn-dec) ." ."
  else
    dup (banner-serial)
  then

  \ Line 3: Ethernet address <mac>[, Host ID: <hostid>].
  (banner-net-and-id)
;

: (banner-advance) ( logo-h -- )
  char-height 1 max >r
  r@ 1- + r> /
  (bn-start-line) +  1+                \ one empty line below the logo
  begin dup line# (bn-scrolls) + > while
    (bn-cr)
  repeat
  drop
  column# 0<> if (bn-cr) then
;

: banner ( -- )
  suppress-banner
  stdout @ ?dup 0= if exit then

  (stdout-display?) if
    dup (can-color-logo?) if
      ( ihandle logo-w logo-h )
      swap char-width 1 max tuck 1- + swap / d# 2 +
      column# 0<> if cr then
      line# to (bn-start-line)
      0 to (bn-scrolls)
      (banner-lines)
      (banner-advance)
      (bn-start-line) (bn-scrolls) - 0 max
      swap fb8-draw-color-logo-at drop
      exit
    then

    dup ihandle>phandle " draw-logo" rot find-method if
      ( ihandle xt )
      \ Compute text indent and vertical clearance for 64x64 logo
      d# 64 char-width 1 max tuck 1- + swap / d# 2 +
      column# 0<> if cr then
      line# to (bn-start-line)
      0 to (bn-scrolls)
      (banner-lines)
      d# 64 (banner-advance)

      \ Blit the 64x64 logo after text so spaces never overwrite logo pixels
      ( ihandle xt )
      swap >r >r
      (bn-start-line) (bn-scrolls) - 0 max
      (banner-logo) h# 200 = if
        d# 64 d# 64 r> r> call-package
      else
        r> r> 2drop 2drop
      then
      exit
    then
  then

  drop
  column# 0<> if cr then
  0 to (bn-start-line)
  0 to (bn-scrolls)
  0 (banner-lines) cr
;
