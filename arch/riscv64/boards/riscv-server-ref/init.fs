\ tag: QEMU RISC-V Server Platform Reference Board probing and console setup
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

\ Fallback load address; init-load-base computes it once the RAM size is known
s" 82000000" s" load-base" hex-config

:noname
  ."   Type 'help' for detailed information" cr
; DIAG-initializer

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
  " (fdt-ram-size)" $find if execute else 2drop 0 0 then  ( ram-lo ram-hi )
  2dup or 0= if 2drop h# 08000000 0 then
  2dup h# 80000000 -rot init-load-base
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
