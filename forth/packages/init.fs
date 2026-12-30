\ tag: /packages FCode package initializer
\
\ Copyright (C) 2026 Stefan Reinauer
\ Copyright (C) 2003 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

: init-fcode-package ( name-str name-len -- )
  active-package >r
  s" /packages" find-device new-device
  eval-fcode-module finish-device
  r> active-package!
;

: modules-init ( -- )
  s" nvram" init-fcode-package
[IFDEF] CONFIG_CMDLINE
  s" cmdline" init-fcode-package
[THEN]
[IFDEF] CONFIG_BOOT_MENU
  s" boot-menu" init-fcode-package
[THEN]
[IFDEF] CONFIG_DEBLOCKER
  s" deblocker" init-fcode-package
[THEN]
[IFDEF] CONFIG_DISK_LABEL
  s" disk-label" init-fcode-package
[THEN]
[IFDEF] CONFIG_HFSP
  s" hfsplus-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_HFS
  s" hfs-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_EXT2
  s" ext2-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_ISO9660
  s" iso9660-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_FAT
  s" fat-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_EXFAT
  s" exfat-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_UFS
  s" ufs-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_AFFS
  s" affs-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_NTFS
  s" ntfs-file-system" init-fcode-package
[THEN]
[IFDEF] CONFIG_MAC_PARTS
  s" mac-parts" init-fcode-package
[THEN]
[IFDEF] CONFIG_GPT_PARTS
  s" gpt-parts" init-fcode-package
[THEN]
[IFDEF] CONFIG_MBR_PARTS
  s" mbr-parts" init-fcode-package
[THEN]
[IFDEF] CONFIG_NEXT_PARTS
  s" next-parts" init-fcode-package
[THEN]
[IFDEF] CONFIG_SUN_PARTS
  s" sun-parts" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_ELF
  s" elf-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_AOUT
  s" aout-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_XCOFF
  s" xcoff-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_BOOTINFO
  s" bootinfo-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_BOOTCODE
  s" bootcode-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_FCODE
  s" fcode-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_FORTH
  s" forth-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_PREP
  s" prep-loader" init-fcode-package
[THEN]
[IFDEF] CONFIG_LOADER_BZIMAGE
  s" bzimage-loader" init-fcode-package
[THEN]
\ Linux kernels can be PE files too, so this has to come after bzimage-loader
[IFDEF] CONFIG_EFI
  s" pe-loader" init-fcode-package
  s" efi-volume" init-fcode-package
  s" android" init-fcode-package
[THEN]
;
