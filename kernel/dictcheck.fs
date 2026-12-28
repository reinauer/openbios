\ dictcheck.fs - Load the sources of a dictionary on the build machine
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ OpenBIOS compiles its Forth sources when it starts. This program does the
\ same during the build, only to find words that do not exist. It prints
\ nothing if all is well. kernel/Makefile.mk puts vtforth/openbios_boot.fs behind
\ this file. Usage: dictcheck <file>

: OB-EMIT        (: c:int -- ) EMIT ;
: OB-TYPE        (: a:addr u:int -- ) TYPE ;
: OB-KEY         (: -- c:int ) 0 ;
: OB-KEY?        (: -- flag:bool ) FALSE ;
DEFER KEY        (: -- c:int )
DEFER KEY?       (: -- flag:bool )
: OB-JIT-PROTECT (: exec?:int -- ) HOOK-JIT-PROTECT ;
: OB-JIT-FLUSH   (: rx:addr len:int -- ) HOOK-JIT-FLUSH ;
: CALL-C         (: cfn:addr -- ) DROP ;

\ kernel/bridge.c adds these to the kernel
: IOC@ (: port:int -- x:int ) DROP 0 ;    : IOC! (: x:int port:int -- ) 2DROP ;
: IOW@ (: port:int -- x:int ) DROP 0 ;    : IOW! (: x:int port:int -- ) 2DROP ;
: IOL@ (: port:int -- x:int ) DROP 0 ;    : IOL! (: x:int port:int -- ) 2DROP ;

: DICT-CHECK (: -- )
  INIT-HERE-VAR @ DP !
  INIT-META-HERE-VAR @ META-DP !
  INIT-LATEST-VAR @ LATEST-VAR !
  LATEST-VAR CURRENT ! LATEST-VAR CONTEXT ! 1 #ORDER !
  0 VOC-LINK ! LATEST-VAR @ LAST-HDR !
  10 BASE-VAR ! 0 STATE ! 0 CUR-FD !
  WIRE-SYSTEM-HOOKS
  ['] OB-KEY IS KEY  ['] OB-KEY? IS KEY?
  1 OPT-DISABLE !
  1 CELLS ARGV@ + @ ZLEN INCLUDED ;

