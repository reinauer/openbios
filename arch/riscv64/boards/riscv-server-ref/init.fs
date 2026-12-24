\ tag: QEMU RISC-V Server Platform Reference Board probing and console setup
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

: riscv-server-ref-probe-devices ( -- )
[IFDEF] CONFIG_DRIVER_PC_SERIAL
  " /" find-device
  new-device
    " serial" device-name
    " serial" device-type
    " ns16550a" encode-string " compatible" property
    0 encode-int h# 10000000 encode-int encode+
    0 encode-int encode+ h# 100 encode-int encode+ " reg" property
    1 encode-int " mmio?" property
    h# 10000000 encode-int " address" property
    0 encode-int " reg-shift" property
    d# 3686400 encode-int " clock-frequency" property
    " pc-serial" eval-fcode-module
  finish-device
  " /aliases" find-device
  " /serial" encode-string " serial" property
  " /serial" encode-string " ttya" property
[THEN]

  \ Populate /memory:reg from FDT RAM size at 0x80000000
  " (rvsp-ram-size)" $find if
    execute
  else
    2drop h# 08000000 0
  then
  swap >r >r                           ( R: ram-lo ram-hi )
  " /memory" find-device
  0 encode-int
  h# 80000000 encode-int encode+
  r> encode-int encode+
  r> encode-int encode+
  " reg" property

[IFDEF] CONFIG_DRIVER_PCI
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " pci" eval-fcode-module
  finish-device
  0 to my-self
  " /aliases" find-device
  " /pci" encode-string " pci" property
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
  " /pci/QEMU,VGA" find-dev if
    drop
    " /aliases" find-device
    " /pci/QEMU,VGA" encode-string " screen" property
    device-end
    " screen" " output-device" $setenv
  then
  " keyboard" find-dev if
    drop
    " keyboard" " input-device" $setenv
  then
; SYSTEM-initializer

:noname
  " screen" find-dev if
    drop " screen"
  else
    " /serial"
  then
  output
; CONSOLE-OUT-initializer

:noname
  " keyboard" find-dev if
    drop " keyboard"
  else
    " /serial"
  then
  input
; CONSOLE-IN-initializer
