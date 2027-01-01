:noname
  ."   Type 'help' for detailed information" cr
  \ ."   boot secondary slave cdrom: " cr
  \ ."    0 >  boot hd:2,\boot\vmlinuz root=/dev/hda2" cr
  ; DIAG-initializer

:noname
  set-defaults
; PREPOST-initializer

\ preopen device nodes (and store the ihandles under /chosen)
:noname
  " memory" " /memory" preopen
  " mmu" " /virtual-memory" preopen
; SYSTEM-initializer

\ For people who look at the tree, like with "prtconf -pv" in Solaris. The
\ kernels take the number in the romvec, which stays the one of a Sun.
:noname
  " /openprom" find-device
  builtin-banner encode-string " version" property
  device-end
; SYSTEM-initializer

device-end

: rmap@    ( virt -- rmentry )
  drop 0
  ;

\ D5.3 SBus specific on-board memory address space
: obmem ( -- space )
  0
  ;

\ (peek) and (poke) implementation
defer sfsr@
defer ignore-dfault

:noname
  \ ( addr xt -- false | value true )
  sfsr@ drop            \ Clear any existing MMU fault status

  -1 ignore-dfault !    \ Disable data fault trap
  execute
  ignore-dfault @ 1 <>  \ Check if trap handler fired
  0 ignore-dfault !     \ Enable data fault trap

  sfsr@ 0= and if
    true
  else
    drop false          \ Failed, drop the read value
  then
; to (peek)

:noname
  \ ( value addr xt -- okay? )
  sfsr@ drop            \ Clear any existing MMU fault status

  -1 ignore-dfault !    \ Disable data fault trap
  execute
  ignore-dfault @ 1 <>  \ Check if trap handler fired
  0 ignore-dfault !     \ Enable data fault trap

  sfsr@ 0= and          \ true if no fault
; to (poke)

\ -------------------------------------------------------------------------
\ Device-tree probing and property setup (called from arch/sparc32/openbios.c)
\ -------------------------------------------------------------------------

: sparc32-probe-fw-cfg ( addr -- )
  " /" find-device
  new-device
    1 encode-int " mmio?" property
    encode-int " address" property
    " fw_cfg" eval-fcode-module
  finish-device
  device-end
;

: sparc32-set-iommu ( base.lo base.hi size virt -- )
  " /iommu" find-device
  encode-int " address" property
  -rot encode-int rot encode-int encode+
  rot encode-int encode+ " reg" property
;

: sparc32-probe-obio ( mach-id -- )
  " /obio" find-device
  encode-int " machine-id" property
  " obio" eval-fcode-module
;

: sparc32-probe-sbus ( mach-id -- )
  " /iommu/sbus" find-device
  encode-int " machine-id" property
  " sbus" eval-fcode-module
;

\ A kernel looks for the settings of the serial ports in their node
: tty-flag ( flag name-str name-len -- )
  rot if 0 0 2swap property else delete-property then
;

: tty-properties ( -- )
  active-package
  s" ttya" ['] find-device catch if 2drop active-package! exit then
  ttya-ignore-cd s" port-a-ignore-cd" tty-flag
  ttyb-ignore-cd s" port-b-ignore-cd" tty-flag
  ttya-rts-dtr-off s" port-a-rts-dtr-off" tty-flag
  ttyb-rts-dtr-off s" port-b-rts-dtr-off" tty-flag
  active-package!
;

\ Show what comes in from the network
: watch-net ( -- )
  s" net" open-dev ?dup 0= if ." Cannot open the network" cr exit then
  >r s" watch-net" r@ ['] $call-method catch if
    3drop ." The driver does not have this" cr
  then
  r> close-dev
;

\ The boot program of NEXTSTEP gives the symbols of the kernel to the debugger
\ of Sun's firmware
: initsyms ( ? -- ) ;

\ A string with its length in front. Solaris asks with  p" power-off" find  if
\ the firmware can switch the machine off.
: p" ( text<"> -- pstr )
  h# 22 parse handle-text
  state @ if postpone pocket postpone pack else pocket pack then
; immediate

\ Programs write their numbers in hex, whatever the user has set at the prompt
: romvec-eval ( ... str len -- ... )
  base @ >r hex ['] eval catch r> base ! throw
;

\ no_setprop of the romvec
: client-setprop ( data-addr data-len name-str name-len phandle -- ok? )
  s" /options" find-dev 0= if 0 then over = if drop $set-option exit then
  >r 2swap encode-bytes 2swap r> (property) true
;
