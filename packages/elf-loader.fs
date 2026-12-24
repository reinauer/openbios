\
\ OpenBIOS ELF32 / ELF64 program loader (IEEE 1275-1994 FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2003 SONE Takeshi
\   Copyright (C) 2002, 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\   Copyright (C) 2009 Laurent Vivier (Laurent@vivier.eu)
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" elf-loader" device-name

headerless

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" state-valid" find-xt value state-valid-xt
" load-state" find-xt value load-state-xt
" >ls.entry" find-xt value ls-entry-xt
" >ls.file-size" find-xt value ls-size-xt
" >ls.file-type" find-xt value ls-type-xt
" elf" find-xt value type-elf-xt
" (arch-init-program)" find-xt value arch-init-xt
" (arch-elf-ok?)" find-xt value arch-elf-ok-xt
" (elf-claim)" find-xt value elf-claim-xt
" (flush-icache-range)" find-xt value flush-icache-xt
" (elf-map)" find-xt value elf-map-xt

: get-load-base ( -- addr )
  " load-base" $find if execute else 2drop 0 then
;

: set-state-valid ( flag -- )
  state-valid-xt execute !
;

: set-ls-entry ( val -- )
  load-state-xt execute ls-entry-xt execute !
;

: set-ls-size ( val -- )
  load-state-xt execute ls-size-xt execute !
;

: set-ls-type ( val -- )
  load-state-xt execute ls-type-xt execute !
;

: type-elf ( -- n )
  type-elf-xt execute
;

\ -------------------------------------------------------------------------
\ Endian-aware unaligned ELF field readers (supports 32/64-bit, BE/LE)
\ -------------------------------------------------------------------------

0 value elf-le?
0 value elf-64?

: get-be16 ( addr -- u )
  dup 1+ c@ swap c@ bwjoin
;

: get-le16 ( addr -- u )
  dup c@ swap 1+ c@ bwjoin
;

: get-be32 ( addr -- u )
  dup 2+ get-be16 swap get-be16 wljoin
;

: get-le32 ( addr -- u )
  dup get-le16 swap 2+ get-le16 wljoin
;

: elf-w@ ( addr -- u16 )
  elf-le? if get-le16 else get-be16 then
;

: elf-l@ ( addr -- u32 )
  elf-le? if get-le32 else get-be32 then
;

\ 64-bit native cell fetch (only invoked on 64-bit targets when elf-64? is true)
: elf-x@ ( addr -- u64 )
  elf-le? if
    dup 4 + get-le32 d# 32 lshift swap get-le32 or
  else
    dup get-be32 d# 32 lshift swap 4 + get-be32 or
  then
;

\ -------------------------------------------------------------------------
\ Parsed ELF header & program-header working state
\ -------------------------------------------------------------------------

0 value el-base
0 value el-entry
0 value el-phoff
0 value el-phentsize
0 value el-phnum
0 value el-idx
0 value el-ph
0 value el-poffs
0 value el-vaddr
0 value el-filesz
0 value el-memsz
0 value el-copy
0 value el-dest

0 value el-dev
0 value el-seek-xt
0 value el-read-xt
0 value el-offs
0 value el-hdrbuf
0 value el-phbuf
0 value el-phtbl-sz
0 value el-img-end

\ Parse e_entry, e_phoff, e_phentsize, e_phnum from validated ELF header
: parse-ehdr ( hdr -- )
  elf-64? if
    dup h# 18 + elf-x@ to el-entry
    dup h# 20 + elf-x@ to el-phoff
    dup h# 36 + elf-w@ to el-phentsize
        h# 38 + elf-w@ to el-phnum
  else
    dup h# 18 + elf-l@ to el-entry
    dup h# 1c + elf-l@ to el-phoff
    dup h# 2a + elf-w@ to el-phentsize
        h# 2c + elf-w@ to el-phnum
  then
;

\ Parse PT_LOAD segment fields from phdr at el-ph
: parse-phdr ( ph -- type )
  dup elf-l@ swap
  elf-64? if
    dup h# 08 + elf-x@ to el-poffs
    dup h# 10 + elf-x@ to el-vaddr
    dup h# 20 + elf-x@ to el-filesz
        h# 28 + elf-x@ to el-memsz
  else
    dup h# 04 + elf-l@ to el-poffs
    dup h# 08 + elf-l@ to el-vaddr
    dup h# 10 + elf-l@ to el-filesz
        h# 14 + elf-l@ to el-memsz
  then
;

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Check if memory at addr holds a valid native ELF executable header
: probe-image ( addr -- flag )
  \ Magic: 0x7f 'E' 'L' 'F'
  dup c@ h# 7f <> if drop false exit then
  dup 1+ c@ h# 45 <> if drop false exit then
  dup 2+ c@ h# 4c <> if drop false exit then
  dup 3 + c@ h# 46 <> if drop false exit then
  \ EI_VERSION == EV_CURRENT (1)
  dup 6 + c@ 1 <> if drop false exit then

  \ Capture class (1=ELF32, 2=ELF64) and data encoding (1=LSB, 2=MSB)
  dup 4 + c@ 2 = to elf-64?
  dup 5 + c@ 1 = to elf-le?

  \ e_type == ET_EXEC (2), e_version == EV_CURRENT (1)
  dup h# 10 + elf-w@ 2 <> if drop false exit then
  dup h# 14 + elf-l@ 1 <> if drop false exit then

  \ e_phentsize must match Elf32_Phdr (32) or Elf64_Phdr (56)
  elf-64? if
    dup h# 36 + elf-w@ h# 38 <> if drop false exit then
  else
    dup h# 2a + elf-w@ h# 20 <> if drop false exit then
  then

  \ Check architecture class, endianness, and e_machine via arch hook
  arch-elf-ok-xt 0= if drop false exit then
  dup 4 + c@                            \ class
  over 5 + c@                           \ data
  rot h# 12 + elf-w@                    \ e_machine
  arch-elf-ok-xt execute
;

\ Scan raw device for an ELF executable and read full image into load-base
\ ( addr dev-ih -- size )
: load ( addr dev-ih -- size )
  nip
  0 set-state-valid

  dup to el-dev
  dup ihandle>phandle " seek" rot find-method 0= if drop 0 exit then
  to el-seek-xt
  ihandle>phandle " read" rot find-method 0= if 0 exit then
  to el-read-xt

  h# 40 alloc-mem to el-hdrbuf
  el-hdrbuf 0= if 0 exit then

  \ Scan first 32 * 0x100 = 0x2000 bytes (MAX_HEADERS * BS)
  0 to el-offs
  false
  begin el-offs h# 2000 u< over 0= and while
    el-offs 0 el-seek-xt el-dev call-package 0>= if
      el-hdrbuf h# 40 el-read-xt el-dev call-package h# 40 = if
        el-hdrbuf probe-image if
          drop true
        else
          el-offs h# 100 + to el-offs
        then
      else
        h# 2000 to el-offs
      then
    else
      h# 2000 to el-offs
    then
  repeat

  0= if
    el-hdrbuf h# 40 free-mem 0 exit
  then

  el-hdrbuf parse-ehdr
  el-hdrbuf h# 40 free-mem

  el-phnum 0= el-phnum h# 20 u> or if
    0 exit
  then

  \ Read program headers to determine total file extent
  el-phnum el-phentsize * to el-phtbl-sz
  el-phtbl-sz alloc-mem to el-phbuf
  el-phbuf 0= if 0 exit then

  el-offs el-phoff + 0 el-seek-xt el-dev call-package 0< if
    el-phbuf el-phtbl-sz free-mem 0 exit
  then
  el-phbuf el-phtbl-sz el-read-xt el-dev call-package el-phtbl-sz <> if
    el-phbuf el-phtbl-sz free-mem 0 exit
  then

  el-phoff el-phtbl-sz + to el-img-end
  0 to el-idx
  begin el-idx el-phnum u< while
    el-phbuf el-idx el-phentsize * + parse-phdr
    1 = if                              \ PT_LOAD
      el-poffs el-filesz + dup el-img-end u> if
        to el-img-end
      else
        drop
      then
    then
    el-idx 1+ to el-idx
  repeat

  el-phbuf el-phtbl-sz free-mem

  \ Read entire ELF image from el-offs into load-base
  el-offs 0 el-seek-xt el-dev call-package 0< if 0 exit then
  get-load-base el-img-end el-read-xt el-dev call-package
  el-img-end <> if 0 exit then

  el-img-end set-ls-size
  type-elf set-ls-type
  el-img-end
;

\ Relocate ELF PT_LOAD segments from load-base into memory and init CPU state
: init-program ( -- )
  get-load-base to el-base
  el-base probe-image 0= if exit then
  el-base parse-ehdr

  0 to el-idx
  begin el-idx el-phnum u< while
    el-base el-phoff + el-idx el-phentsize * + parse-phdr
    1 = if                              \ PT_LOAD
      el-memsz 0> if
        \ Claim virtual/physical memory where supported
        elf-claim-xt ?dup if
          el-vaddr el-memsz rot execute
        then

        \ Address at which the firmware sees the segment
        el-vaddr elf-map-xt ?dup if execute then to el-dest

        \ Copy initialized file bytes
        el-filesz el-memsz min to el-copy
        el-copy 0> if
          el-base el-poffs + el-dest el-copy move
        then

        \ Zero uninitialized BSS tail (p_memsz - p_filesz)
        el-memsz el-copy u> if
          el-dest el-copy + el-memsz el-copy - 0 fill
        then

        \ Synchronize instruction cache on architectures that require it
        flush-icache-xt ?dup if
          el-vaddr el-memsz rot execute
        then
      then
    then
    el-idx 1+ to el-idx
  repeat

  el-entry set-ls-entry
  type-elf set-ls-type
  arch-init-xt ?dup if execute then
  -1 set-state-valid
;

headerless

" register-loader" $find if
  execute
else
  2drop
then

end0
