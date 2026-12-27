\ Minimal Open Firmware console on a reset-only hypervisor board.
include config.fs
" /" find-device
  2 " #address-cells" int-property
  2 " #size-cells" int-property
[IFDEF] CONFIG_PPC64
  " QEMU PowerNV POWER9"
[ELSE]
  " QEMU Niagara T1"
[THEN]
  encode-string " banner-name" property
new-device
  " memory" device-name
  " memory" device-type
  external
  : open true ;
  : close ;
finish-device
new-device
  " serial" device-name
  " serial" device-type
  external
  : open true ;
  : close ;
  : write ( buf len -- actual )
    dup >r bounds ?do i c@ " (uart-out)" evaluate loop r>
  ;
  : read ( buf len -- actual )
    0= if drop 0 exit then
    " (uart-in)" evaluate dup 0< if 2drop -2 exit then swap c! 1
  ;
finish-device
device-end
:noname set-defaults ; PREPOST-initializer
:noname
  " memory" " /memory" preopen
  " /serial" " input-device" $set-detected
  " /serial" " output-device" $set-detected
; SYSTEM-initializer
:noname " /serial" output ; CONSOLE-OUT-initializer
:noname " /serial" input ; CONSOLE-IN-initializer
