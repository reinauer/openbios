\ os_noposix.fs - Freestanding / no-POSIX OS interface stub
\ Suitable as a base for OpenFirmware, AmigaOS, bare-metal, and Z80 targets.
\ Override NP-EMIT, NP-KEY, NP-BYE, or OS-MMAP/OS-MUNMAP with platform hooks.

0 CONSTANT R/O
1 CONSTANT W/O
2 CONSTANT R/W
: BIN      (: fam:int -- fam':int ) ;
: W/O-EXEC (: -- fam:int ) W/O ;

DEFER NP-EMIT (: c:int -- )
DEFER NP-KEY  (: -- c:int )
DEFER NP-BYE  (: -- )

: NP-EMIT-NOOP (: c:int -- ) DROP ;
: NP-KEY-NOOP  (: -- c:int ) 0 ;
: NP-BYE-HALT  (: -- ) BEGIN FALSE UNTIL ;
: NP-TYPE      (: a:addr u:int -- ) 0 ?DO DUP I + C@ NP-EMIT LOOP DROP ;

' NP-EMIT-NOOP IS NP-EMIT
' NP-KEY-NOOP  IS NP-KEY
' NP-BYE-HALT  IS NP-BYE

: BYE   (: -- ) NP-BYE ;
: KEY   (: -- c:int ) NP-KEY ;
: ABORT (: -- ) ." ABORT!" CR NP-BYE ;

' NP-EMIT IS EMIT
' NP-TYPE IS TYPE

: OPEN-FILE   (: a:addr u:int fam:int -- fd:int ior:int ) DROP 2DROP 0 -1 ;
: CREATE-FILE (: a:addr u:int fam:int -- fd:int ior:int ) DROP 2DROP 0 -1 ;
: CLOSE-FILE  (: fd:int -- ior:int ) DROP -1 ;
: READ-FILE   (: a:addr u:int fd:int -- u2:int ior:int ) DROP 2DROP 0 -1 ;
: WRITE-FILE  (: a:addr u:int fd:int -- ior:int ) DROP 2DROP -1 ;
: READ-LINE   (: a:addr u:int fd:int -- u2:int flag:bool ior:int ) DROP 2DROP 0 FALSE -1 ;
VARIABLE NP-ACC-N
: ACCEPT (: a:addr n:int -- n2:int )
  0 NP-ACC-N !
  BEGIN DUP NP-ACC-N @ > WHILE
    KEY DUP 10 = OVER 13 = OR IF DROP 2DROP NP-ACC-N @ EXIT THEN
    2 PICK NP-ACC-N @ + C! 1 NP-ACC-N +!
  REPEAT 2DROP NP-ACC-N @ ;

1 CELLS 2 - 0= [IF]
  2048 CONSTANT NP-HEAP-SZ
[ELSE]
  65536 CONSTANT NP-HEAP-SZ
[THEN]
CREATE NP-HEAP NP-HEAP-SZ ALLOT
VARIABLE NP-HEAP-OFF

: NP-MMAP (: sz:int -- a:any ior:int )
  DUP 0<= IF DROP 0 -1 EXIT THEN
  NP-HEAP-OFF @ OVER + NP-HEAP-SZ > IF DROP 0 -1 EXIT THEN
  NP-HEAP NP-HEAP-OFF @ +
  SWAP NP-HEAP-OFF +!
  0 ;

: NP-MUNMAP (: a:addr sz:int -- ior:int ) 2DROP 0 ;

' NP-MMAP   IS OS-MMAP
' NP-MUNMAP IS OS-MUNMAP

: OS-UNLINK   (: a:addr u:int -- ) 2DROP ;
: OS-RUN-PIPE (: cmd:addr cu:int out:addr cap:int -- len:int status:int ) 2DROP 2DROP 0 -1 ;
: OS-INIT-JIT (: size:int rx-fixed:addr -- rw:any rx:any ) 2DROP 0 0 ;
