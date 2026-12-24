\ tag: QEMU RISC-V virt addresses for arch/common/qemu-virt.fs
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

\ Fallback load address; init-load-base computes it from the memory map
s" 82000000" s" load-base" hex-config

h# 10100000 constant virt-fw-cfg

: virt-make-serial ( -- )
[IFDEF] CONFIG_DRIVER_PC_SERIAL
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
[THEN]
;
