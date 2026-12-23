\ os_openbios.fs - OpenBIOS embedded OS layer for VTForth
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Routes console I/O, heap allocation, and JIT memory management through
\ the host C callback table exposed by OB-HOST-OPS and CALL-C.

0 CONSTANT R/O
1 CONSTANT W/O
2 CONSTANT R/W
: BIN      (: fam:int -- fam':int ) ;
: W/O-EXEC (: -- fam:int ) W/O ;
: OB-NAME-STR (: -- a:addr u:int ) S" openbios" ;

\ Host callback slots in struct vtf_host_ops (offset = index * cell)
: OB-OP-EMIT    (: -- cfn:addr ) OB-HOST-OPS 0 CELLS + @ ;
: OB-OP-TYPE    (: -- cfn:addr ) OB-HOST-OPS 1 CELLS + @ ;
: OB-OP-KEY     (: -- cfn:addr ) OB-HOST-OPS 2 CELLS + @ ;
: OB-OP-KEYQ    (: -- cfn:addr ) OB-HOST-OPS 3 CELLS + @ ;
: OB-OP-ALLOC   (: -- cfn:addr ) OB-HOST-OPS 4 CELLS + @ ;
: OB-OP-FREE    (: -- cfn:addr ) OB-HOST-OPS 5 CELLS + @ ;
: OB-OP-JITPROT (: -- cfn:addr ) OB-HOST-OPS 6 CELLS + @ ;
: OB-OP-JITFLSH (: -- cfn:addr ) OB-HOST-OPS 7 CELLS + @ ;
: OB-OP-BYE     (: -- cfn:addr ) OB-HOST-OPS 8 CELLS + @ ;

: OB-EMIT ( c -- )              OB-OP-EMIT CALL-C ;
: OB-TYPE ( a u -- )            OB-OP-TYPE CALL-C ;
: OB-KEY  ( -- c )              OB-OP-KEY  CALL-C ;
: OB-KEY? ( -- flag )           OB-OP-KEYQ CALL-C ;
: BYE     ( -- )                OB-OP-BYE  CALL-C ;
: ABORT   (: -- )               ." ABORT!" CR -1 THROW ;

DEFER KEY  (: -- c:int )
DEFER KEY? (: -- flag:bool )

' OB-EMIT IS EMIT
' OB-TYPE IS TYPE
' OB-KEY  IS KEY
' OB-KEY? IS KEY?

: OB-MMAP   ( sz -- a ior )          OB-OP-ALLOC CALL-C ;
: OB-MUNMAP ( a sz -- ior )          OB-OP-FREE  CALL-C ;
: OB-JIT-PROTECT ( exec? -- )        OB-OP-JITPROT CALL-C ;
: OB-JIT-FLUSH   ( rx len -- )       OB-OP-JITFLSH CALL-C ;

' OB-MMAP   IS OS-MMAP
' OB-MUNMAP IS OS-MUNMAP

: OS-INIT-JIT (: size:int rx-fixed:addr -- rw:any rx:any )
  2DROP OB-JIT-INFO ;

: OPEN-FILE   (: a:addr u:int fam:int -- fd:int ior:int ) DROP 2DROP 0 -1 ;
: CREATE-FILE (: a:addr u:int fam:int -- fd:int ior:int ) DROP 2DROP 0 -1 ;
: CLOSE-FILE  (: fd:int -- ior:int ) DROP -1 ;
: READ-FILE   (: a:addr u:int fd:int -- u2:int ior:int ) DROP 2DROP 0 -1 ;
: WRITE-FILE  (: a:addr u:int fd:int -- ior:int ) DROP 2DROP -1 ;
: READ-LINE   (: a:addr u:int fd:int -- u2:int flag:bool ior:int ) DROP 2DROP 0 FALSE -1 ;

VARIABLE OB-ACC-N
: ACCEPT ( a n -- n2 )
  0 OB-ACC-N !
  BEGIN DUP OB-ACC-N @ > WHILE
    KEY DUP 10 = OVER 13 = OR IF DROP 2DROP OB-ACC-N @ EXIT THEN
    2 PICK OB-ACC-N @ + C! 1 OB-ACC-N +!
  REPEAT 2DROP OB-ACC-N @ ;

: OS-UNLINK   (: a:addr u:int -- ) 2DROP ;
: OS-RUN-PIPE (: cmd:addr cu:int out:addr cap:int -- len:int status:int ) 2DROP 2DROP 0 -1 ;
