\ Devices of the Sun 4/300 machines
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: probe-eeprom ( -- )
  h# f2000000 h# 800 " eeprom" board-device-mapped drop
  " mk48t02" model
  1 " mmio?" int-prop
  " m48t59" eval-fcode-module
  finish-device
  " /eeprom" " eeprom" board-alias
  " /eeprom" " rtc" board-alias
  " /eeprom" " nvram" board-alias
;

\ These machines have a chip of its own for the IDPROM
: read-idprom ( -- )
  d# 32 0 do i " control@" evaluate no-idprom i + c! loop
  set-idprom
;

: probe-scsi ( -- )
  " /obio" find-device
  new-device
    " dma" device-name
    h# fa001000 1 h# 10 reg
  finish-device
  new-device
    " esp" device-name
    " scsi" device-type
    h# fa000000 1 h# 40 reg
    4 board-intr
    d# 25000000 " clock-frequency" int-prop
    ['] (dma-alloc) " dma-alloc" is-xt-func
    ['] (dma-free) " dma-free" is-xt-func
    ['] (dma-map-in) " dma-map-in" is-xt-func
    ['] (dma-map-out) " dma-map-out" is-xt-func
    ['] (dma-sync) " dma-sync" is-xt-func
    " esp" eval-fcode-module
  finish-device
  " /" find-device
;

: probe-machine ( -- )
  " /" find-device
  h# f1000000 0 false probe-zs
  h# f0000000 1 true probe-zs
  " /zs@1,f1000000:a" " ttya" board-alias
  " /zs@1,f1000000:b" " ttyb" board-alias
  probe-eeprom
  read-idprom
  h# ef000000 probe-timer
  probe-keyboard
  \ Kernels expect to find this mapped
  h# f4000000 h# 10 " memory-error" board-device-mapped drop finish-device
  " mmu-size" evaluate " mmu-npmg" int-prop " mmu-nctx" int-prop
  d# 25000000 " clock-frequency" int-prop
  " Sun 4/300" " banner-name" string-prop
  " SUNW,Sun 4/300" " name" string-prop
  probe-scsi
  device-end
;
