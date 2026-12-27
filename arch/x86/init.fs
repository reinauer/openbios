include config.fs

:noname
  ."   Type 'help' for detailed information" cr
  ; DIAG-initializer

" /" find-device

\ DMA is coherent, and bus addresses are physical addresses
external
: dma-alloc   ( size -- virt ) alloc-mem ;
: dma-free    ( virt size -- ) free-mem ;
: dma-map-in  ( virt size cacheable? -- devaddr )
  2drop " (virt>phys)" $find if execute else 2drop then
;
: dma-map-out ( virt devaddr size -- ) 3drop ;
: dma-sync    ( virt devaddr size -- ) 3drop ;

new-device
  " memory" device-name
  external
  : open true ;
  : close ;
finish-device

new-device
  " cpus" device-name
  1 " #address-cells" int-property
  0 " #size-cells" int-property

  external
  : open true ;
  : close ;
  : decode-unit parse-hex ;
finish-device

[IFDEF] CONFIG_OF_HYPE
new-device
  " hypervisor" device-name
  " openbios,of-hype" encode-string " compatible" property
  external
  : open true ;
  : close ;
  : selftest ( -- error? )
    " (hype-test)" $find if
      execute type space type space
    else
      2drop true
    then
  ;
finish-device
[THEN]

device-end

[IFDEF] CONFIG_OF_HYPE
: hype-test ( -- ) " /hypervisor" $test ;
: mb ( n -- bytes ) dup d# 256 u> if drop 0 exit then d# 20 lshift ;
: (hype-command) ( ... name len -- )
  $find if execute type else 2drop then
  " (hype-publish)" $find if execute else 2drop then
;
: create-domain ( bytes -- ) " (create-domain)" (hype-command) ;
: link-network ( id1 id2 -- ) " (link-network)" (hype-command) ;
: unlink-network ( id -- ) " (unlink-network)" (hype-command) ;
: link-domains ( id1 id2 -- ) " (link-domains)" (hype-command) ;
: unlink-domain ( id -- ) " (unlink-domain)" (hype-command) ;
: show-channels ( -- ) cr " (show-channels)" (hype-command) ;
: use-hvc ( id -- ) " (use-hvc)" (hype-command) ;
: grant-control ( id bytes -- ) " (grant-control)" (hype-command) ;
: pin-service ( server -- ) " (pin-service)" (hype-command) ;
: serve-disk ( server client -- ) " (serve-disk)" (hype-command) ;
: attach-ramdisk ( id bytes -- ) " (attach-ramdisk)" (hype-command) ;
: attach-disk ( id "device" -- ) parse-word " (attach-disk)" (hype-command) ;
: show-domains ( -- ) cr " (show-domains)" (hype-command) ;
: start-domain ( id -- ) " (start-domain)" (hype-command) ;
: stop-domain ( id -- ) " (stop-domain)" (hype-command) ;
: reset-domain ( id -- ) " (reset-domain)" (hype-command) ;
: show-registers ( id -- ) cr " (show-registers)" (hype-command) ;
: destroy-domain ( id -- ) " (destroy-domain)" (hype-command) ;
\ Keep a single interpreter. Run one bounded background turn between
\ polls, with host keystrokes taking priority.
0 value (hype-poll)
: (hype-key) ( -- ch )
  begin io-key? 0= while (hype-poll) execute repeat io-key
;
:noname
  " (hype-idle)" $find if
    to (hype-poll) ['] (hype-key) to key
  else 2drop then
; DIAG-initializer
: console ( id -- )
  " (domain-console)" $find 0= if 2drop drop exit then >r
  cr ." Type detach or press Ctrl-] to return to the host" cr
  -1 begin
    over swap r@ execute type dup
  while
    dup 2 = if drop key? if key else -2 then
    else 3 = if h# 1d else key then then
    dup h# 1d = if
      drop cr ." Detached from domain " . r> drop exit
    then
  repeat
  2drop r> drop
;
[THEN]

false value screen-console?            \ no serial port, but a framebuffer

: (8042-encode-unit) ( unit -- str len ) pocket tohexstr ;

\ Probe ISA timer, PCI, serial, IDE, and floppy device-tree nodes in Forth
: x86-probe-devices ( -- )
[IFDEF] CONFIG_DRIVER_IDE
  \ PCI/IDE probing uses ms. The 8254 PIT is the system clock, unless the
  \ CPU has a better one. Then the PIT may have been turned off.
  " /" find-device
  new-device
    h# 40 encode-int " io-base" property
    " (tsc-msecs)" $find if drop 0 else 2drop 1 then
    encode-int " system-clock?" property
    " timer" eval-fcode-module
  finish-device
[THEN]

[IFDEF] CONFIG_DRIVER_SMM_FLASH
  \ This has to come before the drivers for the flash chip
  " /firmware/coreboot" find-dev if
    " smmstore-command" rot get-package-property 0= if
      2drop
      " /" find-device
      new-device
        " smm-flash" device-name
        " smm-flash" eval-fcode-module
      finish-device
    then
  then
[THEN]

[IFDEF] CONFIG_DRIVER_PCI
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " pci" eval-fcode-module
  finish-device
  0 to my-self
[THEN]

[IFDEF] CONFIG_DRIVER_CFI_FLASH
  \ The boot flash, if it is not behind a SPI controller
  " (flash-size)" $find if
    drop
  else
    2drop
    " /firmware/coreboot" find-dev if
      " flash-window" rot get-package-property 0= if
        " /" find-device
        new-device
          " address" property
          " cfi-flash" eval-fcode-module
        finish-device
      then
    then
  then
[THEN]

  \ coreboot tells us about its serial port. If it only has a framebuffer,
  \ there may be nothing behind the usual address of the first port.
  " ttya" find-dev if
    drop
  else
    " /firmware/coreboot/framebuffer" find-dev if
      drop true to screen-console?
    then
  then

[IFDEF] CONFIG_DRIVER_PC_SERIAL
  " ttya" find-dev if
    drop
  else
    " /pci/isa" find-dev if
      active-package!
    else
      " /" find-device
    then
    new-device
      " serial" device-name
      " serial" device-type
      h# 3f8 encode-int 8 encode-int encode+ " reg" property
      h# 3f8 encode-int " address" property
      0 encode-int " mmio?" property
      " pc-serial" eval-fcode-module
      active-package get-package-path
    finish-device
    " /aliases" find-device
    encode-string " ttya" property
  then
[THEN]

[IFDEF] CONFIG_DRIVER_PC_KBD
  \ Without a keyboard controller, the bus floats
  h# 64 ioc@ h# ff <> if
    " /pci/isa" find-dev if
      active-package!
    else
      " /" find-device
    then
    new-device
      " 8042" device-name
      " 8042" device-type
      h# 60 encode-int 8 encode-int encode+ " reg" property
      1 encode-int " #address-cells" property
      0 encode-int " #size-cells" property
      is-open
      ['] parse-hex " decode-unit" is-xt-func
      ['] (8042-encode-unit) " encode-unit" is-xt-func
      new-device
        " keyboard" device-name
        " keyboard" device-type
        0 encode-int " reg" property
        h# 60 encode-int " address" property
        0 encode-int " mmio?" property
        active-package >r
        " pc-kbd" eval-fcode-module    \ goes on to the mouse
      finish-device
    finish-device
    " /aliases" find-device
    " keyboard" active-package get-package-property if
      r@ get-package-path encode-string " keyboard" property
    else
      2drop
    then
    r> drop
  then
[THEN]

[IFDEF] CONFIG_DRIVER_CHROMEEC
  \ Its window in I/O space starts with an ID
  h# 920 ioc@ h# 45 = h# 921 ioc@ h# 43 = and if
    " /" find-device
    new-device
      " chromeec" eval-fcode-module
    finish-device
  then
[THEN]

[IFDEF] CONFIG_DRIVER_TPM
  \ PCs have it at a fixed address. Without one, the bus floats.
  h# fed40000 0 h# 1000 " (pci-map-io)" $find if execute else 2drop 2drop then
  dup rb@ h# ff <> over h# f00 + rl@ h# ffffffff <> and if
    " /" find-device
    new-device
      " tpm" device-name
      h# fed40000 encode-int h# 1000 encode-int encode+ " reg" property
      dup encode-int " address" property
      " tpm-tis" eval-fcode-module
    finish-device
  then
  drop
[THEN]

[IFDEF] CONFIG_DRIVER_IDE
  " /pci/isa" find-dev if
    active-package!
  else
    " /" find-device
  then
  active-package >r
  " (ide-probe-bus)" $find if
    drop
  else
    2drop
    " /packages" find-device
    new-device
      " ide" eval-fcode-module
    finish-device
  then
  r> active-package!
  h# 1f0 h# 3f6 h# 170 h# 376 " ide" " ide" 0 1
  " (ide-probe-bus)" $find if execute else 2drop then
[THEN]

[IFDEF] CONFIG_DRIVER_FLOPPY
  " /isa" find-dev if
    active-package! false
  else
    " /" find-device
    new-device
      " isa" device-name
    true
  then >r
  new-device
    " floppy0" device-name
    " block" device-type
    0 encode-int 0 encode-int encode+ 0 encode-int encode+ " reg" property
    h# 3f0 encode-int " io-base" property
    0 encode-int " mmio?" property
    is-deblocker
    " floppy" eval-fcode-module
  finish-device
  r> if finish-device then
  " /aliases" find-device
  " /isa/floppy0" encode-string " floppy" property
[THEN]

  device-end
;

:noname
  set-defaults
; SYSTEM-initializer

\ preopen device nodes (and store the ihandles under /chosen)
:noname
  " memory" " /memory" preopen
  " mmu" " /cpus/@0" preopen
  " stdout" " /builtin/console" preopen
  " stdin" " /builtin/console" preopen
; SYSTEM-initializer

\ use ttya (FCode pc-serial) if available, else fall back to /builtin/console
:noname
  screen-console? if
    " keyboard" " input-device" $set-detected
    " screen" " output-device" $set-detected
    exit
  then
  " ttya" find-dev if drop
    " ttya" " input-device" $set-detected
    " ttya" " output-device" $set-detected
  else
    " /builtin/console" find-dev if drop
      " /builtin/console" " input-device" $set-detected
      " /builtin/console" " output-device" $set-detected
    then
  then
; SYSTEM-initializer

\ The settings from the flash replace the defaults
:noname
  " (arch-nvram-size)" $find if
    drop " (nvconf-init)" evaluate
  else
    2drop
  then
; SYSTEM-initializer

:noname
  " ttya" output
; CONSOLE-OUT-initializer

:noname
  " keyboard" input
; CONSOLE-IN-initializer

:noname
  " ttya" input
; CONSOLE-IN-initializer
