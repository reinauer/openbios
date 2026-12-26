\ tag: Probe a preconfigured ECAM host described by the incoming DTB
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

include config.fs

[IFDEF] CONFIG_DRIVER_PCI
\ Get a property of the bridge from the incoming device tree. lib/startup.c
\ adds fdt-prop when the firmware starts.
: ecam-fdt-prop ( name-str name-len -- addr len true | false )
  " pci-host-ecam-generic" 2swap " fdt-prop" evaluate
;

: ecam-prop ( name-str name-len -- )
  2dup 2>r ecam-fdt-prop if
    2r> property
  else
    2r> 2drop
  then
;

: probe-pci-ecam ( -- )
  " reg" ecam-fdt-prop 0= if exit then 2drop
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " compatible" ecam-prop
    " reg" ecam-prop
    " ranges" ecam-prop
    " pci" eval-fcode-module
  finish-device
  0 to my-self
  " /aliases" find-device
  " /pci" encode-string " pci" property
;
[THEN]
