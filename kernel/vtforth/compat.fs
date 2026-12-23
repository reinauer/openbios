\ compat.fs - Host/Target compatibility layer (gforth & vtforth)

[DEFINED] ARGC@ 0= CONSTANT GFORTH?

GFORTH? [IF]
  : VT-ALLOCATE ( u -- addr ior ) ALLOCATE ;
  : VT-FREE     ( addr -- ior )   FREE ;
  : VT-RESIZE   ( a1 u -- a2 ior ) RESIZE ;
  [UNDEFINED] 0<= [IF] : 0<= ( n -- flag ) 0 > 0= ; [THEN]
  [UNDEFINED] 0>= [IF] : 0>= ( n -- flag ) 0 < 0= ; [THEN]

  : ARGS-COUNT ( -- n ) argc @ ;
  : ARG-N ( idx -- c-addr u )
    DUP ARGS-COUNT >= IF DROP S" " EXIT THEN
    CELLS argv @ + @
    0 BEGIN 2DUP + C@ 0<> WHILE 1+ REPEAT ;

  CREATE CHMOD-BUF 512 ALLOT
  : MAKE-EXECUTABLE ( c-addr u -- )
    S" chmod +x " CHMOD-BUF SWAP CMOVE
    DUP >R CHMOD-BUF 9 + SWAP CMOVE
    0 CHMOD-BUF R@ 9 + + C!
    CHMOD-BUF R> 9 + SYSTEM ;

  \ Unlink first so the new image gets a fresh inode (macOS caches code
  \ signatures per vnode; Linux refuses to truncate a running binary).
  [DEFINED] DELETE-FILE [IF]
  : EXEC-UNLINK ( c-addr u -- c-addr u ) 2DUP DELETE-FILE DROP ;
  [ELSE]
  : EXEC-UNLINK ( c-addr u -- c-addr u ) ;
  [THEN]
  : CREATE-EXEC-FILE ( c-addr u -- fd ior )
    EXEC-UNLINK W/O BIN CREATE-FILE ;
[ELSE]
  : VT-ALLOCATE (: u:int -- a:any ior:int ) ALLOCATE ;
  : VT-FREE     (: a:addr -- ior:int ) FREE ;
  : VT-RESIZE   (: a1:addr u:int -- a2:any ior:int ) RESIZE ;
  : ARGS-COUNT  (: -- n:int ) ARGC@ ;
  : ARG-N       (: idx:int -- a:addr u:int )
    DUP ARGS-COUNT >= IF DROP S" " EXIT THEN
    CELLS ARGV@ + @ ZLEN ;
  : MAKE-EXECUTABLE  (: a:addr u:int -- ) 2DROP ;
  [DEFINED] OS-UNLINK [IF]
  : CREATE-EXEC-FILE (: a:addr u:int -- fd:int ior:int )
    2DUP OS-UNLINK W/O-EXEC CREATE-FILE ;
  [ELSE]
  : CREATE-EXEC-FILE (: a:addr u:int -- fd:int ior:int )
    W/O-EXEC CREATE-FILE ;
  [THEN]
[THEN]

[UNDEFINED] STR= [IF]
: STR= (: a1:addr u1:int a2:addr u2:int -- flag:bool ) COMPARE 0= ;
[THEN]

: CH-UPPER (: c:int -- res:int )
  --# pre  0 <= c and c <= 255
  --# post 0 <= res and res <= 255 and (c >= 97 and c <= 122 implies res = c - 32) and ((c < 97 or c > 122) implies res = c)
  DUP [CHAR] a >= OVER [CHAR] z <= AND IF 32 - THEN ;

: ISTR= (: a1:addr u1:int a2:addr u2:int -- flag:bool )
  ROT OVER <> IF DROP 2DROP FALSE EXIT THEN
  0 ?DO
    OVER I + C@ CH-UPPER
    OVER I + C@ CH-UPPER <> IF 2DROP FALSE UNLOOP EXIT THEN
  LOOP
  2DROP TRUE ;

: STR-PREFIX? (: a:addr u:int pa:addr pu:int -- flag:bool )
  ROT OVER < IF 2DROP DROP FALSE EXIT THEN
  DUP >R SWAP R> COMPARE 0= ;

: CELL-ALIGN (: n:int -- res:int )
  --# pre  0 <= n and n <= cell_max - 7
  --# post res >= n and res <= n + 7 and (mod res 8) = 0
  7 + -8 AND ;

: RT-TRAP-DIV0 (: -- ) ." VTForth trap: division by zero" CR ABORT ;
: RT-TRAP-NULL (: -- ) ." VTForth trap: null pointer dereference" CR ABORT ;
