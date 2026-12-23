\ backend_elf32.fs - Little-Endian ELF32 Executable Builder (i386, ARM)
\ Same 4-segment layout as the ELF64/ELF32-BE writers; addresses are 4 bytes.
\ DWARF comes from the shared writer in backend_elf.fs (4-byte LE addresses).
\ --pie emits ET_DYN with an R_386_RELATIVE table (applied by _start itself)
\ plus PT_DYNAMIC; every address written here is then mapped with PIE-VA-IF.

VARIABLE E32-REL-FOFF
VARIABLE E32-REL-SZ
VARIABLE E32-REL-CNT
VARIABLE E32-DYN-FOFF

\ ================================================================
\ .shstrtab / .strtab / .symtab / DWARF / section headers
\ ================================================================

: ELF32-EMIT-SYMTAB (: -- sz:int )
  4 ELF-DW-ADDRSZ ! 0 ELF-DW-BE !
  FALSE ELF-EMIT-SHSTRTAB
  PIE-MODE @ IF
    \ i386 and ARM use REL (implicit addend), not RELA
    S" .rel.dyn" ELF-SHNAME, SHN-RELA !
    S" .dynamic" ELF-SHNAME, SHN-DYN  !
    ELF-CUR-OFF ELF-SHSTR-OFF @ - ELF-SHSTR-LEN !
  THEN
  ELF-EMIT-STRTAB
  ELF-EMIT-SYMS
  ELF-EMIT-DWARF-ALL
  $1000 ELF-EMIT-BASE-SHDRS
  PIE-MODE @ IF
    SHN-RELA @ 9 2 PIE-RELA-OFF E32-REL-FOFF @ E32-REL-SZ @ 0 0 4 8 ELF-SHDR,
    SHN-DYN  @ 6 2 PIE-RELA-OFF E32-REL-SZ @ + E32-DYN-FOFF @ 32 5 0 4 8 ELF-SHDR,
  THEN
  PIE-MODE @ IF 16 ELSE 14 THEN ELF-PATCH-EHDR-SHDR
  ELF-CUR-OFF ;

\ ================================================================
\ ELF32 header, program headers & finalization
\ ================================================================

: E32-PHDR! (: type:int off:int va:any fsz:int msz:int flags:int ph:addr -- )
  >R
  R@ 24 + B-D!  R@ 20 + B-D!  R@ 16 + B-D!
  DUP R@ 8 + B-D! R@ 12 + B-D!
  R@ 4 + B-D!  R@ B-D!
  $1000 R> 28 + B-D! ;

: ELF32-LE-EMIT-HEADER-IMPL (: buf:addr -- )
  DUP ELF-HDR-SZ ERASE
  $7F OVER 0 + C!  [CHAR] E OVER 1 + C!  [CHAR] L OVER 2 + C!  [CHAR] F OVER 3 + C!
  1 OVER 4 + C! \ ELFCLASS32
  1 OVER 5 + C! \ ELFDATA2LSB
  1 OVER 6 + C! \ EV_CURRENT
  PIE-MODE @ IF 3 ELSE 2 THEN OVER 16 + B-W! \ ET_DYN / ET_EXEC
  ELF-MACH @ OVER 18 + B-W!
  1 OVER 20 + B-D!
  ELF-BASE ELF-HDR-SZ + PIE-VA-IF OVER 24 + B-D!
  52 OVER 28 + B-D! \ e_phoff
  ELF-FLAGS @ OVER 36 + B-D!
  52 OVER 40 + B-W! \ e_ehsize
  32 OVER 42 + B-W! \ e_phentsize
  PIE-MODE @ IF 6 ELSE 4 THEN OVER 44 + B-W!  \ e_phnum
  \ Phdr[0..3]: Code (R+X), Data (R+W), Meta (R+W), Stack (R+W BSS)
  >R
  1 0 ELF-BASE       PIE-VA-IF 0 0         5 R@ 52 +  E32-PHDR!
  1 0 ELF-DATA-BASE  PIE-VA-IF 0 $800000   6 R@ 84 +  E32-PHDR!
  1 0 ELF-META-BASE  PIE-VA-IF 0 $1000000  6 R@ 116 + E32-PHDR!
  1 0 ELF-STACK-BASE PIE-VA-IF 0 $100000   6 R@ 148 + E32-PHDR!
  \ --pie: Phdr[4] PT_LOAD (R) for .rel.dyn + .dynamic, Phdr[5] PT_DYNAMIC
  PIE-MODE @ IF
    1 0 PIE-RELA-OFF 0 0 4 R@ 180 + E32-PHDR!
    2 0 0 0 0 4 R@ 212 + E32-PHDR!
    4 R@ 212 + 28 + B-D!
  THEN
  R> DROP ;


VARIABLE E32-SEG-OFF
VARIABLE E32-SEG-SZ
VARIABLE E32-PIE-OFF

\ One R_386_RELATIVE per marked, non-zero image pointer in a segment; the cell
\ is rewritten to its PIE address (implicit addend), _start adds the load base.
: E32-REL-SCAN (: bmap:addr bits:int seg-off:int seg-sz:int pie-off:int -- )
  E32-PIE-OFF ! E32-SEG-SZ ! E32-SEG-OFF !
  0 ?DO
    I 2 LSHIFT E32-SEG-SZ @ < IF
      DUP I B-BMAP-SET? IF
        ELF-BUF-START @ E32-SEG-OFF @ + I 2 LSHIFT +
        DUP B-D@
        DUP 0<> OVER B-IS-TGT-VA? AND IF
          PIE-VA SWAP B-D!
          E32-PIE-OFF @ I 2 LSHIFT + B-D,
          REL-RELA-TYPE @ B-D,
          1 E32-REL-CNT +!
        ELSE 2DROP THEN
      THEN
    THEN
  LOOP DROP ;

\ Read-only PT_LOAD at PIE-RELA-OFF: .rel.dyn followed by .dynamic
: ELF32-EMIT-PIE-REL-SEG (: -- )
  BEGIN ELF-CUR-OFF 4095 AND 0<> WHILE 0 B-C, REPEAT
  ELF-CUR-OFF E32-REL-FOFF !
  0 E32-REL-CNT !
  REL-D-BMAP @ ?DUP IF
    REL-D-BITS @ ELF-DATA-OFF @ ELF-DATA-SZ @ PIE-DATA-OFF E32-REL-SCAN
  THEN
  REL-M-BMAP @ ?DUP IF
    REL-M-BITS @ ELF-META-OFF @ ELF-META-SZ @ PIE-META-OFF E32-REL-SCAN
  THEN
  ELF-CUR-OFF E32-REL-FOFF @ - E32-REL-SZ !
  ELF-CUR-OFF E32-DYN-FOFF !
  17 B-D, PIE-RELA-OFF B-D,      \ DT_REL
  18 B-D, E32-REL-SZ @ B-D,      \ DT_RELSZ
  19 B-D, 8 B-D,                 \ DT_RELENT
  0 B-D, 0 B-D, ;                \ DT_NULL

: ELF32-LE-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  DROP
  DUP ELF-CODE-SZ !
  >R
  OVER ELF-BUF-START !
  PIE-VA-IF OVER 24 + B-D!
  DUP 52 + DUP 16 + R@ SWAP B-D! 20 + R> SWAP B-D!
  DUP 84 + DUP 4 + ELF-DATA-OFF @ SWAP B-D! 16 + ELF-DATA-SZ @ SWAP B-D!
  DUP 116 + DUP 4 + ELF-META-OFF @ SWAP B-D! 16 + ELF-META-SZ @ SWAP B-D!
  DROP
  PIE-MODE @ IF
    ELF32-EMIT-PIE-REL-SEG
    ELF-BUF-START @ E32-REL-CNT @ B-REL-PATCH-CNT
    \ Phdr[4]: PT_LOAD covering .rel.dyn + .dynamic
    ELF-BUF-START @ 180 + >R
    E32-REL-FOFF @ R@ 4 + B-D!
    E32-REL-SZ @ 32 + DUP R@ 16 + B-D! R> 20 + B-D!
    \ Phdr[5]: PT_DYNAMIC
    ELF-BUF-START @ 212 + >R
    E32-DYN-FOFF @ R@ 4 + B-D!
    PIE-RELA-OFF E32-REL-SZ @ + DUP R@ 8 + B-D! R@ 12 + B-D!
    32 R@ 16 + B-D! 32 R> 20 + B-D!
    ELF-CUR-OFF
  ELSE
    ELF-CODE-SZ @
    ELF-DATA-OFF @ ELF-DATA-SZ @ + MAX
    ELF-META-OFF @ ELF-META-SZ @ + MAX
  THEN
  ELF-FILE-SZ !
  SYM-ROOT-HDR @ IF
    ELF32-EMIT-SYMTAB
    0 SYM-ROOT-HDR !
  ELSE
    ELF-FILE-SZ @
  THEN ;
