\ tag: device probing and console setup shared by the QEMU virt boards
\
\ The board defines the addresses first:
\   virt-fw-cfg       base address of the fw_cfg registers
\   virt-make-serial  creates the /serial node
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

:noname
  ."   Type 'help' for detailed information" cr
; DIAG-initializer

: qemu-virt-probe-devices ( -- )
  \ coreboot may already have added /serial
  " /serial" find-dev if drop else virt-make-serial then
  " /serial" find-dev if
    drop
    " /aliases" find-device
    " /serial" encode-string " serial" property
    " /serial" encode-string " ttya" property
  then

[IFDEF] CONFIG_DRIVER_FW_CFG
  " /" find-device
  new-device
    1 encode-int " mmio?" property
    1 encode-int " sel-be?" property
    virt-fw-cfg 8 + encode-int " address" property
    virt-fw-cfg encode-int " data-address" property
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
[THEN]

[IFDEF] CONFIG_DRIVER_CFI_FLASH
  \ The first bank is for the firmware, the second one for its settings
  " cfi-flash" " reg" " fdt-prop" evaluate if
    d# 32 = if
      " /" find-device
      new-device
        d# 20 + 4 decode-int nip nip encode-int " address" property
        4 encode-int " bank-width" property
        2 encode-int " device-width" property
        " cfi-flash" eval-fcode-module
      finish-device
    else
      drop
    then
  then
[THEN]

  set-memory-reg
  init-load-base

[IFDEF] CONFIG_DRIVER_PCI
  probe-pci-ecam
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
    " /serial" " input-device" $set-detected
    " /serial" " output-device" $set-detected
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
      " screen" " output-device" $set-detected
    then
  then
; SYSTEM-initializer

\ The settings from the flash replace the defaults
:noname
  " (arch-nvram-size)" $find if
    drop " (nvconf-init)" evaluate
  else
    2drop
  then
; SYSTEM-initializer

:noname
  " /serial" output
; CONSOLE-OUT-initializer

:noname
  " /serial" input
; CONSOLE-IN-initializer
