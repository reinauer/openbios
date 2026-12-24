\ tag: UEFI support
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

[IFDEF] CONFIG_EFI

defer (efi-boot) ( dev-str dev-len -- )
['] 2drop to (efi-boot)

\ Open a package on top of another instance
: (efi-stack) ( arg-str arg-len name-str name-len parent-ih -- ihandle | 0 )
  my-self >r to my-self
  ['] $open-package catch if 2drop 2drop 0 then
  r> to my-self
;

\ Open a file or directory of the FAT file system that starts at offs
: efi-open-file ( path-str path-len offs-str offs-len dev-ih -- ihandle | 0 )
  " efi-volume" rot (efi-stack)
  dup 0= if 3drop 0 exit then
  >r " fat-file-system" r@ (efi-stack)
  dup if r> drop else r> close-package then
;

: efi-close-file ( ihandle -- )
  dup >in.my-parent @ swap close-package close-package
;

\ Boot from the EFI system partition of a device, or of the first one that
\ has a boot loader
: efi-boot ( "{device-specifier}<eol>" -- )
  parse-word (efi-boot)
;

[THEN]
