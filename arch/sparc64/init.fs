\ va>tte-data defer MMU virtual to physical address hook for Solaris
\ We need to make sure this is in the global wordlist
active-package 0 active-package!
defer va>tte-data
0 to va>tte-data
active-package!

:noname
  ."   Type 'help' for detailed information" cr
  \ ."   boot secondary slave cdrom: " cr
  \ ."    0 >  boot hd:2,\boot\vmlinuz root=/dev/hda2" cr
  ; DIAG-initializer

:noname
  set-defaults
; PREPOST-initializer

\ preopen device nodes (and store the ihandles under /chosen)
:noname
  " memory" " /memory" preopen

; SYSTEM-initializer

device-end

: rmap@    ( virt -- rmentry )
  drop 0
  ;

\ -------------------------------------------------------------------------
\ Device-tree probing and property setup (called from arch/sparc64/*.c)
\ -------------------------------------------------------------------------

: sparc64-probe-fw-cfg ( io-base -- )
  " /" find-device
  new-device
    0 encode-int " mmio?" property
    encode-int " io-base" property
    " fw_cfg" eval-fcode-module
  finish-device
  device-end
;

\ On a Sun, the alias cdrom means slice f. Boot blocks add a file name to
\ the path that they were started from, so the slice has to be part of it.
: sparc64-cdrom-alias ( -- )
  " /aliases" find-dev 0= if exit then >r
  " cdrom" r@ get-package-property 0= if
    decode-string 2swap 2drop          ( path-str path-len  R: phandle )
    2dup [char] : strchr 0= if
      " :f" 2swap here h# 200 + tmpstrcat drop
      encode-string " cdrom" r@ (property)
    else
      2drop
    then
  then
  r> drop
;

: sparc64-probe-pci ( -- )
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " pci" eval-fcode-module
  finish-device
  0 to my-self
  sparc64-cdrom-alias
;
