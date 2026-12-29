\ Devices that the boards of sun4 and sun4c machines have
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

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

: set-idprom ( -- )
  no-idprom to idprom
  idprom d# 32 encode-bytes " idprom" property
;

\ Level 14 comes every 10 ms and counts the time
: probe-timer ( phys -- )
  h# 10 " counter-timer" board-device-mapped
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

\ -------------------------------------------------------------------------
\ Console
\ -------------------------------------------------------------------------

\ A kernel only leaves the mappings of the firmware between lo and hi alone.
\ Displays elsewhere lose the property "address", so that it maps them itself.
: hide-displays ( lo hi -- address | 0 )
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

: set-console ( -- screen? )
  0 " display" iterate-device-type 0<> keyboard? and
  dup if
    " keyboard" " input-device" $setenv
    " screen" " output-device" $setenv
  else
    " ttya" " input-device" $setenv
    " ttya" " output-device" $setenv
  then
;
