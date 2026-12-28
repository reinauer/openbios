\ tag: Intel i82378 PCI-to-ISA bridge driver (PPC PReP)
\
\ FCode bus driver for the Intel 82378IB PCI-to-ISA bridge (pci8086,484).
\ Exposes 1-cell ISA decode-unit/encode-unit and probes 8254 PIT timer,
\ m48t59 NVRAM/RTC (on PReP), NS16550 serial, 8042 PS/2 keyboard, and ISA IDE.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" active-package"     (find-xt) value active-pkg-xt
" active-package!"    (find-xt) value active-pkg!-xt
" find-dev"           (find-xt) value find-dev-xt
" get-package-path"   (find-xt) value get-pkg-path-xt
" (property)"         (find-xt) value (property)-xt
" $eval-fcode-module" (find-xt) value eval-mod-xt
" is-open"            (find-xt) value is-open-xt
" open-dev"           (find-xt) value open-dev-xt
" evaluate"           (find-xt) value evaluate-xt
" fw-cfg-read-i16"    (find-xt) value fw-cfg-i16-xt

: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if execute ?dup if exit then then
  my-self ?dup if ihandle>phandle else 0 then
;

: do-find-dev ( str len -- ph true | false )
  find-dev-xt ?dup if execute else 2drop false then
;

: set-node-prop ( prop-a prop-l name-a name-l ph -- )
  (property)-xt ?dup if execute else drop 2drop 2drop then
;

: run-fcode-module ( str len -- found? )
  eval-mod-xt ?dup if execute else 2drop false then
;

: do-is-open ( -- )
  is-open-xt ?dup if
    execute
  else
    evaluate-xt ?dup if
      " external : open true ; : close ;" rot execute
    then
  then
;

\ -------------------------------------------------------------------------
\ ISA 1-cell unit-address codec
\ -------------------------------------------------------------------------

create isa-unit-buf d# 24 allot
0 value du-ptr
0 value du-end

: hex-digit? ( ch -- n true | false )
  dup h# 30 >= over h# 39 <= and if h# 30 - true exit then
  dup h# 41 >= over h# 46 <= and if h# 37 - true exit then
  dup h# 61 >= over h# 66 <= and if h# 57 - true exit then
  drop false
;

external

: open ( -- flag )
  true
;

: close ( -- )
;

: decode-unit ( str len -- addr )
  over + to du-end to du-ptr
  0
  begin
    du-ptr du-end u< if du-ptr c@ hex-digit? else false then
  while
    swap 4 lshift or
    du-ptr 1+ to du-ptr
  repeat
;

: encode-unit ( addr -- str len )
  base @ >r hex
  <# u#s u#>
  d# 23 min tuck isa-unit-buf swap move
  isa-unit-buf swap
  r> base !
;

headerless

create isa-path-buf d# 160 allot
0 value isa-path-len
0 value sa-a
0 value sa-l
0 value mcp-sa
0 value mcp-sl

: set-alias ( path-a path-l alias-a alias-l -- )
  to sa-l to sa-a
  " /aliases" do-find-dev if
    >r encode-string sa-a sa-l r> set-node-prop
  else
    2drop
  then
;

: make-cur-child-path ( sfx-a sfx-l -- path-a path-l )
  to mcp-sl to mcp-sa
  get-pkg-path-xt ?dup if
    cur-phandle swap execute
    d# 159 mcp-sl - min
    dup to isa-path-len
    isa-path-buf swap move
    mcp-sa isa-path-buf isa-path-len + mcp-sl move
    isa-path-len mcp-sl + to isa-path-len
    isa-path-buf isa-path-len
  else
    mcp-sa mcp-sl
  then
;

: prep-platform? ( -- flag )
  fw-cfg-i16-xt ?dup if
    6 swap execute 0=
  else
    false
  then
;

: probe-isa-ide ( -- )
  " (ide-probe-bus)" (find-xt) dup 0= if
    drop
    " /packages" do-find-dev if
      cur-phandle >r
      active-pkg!-xt ?dup if execute else drop then
      new-device
      " ide" run-fcode-module drop
      finish-device
      r> active-pkg!-xt ?dup if execute else drop then
    then
    " (ide-probe-bus)" (find-xt)
  then
  ?dup if
    >r h# 1f0 h# 3f6 h# 170 h# 376 " ata" " ata" 1 0 r> execute
  then
;

\ The numbers are those of the 8259, 3: a rising edge
0 value pic-ph

: isa-interrupt ( prop-a prop-l irq -- prop-a' prop-l' )
  encode-int encode+ 3 encode-int encode+
;

: isa-interrupts ( prop-a prop-l -- )
  " interrupts" property
  pic-ph encode-int " interrupt-parent" property
;

0 value ide-ph

: ide-interrupt ( irq -- )
  0 0 encode-bytes rot isa-interrupt " interrupts" ide-ph set-node-prop
  pic-ph encode-int " interrupt-parent" ide-ph set-node-prop
;

: ide-interrupts ( -- )
  cur-phandle child to ide-ph
  begin ide-ph while
    " io-base" ide-ph get-package-property 0= if
      decode-int nip nip case
        h# 1f0 of d# 14 ide-interrupt endof
        h# 170 of d# 15 ide-interrupt endof
      endcase
    then
    ide-ph peer to ide-ph
  repeat
;

: i82378-init ( -- )
  " isa" device-name
  " isa" device-type
  " isa" model
  " pci8086,484" encode-string " compatible" property
  1 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  1 encode-int " #interrupt-cells" property

  \ The two 8259
  new-device
  " interrupt-controller" device-name
  " interrupt-controller" device-type
  " chrp,iic" encode-string " compatible" property
  0 0 " interrupt-controller" property
  0 encode-int " #address-cells" property
  2 encode-int " #interrupt-cells" property
  h# 20 encode-int 2 encode-int encode+
  h# a0 encode-int encode+ 2 encode-int encode+
  h# 4d0 encode-int encode+ 2 encode-int encode+ " reg" property
  cur-phandle to pic-ph
  finish-device

  \ 8254 PIT timer
  new-device
  h# 40 encode-int " io-base" property
  0 encode-int " system-clock?" property
  " timer" run-fcode-module drop
  finish-device

  \ m48t59 NVRAM / RTC (indexed PIO 0x74..0x77 on PReP)
  prep-platform? if
    new-device
    " eeprom" device-name
    " mk48t59" model
    h# 74 encode-int 4 encode-int encode+ " reg" property
    h# 74 encode-int " io-base" property
    1 encode-int " indexed?" property
    0 encode-int " mmio?" property
    d# 1900 encode-int " year-base" property
    " m48t59" run-fcode-module drop
    finish-device
    " /eeprom" make-cur-child-path
    2dup " eeprom" set-alias
    2dup " rtc"    set-alias
         " nvram"  set-alias
  then

  \ NS16550 serial
  new-device
  " serial" device-name " serial" device-type
  h# 3f8 encode-int 8 encode-int encode+ " reg" property
  h# 3f8 encode-int " address" property
  0 0 encode-bytes 4 isa-interrupt isa-interrupts
  " pc-serial" run-fcode-module drop
  finish-device
  " /serial" make-cur-child-path " ttya" set-alias

  \ 8042 / keyboard
  new-device
  " 8042" device-type " 8042" device-name
  do-is-open
  h# 60 encode-int 8 encode-int encode+ " reg" property
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  0 0 encode-bytes 1 isa-interrupt d# 12 isa-interrupt isa-interrupts
  new-device
  " keyboard" device-name " keyboard" device-type
  0 encode-int " reg" property
  -1 encode-int " keyboard" property
  h# 60 encode-int " address" property
  " pc-kbd" run-fcode-module drop
  finish-device
  finish-device
  " /8042/keyboard" make-cur-child-path
  2dup " keyboard" set-alias
  open-dev-xt ?dup if
    execute " /chosen" do-find-dev if
      >r encode-int " keyboard" r> set-node-prop
    else
      drop
    then
  else
    2drop
  then

  probe-isa-ide
  ide-interrupts
;

i82378-init

end0
