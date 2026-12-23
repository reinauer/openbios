\ vtforth.fs - Bootstrap loader for Verified & Typed Forth

INCLUDE compat.fs
INCLUDE frontend.fs
INCLUDE ir.fs
INCLUDE backend.fs
INCLUDE backend_elf.fs
INCLUDE backend_elf64.fs
INCLUDE backend_amd64.fs
INCLUDE backend_aarch64.fs
INCLUDE backend_riscv64.fs
INCLUDE backend_wasm.fs
INCLUDE backend_macho.fs
INCLUDE backend_be_elf.fs
INCLUDE backend_ppc64.fs
INCLUDE backend_ppc.fs
INCLUDE backend_sparc64.fs
INCLUDE backend_sparc.fs
INCLUDE backend_m68k.fs
INCLUDE backend_amiga.fs
INCLUDE backend_z80.fs
INCLUDE backend_elf32.fs
INCLUDE backend_i386.fs
INCLUDE backend_arm.fs
INCLUDE backend_openbios.fs
INCLUDE types.fs
INCLUDE verify.fs
INCLUDE target.fs
INCLUDE backend_c.fs

' REG-AMD64   IS HOOK-REG-AMD64
' REG-AARCH64 IS HOOK-REG-AARCH64
' REG-RISCV64 IS HOOK-REG-RISCV64
' REG-WASM    IS HOOK-REG-WASM
' REG-MACHO   IS HOOK-REG-MACHO
' REG-PPC     IS HOOK-REG-PPC
' REG-PPC64   IS HOOK-REG-PPC64
' REG-SPARC   IS HOOK-REG-SPARC
' REG-SPARC64 IS HOOK-REG-SPARC64
' REG-M68K    IS HOOK-REG-M68K
' REG-AMIGA   IS HOOK-REG-AMIGA
' REG-Z80     IS HOOK-REG-Z80
' REG-I386    IS HOOK-REG-I386
' REG-ARM     IS HOOK-REG-ARM
' REG-OPENBIOS IS HOOK-REG-OPENBIOS

GFORTH? [IF]
  : G-HERE  ( -- addr ) HERE ;
  : G-ALLOT ( n -- )    ALLOT ;
  : G-C,    ( c -- )    C, ;
  : G-ID    ( a -- a )  ;

  : G-RESTORE-B ( -- )
    ['] G-HERE  IS B-HERE
    ['] G-ALLOT IS B-ALLOT
    ['] G-C,    IS B-C,
    ['] G-ID    IS B-VADDR
    ['] G-ID    IS B-V>H
    ['] G-HERE  IS D-HERE
    ['] G-ALLOT IS D-ALLOT
    ['] G-C,    IS D-C,
    ['] G-ID    IS D-VADDR
    ['] G-HERE  IS M-HERE
    ['] G-ALLOT IS M-ALLOT
    ['] G-C,    IS M-C,
    ['] G-ID    IS M-VADDR
    ['] PARSE-NAME IS FE-PARSE-NAME
    ['] PARSE      IS FE-PARSE
    ['] @          IS FE-T@
    ['] @          IS FE-TS@
    ['] !          IS FE-T!
    ['] FE-ID      IS FE-TFLD
    ['] IR-ID      IS IR-MAP-VA
    ['] IR-ID      IS IR-UNMAP-VA
    ['] IR-ID      IS IR-WRAP ;

  ' G-RESTORE-B IS RESTORE-HOST-B
  ' G-RESTORE-B IS RESTORE-HOST-FE
  G-RESTORE-B
  INIT-BACKEND
[ELSE]
  INIT-BACKEND
  ' WIRE-SYSTEM-HOOKS IS RESTORE-HOST-B
  \ A bootstrap binary older than WIRE-LIVE-HOOKS keeps the target hooks
  \ for the whole build, as before.
  [DEFINED] WIRE-LIVE-HOOKS [IF] ' WIRE-LIVE-HOOKS [ELSE] ' NOOP [THEN] IS RESTORE-HOST-FE
[THEN]
