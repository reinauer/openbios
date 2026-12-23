\   qemu specific initialization code
\
\   Copyright (C) 2005 Stefan Reinauer
\
\   This program is free software; you can redistribute it and/or
\   modify it under the terms of the GNU General Public License
\   as published by the Free Software Foundation
\


\ -------------------------------------------------------------------------
\ initialization
\ -------------------------------------------------------------------------

: make-openable ( path )
  find-dev if
    begin ?dup while
      \ install trivial open and close methods
      dup active-package! is-open
      parent
    repeat
  then
;

: preopen ( chosen-str node-path )
  2dup make-openable

  " /chosen" find-device
  open-dev ?dup if
    encode-int 2swap property
  else
    2drop
  then
;

\ preopen device nodes (and store the ihandles under /chosen)
:noname
  " rtc" " rtc" preopen
  " memory" " /memory" preopen
; SYSTEM-initializer


variable keyboard-phandle 0 keyboard-phandle !

: (find-keyboard-device) ( phandle -- )
  recursive
  ?dup 0= if exit then
  keyboard-phandle @ 0= if  \ Return first match
    >dn.child @
    begin ?dup while
      >r
      " device_type" r@ get-package-property 0= if
        decode-string 2swap 2drop
        " keyboard" strcmp 0= if
          r@ keyboard-phandle !
        then
      then
      r@ (find-keyboard-device)
      r> >dn.peer @
    repeat
  else
    drop
  then
;

\ create the keyboard devalias 
:noname
  device-tree @ (find-keyboard-device)
  keyboard-phandle @ if
    active-package
    " /aliases" find-device
    keyboard-phandle @ get-package-path 2dup
    encode-string " kbd" property
    encode-string " keyboard" property
    active-package!  
  then
; SYSTEM-initializer

\ -------------------------------------------------------------------------
\ pre-booting
\ -------------------------------------------------------------------------

: update-chosen
  " /chosen" find-device
  stdin @ encode-int " stdin" property
  stdout @ encode-int " stdout" property
  device-end
;

:noname
  set-defaults
; PREPOST-initializer

\ -------------------------------------------------------------------------
\ Mac OF specific words
\ -------------------------------------------------------------------------

: parse-1hex 1 parse-nhex ;
: parse-2hex 2 parse-nhex ;
: parse-3hex 3 parse-nhex ;

\ -------------------------------------------------------------------------
\ copyright property handling
\ -------------------------------------------------------------------------

: insert-copyright-property
  \ As required for MacOS 9 and below
  " Pbclevtug 1983-2001 Nccyr Pbzchgre, Vap. GUVF ZRFFNTR SBE PBZCNGVOVYVGL BAYL"
  rot13-str encode-string " copyright"
  " /" find-package if
    " set-property" $find if
      execute
    else
      3drop drop
    then
  then
;

: delete-copyright-property
  \ Remove copyright property created above
  active-package
  " /" find-package if
      active-package!
      " copyright" delete-property
  then
  active-package!
;

: (exit)
  \ Clean up before returning to the interpreter
  delete-copyright-property
;

\ -------------------------------------------------------------------------
\ Adler-32 wrapper
\ -------------------------------------------------------------------------

: adler32 ( adler buf len -- checksum )
  " (adler32)" $find if
    execute
  else
    ." Can't find " ( adler32-name ) type cr
    3drop 0
  then
;

\ -------------------------------------------------------------------------
\ Device-tree probing and platform hooks (called from arch/ppc/boards/qemu/init.c)
\ -------------------------------------------------------------------------

: ppc-probe-fw-cfg ( addr -- )
  " /" find-device
  new-device
    1 encode-int " mmio?" property
    encode-int " address" property
    " fw_cfg" eval-fcode-module
  finish-device
  device-end
;

: ppc-probe-pci ( -- )
  " /" find-device
  " /" open-dev to my-self
  new-device
    " pci" device-name
    " pci" device-type
    " pci" eval-fcode-module
  finish-device
  0 to my-self
;

: ppc-init-memory-reg ( ram-size -- )
  " /memory" find-device
  0 [IFDEF] CONFIG_PPC64 0 [THEN] encode-phys
  rot encode-int encode+
  " reg" property
  device-end
;

: ppc-set-chosen-mmu ( path-str path-len -- )
  open-dev ?dup if
    " /chosen" find-device
    encode-int " mmu" property
    device-end
  then
;

: ppc-go-hook ( apple? -- )
  " /rom/macos" find-dev if
    drop insert-copyright-property
  then
  0= if
    0 " display" iterate-device-type ?dup if
      " vbe-deinit" rot find-method if execute then
    then
  then
;
