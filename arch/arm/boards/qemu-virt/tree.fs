\ tag: QEMU ARM 32-bit virt base Open Firmware device tree
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

" /" find-device
  1 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  " linux,dummy-virt" encode-string " compatible" property
  " QEMU ARM Virt" encode-string " model" property
  " QEMU ARM Virt" encode-string " banner-name" property

  external
  : open true ;
  : close ;

new-device
  " memory" device-name
  " memory" device-type
  external
  : open true ;
  : close ;
finish-device

new-device
  " cpus" device-name
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  external
  : open true ;
  : close ;
  : decode-unit parse-hex ;

  new-device
    " cpu" device-name
    " cpu" device-type
    0 encode-int " reg" property
    " arm,cortex-a15" encode-string " compatible" property
    external
    : open true ;
    : close ;
  finish-device
finish-device

device-end
