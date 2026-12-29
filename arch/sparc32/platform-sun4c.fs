\ Devices and models of the sun4c machines
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ -------------------------------------------------------------------------
\ Devices on the board. They are children of the root node.
\ -------------------------------------------------------------------------

: board-device ( phys size name-str name-len -- )
  new-device device-name               ( phys size )
  >r 1 r> reg
;

\ The words of the C part come after the dictionary
: board-map ( phys size -- virt )
  1 swap " (ofmem-map-io)" evaluate
;

\ With registers that stay mapped
: board-device-mapped ( phys size name-str name-len -- virt )
  2over 2>r board-device 2r> board-map
  dup " address" int-prop
;

\ sun4c gives the interrupt level of the CPU
: board-intr ( level -- )
  dup encode-int 0 encode-int encode+ " intr" property
  " interrupts" int-prop
;

: board-alias ( path-str path-len name-str name-len -- )
  " /aliases" find-device string-prop
  " /" find-device
;

: probe-zs ( phys slave keyboard? -- )
  rot 8 " zs" board-device-mapped drop
  " serial" device-type
  if " keyboard" flag-prop then
  " slave" int-prop
  d# 12 board-intr
  " port-a-ignore-cd" flag-prop
  " port-b-ignore-cd" flag-prop
  " escc" eval-fcode-module
  finish-device
;

0 value idprom
create no-idprom d# 32 allot

: idprom-ok? ( -- flag )
  idprom c@ 1 =
  0 d# 16 0 do idprom i + c@ xor loop
  0= and
;

: probe-eeprom ( -- )
  h# f2000000 h# 800 " eeprom" board-device-mapped
  " mk48t02" model
  1 " mmio?" int-prop
  1 " idprom?" int-prop
  " m48t59" eval-fcode-module
  finish-device
  h# 7d8 + no-idprom d# 32 move
  no-idprom to idprom
  idprom d# 32 encode-bytes " idprom" property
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

\ Level 14 comes every 10 ms and counts the time
: probe-timer ( -- )
  h# f3000000 h# 10 " counter-timer" board-device-mapped
  d# 10 encode-int 0 encode-int encode+
  d# 14 encode-int encode+ 0 encode-int encode+ " intr" property
  finish-device
  d# 10000 d# 10 lshift over h# c + rl!
  " (set-counter-regs)" evaluate

  h# f5000000 1 " interrupt-enable" board-device-mapped
  finish-device
  h# 81 swap rb!
;

\ The keyboard is behind the second serial chip, with 1200 baud
create kbd-setup
  9 c, h# 80 c,  4 c, h# 44 c,  d# 11 c, h# 50 c,  d# 12 c, d# 126 c,
  d# 13 c, 0 c,  d# 14 c, 3 c,  3 c, h# c1 c,  5 c, h# 6a c,
here kbd-setup - constant /kbd-setup

false value keyboard?

\ A keyboard answers to a reset, in half a second
: probe-keyboard ( -- )
  h# f0000004 4 board-map              ( virt )
  /kbd-setup 0 do kbd-setup i + c@ over rb! loop
  1 over 2+ rb!
  d# 500 0 do
    dup rb@ 1 and if
      dup 2+ rb@ drop true to keyboard? leave
    then
    1 ms
  loop
  4 " ofmem-release-io" evaluate
  keyboard? if " /zs@1,f0000000" " keyboard" board-alias then
;

: probe-board ( -- )
  h# f1000000 0 false probe-zs
  h# f0000000 1 true probe-zs
  " /zs@1,f1000000:a" " ttya" board-alias
  " /zs@1,f1000000:b" " ttyb" board-alias
  probe-eeprom
  probe-audio
  probe-timer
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

: sun4c-probe ( -- )
  " /" find-device
  probe-board
  sun4c-set-machine
  " /sbus" find-device
  (sun4c-id) " machine-id" int-prop
  " sbus" eval-fcode-module
  device-end
;

\ -------------------------------------------------------------------------
\ Console
\ -------------------------------------------------------------------------

\ A kernel only leaves the mappings of the firmware between lo and hi alone.
\ Displays elsewhere lose the property "address", so that it maps them itself.
: sun4c-hide-displays ( lo hi -- address | 0 )
  0 >r 0
  begin " display" iterate-device-type ?dup while  ( lo hi ph )
    " address" 2 pick get-package-property 0= if
      decode-int nip nip                           ( lo hi ph address )
      dup 4 pick 4 pick within if drop else
        r> drop >r
        active-package over active-package!
        " address" delete-property active-package!
      then
    then
  repeat
  2drop r>
;

: sun4c-set-console ( -- screen? )
  0 " display" iterate-device-type 0<> keyboard? and
  dup if
    " keyboard" " input-device" $setenv
    " screen" " output-device" $setenv
  else
    " ttya" " input-device" $setenv
    " ttya" " output-device" $setenv
  then
;
