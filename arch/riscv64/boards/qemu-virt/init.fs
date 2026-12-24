\ tag: QEMU RISC-V virt device probing and console setup
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

\ Default program load address: 64 MiB into RAM, above the firmware and its heap
s" 84000000" s" load-base" hex-config

:noname
  ."   Type 'help' for detailed information" cr
; DIAG-initializer

: make-openable ( path )
  find-dev if
    begin ?dup while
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
  device-end
;

: qemu-virt-probe-devices ( -- )
[IFDEF] CONFIG_DRIVER_PC_SERIAL
  \ Only create default NS16550A node if coreboot did not already add /serial
  " /serial" find-dev if
    drop
  else
    " /" find-device
    new-device
      " serial" device-name
      " serial" device-type
      " ns16550a" encode-string " compatible" property
      1 encode-int " mmio?" property
      h# 10000000 encode-int " address" property
      0 encode-int " reg-shift" property
      d# 3686400 encode-int " clock-frequency" property
      " pc-serial" eval-fcode-module
    finish-device
  then
  " /aliases" find-device
  " /serial" encode-string " serial" property
  " /serial" encode-string " ttya" property
[THEN]

[IFDEF] CONFIG_DRIVER_FW_CFG
  " /" find-device
  new-device
    1 encode-int " mmio?" property
    1 encode-int " sel-be?" property
    h# 10100008 encode-int " address" property
    h# 10100000 encode-int " data-address" property
    8 encode-int " dma-offset" property
    " fw_cfg" eval-fcode-module
  finish-device

[IFDEF] CONFIG_DRIVER_RAMFB
  " fw-cfg-find-file" $find if
    >r " etc/ramfb" r> execute if
      2drop
      " /" find-device
      new-device
        " ramfb" eval-fcode-module
      finish-device
    then
  else
    2drop
  then
[THEN]

  \ Populate /memory:reg from QEMU fw_cfg RAM size (fallback 128 MiB at 0x80000000)
  0 0
  " fw-cfg-read-i64" $find if
    >r 2drop h# 03 r> execute          ( ram-lo ram-hi )
  else
    2drop
  then
  2dup or 0= if 2drop h# 08000000 0 then
  swap >r >r                           ( R: ram-lo ram-hi )
  " /memory" find-device
  0 encode-int
  h# 80000000 encode-int encode+
  r> encode-int encode+
  r> encode-int encode+
  " reg" property
[THEN]

  device-end
;

:noname
  set-defaults
; PREPOST-initializer

:noname
  " memory" " /memory" preopen
  " /serial" find-dev if
    drop
    " /serial" " input-device" $setenv
    " /serial" " output-device" $setenv
  then
  " /ramfb" find-dev if
    drop
    " /aliases" find-device
    " /ramfb" encode-string " screen" property
    device-end
    0
    " fw-cfg-read-i16" $find if
      >r drop h# 04 r> execute
    else
      2drop
    then
    0= if
      " screen" " output-device" $setenv
    then
  then
; SYSTEM-initializer

:noname
  " /serial" output
; CONSOLE-OUT-initializer

:noname
  " /serial" input
; CONSOLE-IN-initializer
