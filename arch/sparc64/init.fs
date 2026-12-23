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

: make-openable ( path )
  find-dev if
    begin ?dup while
      \ install trivial open and close methods
      dup active-package! is-open
      parent
    repeat
  then
;

: preopen ( chosen-str node-path )
  2dup make-openable

  " /chosen" find-device
  open-dev ?dup if
    encode-int 2swap property
  else
    2drop
  then
;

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

: sparc64-probe-pci ( -- )
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " pci" eval-fcode-module
  finish-device
  0 to my-self
;

: sparc64-init-memory-reg ( ram-hi ram-lo -- )
  >r >r
  " /chosen" find-device
  " /virtual-memory" open-dev encode-int " mmu" property
  " /memory" find-device
  0 encode-int
  0 encode-int encode+
  r> encode-int encode+
  r> encode-int encode+
  " reg" property
  device-end
;
