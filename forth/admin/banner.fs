\ 7.4.10    Banner

defer builtin-logo
defer builtin-banner
0 value suppress-banner?

:noname
  (romlogo-64x64) h# 200
; to builtin-logo

:noname
  builddate s"  built on " version s" OpenBIOS v" pocket
  tmpstrcat tmpstrcat tmpstrcat drop
; to builtin-banner

: suppress-banner ( -- )
  1 to suppress-banner?
;

: (banner-machine) ( -- str len )
  " /" find-dev if
    dup " banner-name" rot get-package-property 0= if
      rot drop decode-string 2swap 2drop exit
    then
    " model" rot get-package-property 0= if
      decode-string 2swap 2drop exit
    then
  then
  0 0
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
  oem-logo? if oem-logo else builtin-logo then
;

: (banner-lines) ( indent -- )
  \ Line 1: machine banner-name / model (if present)
  (banner-machine) dup if
    cr 2 pick spaces type
  else
    2drop
  then

  \ Line 2: OEM banner or OpenBIOS version + build date
  cr dup spaces
  oem-banner? if oem-banner else builtin-banner then
  type

  \ Line 3: standard subtitle (when not overridden by oem-banner)
  oem-banner? 0= if
    cr dup spaces
    ." IEEE 1275-1994 Open Firmware"
  then
  drop
;

: banner ( -- )
  suppress-banner
  stdout @ ?dup 0= if exit then

  (stdout-display?) if
    dup ihandle>phandle " draw-logo" rot find-method if
      ( ihandle xt )
      \ Compute text indent and vertical clearance for 64x64 logo
      d# 64 char-width 1- + char-width / 2 +
      (banner-lines)

      \ Advance cursor cleanly below the 64x64 logo
      d# 64 char-height 1- + char-height /
      begin dup line# > while
        cr
      repeat
      drop cr

      \ Blit the 64x64 logo at top-left (line# = 0)
      ( ihandle xt )
      swap >r >r
      0 (banner-logo) h# 200 = if
        d# 64 d# 64 r> r> call-package
      else
        r> r> 2drop 2drop
      then
      exit
    then
  then

  drop
  0 (banner-lines) cr
;
