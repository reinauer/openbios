\ Words that the sparc32 and sparc64 ports share
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on the C code in arch/sparc32/openbios.c and arch/sparc64/openbios.c
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: int-prop ( n name-str name-len -- )
  rot encode-int 2swap property
;

: string-prop ( str len name-str name-len -- )
  2swap encode-string 2swap property
;

\ A property that says yes by being there
: flag-prop ( name-str name-len -- )
  0 0 2swap string-prop
;

\ On a Sun, the alias cdrom means the slice with the boot block for this kind
\ of machine: c for sun4c, d for sun4m, e for sun4d, f for sun4u. Boot blocks
\ add a file name to the path that they were started from, so the slice has to
\ be part of it.
: sun-cdrom-alias ( slice$ -- )
  " /aliases" find-dev 0= if 2drop exit then >r
  " cdrom" r@ get-package-property 0= if
    decode-string 2swap 2drop          ( slice$ path$  R: phandle )
    2dup [char] : strchr 0= if
      here h# 200 + tmpstrcat drop
      encode-string " cdrom" r@ (property)
    else
      2drop 2drop
    then
  else
    2drop
  then
  r> drop
;

\ The fw_cfg driver defines its words when it is probed
: cfg-read ( cmd addr len -- )
  " fw-cfg-read" $find 0= abort" no fw_cfg" execute
;

: cfg-w@ ( cmd -- u16 )
  " fw-cfg-read-i16" $find 0= abort" no fw_cfg" execute
;

: .freezing ( -- )
  ." , freezing" cr
  begin again
;

\ Read the UUID of the machine from fw_cfg into the property /uuid
: .uuid ( addr -- )
  base @ >r hex
  ." UUID: "
  d# 16 0 do
    i 4 = i 6 = or i 8 = or i d# 10 = or if ." -" then
    dup i + c@ <# u# u# u#> type
  loop
  drop cr
  r> base !
;

: sparc-set-uuid ( -- )
  " /" find-device
  h# 2 d# 16 alloc-mem                 ( cmd addr )
  tuck d# 16 cfg-read               ( addr )
  dup .uuid
  dup d# 16 encode-bytes " uuid" property
  d# 16 free-mem
  device-end
;

\ Use the serial port without a display, or if QEMU runs with -nographic
: sparc-set-console ( -- screen? )
  h# 4 cfg-w@ h# ff and 0=
  0 " display" iterate-device-type 0<> and
  dup if
    " keyboard" " input-device" $setenv
    " screen" " output-device" $setenv
  else
    " ttya" " input-device" $setenv
    " ttya" " output-device" $setenv
  then
;
