\ tag: Devices that come and go
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

\ Does the path of an alias lead to this device, or below it?
: (alias-below?) ( alias-str alias-len path-str path-len -- flag )
  rot over < if 3drop false exit then  ( alias path path-len )
  >r over r@ comp if r> 2drop false exit then
  r> + c@
  case
    0 of true endof
    ascii / of true endof
    ascii : of true endof
    false swap
  endcase
;

: (remove-aliases) ( path-str path-len -- )
  " /aliases" find-dev 0= if 2drop exit then
  >dn.properties @                     ( path-str path-len prop )
  begin ?dup while
    dup >prop.next @ >r
    dup >prop.addr @ over >prop.len @  ( path-str path-len prop alias len )
    1- 0 max 4 pick 4 pick (alias-below?) if
      dup >prop.name @ dup cstrlen
      " /aliases" find-dev drop (delete-property)
    then
    drop r>
  repeat
  2drop
;

\ Remove a device that is gone, with all devices below it and their aliases.
\ Instances of it can still be closed.
: remove-device ( phandle -- )
  dup get-package-path strdup          ( phandle path-str path-len )
  2dup (remove-aliases) free-mem
  delete-device
;

: (unit-child) ( unit phandle -- phandle' | 0 )
  child
  begin dup while                      ( unit phandle )
    " reg" 2 pick get-package-property 0= if
      dup 4 >= if
        decode-int nip nip 2 pick = if nip exit then
      else
        2drop
      then
    then
    peer
  repeat
  nip
;

\ Remove the devices below a node which have this unit number
: remove-unit ( unit phandle -- )
  begin 2dup (unit-child) ?dup while remove-device repeat
  2drop
;

\ Buses have a method "rescan" ( -- changed? ), which adds new devices, and
\ removes the ones that are gone.
: (rescan-node) ( phandle -- changed? )
  get-package-path open-dev dup 0= if exit then
  >r
  " rescan" r@ ['] $call-method catch if 3drop false then
  r> close-dev
;

: (rescan-tree) ( phandle -- changed? )
  " rescan" 2 pick find-method if
    drop dup (rescan-node)
  else
    false
  then                                 ( phandle changed? )
  swap child
  begin ?dup while                     ( changed? phandle )
    dup >r recurse or r> peer
  repeat
;

\ Look for USB devices that were plugged in or removed
: probe-usb ( -- changed? )
  device-tree @ (rescan-tree)
  (default-disk)
;
