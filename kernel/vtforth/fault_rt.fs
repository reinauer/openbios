\ fault_rt.fs - Fault report shared by the targets whose backend supplies only
\ the signal and trap entry points (every Linux/macOS target except amd64 and
\ i386, whose report is native code with the same output).
\
\ The backend emits FAULT-REC, a record it fills before jumping here with
\ fresh data and return stacks:
\   0 code   signal number, or FLT-TRAP-DIV0 / FLT-TRAP-NULL
\   1 pc     faulting instruction (traps: the call site)
\   2 addr   fault address (si_addr), 0 for traps
\   3 dsp    data stack pointer at the fault
\   4 rsp    return stack pointer at the fault
\   5 csp    CPU stack pointer at the fault
\   6 lr     link register at the fault (0 where calls push the return address)
\   7 csp0   CPU stack pointer at _start, the end of the backtrace scan
\   8 base   start of the 1 MB stack region (load address in --pie builds)
\   9 xt     FAULT-REPORT (set when the image is written)
\ FAULT-REPORT never returns: it prints to stderr and exits with 128 + the
\ signal (139 for stack faults, 136 for SIGFPE) or 1 for --safe-runtime traps.

1001 CONSTANT FLT-TRAP-DIV0
1002 CONSTANT FLT-TRAP-NULL

: FLT-F (: i:int -- x:any ) CELLS FAULT-REC + @ ;

CREATE FLT-BUF 24 ALLOT
VARIABLE FLT-IDX
VARIABLE FLT-EXIT
VARIABLE FLT-PC-HDR
VARIABLE FLT-LR

: FLT-TYPE (: a:addr u:int -- )
  DUP 0<= IF 2DROP EXIT THEN
  2 -ROT 0 0 0 SYS-WRITE SYSCALL6 DROP ;
: FLT-CH (: c:int -- ) FLT-BUF C! FLT-BUF 1 FLT-TYPE ;
: FLT-NL (: -- ) 10 FLT-CH ;

\ "$" and two hex digits per byte of a cell
: FLT-HEX (: u:int -- )
  [CHAR] $ FLT-BUF C!
  1 CELLS 2* 0 ?DO
    DUP 15 AND DUP 10 < IF 48 ELSE 55 THEN +
    FLT-BUF 1 CELLS 2* + I - C!
    4 RSHIFT
  LOOP DROP
  FLT-BUF 1 CELLS 2* 1+ FLT-TYPE ;

\ 0..99 and a space
: FLT-DEC (: n:int -- )
  DUP 9 > IF DUP 10 / 48 + FLT-CH THEN
  10 MOD 48 + FLT-CH 32 FLT-CH ;

\ The word whose code holds pc, in one word list
: FLT-IN-LIST (: pc:int hdr:addr -- hdr:addr | 0 )
  BEGIN ?DUP WHILE
    DUP HDR-FLAGS + @ FLG-SMUDGE AND 0= IF
      DUP HDR-XT + @ ?DUP IF
        OVER HDR-CLEN + @ ?DUP IF
          OVER + 3 PICK U> SWAP 3 PICK SWAP U< 0= AND IF NIP EXIT THEN
        ELSE DROP THEN
      THEN
    THEN
    HDR-LINK + @
  REPEAT DROP 0 ;

\ The live dictionary (JIT words included), then the image's own words,
\ then every other word list
: FLT-FIND (: pc:int -- hdr:addr | 0 )
  LATEST-VAR @ DUP 0= IF DROP INIT-LATEST-VAR @ THEN
  OVER SWAP FLT-IN-LIST ?DUP IF NIP EXIT THEN
  VOC-LINK @
  BEGIN ?DUP WHILE
    2DUP @ FLT-IN-LIST ?DUP IF NIP NIP EXIT THEN
    CELL+ @
  REPEAT DROP 0 ;

\ "  #N name ($pc)"
: FLT-FRAME (: pc:int hdr:addr -- )
  S"   #" FLT-TYPE FLT-IDX @ FLT-DEC
  ?DUP IF
    DUP HDR-NAMEPTR + @ SWAP HDR-NLEN + @
    OVER 0<> OVER 0<> AND IF FLT-TYPE ELSE 2DROP S" <stripped>" FLT-TYPE THEN
  ELSE
    S" <unknown>" FLT-TYPE
  THEN
  S"  (" FLT-TYPE FLT-HEX S" )" FLT-TYPE FLT-NL
  1 FLT-IDX +! ;

\ A return address names a frame when the byte before it is inside a word.
\ The first stack copy of a link register already shown is skipped.
: FLT-RET-FRAME (: ret:int -- )
  DUP 0= IF DROP EXIT THEN
  DUP FLT-LR @ = IF DROP 0 FLT-LR ! EXIT THEN
  1- DUP FLT-FIND ?DUP IF FLT-FRAME ELSE DROP THEN ;

\ Words on the CPU stack between the fault and _start that are return
\ addresses: at most 16 frames from at most 128 cells
: FLT-SCAN (: -- )
  5 FLT-F 7 FLT-F
  OVER 4096 U< IF 2DROP EXIT THEN
  OVER 1 CELLS 1- AND 0<> IF 2DROP EXIT THEN
  2DUP U> IF 2DROP EXIT THEN
  2DUP SWAP - $800000 U> IF 2DROP EXIT THEN
  SWAP 128 0 DO
    2DUP U> 0= IF LEAVE THEN
    FLT-IDX @ 16 < 0= IF LEAVE THEN
    DUP @ FLT-RET-FRAME
    CELL+
  LOOP 2DROP ;


\ Fault classes, by the fault address's offset into the stack region. The
\ guard pages are 4K on Linux; hosts with 16K pages (macOS, qemu-user there)
\ round them up, so the first two classes span 16K: below the data stack,
\ and above SP0 (data underflow, or the return stack ran into it). Then the
\ return stack's top.
: FLT-OFF (: i:int -- off:int ) FLT-F 8 FLT-F - ;
: FLT-CLASS (: -- n:int )
  2 FLT-OFF
  DUP $4000 + $8000 U< IF DROP 1 EXIT THEN
  DUP $80000 - $4000 U< IF DROP 4 FLT-OFF $84000 U> IF 2 ELSE 3 THEN EXIT THEN
  $FF000 - $1000 U< IF 4 EXIT THEN
  0 ;

: FLT-WHY (: n:int -- a:addr u:int )
  CASE
    1 OF S" data stack overflow" ENDOF
    2 OF S" data stack underflow" ENDOF
    3 OF S" return stack overflow" ENDOF
    4 OF S" return stack underflow" ENDOF
    5 OF S" SIGFPE (division by zero / arithmetic fault)" ENDOF
    6 OF S" SIGSEGV (invalid memory access)" ENDOF
    7 OF S" SIGBUS (misaligned access / bus error)" ENDOF
    8 OF S" division by zero" ENDOF
    >R S" null pointer dereference" R>
  ENDCASE ;

\ The headline; sets the exit status: 1 for a trap, 136 for SIGFPE, 139
\ for a stack fault or SIGSEGV, else 128 + the signal (SIGBUS)
: FLT-CLASSIFY (: -- )
  0 FLT-F DUP FLT-TRAP-DIV0 - 2 U< IF
    FLT-TRAP-DIV0 - 8 + 1 FLT-EXIT ! S" VTForth trap: " ELSE
    DUP 8 = IF DROP 5 136 ELSE
      FLT-CLASS ?DUP IF NIP 139 ELSE
        DUP 11 = IF DROP 6 139 ELSE 128 + 7 SWAP THEN
      THEN
    THEN
    FLT-EXIT ! S" VTForth fault: " THEN
  FLT-NL FLT-TYPE FLT-WHY FLT-TYPE FLT-NL ;

\ " name=$value" for record field i
: FLT-REG (: a:addr u:int i:int -- ) >R FLT-TYPE R> FLT-F FLT-HEX ;

: FAULT-REPORT (: -- )
  0 FLT-IDX ! 0 FLT-LR !
  FLT-CLASSIFY
  S"   PC=" 1 FLT-REG S"  Addr=" 2 FLT-REG
  S"  SP=" 3 FLT-REG S"  RP=" 4 FLT-REG FLT-NL
  S" Backtrace:" FLT-TYPE FLT-NL
  1 FLT-F DUP FLT-FIND DUP FLT-PC-HDR ! FLT-FRAME
  \ A leaf primitive leaves its caller only in the link register
  6 FLT-F ?DUP IF
    DUP 1- FLT-FIND ?DUP IF
      DUP FLT-PC-HDR @ <> IF
        OVER FLT-LR ! SWAP 1- SWAP FLT-FRAME
      ELSE 2DROP THEN
    ELSE DROP THEN
  THEN
  FLT-SCAN
  FLT-EXIT @ 0 0 0 0 0 SYS-EXIT SYSCALL6 DROP ;
