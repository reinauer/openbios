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
device-end

: x86-probe-devices ( -- )
  " /" find-device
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
  " false" " auto-boot?" $set-detected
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
