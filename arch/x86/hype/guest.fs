\ OF Hype virtual board. See COPYING for license details.
include config.fs

" /" find-device
new-device
  " memory" device-name
  external
  : open true ;
  : close ;
finish-device

new-device
  " cpus" device-name
  1 " #address-cells" int-property
  0 " #size-cells" int-property
  external
  : open true ;
  : close ;
  : decode-unit parse-hex ;
finish-device

new-device
  " ramdisk" device-name
  external
  : image ( -- addr size )
    " (ramdisk)" $find if execute else 2drop 0 0 then
  ;
  : open image nip 0<> ;
  : close ;
  : load ( addr -- size ) image dup >r rot swap move r> ;
finish-device
device-end

false value guest-autoboot?
0 value disk-base
0 value disk-irq
0 value net-base
0 value net-irq
0 value hvc-base
0 value hvc-irq

: virtio-node ( base irq -- )
  new-device
    " virtio" device-name
    " virtio,mmio" encode-string " compatible" property
    " interrupts" int-property
    dup encode-int h# 1000 encode-int encode+ " reg" property
    disk-base = if " hype-blk" eval-fcode-module then
  finish-device
;

: x86-probe-devices ( -- )
  " /" find-device
  disk-base if disk-base disk-irq virtio-node then
  net-base if net-base net-irq virtio-node then
  hvc-base if hvc-base hvc-irq virtio-node then
  new-device
    " serial" device-name
    " serial" device-type
    h# 3f8 encode-int 8 encode-int encode+ " reg" property
    h# 3f8 encode-int " address" property
    0 encode-int " mmio?" property
    " pc-serial" eval-fcode-module
    active-package get-package-path
  finish-device
  " /aliases" find-device
  encode-string " ttya" property
  device-end
;

:noname
  set-defaults
  guest-autoboot? if
    " true" " auto-boot?" $set-detected
    " boot" " boot-command" $set-detected
  else
    " false" " auto-boot?" $set-detected
  then
  " (linux-args)" $find if
    execute " boot-file" $set-detected
    " (ramdisk)" $find if execute nip else 2drop 0 then if
      " /ramdisk"
    else
      " disk:,\boot\vmlinuz"
    then " boot-device" $set-detected
  else 2drop then
  " memory" " /memory" preopen
  " mmu" " /cpus/@0" preopen
  " ttya" " input-device" $set-detected
  " ttya" " output-device" $set-detected
; SYSTEM-initializer

\ Yield only for blocking reads. key? and UART status stay nonblocking.
: guest-key ( -- ch )
  begin io-key? 0= while
    " (wait-key)" $find if execute else 2drop then
  repeat
  io-key
;

0 value guest-id
: guest-status ( -- ) ." [guest " guest-id (u.) type ." ] " ;
:noname
  ['] guest-key to key
  ['] guest-status to status
; DIAG-initializer
