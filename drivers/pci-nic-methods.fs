\ tag: methods all PCI Ethernet drivers have in common
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

external

overload
: mac-address ( -- addr len )
  nic-mac 6
;

: open ( -- flag )
  nic-open? 0= if
    nic-regs 0= if false exit then
    nic-bus-master
    nic-start dup to nic-open?
    0= if nic-free false exit then
  then
  my-args nip if
    " obp-tftp" find-package-xt execute if
      my-args rot interpose-xt execute
    then
  then
  true
;

: quiesce ( -- )
  nic-open? if nic-reset false to nic-open? then
;

: close ( -- )
  quiesce nic-free
;

: load ( addr -- size )
  my-args " obp-tftp" find-package-xt execute if
    open-package ?dup if
      >r " load" r@ ['] $call-method catch
      r> close-package throw
      exit
    then
  else
    2drop
  then
  drop 0
;

headerless
