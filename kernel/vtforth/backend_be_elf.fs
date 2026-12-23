\ backend_be_elf.fs - Big-Endian ELF64-BE / ELF32-BE builders & BE syscall tables

\ ================================================================
\ Big-Endian ELF64 Executable Builder (ppc64, sparc64)
\ ================================================================

VARIABLE ELF64-BE-ENTRY-OVERRIDE

: ELF64-BE-EMIT-SYMTAB (: -- sz:int )
  8 ELF-DW-ADDRSZ ! 1 ELF-DW-BE !
  FALSE ELF-EMIT-SHSTRTAB
  ELF-EMIT-STRTAB
  ELF-EMIT-SYMS
  ELF-EMIT-DWARF-ALL
  $2000 ELF-EMIT-BASE-SHDRS
  14 ELF-PATCH-EHDR-SHDR
  ELF-CUR-OFF ;

: ELF64-BE-EMIT-HEADER-IMPL (: buf:addr -- )
  DUP ELF-HDR-SZ ERASE
  $7F OVER 0 + C!  [CHAR] E OVER 1 + C!  [CHAR] L OVER 2 + C!  [CHAR] F OVER 3 + C!
  2 OVER 4 + C! \ ELFCLASS64
  2 OVER 5 + C! \ ELFDATA2MSB (big-endian)
  1 OVER 6 + C! \ EV_CURRENT
  2 OVER 16 + B-BE-W! \ ET_EXEC
  ELF-MACH @ OVER 18 + B-BE-W!
  1 OVER 20 + B-BE-D!
  ELF-BASE ELF-HDR-SZ + OVER 24 + B-BE-!
  64 OVER 32 + B-BE-!
  ELF-FLAGS @ OVER 48 + B-BE-D!
  64 OVER 52 + B-BE-W!
  56 OVER 54 + B-BE-W!
  4 OVER 56 + B-BE-W!
  \ Phdr[0]: Code (R+X)
  DUP 64 + >R
  1 R@ 0 + B-BE-D!  5 R@ 4 + B-BE-D!  0 R@ 8 + B-BE-!
  ELF-BASE R@ 16 + B-BE-!  ELF-BASE R@ 24 + B-BE-!  $2000 R> 48 + B-BE-!
  \ Phdr[1]: Data (R+W)
  DUP 120 + >R
  1 R@ 0 + B-BE-D!  6 R@ 4 + B-BE-D!
  ELF-DATA-BASE R@ 16 + B-BE-!  ELF-DATA-BASE R@ 24 + B-BE-!
  $800000 R@ 40 + B-BE-!  $2000 R> 48 + B-BE-!
  \ Phdr[2]: Meta (R+W)
  DUP 176 + >R
  1 R@ 0 + B-BE-D!  6 R@ 4 + B-BE-D!
  ELF-META-BASE R@ 16 + B-BE-!  ELF-META-BASE R@ 24 + B-BE-!
  $1000000 R@ 40 + B-BE-!  $2000 R> 48 + B-BE-!
  \ Phdr[3]: Stack (R+W BSS)
  DUP 232 + >R
  1 R@ 0 + B-BE-D!  6 R@ 4 + B-BE-D!  0 R@ 8 + B-BE-!
  ELF-STACK-BASE R@ 16 + B-BE-!  ELF-STACK-BASE R@ 24 + B-BE-!
  0 R@ 32 + B-BE-!  $100000 R@ 40 + B-BE-!  $2000 R> 48 + B-BE-!
  DROP ;

: ELF64-BE-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  DROP
  DUP B-STG-CSZ ! DUP ELF-CODE-SZ !
  >R
  OVER DUP B-STG-BUF ! ELF-BUF-START !
  ELF64-BE-ENTRY-OVERRIDE @ ?DUP IF NIP 0 ELF64-BE-ENTRY-OVERRIDE ! THEN
  OVER 24 + B-BE-!
  DUP 64 + DUP 32 + R@ SWAP B-BE-! 40 + R> SWAP B-BE-!
  DUP 120 + DUP 8 + ELF-DATA-OFF @ SWAP B-BE-! 32 + ELF-DATA-SZ @ SWAP B-BE-!
  DUP 176 + DUP 8 + ELF-META-OFF @ SWAP B-BE-! 32 + ELF-META-SZ @ SWAP B-BE-!
  DROP
  BE-SWAP-SEGS
  ELF-CODE-SZ @
  ELF-DATA-OFF @ ELF-DATA-SZ @ + MAX
  ELF-META-OFF @ ELF-META-SZ @ + MAX
  ELF-FILE-SZ !
  SYM-ROOT-HDR @ IF
    ELF64-BE-EMIT-SYMTAB
    0 SYM-ROOT-HDR !
  ELSE
    ELF-FILE-SZ @
  THEN ;

\ ================================================================
\ Big-Endian ELF32 Executable Builder (ppc, sparc)
\ ================================================================

VARIABLE EB32-REL-FOFF
VARIABLE EB32-REL-SZ
VARIABLE EB32-REL-CNT
VARIABLE EB32-DYN-FOFF

: ELF32-BE-EMIT-SYMTAB (: -- sz:int )
  4 ELF-DW-ADDRSZ ! 1 ELF-DW-BE !
  PIE-MODE @ ELF-EMIT-SHSTRTAB
  ELF-EMIT-STRTAB
  ELF-EMIT-SYMS
  ELF-EMIT-DWARF-ALL
  $1000 ELF-EMIT-BASE-SHDRS
  PIE-MODE @ IF
    SHN-RELA @ 4 2 PIE-RELA-OFF EB32-REL-FOFF @ EB32-REL-SZ @ 0 0 4 12 ELF-SHDR,
    SHN-DYN  @ 6 2 PIE-RELA-OFF EB32-REL-SZ @ + EB32-DYN-FOFF @ 32 5 0 4 8 ELF-SHDR,
  THEN
  PIE-MODE @ IF 16 ELSE 14 THEN ELF-PATCH-EHDR-SHDR
  ELF-CUR-OFF ;

: ELF32-BE-EMIT-HEADER-IMPL (: buf:addr -- )
  DUP ELF-HDR-SZ ERASE
  $7F OVER 0 + C!  [CHAR] E OVER 1 + C!  [CHAR] L OVER 2 + C!  [CHAR] F OVER 3 + C!
  1 OVER 4 + C! \ ELFCLASS32
  2 OVER 5 + C! \ ELFDATA2MSB (big-endian)
  1 OVER 6 + C! \ EV_CURRENT
  PIE-MODE @ IF 3 ELSE 2 THEN OVER 16 + B-BE-W! \ ET_DYN / ET_EXEC
  ELF-MACH @ OVER 18 + B-BE-W!
  1 OVER 20 + B-BE-D!
  ELF-BASE ELF-HDR-SZ + PIE-VA-IF OVER 24 + B-BE-D!
  52 OVER 28 + B-BE-D! \ e_phoff
  ELF-FLAGS @ OVER 36 + B-BE-D!
  52 OVER 40 + B-BE-W! \ e_ehsize
  32 OVER 42 + B-BE-W! \ e_phentsize
  PIE-MODE @ IF 6 ELSE 4 THEN OVER 44 + B-BE-W!  \ e_phnum
  \ Phdr[0]: Code (R+X)
  DUP 52 + >R
  1 R@ 0 + B-BE-D!  0 R@ 4 + B-BE-D!
  ELF-BASE PIE-VA-IF R@ 8 + B-BE-D!  ELF-BASE PIE-VA-IF R@ 12 + B-BE-D!
  5 R@ 24 + B-BE-D!  $1000 R> 28 + B-BE-D!
  \ Phdr[1]: Data (R+W)
  DUP 84 + >R
  1 R@ 0 + B-BE-D!
  ELF-DATA-BASE PIE-VA-IF R@ 8 + B-BE-D!  ELF-DATA-BASE PIE-VA-IF R@ 12 + B-BE-D!
  $800000 R@ 20 + B-BE-D!  6 R@ 24 + B-BE-D!  $1000 R> 28 + B-BE-D!
  \ Phdr[2]: Meta (R+W)
  DUP 116 + >R
  1 R@ 0 + B-BE-D!
  ELF-META-BASE PIE-VA-IF R@ 8 + B-BE-D!  ELF-META-BASE PIE-VA-IF R@ 12 + B-BE-D!
  $1000000 R@ 20 + B-BE-D!  6 R@ 24 + B-BE-D!  $1000 R> 28 + B-BE-D!
  \ Phdr[3]: Stack (R+W BSS)
  DUP 148 + >R
  1 R@ 0 + B-BE-D!  0 R@ 4 + B-BE-D!
  ELF-STACK-BASE PIE-VA-IF R@ 8 + B-BE-D!  ELF-STACK-BASE PIE-VA-IF R@ 12 + B-BE-D!
  0 R@ 16 + B-BE-D!  $100000 R@ 20 + B-BE-D!  6 R@ 24 + B-BE-D!  $1000 R> 28 + B-BE-D!
  \ --pie: Phdr[4] PT_LOAD (R) for .rela.dyn + .dynamic, Phdr[5] PT_DYNAMIC
  PIE-MODE @ IF
    DUP 180 + >R
    1 R@ B-BE-D!  PIE-RELA-OFF R@ 8 + B-BE-D!  PIE-RELA-OFF R@ 12 + B-BE-D!
    4 R@ 24 + B-BE-D!  $1000 R> 28 + B-BE-D!
    DUP 212 + >R
    2 R@ B-BE-D!  4 R@ 24 + B-BE-D!  4 R> 28 + B-BE-D!
  THEN
  DROP ;

VARIABLE EB32-SEG-OFF
VARIABLE EB32-SEG-SZ
VARIABLE EB32-PIE-OFF

\ One R_*_RELATIVE per marked, non-zero image pointer in a segment. Runs before
\ the big-endian swap, while the cells are still in host order; each cell is
\ rewritten to its PIE address and _start stores load base + addend.
: EB32-REL-SCAN (: bmap:addr bits:int seg-off:int seg-sz:int pie-off:int -- )
  EB32-PIE-OFF ! EB32-SEG-SZ ! EB32-SEG-OFF !
  0 ?DO
    I 2 LSHIFT EB32-SEG-SZ @ < IF
      DUP I B-BMAP-SET? IF
        ELF-BUF-START @ EB32-SEG-OFF @ + I 2 LSHIFT +
        DUP B-D@
        DUP 0<> OVER B-IS-TGT-VA? AND IF
          PIE-VA DUP ROT B-D!
          EB32-PIE-OFF @ I 2 LSHIFT + B-BE-D,
          REL-RELA-TYPE @ B-BE-D,
          B-BE-D,
          1 EB32-REL-CNT +!
        ELSE 2DROP THEN
      THEN
    THEN
  LOOP DROP ;

\ Read-only PT_LOAD at PIE-RELA-OFF: .rela.dyn followed by .dynamic
: ELF32-BE-EMIT-PIE-RELA-SEG (: -- )
  BEGIN ELF-CUR-OFF 4095 AND 0<> WHILE 0 B-C, REPEAT
  ELF-CUR-OFF EB32-REL-FOFF !
  0 EB32-REL-CNT !
  REL-D-BMAP @ ?DUP IF
    REL-D-BITS @ ELF-DATA-OFF @ ELF-DATA-SZ @ PIE-DATA-OFF EB32-REL-SCAN
  THEN
  REL-M-BMAP @ ?DUP IF
    REL-M-BITS @ ELF-META-OFF @ ELF-META-SZ @ PIE-META-OFF EB32-REL-SCAN
  THEN
  ELF-CUR-OFF EB32-REL-FOFF @ - EB32-REL-SZ !
  ELF-CUR-OFF EB32-DYN-FOFF !
  7 B-BE-D, PIE-RELA-OFF B-BE-D,     \ DT_RELA
  8 B-BE-D, EB32-REL-SZ @ B-BE-D,    \ DT_RELASZ
  9 B-BE-D, 12 B-BE-D,               \ DT_RELAENT
  0 B-BE-D, 0 B-BE-D, ;              \ DT_NULL

: ELF32-BE-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  DROP
  DUP B-STG-CSZ ! DUP ELF-CODE-SZ !
  >R
  OVER DUP B-STG-BUF ! ELF-BUF-START !
  PIE-VA-IF OVER 24 + B-BE-D!
  DUP 52 + DUP 16 + R@ SWAP B-BE-D! 20 + R> SWAP B-BE-D!
  DUP 84 + DUP 4 + ELF-DATA-OFF @ SWAP B-BE-D! 16 + ELF-DATA-SZ @ SWAP B-BE-D!
  DUP 116 + DUP 4 + ELF-META-OFF @ SWAP B-BE-D! 16 + ELF-META-SZ @ SWAP B-BE-D!
  DROP
  PIE-MODE @ IF
    ELF32-BE-EMIT-PIE-RELA-SEG
    ELF-BUF-START @ EB32-REL-CNT @ B-REL-PATCH-CNT
    \ Phdr[4]: PT_LOAD covering .rela.dyn + .dynamic
    ELF-BUF-START @ 180 + >R
    EB32-REL-FOFF @ R@ 4 + B-BE-D!
    EB32-REL-SZ @ 32 + DUP R@ 16 + B-BE-D! R> 20 + B-BE-D!
    \ Phdr[5]: PT_DYNAMIC
    ELF-BUF-START @ 212 + >R
    EB32-DYN-FOFF @ R@ 4 + B-BE-D!
    PIE-RELA-OFF EB32-REL-SZ @ + DUP R@ 8 + B-BE-D! R@ 12 + B-BE-D!
    32 R@ 16 + B-BE-D! 32 R> 20 + B-BE-D!
  THEN
  BE-SWAP-SEGS
  PIE-MODE @ IF
    ELF-CUR-OFF
  ELSE
    ELF-CODE-SZ @
    ELF-DATA-OFF @ ELF-DATA-SZ @ + MAX
    ELF-META-OFF @ ELF-META-SZ @ + MAX
  THEN
  ELF-FILE-SZ !
  SYM-ROOT-HDR @ IF
    ELF32-BE-EMIT-SYMTAB
    0 SYM-ROOT-HDR !
  ELSE
    ELF-FILE-SZ @
  THEN ;

\ ================================================================
\ Linux PowerPC & SPARC Syscall Number Tables
\ ================================================================

: PPC-EMIT-SYSCALLS-IMPL (: -- )
  3   S" SYS-READ"         TGT-MK-CONST
  4   S" SYS-WRITE"        TGT-MK-CONST
  5   S" SYS-OPEN"         TGT-MK-CONST
  6   S" SYS-CLOSE"        TGT-MK-CONST
  ARCH-CELL-SIZE 4 = IF 192 ELSE 90 THEN S" SYS-MMAP" TGT-MK-CONST
  125 S" SYS-MPROTECT"     TGT-MK-CONST
  91  S" SYS-MUNMAP"       TGT-MK-CONST
  1   S" SYS-EXIT"         TGT-MK-CONST
  93  S" SYS-FTRUNCATE"    TGT-MK-CONST
  286 S" SYS-OPENAT"       TGT-MK-CONST
  360 S" SYS-MEMFD-CREATE" TGT-MK-CONST
  120 S" SYS-CLONE"        TGT-MK-CONST
  11  S" SYS-EXECVE"       TGT-MK-CONST
  114 S" SYS-WAIT4"        TGT-MK-CONST
  316 S" SYS-DUP3"         TGT-MK-CONST
  317 S" SYS-PIPE2"        TGT-MK-CONST
  292 S" SYS-UNLINKAT"     TGT-MK-CONST ;

: SPARC-EMIT-SYSCALLS-IMPL (: -- )
  3   S" SYS-READ"         TGT-MK-CONST
  4   S" SYS-WRITE"        TGT-MK-CONST
  5   S" SYS-OPEN"         TGT-MK-CONST
  6   S" SYS-CLOSE"        TGT-MK-CONST
  71  S" SYS-MMAP"         TGT-MK-CONST
  74  S" SYS-MPROTECT"     TGT-MK-CONST
  73  S" SYS-MUNMAP"       TGT-MK-CONST
  1   S" SYS-EXIT"         TGT-MK-CONST
  130 S" SYS-FTRUNCATE"    TGT-MK-CONST
  284 S" SYS-OPENAT"       TGT-MK-CONST
  348 S" SYS-MEMFD-CREATE" TGT-MK-CONST
  217 S" SYS-CLONE"        TGT-MK-CONST
  59  S" SYS-EXECVE"       TGT-MK-CONST
  7   S" SYS-WAIT4"        TGT-MK-CONST
  320 S" SYS-DUP3"         TGT-MK-CONST
  321 S" SYS-PIPE2"        TGT-MK-CONST
  290 S" SYS-UNLINKAT"     TGT-MK-CONST ;

: M68K-EMIT-SYSCALLS-IMPL (: -- )
  3   S" SYS-READ"         TGT-MK-CONST
  4   S" SYS-WRITE"        TGT-MK-CONST
  5   S" SYS-OPEN"         TGT-MK-CONST
  6   S" SYS-CLOSE"        TGT-MK-CONST
  192 S" SYS-MMAP"         TGT-MK-CONST
  125 S" SYS-MPROTECT"     TGT-MK-CONST
  91  S" SYS-MUNMAP"       TGT-MK-CONST
  1   S" SYS-EXIT"         TGT-MK-CONST
  93  S" SYS-FTRUNCATE"    TGT-MK-CONST
  288 S" SYS-OPENAT"       TGT-MK-CONST
  353 S" SYS-MEMFD-CREATE" TGT-MK-CONST
  120 S" SYS-CLONE"        TGT-MK-CONST
  11  S" SYS-EXECVE"       TGT-MK-CONST
  114 S" SYS-WAIT4"        TGT-MK-CONST
  326 S" SYS-DUP3"         TGT-MK-CONST
  327 S" SYS-PIPE2"        TGT-MK-CONST
  294 S" SYS-UNLINKAT"     TGT-MK-CONST ;

\ ================================================================
\ Linux/m68k ELF32-BE OS Backend
\ ================================================================

: ELF32-M68K-NAME-STR (: -- a:addr u:int ) S" linux" ;

: ELF32-M68K-EMIT-HEADER-IMPL (: buf:addr -- )
  PIE-MODE @ IF ." Error: --pie is not supported on m68k" CR ABORT THEN
  4 ELF-MACH ! 0 ELF-FLAGS ! \ EM_68K
  ELF32-BE-EMIT-HEADER-IMPL ;

: ELF32-M68K-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  24 ELF-DF-RA ! 15 ELF-DF-SP ! 2 ELF-DF-CALIGN ! -4 ELF-DF-DALIGN ! 4 ELF-DF-CFA-OFF !
  13 ELF-DF-R1 ! 14 ELF-DF-R2 !
  ELF32-BE-FINALIZE-IMPL ;

: ELF32-M68K-WIRE-TARGET-IMPL (: -- )
  S" ELF32-M68K-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;

: REG-LINUX-M68K (: -- )
  ['] ELF32-M68K-WIRE-TARGET-IMPL
  ['] ELF64-SET-OUTBUF-IMPL
  ['] ELF64-SET-LAYOUT-IMPL
  ['] M68K-EMIT-SYSCALLS-IMPL
  ['] B-WRITE-EXEC-IMPL
  ['] ELF32-M68K-FINALIZE-IMPL
  ['] ELF32-M68K-EMIT-HEADER-IMPL
  ELF-HDR-SZ ELF-STACK-BASE ELF-META-BASE ELF-DATA-BASE ELF-BASE
  S" m68k" S" linux" REGISTER-OS DROP ;
