\ What the sun4m machines need that start from our ROM, not from QEMU
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: set-clock ( mhz -- )
  " /" find-device
[IFDEF] CONFIG_MRCOFFEE
  ?dup 0= if d# 100 then
[THEN]
  ?dup if d# 1000000 * " clock-frequency" int-prop then
  device-end
;

[IFDEF] CONFIG_MRCOFFEE
\ This machine has no SCSI
" /iommu/sbus/espdma" find-package [IF] delete-device [THEN]
[THEN]

\ A PC keyboard answers to an echo, or tells that its test after the reset by
\ the driver is over
: pc-keyboard? ( virt -- flag )
  h# ee over rb!
  false swap                           ( flag virt )
  d# 700 0 do
    dup 4 + rb@ 1 and if
      dup rb@ drop nip true swap leave
    then
    1 ms
  loop
  d# 10 ms
  dup 4 + rb@ 1 and if dup rb@ drop then
  drop
;

: device-address ( path-str path-len -- virt true | false )
  find-dev 0= if false exit then
  " address" rot get-package-property if false exit then
  decode-int nip nip true
;

: rom-keyboard? ( -- flag )
  " /obio/8042" device-address if pc-keyboard? exit then
  " /obio/zs@0,0" device-address if 4 + sun-keyboard? exit then
  false
;

: device? ( dev-str dev-len name-str name-len -- flag )
  2swap ascii : left-parse-string 2swap 2drop $=
;

\ Without a choice by the user: the screen, if there is one with a keyboard,
\ or the serial port
: rom-set-console ( -- screen? )
[IFDEF] CONFIG_MRCOFFEE
  \ There is no disk
  boot-device " disk" $= if " net" " boot-device" $set-detected then
[THEN]
  output-device " screen" device? input-device " keyboard" device? and if
    0 " display" iterate-device-type 0<> dup if drop rom-keyboard? then
    0= if
      " ttya" 2dup " input-device" $set-detected
      " output-device" $set-detected
    then
  then
  output-device " screen" device?
;
