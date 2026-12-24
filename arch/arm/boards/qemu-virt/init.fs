\ tag: QEMU ARM 32-bit virt addresses for arch/common/qemu-virt.fs
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

\ Fallback load address; init-load-base computes it from the memory map
s" 42000000" s" load-base" hex-config

h# 09020000 constant virt-fw-cfg

: virt-make-serial ( -- )
[IFDEF] CONFIG_DRIVER_PL011
  " /" find-device
  new-device
    " serial" device-name
    " serial" device-type
    h# 09000000 encode-int " address" property
    d# 24000000 encode-int " clock-frequency" property
    " pl011" eval-fcode-module
  finish-device
[THEN]
;
