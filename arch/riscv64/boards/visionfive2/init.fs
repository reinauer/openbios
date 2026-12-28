\ tag: StarFive VisionFive 2 serial console and preconfigured PCIe
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

s" 42000000" s" load-base" hex-config

\ The memory is for the picture, and its size is 0 if there is no display
: visionfive2-probe-devices ( address size -- )
  " /" find-device
  new-device
    " serial" device-name
    " serial" device-type
    " starfive,jh7110-uart" encode-string " snps,dw-apb-uart" encode-string
    encode+ " compatible" property
    0 encode-int h# 10000000 encode-int encode+
    0 encode-int encode+ h# 10000 encode-int encode+ " reg" property
    1 encode-int " mmio?" property
    h# 10000000 encode-int " address" property
    4 encode-int " reg-io-width" property
    2 encode-int " reg-shift" property
    d# 24000000 encode-int " clock-frequency" property
    d# 32 encode-int " interrupts" property
    d# 115200 encode-int " baud" property
    " pc-serial" eval-fcode-module
  finish-device
  " /aliases" find-device
  " /serial" encode-string " serial" property
  " /serial" encode-string " ttya" property

[IFDEF] CONFIG_DRIVER_JH7110_DISPLAY
  ?dup if
    " /" find-device
    new-device
      swap encode-int rot encode-int encode+ " frame-memory" property
      " jh7110-display" eval-fcode-module
    finish-device
  else
    drop
  then
[ELSE]
  2drop
[THEN]

  set-memory-reg
  init-load-base
[IFDEF] CONFIG_DRIVER_PCI
  \ Only a generic host with assigned windows is ready for enumeration.
  probe-pci-ecam
  fdt-pic-node if
    " /serial" find-device
    fdt-pic-node encode-int " interrupt-parent" property
  then
[THEN]
  device-end
;

:noname set-defaults ; PREPOST-initializer

:noname
  " memory" " /memory" preopen
  " /serial" " input-device" $set-detected
  " /serial" " output-device" $set-detected
  \ With a monitor, use it and the serial port
  " /aliases" find-device
  0 " display" iterate-device-type ?dup if
    get-package-path encode-string " screen" property
    " screen,ttya" " output-device" $set-detected
    " keyboard" active-package get-package-property 0= if
      2drop " keyboard,ttya" " input-device" $set-detected
    then
  then
  device-end
; SYSTEM-initializer

:noname " /serial" output ; CONSOLE-OUT-initializer
:noname " /serial" input ; CONSOLE-IN-initializer
