\ Devices of the sun4d machines
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: sun4d? ( -- flag )
  sparc32-id d# 96 >=
;

: delete-node ( path-str path-len -- )
  find-package if delete-device then
;

\ -------------------------------------------------------------------------
\ Boot bus
\ -------------------------------------------------------------------------

: bootbus-map ( offset size -- virt )
  h# f swap " (ofmem-map-io)" evaluate
;

: bootbus-device ( offset size name-str name-len -- )
  new-device device-name
  >r 1 r> reg
;

\ With registers that stay mapped
: bootbus-device-mapped ( offset size name-str name-len -- virt )
  2over 2>r bootbus-device 2r> bootbus-map
  dup " address" int-prop
;

: bootbus-zs ( offset slave keyboard? -- )
  rot 8 " zs" bootbus-device-mapped drop
  " serial" device-type
  if " keyboard" flag-prop then
  " slave" int-prop
  d# 12 encode-int 0 encode-int encode+ " intr" property
  d# 12 " interrupts" int-prop
  " port-a-ignore-cd" flag-prop
  " port-b-ignore-cd" flag-prop
  " escc" eval-fcode-module
  finish-device
;

: bootbus-eeprom ( -- )
  h# 280000 h# 2000 " eeprom" bootbus-device-mapped
  " mk48t08" model
  1 " mmio?" int-prop
  1 " idprom?" int-prop
  " m48t59" eval-fcode-module
  finish-device
  " /" find-device
  h# 1fd8 + d# 32 encode-bytes " idprom" property
;

: sun4d-alias ( path-str path-len name-str name-len -- )
  " /aliases" find-device string-prop
;

: sun4d-reset-all ( -- )
  h# 01c00000 h# f h# 1000 " (ofmem-map-io)" evaluate
  2 swap h# c04 + rl!
;

\ The level 14 timer comes every 10 ms and counts the time. The PSR
\ keeps the other levels away from us. The cache controller only stops 10 and
\ 12, the second timer and the serial ports. It has to let the others pass:
\ Linux does not turn on the levels 13 and 15, for messages between the CPUs,
\ and takes the wrong CPU for those of the SBus.
: sun4d-timer ( -- )
  h# 1400 h# 01f00000 h# f h# 1000 " (ofmem-map-io)" evaluate
  h# 506 + rw!
  h# e0002000 h# f h# 14 " (ofmem-map-io)" evaluate
  h# 009c4000 over rl!
  " (set-counter-regs)" evaluate
;

: sun4d-probe-bootbus ( -- )
  " /cpu-unit/bootbus" find-device
  h# 200000 0 false bootbus-zs
  h# 240000 1 true bootbus-zs
  h# 1e0000 h# 2000 " sram" bootbus-device finish-device
  h# 2e0000 h# 2000 " leds" bootbus-device finish-device
  bootbus-eeprom
  " /cpu-unit@f,e0000000/bootbus/zs@1,200000:a" " ttya" sun4d-alias
  " /cpu-unit@f,e0000000/bootbus/zs@1,200000:b" " ttyb" sun4d-alias
  " /cpu-unit@f,e0000000/bootbus/zs@1,240000" " keyboard" sun4d-alias
  " /cpu-unit@f,e0000000/bootbus/eeprom" 2dup " eeprom" sun4d-alias
  2dup " rtc" sun4d-alias " nvram" sun4d-alias
  device-end
  sun4d-timer
  ['] sun4d-reset-all to reset-all
;

: sun4d-probe-sbus ( mach-id -- )
  " /io-unit/sbi" find-device
  " machine-id" int-prop
  " sbus" eval-fcode-module
  device-end
;

\ -------------------------------------------------------------------------
\ CPUs
\ -------------------------------------------------------------------------

\ Each CPU has a unit of its own, and the boot bus is below the first one
: sun4d-make-cpu ( cpu version -- )
  over if
    " /" find-device
    new-device
    " cpu-unit" device-name
    over cpu-unit-props
    " external : open true ; : close ;" evaluate
    " : encode-unit encode-unit-sbus ; : decode-unit decode-unit-sbus ;" evaluate
  else
    " /cpu-unit" find-device
  then
  new-device
    sparc32-cpu-node
    d# 50000000 " clock-frequency" int-prop
    dup " cpu-id" int-prop
    h# 01f00000 1 h# 1000 reg
  finish-device
  if finish-device then
;

\ Only keep the nodes of this kind of machine
: sparc32-choose-tree ( -- )
  sun4d? if
    ['] sun4d-make-cpu to make-cpu
    " /iommu" delete-node
    " /obio" delete-node
    " /" find-device
    " sun4d" " compatible" string-prop
    d# 40000000 " clock-frequency" int-prop
    1 " n-xdbus" int-prop
    device-end
  else
    " /boards" delete-node
    " /cpu-unit" delete-node
    " /mem-unit" delete-node
    " /io-unit" delete-node
  then
;
