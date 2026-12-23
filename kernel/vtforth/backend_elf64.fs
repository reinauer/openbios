\ backend_elf64.fs - Little-Endian ELF64 Executable & Static-PIE Builder

: ELF64-EMIT-SYMTAB (: -- sz:int )
  8 ELF-DW-ADDRSZ ! 0 ELF-DW-BE !
  PIE-MODE @ ELF-EMIT-SHSTRTAB
  ELF-EMIT-STRTAB
  ELF-EMIT-SYMS
  ELF-EMIT-DWARF-ALL
  $1000 ELF-EMIT-BASE-SHDRS
  PIE-MODE @ IF
    SHN-RELA @ 4 2 PIE-RELA-OFF ELF-RELA-FOFF @ ELF-RELA-SZ @ 0 0 8 24 ELF-SHDR,
    SHN-DYN  @ 6 2 PIE-RELA-OFF ELF-RELA-SZ @ + ELF-DYN-FOFF @ 64 0 0 8 16 ELF-SHDR,
  THEN
  PIE-MODE @ IF 16 ELSE 14 THEN ELF-PATCH-EHDR-SHDR
  ELF-CUR-OFF ;

VARIABLE E64-SEG-OFF
VARIABLE E64-SEG-SZ
VARIABLE E64-PIE-OFF

\ Emit R_*_RELATIVE for every marked non-zero target pointer in a segment
: E64-REL-SCAN (: bmap:addr bits:int seg-off:int seg-sz:int pie-off:int -- )
  E64-PIE-OFF ! E64-SEG-SZ ! E64-SEG-OFF !
  0 ?DO
    I 3 LSHIFT E64-SEG-SZ @ < IF
      DUP I B-BMAP-SET? IF
        ELF-BUF-START @ E64-SEG-OFF @ + I 3 LSHIFT +
        DUP @
        DUP 0<> OVER B-IS-TGT-VA? AND IF
          PIE-VA
          E64-PIE-OFF @ I 3 LSHIFT + B-,
          REL-RELA-TYPE @ B-,
          DUP B-,
          SWAP B-!
          1 ELF-RELA-CNT +!
        ELSE 2DROP THEN
      THEN
    THEN
  LOOP DROP ;

: ELF64-EMIT-PIE-RELA-SEG (: -- )
  \ Pad to next 4K boundary for read-only PT_LOAD holding .rela.dyn + .dynamic
  BEGIN ELF-CUR-OFF 4095 AND 0<> WHILE 0 B-C, REPEAT
  ELF-CUR-OFF ELF-RELA-FOFF !
  0 ELF-RELA-CNT !
  REL-D-BMAP @ ?DUP IF
    REL-D-BITS @ ELF-DATA-OFF @ ELF-DATA-SZ @ PIE-DATA-OFF E64-REL-SCAN
  THEN
  REL-M-BMAP @ ?DUP IF
    REL-M-BITS @ ELF-META-OFF @ ELF-META-SZ @ PIE-META-OFF E64-REL-SCAN
  THEN
  ELF-CUR-OFF ELF-RELA-FOFF @ - ELF-RELA-SZ !
  \ Emit minimal .dynamic table (DT_RELA, DT_RELASZ, DT_RELAENT, DT_NULL)
  ELF-CUR-OFF ELF-DYN-FOFF !
  7 B-, PIE-RELA-OFF B-,
  8 B-, ELF-RELA-SZ @ B-,
  9 B-, 24 B-,
  0 B-, 0 B-, ;

: ELF64-EMIT-HEADER-IMPL (: buf:addr -- )
  DUP ELF-HDR-SZ ERASE
  $7F OVER 0 + C!  [CHAR] E OVER 1 + C!  [CHAR] L OVER 2 + C!  [CHAR] F OVER 3 + C!
  2 OVER 4 + C!
  1 OVER 5 + C!
  1 OVER 6 + C!
  PIE-MODE @ IF 3 ELSE 2 THEN OVER 16 + B-W!
  ELF-MACH @ OVER 18 + B-W!
  1 OVER 20 + B-D!
  ELF-BASE ELF-HDR-SZ + PIE-VA-IF OVER 24 + B-!
  64 OVER 32 + B-!
  ELF-FLAGS @ OVER 48 + B-D!
  64 OVER 52 + B-W!
  56 OVER 54 + B-W!
  PIE-MODE @ IF 6 ELSE 4 THEN OVER 56 + B-W!
  \ Phdr[0]: Code (R+X)
  DUP 64 + >R
  1 R@ 0 + B-D!  5 R@ 4 + B-D!  0 R@ 8 + B-!
  ELF-BASE PIE-VA-IF R@ 16 + B-!  ELF-BASE PIE-VA-IF R@ 24 + B-!  $1000 R> 48 + B-!
  \ Phdr[1]: Data (R+W)
  DUP 120 + >R
  1 R@ 0 + B-D!  6 R@ 4 + B-D!
  ELF-DATA-BASE PIE-VA-IF R@ 16 + B-!  ELF-DATA-BASE PIE-VA-IF R@ 24 + B-!
  $800000 R@ 40 + B-!  $1000 R> 48 + B-!
  \ Phdr[2]: Meta (R+W)
  DUP 176 + >R
  1 R@ 0 + B-D!  6 R@ 4 + B-D!
  ELF-META-BASE PIE-VA-IF R@ 16 + B-!  ELF-META-BASE PIE-VA-IF R@ 24 + B-!
  $1000000 R@ 40 + B-!  $1000 R> 48 + B-!
  \ Phdr[3]: Stack (R+W BSS)
  DUP 232 + >R
  1 R@ 0 + B-D!  6 R@ 4 + B-D!  0 R@ 8 + B-!
  ELF-STACK-BASE PIE-VA-IF R@ 16 + B-!  ELF-STACK-BASE PIE-VA-IF R@ 24 + B-!
  0 R@ 32 + B-!  $100000 R@ 40 + B-!  $1000 R> 48 + B-!
  PIE-MODE @ IF
    \ Phdr[4]: Rela + Dynamic (R)
    DUP 288 + >R
    1 R@ 0 + B-D!  4 R@ 4 + B-D!
    PIE-RELA-OFF R@ 16 + B-!  PIE-RELA-OFF R@ 24 + B-!
    $1000 R> 48 + B-!
    \ Phdr[5]: PT_DYNAMIC (R)
    DUP 344 + >R
    2 R@ 0 + B-D!  4 R@ 4 + B-D!
    8 R> 48 + B-!
  THEN
  DROP ;

: ELF64-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  DROP
  DUP ELF-CODE-SZ !
  >R
  OVER ELF-BUF-START !
  PIE-VA-IF OVER 24 + B-!
  DUP 64 + DUP 32 + R@ SWAP B-! 40 + R> SWAP B-!
  DUP 120 + DUP 8 + ELF-DATA-OFF @ SWAP B-! 32 + ELF-DATA-SZ @ SWAP B-!
  DUP 176 + DUP 8 + ELF-META-OFF @ SWAP B-! 32 + ELF-META-SZ @ SWAP B-!
  DROP
  PIE-MODE @ IF
    ELF64-EMIT-PIE-RELA-SEG
    ELF-BUF-START @ ELF-RELA-CNT @ B-REL-PATCH-CNT
    \ Patch Phdr[4] (PT_LOAD for .rela.dyn + .dynamic)
    ELF-BUF-START @ 288 + >R
    ELF-RELA-FOFF @ R@ 8 + B-!
    ELF-RELA-SZ @ 64 + R@ 32 + B-!
    ELF-RELA-SZ @ 64 + R> 40 + B-!
    \ Patch Phdr[5] (PT_DYNAMIC)
    ELF-BUF-START @ 344 + >R
    ELF-DYN-FOFF @ R@ 8 + B-!
    PIE-RELA-OFF ELF-RELA-SZ @ + R@ 16 + B-!
    PIE-RELA-OFF ELF-RELA-SZ @ + R@ 24 + B-!
    64 R@ 32 + B-!
    64 R> 40 + B-!
  THEN
  PIE-MODE @ IF
    ELF-CUR-OFF
  ELSE
    ELF-CODE-SZ @
    ELF-DATA-OFF @ ELF-DATA-SZ @ + MAX
    ELF-META-OFF @ ELF-META-SZ @ + MAX
  THEN
  ELF-FILE-SZ !
  SYM-ROOT-HDR @ IF
    ELF64-EMIT-SYMTAB
    0 SYM-ROOT-HDR !
  ELSE
    ELF-FILE-SZ @
  THEN ;


: ELF64-NAME-STR (: -- a:addr u:int ) S" linux" ;

: ELF64-EMIT-SYSCALLS-IMPL (: -- )
  0   S" SYS-READ"         TGT-MK-CONST
  1   S" SYS-WRITE"        TGT-MK-CONST
  2   S" SYS-OPEN"         TGT-MK-CONST
  3   S" SYS-CLOSE"        TGT-MK-CONST
  9   S" SYS-MMAP"         TGT-MK-CONST
  10  S" SYS-MPROTECT"     TGT-MK-CONST
  11  S" SYS-MUNMAP"       TGT-MK-CONST
  60  S" SYS-EXIT"         TGT-MK-CONST
  77  S" SYS-FTRUNCATE"    TGT-MK-CONST
  257 S" SYS-OPENAT"       TGT-MK-CONST
  319 S" SYS-MEMFD-CREATE" TGT-MK-CONST
  56  S" SYS-CLONE"        TGT-MK-CONST
  59  S" SYS-EXECVE"       TGT-MK-CONST
  61  S" SYS-WAIT4"        TGT-MK-CONST
  292 S" SYS-DUP3"         TGT-MK-CONST
  293 S" SYS-PIPE2"        TGT-MK-CONST
  263 S" SYS-UNLINKAT"     TGT-MK-CONST ;


: ELF64-WIRE-TARGET-IMPL (: -- )
  S" ELF64-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;

