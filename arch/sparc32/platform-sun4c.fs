\ Devices and models of the sun4c machines
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

: probe-eeprom ( -- )
  h# f2000000 h# 800 " eeprom" board-device-mapped
  " mk48t02" model
  1 " mmio?" int-prop
  1 " idprom?" int-prop
  " m48t59" eval-fcode-module
  finish-device
  h# 7d8 + no-idprom d# 32 move
  set-idprom
  " /eeprom" " eeprom" board-alias
  " /eeprom" " rtc" board-alias
  " /eeprom" " nvram" board-alias
;

: probe-audio ( -- )
  h# f7201000 8 board-map cpeek if
    drop
    h# f7201000 8 " audio" board-device
    d# 13 board-intr
    " am7930" eval-fcode-module
    finish-device
    " /audio" " audio" board-alias
  then
;

: probe-board ( -- )
  h# f1000000 0 false probe-zs
  h# f0000000 1 true probe-zs
  " /zs@1,f1000000:a" " ttya" board-alias
  " /zs@1,f1000000:b" " ttyb" board-alias
  probe-eeprom
  probe-audio
  h# f3000000 probe-timer
  probe-keyboard
  h# f4000000 h# 10 " memory-error" board-device finish-device
  h# f7400003 1 " auxiliary-io" board-device-mapped drop finish-device
  h# f7200000 8 " fd" board-device
    " block" device-type d# 11 board-intr
  finish-device
;

\ -------------------------------------------------------------------------
\ Models, by the number in the IDPROM
\ -------------------------------------------------------------------------

: sun4c-model ( id -- banner$ name$ mhz )
  case
    h# 52 of " SPARCstation IPC" " SUNW,Sun 4/40" d# 25 endof
    h# 53 of " SPARCstation 1+" " SUNW,Sun 4/65" d# 25 endof
    h# 54 of " SPARCstation SLC" " SUNW,Sun 4/20" d# 20 endof
    h# 55 of " SPARCstation 2" " SUNW,Sun 4/75" d# 40 endof
    h# 56 of " SPARCstation ELC" " SUNW,Sun 4/25" d# 33 endof
    h# 57 of " SPARCstation IPX" " SUNW,Sun 4/50" d# 40 endof
    >r " SPARCstation 1" " SUNW,Sun 4/60" d# 20 r>
  endcase
;

\ Without a valid IDPROM, the size of the MMU tells the group of machines
: sun4c-id ( contexts pmegs -- id )
  idprom-ok? idprom 1+ c@ h# f0 and h# 50 = and if
    2drop idprom 1+ c@ exit
  then
  d# 128 = if drop h# 51 exit then
  d# 16 = if h# 55 else h# 57 then
;

0 value (sun4c-id)

: sun4c-set-machine ( -- )
  " mmu-size" evaluate 2dup " mmu-npmg" int-prop " mmu-nctx" int-prop
  sun4c-id dup to (sun4c-id)
  h# 10000 " vac-size" int-prop
  dup h# 55 >= if
    h# 20 1 1                          \ line size, flush by hardware, errors
  else
    h# 10 0 0
  then
  " buserr-type" int-prop
  " vac_hwflush" int-prop
  " vac-linesize" int-prop
  sun4c-model
  d# 1000000 * " clock-frequency" int-prop
  " name" string-prop
  " banner-name" string-prop
  7 " busmaster-regval" int-prop
;

: probe-machine ( -- )
  " /" find-device
  probe-board
  sun4c-set-machine
  " /sbus" find-device
  (sun4c-id) " machine-id" int-prop
  " sbus" eval-fcode-module
  device-end
;
