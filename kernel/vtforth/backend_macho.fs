\ backend_macho.fs - macOS AArch64 (Mach-O 64 + libSystem + LC_CODE_SIGNATURE SHA-256) Backend

$100000000 CONSTANT MACHO-BASE
$108000000 CONSTANT MACHO-DATA-BASE
$110000000 CONSTANT MACHO-META-BASE
$118000000 CONSTANT MACHO-STACK-BASE
$120000000 CONSTANT MACHO-LINK-BASE
4096       CONSTANT MACHO-HDR-SZ

\ Output buffer management for final Mach-O assembly
VARIABLE MACHO-OUT-PTR
VARIABLE MACHO-MOD-PTR
VARIABLE MACHO-MOD-CAP
VARIABLE MACHO-MOD-OFF

: MO-INIT (: bytes:int -- )
  \ Allow for segment padding, relocation opcodes and page hashes.
  \ MO-ENSURE grows the image if the actual linkedit tables need more.
  DUP 3 RSHIFT + 131072 + DUP MACHO-MOD-CAP !
  VT-ALLOCATE 0<> IF ." Cannot allocate Mach-O image" CR ABORT THEN
  MACHO-MOD-PTR !
  0 MACHO-MOD-OFF ! ;

: MO-ENSURE (: extra:int -- )
  MACHO-MOD-OFF @ + DUP MACHO-MOD-CAP @ <= IF DROP EXIT THEN
  MACHO-MOD-CAP @ BEGIN 2DUP > WHILE 2* REPEAT NIP
  DUP MACHO-MOD-CAP !
  MACHO-MOD-PTR @ SWAP VT-RESIZE 0<> IF ." Cannot grow Mach-O image" CR ABORT THEN MACHO-MOD-PTR ! ;

: MO-C, (: c:int -- )
  1 MO-ENSURE
  255 AND MACHO-MOD-PTR @ MACHO-MOD-OFF @ + C!
  1 MACHO-MOD-OFF +! ;

: MO-BYTES (: a:addr n:int -- )
  DUP 0<= IF 2DROP EXIT THEN
  DUP MO-ENSURE
  OVER MACHO-MOD-PTR @ MACHO-MOD-OFF @ + ROT
  DUP >R CMOVE DROP R> MACHO-MOD-OFF +! ;

: MO-ZERO (: n:int -- )
  DUP 0<= IF DROP EXIT THEN
  DUP MO-ENSURE
  MACHO-MOD-PTR @ MACHO-MOD-OFF @ + OVER ERASE
  MACHO-MOD-OFF +! ;

: MO-W, (: w:int -- ) DUP 255 AND MO-C, 8 RSHIFT MO-C, ;
: MO-D, (: d:int -- ) 4 0 DO DUP 255 AND MO-C, 8 RSHIFT LOOP DROP ;
: MO-Q, (: q:any -- ) 8 0 DO DUP 255 AND MO-C, 8 RSHIFT LOOP DROP ;
: MO-BE32, (: d:int -- )
  DUP 24 RSHIFT MO-C, DUP 16 RSHIFT MO-C, DUP 8 RSHIFT MO-C, MO-C, ;
: MO-BE64, (: q:any -- )
  DUP 32 RSHIFT MO-BE32, MO-BE32, ;

: MO-FIXED-STR (: a:addr u:int sz:int -- )
  >R R@ MIN DUP >R
  MO-BYTES
  R> R> SWAP - MO-ZERO ;

: MO-CSTR, (: a:addr u:int -- )
  MO-BYTES 0 MO-C, ;

: MO-ALIGN (: align:int -- )
  DUP 1- MACHO-MOD-OFF @ + SWAP NEGATE AND MACHO-MOD-OFF @ - MO-ZERO ;

: MO-ULEB (: u:any -- )
  BEGIN
    DUP $7F AND
    SWAP 7 RSHIFT DUP 0<> IF SWAP $80 OR MO-C, FALSE ELSE SWAP MO-C, TRUE THEN
  UNTIL DROP ;

: MO-D! (: d:int off:int -- ) MACHO-MOD-PTR @ + B-D! ;

\ ================================================================
\ FIPS 180-4 SHA-256 Implementation (for LC_CODE_SIGNATURE)
\ ================================================================

CREATE SHA-K
  $428A2F98 , $71374491 , $B5C0FBCF , $E9B5DBA5 , $3956C25B , $59F111F1 , $923F82A4 , $AB1C5ED5 ,
  $D807AA98 , $12835B01 , $243185BE , $550C7DC3 , $72BE5D74 , $80DEB1FE , $9BDC06A7 , $C19BF174 ,
  $E49B69C1 , $EFBE4786 , $0FC19DC6 , $240CA1CC , $2DE92C6F , $4A7484AA , $5CB0A9DC , $76F988DA ,
  $983E5152 , $A831C66D , $B00327C8 , $BF597FC7 , $C6E00BF3 , $D5A79147 , $06CA6351 , $14292967 ,
  $27B70A85 , $2E1B2138 , $4D2C6DFC , $53380D13 , $650A7354 , $766A0ABB , $81C2C92E , $92722C85 ,
  $A2BFE8A1 , $A81A664B , $C24B8B70 , $C76C51A3 , $D192E819 , $D6990624 , $F40E3585 , $106AA070 ,
  $19A4C116 , $1E376C08 , $2748774C , $34B0BCB5 , $391C0CB3 , $4ED8AA4A , $5B9CCA4F , $682E6FF3 ,
  $748F82EE , $78A5636F , $84C87814 , $8CC70208 , $90BEFFFA , $A4506CEB , $BEF9A3F7 , $C67178F2 ,

CREATE SHA-H 8 CELLS ALLOT
CREATE SHA-V 8 CELLS ALLOT
CREATE SHA-W 64 CELLS ALLOT
CREATE SHA-PAD 128 ALLOT

: ROR32 (: x:int n:int -- y:int )
  >R $FFFFFFFF AND DUP R@ RSHIFT SWAP 32 R> - LSHIFT OR $FFFFFFFF AND ;

: SHA-BLOCK (: blk:addr -- )
  16 0 ?DO
    DUP I 4 * + >R
    R@ 0 + C@ 255 AND 24 LSHIFT
    R@ 1 + C@ 255 AND 16 LSHIFT OR
    R@ 2 + C@ 255 AND  8 LSHIFT OR
    R> 3 + C@ OR
    SHA-W I CELLS + !
  LOOP DROP
  64 16 ?DO
    SHA-W I 15 - CELLS + @
    DUP 7 ROR32 OVER 18 ROR32 XOR SWAP $FFFFFFFF AND 3 RSHIFT XOR
    SHA-W I 2 - CELLS + @
    DUP 17 ROR32 OVER 19 ROR32 XOR SWAP $FFFFFFFF AND 10 RSHIFT XOR
    +
    SHA-W I 16 - CELLS + @ +
    SHA-W I 7 - CELLS + @ +
    $FFFFFFFF AND
    SHA-W I CELLS + !
  LOOP
  8 0 DO SHA-H I CELLS + @ SHA-V I CELLS + ! LOOP
  64 0 DO
    \ s1 = rotr(e,6)^rotr(e,11)^rotr(e,25)
    SHA-V 4 CELLS + @ DUP 6 ROR32 OVER 11 ROR32 XOR SWAP 25 ROR32 XOR
    \ ch = (e & f) ^ ((~e) & g)
    SHA-V 4 CELLS + @ SHA-V 5 CELLS + @ AND
    SHA-V 4 CELLS + @ INVERT $FFFFFFFF AND SHA-V 6 CELLS + @ AND XOR
    +
    SHA-V 7 CELLS + @ +
    SHA-K I CELLS + @ +
    SHA-W I CELLS + @ +
    $FFFFFFFF AND \ temp1 on stack
    \ s0 = rotr(a,2)^rotr(a,13)^rotr(a,22)
    SHA-V 0 CELLS + @ DUP 2 ROR32 OVER 13 ROR32 XOR SWAP 22 ROR32 XOR
    \ maj = (a&b)^(a&c)^(b&c)
    SHA-V 0 CELLS + @ SHA-V 1 CELLS + @ AND
    SHA-V 0 CELLS + @ SHA-V 2 CELLS + @ AND XOR
    SHA-V 1 CELLS + @ SHA-V 2 CELLS + @ AND XOR
    + $FFFFFFFF AND \ ( temp1 temp2 )
    OVER SHA-V 3 CELLS + @ + $FFFFFFFF AND >R
    2DUP + $FFFFFFFF AND >R
    DROP DROP
    SHA-V 6 CELLS + @ SHA-V 7 CELLS + !
    SHA-V 5 CELLS + @ SHA-V 6 CELLS + !
    SHA-V 4 CELLS + @ SHA-V 5 CELLS + !
    R> R> SHA-V 4 CELLS + !
    SHA-V 2 CELLS + @ SHA-V 3 CELLS + !
    SHA-V 1 CELLS + @ SHA-V 2 CELLS + !
    SHA-V 0 CELLS + @ SHA-V 1 CELLS + !
    SHA-V 0 CELLS + !
  LOOP
  8 0 DO
    SHA-H I CELLS + @ SHA-V I CELLS + @ + $FFFFFFFF AND
    SHA-H I CELLS + !
  LOOP ;

VARIABLE SHA-TOTAL
: SHA256-EMIT (: data:addr len:int -- )
  $6A09E667 SHA-H 0 CELLS + !
  $BB67AE85 SHA-H 1 CELLS + !
  $3C6EF372 SHA-H 2 CELLS + !
  $A54FF53A SHA-H 3 CELLS + !
  $510E527F SHA-H 4 CELLS + !
  $9B05688C SHA-H 5 CELLS + !
  $1F83D9AB SHA-H 6 CELLS + !
  $5BE0CD19 SHA-H 7 CELLS + !
  DUP SHA-TOTAL !
  BEGIN DUP 64 >= WHILE
    OVER SHA-BLOCK
    SWAP 64 + SWAP 64 -
  REPEAT
  \ Remainder (0..63 bytes) padded into 1 or 2 blocks in SHA-PAD
  SHA-PAD 128 ERASE
  DUP 0> IF 2DUP SHA-PAD SWAP CMOVE THEN
  $80 OVER SHA-PAD + C!
  NIP
  DUP 56 < IF
    SHA-TOTAL @ 3 LSHIFT >R
    R@ 56 RSHIFT SHA-PAD 56 + C!
    R@ 48 RSHIFT SHA-PAD 57 + C!
    R@ 40 RSHIFT SHA-PAD 58 + C!
    R@ 32 RSHIFT SHA-PAD 59 + C!
    R@ 24 RSHIFT SHA-PAD 60 + C!
    R@ 16 RSHIFT SHA-PAD 61 + C!
    R@  8 RSHIFT SHA-PAD 62 + C!
    R>           SHA-PAD 63 + C!
    DROP
    SHA-PAD SHA-BLOCK
  ELSE
    SHA-TOTAL @ 3 LSHIFT >R
    R@ 56 RSHIFT SHA-PAD 120 + C!
    R@ 48 RSHIFT SHA-PAD 121 + C!
    R@ 40 RSHIFT SHA-PAD 122 + C!
    R@ 32 RSHIFT SHA-PAD 123 + C!
    R@ 24 RSHIFT SHA-PAD 124 + C!
    R@ 16 RSHIFT SHA-PAD 125 + C!
    R@  8 RSHIFT SHA-PAD 126 + C!
    R>           SHA-PAD 127 + C!
    DROP
    SHA-PAD SHA-BLOCK
    SHA-PAD 64 + SHA-BLOCK
  THEN
  8 0 DO SHA-H I CELLS + @ MO-BE32, LOOP ;

\ ================================================================
\ Mach-O 64 Layout, LibSystem Stubs & ARM64 Syscall Adapters
\ ================================================================

VARIABLE MACHO-DATA-PTR
VARIABLE MACHO-DSZ
VARIABLE MACHO-META-PTR
VARIABLE MACHO-MSZ
VARIABLE MACHO-CSZ

VARIABLE MACHO-TEXT-FILESZ
VARIABLE MACHO-STUBS-OFF
VARIABLE MACHO-STUBS-VA
VARIABLE MACHO-DISP-VA
VARIABLE MACHO-DCONST-FOFF
VARIABLE MACHO-DCONST-VA
VARIABLE MACHO-D-FOFF
VARIABLE MACHO-M-FOFF
VARIABLE MACHO-L-FOFF
VARIABLE MACHO-REBASE-OFF
VARIABLE MACHO-REBASE-SZ
VARIABLE MACHO-BIND-OFF
VARIABLE MACHO-BIND-SZ
VARIABLE MACHO-SYMS-OFF
VARIABLE MACHO-INDSYM-OFF
VARIABLE MACHO-STR-OFF
VARIABLE MACHO-STR-SZ
VARIABLE MACHO-SIG-OFF
VARIABLE MACHO-SIG-SZ

18 CONSTANT MACHO-NSYMS
: MACHO-SYM (: idx:int -- a:addr u:int )
  CASE
    0 OF S" _read" ENDOF
    1 OF S" _write" ENDOF
    2 OF S" _open" ENDOF
    3 OF S" _close" ENDOF
    4 OF S" _mmap" ENDOF
    5 OF S" _mprotect" ENDOF
    6 OF S" _munmap" ENDOF
    7 OF S" _exit" ENDOF
    8 OF S" _ftruncate" ENDOF
    9 OF S" _pthread_jit_write_protect_np" ENDOF
    10 OF S" _sys_icache_invalidate" ENDOF
    11 OF S" _unlink" ENDOF
    12 OF S" _pipe" ENDOF
    13 OF S" _fork" ENDOF
    14 OF S" _dup2" ENDOF
    15 OF S" _execve" ENDOF
    16 OF S" _wait4" ENDOF
    17 OF S" _sigaction" ENDOF
    >R S" _read" R>
  ENDCASE ;

: MACHO-NAME-STR (: -- a:addr u:int ) S" macos" ;

\ Darwin slides arm64 executables. Use PC-relative code and dyld rebases
\ from the first instruction, including when building the compiler itself.
: MACHO-EMIT-HEADER-IMPL (: buf:addr -- ) DROP 1 PIE-MODE ! 1 OS-DIRECT-IMAGE ! ;

: MACHO-SET-LAYOUT-IMPL (: data:any dsz:int meta:any msz:int symroot:any -- )
  DROP MACHO-MSZ ! MACHO-META-PTR ! MACHO-DSZ ! MACHO-DATA-PTR ! ;

: MACHO-SET-OUTBUF-IMPL (: buf:addr -- ) MACHO-OUT-PTR ! ;

: MACHO-WIRE-TARGET-IMPL (: -- )
  S" MACHO-NAME-STR"  S" HOOK-OS-NAME"     TGT-WIRE-HOOK
  S" MACHO-JIT-FLUSH" S" HOOK-JIT-FLUSH"   TGT-WIRE-HOOK
  S" MACHO-JIT-PROT"  S" HOOK-JIT-PROTECT" TGT-WIRE-HOOK ;



\ Clean variable-backed LC_SEGMENT_64 emitter
VARIABLE MS-VA   VARIABLE MS-VSZ   VARIABLE MS-FOFF  VARIABLE MS-FSZ
VARIABLE MS-MAX  VARIABLE MS-INIT  VARIABLE MS-NS   VARIABLE MS-FLG
: MO-LC-SEG64 (: na:addr nu:int va:any vsz:any foff:any fsz:any maxp:int initp:int nsects:int flags:int -- )
  MS-FLG ! MS-NS ! MS-INIT ! MS-MAX ! MS-FSZ ! MS-FOFF ! MS-VSZ ! MS-VA !
  $19 MO-D,
  72 MS-NS @ 80 * + MO-D,
  16 MO-FIXED-STR
  MS-VA @ MO-Q,
  MS-VSZ @ MO-Q,
  MS-FOFF @ MO-Q,
  MS-FSZ @ MO-Q,
  MS-MAX @ MO-D,
  MS-INIT @ MO-D,
  MS-NS @ MO-D,
  MS-FLG @ MO-D, ;

VARIABLE MSE-VA  VARIABLE MSE-SZ  VARIABLE MSE-OFF  VARIABLE MSE-ALG
VARIABLE MSE-FLG VARIABLE MSE-R1  VARIABLE MSE-R2
: MO-SECTION64 (: snamea:addr u:int segnamea:addr u2:int va:any sz:any off:int align:int flags:int r1:int r2:int -- )
  MSE-R2 ! MSE-R1 ! MSE-FLG ! MSE-ALG ! MSE-OFF ! MSE-SZ ! MSE-VA !
  2>R 16 MO-FIXED-STR 2R> 16 MO-FIXED-STR
  MSE-VA @ MO-Q,
  MSE-SZ @ MO-Q,
  MSE-OFF @ MO-D,
  MSE-ALG @ MO-D,
  0 MO-D, 0 MO-D, \ reloff, nreloc
  MSE-FLG @ MO-D,
  MSE-R1 @ MO-D, MSE-R2 @ MO-D, 0 MO-D, ;

\ Emit ARM64 syscall adapter into MACHO-MOD-PTR
: MO-32, (: d:int -- ) MO-D, ;
: MO-B-VA (: target_va:any -- )
  MACHO-BASE MACHO-MOD-OFF @ + - 2 RSHIFT $3FFFFFF AND $14000000 OR MO-32, ;
: MO-BL-VA (: target_va:any -- )
  MACHO-BASE MACHO-MOD-OFF @ + - 2 RSHIFT $3FFFFFF AND $94000000 OR MO-32, ;

: MO-CMP-X8 (: imm:int -- )
  $FFF AND 10 LSHIFT 8 5 LSHIFT OR $F100001F OR MO-32, ;

: MACHO-EMIT-DISPATCH (: -- )
  \ Enter with Linux args X0..X5, Linux sysno in X8
  MACHO-BASE MACHO-MOD-OFF @ + MACHO-DISP-VA !
  \ 63: _read (stub 0)
  63 MO-CMP-X8
  $54000041 MO-32, \ B.NE +8
  MACHO-STUBS-VA @ 0 12 * + MO-B-VA
  \ 64: _write (stub 1)
  64 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 1 12 * + MO-B-VA
  \ 57: _close (stub 3)
  57 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 3 12 * + MO-B-VA
  \ 93: _exit (stub 7)
  93 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 7 12 * + MO-B-VA
  \ 226: _mprotect (stub 5)
  226 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 5 12 * + MO-B-VA
  \ 215: _munmap (stub 6)
  215 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 6 12 * + MO-B-VA
  \ 46: _ftruncate (stub 8)
  46 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 8 12 * + MO-B-VA
  \ 222: _mmap (stub 4): translate Linux MAP_ANON $20 -> Darwin $1000
  222 MO-CMP-X8
  $54000101 MO-32, \ B.NE +32 (skip 6 insts + B stub_4)
  $D3451469 MO-32, \ UBFX X9, X3, #5, #1
  $B40000A9 MO-32, \ CBZ X9, +20 (skip 4 insts to B stub_4)
  $D280040A MO-32, \ MOVZ X10, #$20
  $8A2A0063 MO-32, \ BIC X3, X3, X10
  $D282000A MO-32, \ MOVZ X10, #$1000
  $AA0A0063 MO-32, \ ORR X3, X3, X10
  MACHO-STUBS-VA @ 4 12 * + MO-B-VA
  \ 56: _openat (X0=dirfd, X1=path, X2=flags, X3=mode) -> _open(path, darwin_flags, mode_on_stack)
  56 MO-CMP-X8
  $540001A1 MO-32, \ B.NE +52 (skip 12 insts)
  $A9BE7BFD MO-32, \ STP X29, X30, [SP, #-32]!
  $AA0103E0 MO-32, \ MOV X0, X1 (path)
  $92400449 MO-32, \ AND X9, X2, #3 (O_RDONLY/WRONLY/RDWR)
  $D346184A MO-32, \ UBFX X10, X2, #6, #1 (O_CREAT)
  $AA0A2529 MO-32, \ ORR X9, X9, X10, LSL #9 ($0200 Darwin O_CREAT)
  $D349244A MO-32, \ UBFX X10, X2, #9, #1 (O_TRUNC)
  $AA0A2929 MO-32, \ ORR X9, X9, X10, LSL #10 ($0400 Darwin O_TRUNC)
  $AA0903E1 MO-32, \ MOV X1, X9
  $F90003E3 MO-32, \ STR X3, [SP, #0] (variadic mode arg)
  MACHO-STUBS-VA @ 2 12 * + MO-BL-VA
  $A8C27BFD MO-32, \ LDP X29, X30, [SP], #32
  $D65F03C0 MO-32, \ RET
  \ 999: _pthread_jit_write_protect_np (stub 9)
  999 MO-CMP-X8
  $54000041 MO-32, \ B.NE +8
  MACHO-STUBS-VA @ 9 12 * + MO-B-VA
  \ 1000: _sys_icache_invalidate (stub 10)
  1000 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 10 12 * + MO-B-VA
  \ 35: unlinkat(AT_FDCWD, path, 0) -> _unlink(path) (stub 11)
  35 MO-CMP-X8
  $54000061 MO-32, \ B.NE +12
  $AA0103E0 MO-32, \ MOV X0, X1 (path)
  MACHO-STUBS-VA @ 11 12 * + MO-B-VA
  \ Process spawning (OS-RUN-PIPE): Linux args already match libSystem's.
  \ 59: pipe2(fds, flags) -> _pipe(fds) (stub 12)
  59 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 12 12 * + MO-B-VA
  \ 220: clone(SIGCHLD, 0, ...) -> _fork() (stub 13)
  220 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 13 12 * + MO-B-VA
  \ 24: dup3(old, new, 0) -> _dup2(old, new) (stub 14)
  24 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 14 12 * + MO-B-VA
  \ 221: execve(path, argv, envp) -> _execve (stub 15)
  221 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 15 12 * + MO-B-VA
  \ 260: wait4(pid, status, options, rusage) -> _wait4 (stub 16)
  260 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 16 12 * + MO-B-VA
  \ 134: rt_sigaction(sig, act, oact, size) -> _sigaction(sig, act, oact):
  \ the caller passes Darwin's struct sigaction (stub 17)
  134 MO-CMP-X8
  $54000041 MO-32,
  MACHO-STUBS-VA @ 17 12 * + MO-B-VA
  \ Fallback: return -1
  $92800000 MO-32, \ MOVN X0, #0
  $D65F03C0 MO-32, ; \ RET

: MACHO-EMIT-STUB (: idx:int -- )
  MACHO-BASE MACHO-MOD-OFF @ + >R
  MACHO-DCONST-VA @ SWAP 8 * +
  DUP -4096 AND R> -4096 AND -
  DUP 14 RSHIFT $7FFFF AND 5 LSHIFT
  SWAP 12 RSHIFT 3 AND 29 LSHIFT OR
  16 OR $90000000 OR MO-32,
  $FFF AND 3 RSHIFT 10 LSHIFT 16 5 LSHIFT OR 16 OR $F9400000 OR MO-32,
  $D61F0200 MO-32, ;

: MACHO-EMIT-STUBS (: -- )
  MACHO-NSYMS 0 DO I MACHO-EMIT-STUB LOOP ;

VARIABLE MACHO-D-VSZ  VARIABLE MACHO-D-FSZ
VARIABLE MACHO-M-VSZ  VARIABLE MACHO-M-FSZ
VARIABLE MACHO-L-VSZ  VARIABLE MACHO-L-FSZ
VARIABLE MACHO-INDSYM-CNT
VARIABLE MACHO-NSC
VARIABLE MACHO-NSLOTS
VARIABLE MACHO-CD-SZ
VARIABLE MACHO-STR-CUR

\ dyld advances the cursor by one pointer for each applied rebase.
VARIABLE MO-RB-NEXT
VARIABLE MO-RB-RUN
VARIABLE MO-RB-SEG
VARIABLE MO-RB-OFF
VARIABLE MO-RB-MAP

: MO-RB-FLUSH (: -- )
  MO-RB-RUN @ ?DUP IF
    DUP 16 < IF $50 OR MO-C, ELSE $60 MO-C, MO-ULEB THEN
    0 MO-RB-RUN !
  THEN ;

: MO-RB-ADD (: offset:int -- )
  DUP MO-RB-NEXT @ <> IF
    MO-RB-FLUSH
    MO-RB-NEXT @ 0< IF
      MO-RB-SEG @ $20 OR MO-C, DUP MO-ULEB
    ELSE
      DUP MO-RB-NEXT @ -
      DUP 120 <= IF 3 RSHIFT $40 OR MO-C, ELSE $30 MO-C, MO-ULEB THEN
    THEN
  THEN
  8 + MO-RB-NEXT ! 1 MO-RB-RUN +! ;

: MO-RB-SEGMENT (: map:addr bits:int off:int bytes:int seg:int -- )
  MO-RB-SEG ! 3 RSHIFT SWAP MO-RB-OFF ! MIN SWAP MO-RB-MAP !
  MO-RB-MAP @ 0= IF DROP EXIT THEN
  -1 MO-RB-NEXT ! 0 MO-RB-RUN !
  0 ?DO
    MO-RB-MAP @ I B-BMAP-SET? IF
      MACHO-MOD-PTR @ MO-RB-OFF @ + I CELLS + @
      DUP 0<> SWAP B-IS-TGT-VA? AND IF I CELLS MO-RB-ADD THEN
    THEN
  LOOP MO-RB-FLUSH ;

: MACHO-EMIT-REBASES (: -- )
  MACHO-MOD-OFF @ MACHO-REBASE-OFF !
  PIE-MODE @ IF
    $11 MO-C, \ REBASE_TYPE_POINTER
    REL-D-BMAP @ REL-D-BITS @ MACHO-D-FOFF @ MACHO-D-FSZ @ 3 MO-RB-SEGMENT
    REL-M-BMAP @ REL-M-BITS @ MACHO-M-FOFF @ MACHO-M-FSZ @ 4 MO-RB-SEGMENT
    $00 MO-C, 8 MO-ALIGN
  THEN
  MACHO-MOD-OFF @ MACHO-REBASE-OFF @ - MACHO-REBASE-SZ ! ;

: MACHO-EMIT-LINKEDIT (: -- )
  MACHO-MOD-OFF @ MACHO-L-FOFF !
  MACHO-EMIT-REBASES
  MACHO-MOD-OFF @ MACHO-BIND-OFF !
  $11 MO-C, \ BIND_OPCODE_SET_DYLIB_ORDINAL_IMM(1)
  $51 MO-C, \ BIND_OPCODE_SET_TYPE_IMM(POINTER=1)
  MACHO-NSYMS 0 DO
    $40 MO-C, I MACHO-SYM MO-CSTR, \ SET_SYMBOL_TRAILING_FLAGS(0) + name
    $72 MO-C, I 8 * MO-ULEB        \ SET_SEGMENT_AND_OFFSET_ULEB(seg=2=__DATA_CONST, off=i*8)
    $90 MO-C,                      \ DO_BIND
  LOOP
  $00 MO-C, \ BIND_OPCODE_DONE
  8 MO-ALIGN
  MACHO-MOD-OFF @ MACHO-BIND-OFF @ - MACHO-BIND-SZ !

  \ Symbol table: undefined external nlist_64 entries (16 bytes each)
  MACHO-MOD-OFF @ MACHO-SYMS-OFF !
  1 MACHO-STR-CUR !
  MACHO-NSYMS 0 DO
    MACHO-STR-CUR @ MO-D, \ n_strx
    $01 MO-C,             \ N_UNDF | N_EXT
    0 MO-C,               \ n_sect
    $0100 MO-W,           \ n_desc: ordinal 1 (libSystem.B.dylib)
    0 MO-Q,               \ n_value
    I MACHO-SYM NIP 1+ MACHO-STR-CUR +!
  LOOP

  \ Indirect symbol table: GOT followed by stubs
  MACHO-MOD-OFF @ MACHO-INDSYM-OFF !
  MACHO-NSYMS 0 DO I MO-D, LOOP
  MACHO-NSYMS 0 DO I MO-D, LOOP
  8 MO-ALIGN

  \ String table
  MACHO-MOD-OFF @ MACHO-STR-OFF !
  0 MO-C,
  MACHO-NSYMS 0 DO I MACHO-SYM MO-CSTR, LOOP
  16 MO-ALIGN
  MACHO-MOD-OFF @ MACHO-STR-OFF @ - MACHO-STR-SZ ! ;

: MACHO-EMIT-CMDS (: -- )
  0 MACHO-MOD-OFF !
  $FEEDFACF MO-D, \ MH_MAGIC_64
  $0100000C MO-D, \ CPU_TYPE_ARM64
  0 MO-D,         \ CPU_SUBTYPE_ARM64_ALL
  2 MO-D,         \ MH_EXECUTE
  14 MO-D,        \ ncmds
  1024 MO-D,      \ sizeofcmds
  PIE-MODE @ IF $00200085 ELSE $00000085 THEN MO-D, \ MH_NOUNDEFS | MH_DYLDLINK | MH_TWOLEVEL [| MH_PIE]
  0 MO-D,         \ reserved

  \ LC 1: __PAGEZERO
  S" __PAGEZERO" 0 MACHO-BASE 0 0 0 0 0 0 MO-LC-SEG64
  \ LC 2: __TEXT + __text + __stubs
  S" __TEXT" MACHO-BASE MACHO-TEXT-FILESZ @ 0 MACHO-TEXT-FILESZ @ 5 5 2 0 MO-LC-SEG64
  S" __text" S" __TEXT" MACHO-BASE 4096 + MACHO-STUBS-OFF @ 4096 - 4096 4 $80000400 0 0 MO-SECTION64
  S" __stubs" S" __TEXT" MACHO-STUBS-VA @ MACHO-NSYMS 12 * MACHO-STUBS-OFF @ 2 $80000408 MACHO-NSYMS 12 MO-SECTION64
  \ LC 3: __DATA_CONST + __got
  S" __DATA_CONST" MACHO-DCONST-VA @ 16384 MACHO-DCONST-FOFF @ 16384 3 3 1 $10 MO-LC-SEG64
  S" __got" S" __DATA_CONST" MACHO-DCONST-VA @ MACHO-NSYMS 8 * MACHO-DCONST-FOFF @ 3 6 0 0 MO-SECTION64
  \ LC 4: __DATA
  S" __DATA" MACHO-DATA-BASE MACHO-D-VSZ @ $800000 MAX MACHO-D-FOFF @ MACHO-D-FSZ @ 3 3 0 0 MO-LC-SEG64
  \ LC 5: __META
  S" __META" MACHO-META-BASE MACHO-M-VSZ @ $1000000 MAX MACHO-M-FOFF @ MACHO-M-FSZ @ 3 3 0 0 MO-LC-SEG64
  \ LC 6: __STACK
  S" __STACK" MACHO-STACK-BASE $800000 0 0 3 3 0 0 MO-LC-SEG64
  \ LC 7: __LINKEDIT
  S" __LINKEDIT" MACHO-LINK-BASE MACHO-L-VSZ @ MACHO-L-FOFF @ MACHO-L-FSZ @ 1 1 0 0 MO-LC-SEG64

  \ LC 8: LC_DYLD_INFO_ONLY (48B)
  $80000022 MO-D, 48 MO-D,
  MACHO-REBASE-OFF @ MO-D, MACHO-REBASE-SZ @ MO-D,
  MACHO-BIND-OFF @ MO-D, MACHO-BIND-SZ @ MO-D,
  0 MO-D, 0 MO-D,
  0 MO-D, 0 MO-D,
  0 MO-D, 0 MO-D,

  \ LC 9: LC_SYMTAB (24B)
  $02 MO-D, 24 MO-D,
  MACHO-SYMS-OFF @ MO-D, MACHO-NSYMS MO-D,
  MACHO-STR-OFF @ MO-D, MACHO-STR-SZ @ MO-D,

  \ LC 10: LC_DYSYMTAB (80B)
  $0B MO-D, 80 MO-D,
  0 MO-D, 0 MO-D, 0 MO-D, 0 MO-D, 0 MO-D, MACHO-NSYMS MO-D,
  0 MO-D, 0 MO-D, 0 MO-D, 0 MO-D, 0 MO-D, 0 MO-D,
  MACHO-INDSYM-OFF @ MO-D, MACHO-NSYMS 2* MO-D,
  0 MO-D, 0 MO-D, 0 MO-D, 0 MO-D,

  \ LC 11: LC_LOAD_DYLINKER (32B)
  $0E MO-D, 32 MO-D, 12 MO-D,
  S" /usr/lib/dyld" 20 MO-FIXED-STR

  \ LC 12: LC_MAIN (24B)
  $80000028 MO-D, 24 MO-D,
  4096 MO-Q, 0 MO-Q,

  \ LC 13: LC_LOAD_DYLIB (56B)
  $0C MO-D, 56 MO-D, 24 MO-D, 2 MO-D, $05470000 MO-D, $00010000 MO-D,
  S" /usr/lib/libSystem.B.dylib" 32 MO-FIXED-STR

  \ LC 14: LC_CODE_SIGNATURE (16B)
  $1D MO-D, 16 MO-D,
  MACHO-SIG-OFF @ MO-D, MACHO-SIG-SZ @ MO-D, ;

: MACHO-EMIT-CSIG (: -- )
  MACHO-SIG-OFF @ MACHO-MOD-OFF !
  $FADE0CC0 MO-BE32,      \ CSMAGIC_EMBEDDED_SIGNATURE
  MACHO-SIG-SZ @ MO-BE32, \ SuperBlob length
  1 MO-BE32,              \ count
  0 MO-BE32,              \ CSSLOT_CODEDIRECTORY
  20 MO-BE32,             \ offset of CodeDirectory

  $FADE0C02 MO-BE32,           \ CSMAGIC_CODEDIRECTORY
  MACHO-CD-SZ @ MO-BE32,       \ length
  $00020400 MO-BE32,           \ version 0x20400
  $00020002 MO-BE32,           \ CS_ADHOC | CS_LINKER_SIGNED
  96 MO-BE32,                  \ hashOffset
  88 MO-BE32,                  \ identOffset
  0 MO-BE32,                   \ nSpecialSlots
  MACHO-NSLOTS @ MO-BE32,      \ nCodeSlots
  MACHO-SIG-OFF @ MO-BE32,     \ codeLimit
  32 MO-C, 2 MO-C, 0 MO-C, 12 MO-C, \ hashSize=32, hashType=SHA256(2), platform=0, pageSize=12
  0 MO-BE32, 0 MO-BE32, 0 MO-BE32, 0 MO-BE32, \ spare2, scatterOffset, teamOffset, spare3
  0 MO-BE64,                   \ codeLimit64
  0 MO-BE64,                   \ execSegBase
  MACHO-TEXT-FILESZ @ MO-BE64, \ execSegLimit
  1 MO-BE64,                   \ execSegFlags (CS_EXECSEG_MAIN_BINARY)
  S" vtforth" 8 MO-FIXED-STR

  MACHO-NSLOTS @ 0 ?DO
    I 4096 *
    DUP MACHO-MOD-PTR @ +
    SWAP MACHO-SIG-OFF @ SWAP - 4096 MIN
    SHA256-EMIT
  LOOP ;

: MACHO-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- sz:int )
  DROP >R DROP
  MACHO-OUT-PTR !
  R> MACHO-CSZ !

  MACHO-CSZ @ MACHO-DSZ @ + MACHO-MSZ @ + MO-INIT
  \ 1. Reserve 4096 bytes for Mach-O header + load commands; copy compiled code
  4096 MO-ZERO
  MACHO-CSZ @ 4096 > IF
    MACHO-OUT-PTR @ 4096 + MACHO-CSZ @ 4096 - MO-BYTES
  THEN
  16 MO-ALIGN

  \ 2. Reserve space for __TEXT.__stubs, then emit ARM64 syscall dispatch
  MACHO-MOD-OFF @ DUP MACHO-STUBS-OFF ! MACHO-BASE + MACHO-STUBS-VA !
  MACHO-NSYMS 12 * MO-ZERO
  MACHO-EMIT-DISPATCH
  16384 MO-ALIGN

  \ 3. Record end of __TEXT and start of __DATA_CONST (16 KB)
  MACHO-MOD-OFF @ DUP MACHO-TEXT-FILESZ ! DUP MACHO-DCONST-FOFF ! MACHO-BASE + MACHO-DCONST-VA !
  \ Back-patch the stubs now that __DATA_CONST VA is finalized
  MACHO-MOD-OFF @
  MACHO-STUBS-OFF @ MACHO-MOD-OFF !
  MACHO-EMIT-STUBS
  MACHO-MOD-OFF !
  16384 MO-ZERO \ __DATA_CONST (__got + padding)

  \ 4. __DATA segment: copy .data, ensure slot fits, patch A64M-MACHO-STUB-SLOT, align 16 KB
  MACHO-MOD-OFF @ MACHO-D-FOFF !
  MACHO-DSZ @
  A64M-MACHO-STUB-SLOT @ MACHO-DATA-BASE - 8 + MAX
  >R
  MACHO-DSZ @ 0> IF
    MACHO-DATA-PTR @ MACHO-DSZ @ MO-BYTES
  THEN
  R@ MACHO-DSZ @ - DUP 0> IF MO-ZERO ELSE DROP THEN
  A64M-MACHO-STUB-SLOT @ B-REL-MARK
  MACHO-DISP-VA @
  MACHO-MOD-PTR @ MACHO-D-FOFF @ + A64M-MACHO-STUB-SLOT @ MACHO-DATA-BASE - + B-!
  R> 16383 + -16384 AND DUP MACHO-D-VSZ !
  DUP MACHO-D-FSZ !
  MACHO-MOD-OFF @ MACHO-D-FOFF @ - - MO-ZERO

  \ 5. __META segment (align 16 KB, non-zero if MSZ > 0)
  MACHO-MOD-OFF @ MACHO-M-FOFF !
  MACHO-MSZ @ 0> IF
    MACHO-META-PTR @ MACHO-MSZ @ MO-BYTES
    16384 MO-ALIGN
    MACHO-MOD-OFF @ MACHO-M-FOFF @ - DUP MACHO-M-FSZ ! MACHO-M-VSZ !
  ELSE
    0 MACHO-M-FSZ ! 16384 MACHO-M-VSZ !
  THEN

  \ 6. __LINKEDIT: dyld bind opcodes + symtab + indirectsyms + strtab
  MACHO-EMIT-LINKEDIT

  \ 7. Compute signature & __LINKEDIT dimensions
  MACHO-MOD-OFF @ MACHO-SIG-OFF !
  MACHO-SIG-OFF @ 4095 + 4096 / DUP MACHO-NSLOTS !
  32 * 96 + MACHO-CD-SZ !
  20 MACHO-CD-SZ @ + MACHO-SIG-SZ !
  MACHO-SIG-OFF @ MACHO-SIG-SZ @ + MACHO-L-FOFF @ -
  DUP MACHO-L-FSZ !
  16383 + -16384 AND MACHO-L-VSZ !

  \ 8. Write mach_header_64 (32B) + 14 Load Commands (1024B) at offset 0
  MACHO-EMIT-CMDS

  \ 9. Emit CS_SuperBlob + CS_CodeDirectory + SHA-256 page hashes
  MACHO-EMIT-CSIG

  MACHO-MOD-OFF @ ;

: MACHO-WRITE-EXEC-IMPL (: buf:addr len:int na:addr nu:int -- ior:int )
  2>R 2DROP
  MACHO-MOD-PTR @ MACHO-MOD-OFF @ 2R> B-WRITE-EXEC-IMPL
  MACHO-MOD-PTR @ VT-FREE DROP 0 MACHO-MOD-PTR ! ;

: REG-MACHO (: -- )
  ['] MACHO-WIRE-TARGET-IMPL
  ['] MACHO-SET-OUTBUF-IMPL
  ['] MACHO-SET-LAYOUT-IMPL
  ['] ELF64-GEN-EMIT-SYSCALLS-IMPL
  ['] MACHO-WRITE-EXEC-IMPL
  ['] MACHO-FINALIZE-IMPL
  ['] MACHO-EMIT-HEADER-IMPL
  MACHO-HDR-SZ MACHO-STACK-BASE MACHO-META-BASE MACHO-DATA-BASE MACHO-BASE
  S" aarch64" S" macos" REGISTER-OS DROP ;


