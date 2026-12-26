\ tag: TPM in the setup screen
\
\ Shows what kind of TPM 2.0 there is, what has been measured into it, and
\ the log of these measurements. It can also be cleared.
\
\ This is a part of boot-setup.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

h# 8001 constant TS-PLAIN              \ a command without a password
h# 8002 constant TS-AUTH

h# 800 constant /tp-ans
d# 64 constant /tp-cmd
/tp-cmd buffer: tp-cmd
/tp-ans buffer: tp-ans
0 value tp-n                           \ bytes in the command
0 value tp-len                         \ and in the answer

: tc-c ( n -- ) tp-cmd tp-n + c! tp-n 1+ to tp-n ;
: tc-w ( n -- ) wbsplit tc-c tc-c ;
: tc-l ( n -- ) lwsplit tc-w tc-w ;
: tc-begin ( tag code -- ) 0 to tp-n swap tc-w 0 tc-l tc-l ;

\ The result is 0 if the TPM has done it
: tc-send ( -- error )
  tp-n tp-cmd 5 + c!
  tp-cmd tp-n tp-ans /tp-ans
  " (tpm-command)" find-xt ?dup if execute else 2drop 2drop 0 then to tp-len
  tp-len d# 10 < if -1 else tp-ans 6 + be-l@ then
;

\ --- Properties ---

d# 32 constant MAX-PROPS
MAX-PROPS 2* cells buffer: tp-props    \ number and value
0 value #tp-props

: tc-capability ( what first count -- error )
  TS-PLAIN h# 17a tc-begin rot tc-l swap tc-l tc-l tc-send
;

: add-props ( first count -- )
  6 -rot tc-capability if exit then
  tp-ans d# 15 + be-l@ 0 ?do
    #tp-props MAX-PROPS < i 8 * d# 27 + tp-len <= and if
      tp-ans d# 19 + i 8 * +
      tp-props #tp-props 2* cells +    ( from to )
      over be-l@ over ! swap 4 + be-l@ swap cell+ !
      #tp-props 1+ to #tp-props
    then
  loop
;

: tp-prop ( number -- value | 0 )
  #tp-props 0 ?do
    tp-props i 2* cells + dup @ 2 pick = if nip cell+ @ unloop exit then
    drop
  loop
  drop 0
;

\ --- Hash algorithms ---

0 value tp-alg                         \ the one that is shown

: alg-size ( algorithm -- n | 0 )
  case
    h# 04 of d# 20 exit endof
    h# 0b of d# 32 exit endof
    h# 0c of d# 48 exit endof
    h# 0d of d# 64 exit endof
    h# 12 of d# 32 exit endof
  endcase
  0
;

: alg-name ( algorithm -- str len )
  case
    h# 04 of " SHA-1" exit endof
    h# 0b of " SHA-256" exit endof
    h# 0c of " SHA-384" exit endof
    h# 0d of " SHA-512" exit endof
    h# 12 of " SM3-256" exit endof
  endcase
  " none"
;

\ Take SHA-256 if the TPM has registers for it, or else what there is
: find-alg ( -- )
  0 to tp-alg
  5 0 1 tc-capability if exit then
  tp-ans d# 19 +
  tp-ans d# 15 + be-l@ 0 ?do           ( addr )
    dup tp-ans - 6 + tp-len > if leave then
    0 over 2+ c@ 0 ?do over 3 + i + c@ or loop  ( addr used )
    over be-w@ alg-size 0<> and if
      dup be-w@ tp-alg h# 0b <> if to tp-alg else drop then
    then
    dup 2+ c@ 3 + +
  loop
  drop
;

\ --- Registers ---

d# 16 constant #PCR                    \ the others are for the OS
d# 64 constant /DIGEST
#PCR /DIGEST * buffer: tp-pcrs
0 value tp-used                        \ bit mask

: pcr-digest ( n -- addr len ) /DIGEST * tp-pcrs + tp-alg alg-size ;

: pcr-used? ( n -- flag )
  pcr-digest 0 -rot bounds ?do i c@ or loop 0<>
;

\ The TPM gives as many as fit in an answer, and tells which these are
: read-some ( mask -- done | 0 )
  TS-PLAIN h# 17e tc-begin
  1 tc-l tp-alg tc-w 3 tc-c wbsplit swap tc-c tc-c 0 tc-c
  tc-send if 0 exit then
  tp-len d# 28 < if 0 exit then
  tp-ans d# 21 + c@ tp-ans d# 22 + c@ bwjoin  ( done )
  tp-ans d# 28 +                       ( done addr )
  #PCR 0 do
    over 1 i lshift and if
      dup be-w@ tp-alg alg-size = over tp-ans - 2+ tp-alg alg-size + tp-len <=
      and 0= if 2drop 0 unloop exit then
      dup 2+ i pcr-digest move
      2+ tp-alg alg-size +
    then
  loop
  drop
;

: read-pcrs ( -- )
  tp-pcrs #PCR /DIGEST * 0 fill
  0 to tp-used
  tp-alg 0= if exit then
  h# ffff
  begin ?dup while                     ( mask )
    dup read-some ?dup 0= if drop exit then
    invert and
  repeat
  #PCR 0 do i pcr-used? if tp-used 1 i lshift or to tp-used then loop
;

\ The n-th register that is in use
: nth-pcr ( n -- pcr )
  #PCR 0 do
    tp-used i rshift 1 and if dup 0= if drop i unloop exit then 1- then
  loop
  drop 0
;
: #pcrs ( -- n ) 0 #PCR 0 do tp-used i rshift 1 and + loop ;

\ --- Log ---

\ The first record tells the format. The others have a register, a type, a
\ number of digests, for each its algorithm and the digest, and then data.
d# 256 constant MAX-EVENTS
0 value tl-adr
0 value tl-len
0 value tl-events                      \ offsets of the records
0 value #tl-events
0 value ev-digest                      \ of the record looked at last
0 value ev-data
0 value ev-len

: tl-w@ ( offset -- u16 ) tl-adr + le-w@ ;
: tl-l@ ( offset -- u32 ) tl-adr + le-l@ ;

\ Find the parts of a record, and the offset of the next one
: ev-look ( offset -- next true | false )
  0 to ev-digest 0 to ev-data 0 to ev-len
  dup d# 16 + tl-len > if drop false exit then
  dup 8 + tl-l@ dup 1 8 between 0= if 2drop false exit then
  swap d# 12 + swap 0 ?do              ( offset' )
    dup d# 6 + tl-len > if drop false unloop exit then
    dup tl-w@ dup alg-size             ( offset' alg size )
    ?dup 0= if 2drop false unloop exit then
    swap tp-alg = if over 2+ tl-adr + to ev-digest then
    2+ +
  loop
  dup 4 + tl-len > if drop false exit then
  dup tl-l@ swap 4 +                   ( size offset' )
  over tl-len u> if 2drop false exit then
  2dup + tl-len > if 2drop false exit then
  dup tl-adr + to ev-data over to ev-len
  + true
;

: tl-free ( -- )
  tl-events ?dup if MAX-EVENTS cells free-mem 0 to tl-events then
  0 to #tl-events
;

: read-log ( -- )
  tl-free
  " (tpm-log)" find-xt ?dup 0= if exit then
  execute to tl-len to tl-adr
  tl-len d# 64 < if exit then
  tl-adr d# 32 + d# 15 " Spec ID Event03" $= 0= if exit then
  MAX-EVENTS cells alloc-mem dup to tl-events 0= if exit then
  d# 28 tl-l@ dup tl-len u> if drop exit then d# 32 +  ( offset )
  begin
    #tl-events MAX-EVENTS < if dup ev-look else false then
  while                                ( offset next )
    swap tl-events #tl-events cells + !
    #tl-events 1+ to #tl-events
  repeat
  drop
;

: event ( n -- offset ) cells tl-events + @ dup ev-look if drop then ;

: event-type ( type -- str len )
  dup d# 31 rshift 1 and if h# ff and h# 100 + then  \ the ones of UEFI
  case
    0 of " Preboot certificate" exit endof
    1 of " Firmware code" exit endof
    4 of " End of the firmware" exit endof
    5 of " Action" exit endof
    6 of " Event" exit endof
    7 of " First code" exit endof
    8 of " Version of the first code" exit endof
    9 of " Processor microcode" exit endof
    d# 10 of " Settings" exit endof
    d# 11 of " Table of devices" exit endof
    d# 13 of " Boot loader" exit endof
    d# 14 of " Partition table" exit endof
    d# 15 of " Code of a device" exit endof
    h# 101 of " EFI variable" exit endof
    h# 102 of " EFI boot variable" exit endof
    h# 103 of " EFI boot loader" exit endof
    h# 104 of " EFI driver" exit endof
    h# 106 of " Partition table" exit endof
    h# 107 of " EFI action" exit endof
    h# 108 of " Firmware volume" exit endof
  endcase
  " Measurement"
;

\ Some records have a text in them, which says more than the type
: event-text ( -- str len )
  ev-data ev-len
  dup 0 ?do over i + c@ 0= if drop i leave then loop
  dup 3 < if drop 0 exit then
  2dup bounds ?do i c@ bl h# 7e between 0= if drop 0 leave then loop
;

: event-name ( n -- str len )
  event event-text dup if rot drop exit then
  2drop 4 + tl-l@ event-type
;

\ --- Rows ---

0 value tp-version                     \ 0: not asked yet, -1: not a TPM 2.0
0 value tp-error                       \ of the last command to clear it
false value tp-cleared?

: tpm-there? ( -- flag ) " (tpm-command)" find-xt 0<> ;

\ Some chips are slow. This tells what we are waiting for.
defer tpm-busy ( str len -- )

\ Keys that were pressed in the meantime were not meant for what comes now
: forget-keys ( -- )
  su-text? if exit then
  begin wait-next-key? while key drop repeat
;

: tpm-look ( -- )
  " Reading the TPM ..." tpm-busy
  0 to #tp-props
  h# 100 d# 13 add-props
  h# 200 2 add-props
  #tp-props if h# 102 tp-prop else -1 then to tp-version
  tp-version 0< if 0 to tp-alg 0 to tp-used tl-free forget-keys exit then
  find-alg read-pcrs read-log
  forget-keys
;

\ The next visit reads it again
: tpm-free ( -- ) tl-free 0 to tp-used 0 to tp-version ;

6 constant TP-CLEAR                    \ row, behind the information
: tp-head2 ( -- row ) TP-CLEAR 2+ #pcrs 1 max + ;

: #tpm ( -- n )
  tp-version 0< if 1 exit then
  tp-head2 1+ #tl-events 1 max +
;

\ What a row is about
0 constant TR-INFO
1 constant TR-CLEAR
2 constant TR-PCR-HEAD
3 constant TR-PCR
4 constant TR-LOG-HEAD
5 constant TR-EVENT

: tpm-kind ( row -- index kind )
  dup TP-CLEAR < if TR-INFO exit then
  TP-CLEAR - dup 0= if TR-CLEAR exit then
  1- dup 0= if TR-PCR-HEAD exit then
  1- dup #pcrs 1 max < if TR-PCR exit then
  #pcrs 1 max - dup 0= if TR-LOG-HEAD exit then
  1- TR-EVENT
;

: tpm-head? ( row -- flag )
  tp-version 0< if drop false exit then
  tpm-kind nip dup TR-PCR-HEAD = swap TR-LOG-HEAD = or
;

: cat-hex ( addr len -- )
  bounds ?do i c@ dup 4 rshift hex-digit hex-digit loop
;

: cat-chars ( n -- )                   \ four characters
  lbsplit 4 0 do dup bl h# 7e between if probe-cat-ch else drop then loop
;

: tp-maker ( -- str len )
  probe-reset
  h# 105 tp-prop case
    h# 474f4f47 of " Google" probe-cat endof
    h# 49465800 of " Infineon" probe-cat endof
    h# 53544d20 of " STMicroelectronics" probe-cat endof
    h# 4e544300 of " Nuvoton" probe-cat endof
    h# 494e5443 of " Intel" probe-cat endof
    dup cat-chars
  endcase
  "  " probe-cat
  h# 10a h# 106 do i tp-prop cat-chars loop
  probe-buf probe-len
  begin dup 0> while 2dup + 1- c@ bl = while 1- repeat then
;

: tp-revision ( -- str len )
  probe-reset " 2.0, revision " probe-cat
  tp-version d# 100 /mod probe-cat-num
  h# 2e probe-cat-ch d# 10 /mod probe-cat-num probe-cat-num
  probe-buf probe-len
;

: tp-firmware ( -- str len )
  probe-reset
  h# 10b tp-prop lwsplit probe-cat-num h# 2e probe-cat-ch probe-cat-num
  h# 2e probe-cat-ch
  h# 10c tp-prop lwsplit probe-cat-num h# 2e probe-cat-ch probe-cat-num
  probe-buf probe-len
;

: tpm-info ( n -- label$ value$ )
  case
    0 of " Maker" tp-maker exit endof
    1 of " Version" tp-revision exit endof
    2 of " Firmware" tp-firmware exit endof
    3 of " Owner password" h# 200 tp-prop 1 and if " Set" else " Not set" then
      exit endof
    4 of " Locked after wrong passwords"
      h# 200 tp-prop h# 200 and if " Yes" else " No" then exit endof
  endcase
  " Measured with" tp-alg alg-name
;

\ There is not room for all of a digest next to a name
: digest$ ( addr len -- str len )
  su-text? 0= if 8 min then cat-hex
  su-text? 0= if "  ..." probe-cat then
  probe-buf probe-len
;

: cat-pcr ( n -- ) " PCR " probe-cat probe-cat-num ;

: pcr-row ( n -- label$ value$ )
  tp-used 0= if drop " Nothing" 0 0 exit then
  nth-pcr dup >r
  case
    0 of " PCR 0" endof
    1 of " PCR 1" endof
    2 of " PCR 2" endof
    3 of " PCR 3" endof
    4 of " PCR 4" endof
    5 of " PCR 5" endof
    6 of " PCR 6" endof
    7 of " PCR 7" endof
    8 of " PCR 8" endof
    9 of " PCR 9" endof
    d# 10 of " PCR 10" endof
    d# 11 of " PCR 11" endof
    d# 12 of " PCR 12" endof
    d# 13 of " PCR 13" endof
    d# 14 of " PCR 14" endof
    " PCR 15" rot
  endcase
  probe-reset r> pcr-digest digest$
;

: event-row ( n -- label$ value$ )
  #tl-events 0= if drop " No log" 0 0 exit then
  dup event-name rot event             ( name$ offset )
  probe-reset tl-l@ cat-pcr probe-buf probe-len
;

: tpm-row ( row -- )
  tp-version 0< if
    drop " This is not a TPM 2.0, or it does not answer." 0 0 ROW-INFO true row!
    exit
  then
  tpm-kind case
    TR-INFO of tpm-info ROW-INFO endof
    TR-CLEAR of
      drop " Clear the TPM"
      su-confirm? if " Press again to erase its keys" else
        tp-cleared? if " Done" else tp-error if " Refused" else 0 0 then then
      then
      ROW-ACTION
    endof
    TR-PCR-HEAD of drop " Measurements" 0 0 ROW-HEAD endof
    TR-PCR of pcr-row ROW-INFO endof
    TR-LOG-HEAD of drop " Log of the measurements" 0 0 ROW-HEAD endof
    swap event-row 4 roll ROW-INFO swap
  endcase
  dup ROW-HEAD <> row!
;

: tpm-help ( row -- str len )
  tp-version 0< if drop 0 0 exit then
  tpm-kind case
    TR-CLEAR of
      drop
      tp-error if " The TPM has refused to be cleared." exit then
      tp-cleared? if " The TPM is like new." exit then
      " This erases all keys in the TPM. Disks that were encrypted with them, "
      probe-reset probe-cat
      " such as with BitLocker, can then only be opened with their recovery "
      probe-cat " key." probe-cat
      probe-buf probe-len exit
    endof
    TR-PCR of
      tp-used 0= if drop 0 0 exit then
      probe-reset nth-pcr pcr-digest cat-hex probe-buf probe-len exit
    endof
    TR-EVENT of
      #tl-events 0= if drop 0 0 exit then
      event drop ev-digest 0= if 0 0 exit then
      probe-reset ev-digest tp-alg alg-size cat-hex probe-buf probe-len exit
    endof
  endcase
  drop 0 0
;

\ --- Clear ---

h# 4000000c constant TH-PLATFORM       \ the firmware
h# 4000000a constant TH-LOCKOUT        \ the administrator of the OS

\ With an empty password
: tc-auth ( who code -- )
  TS-AUTH swap tc-begin
  tc-l 9 tc-l h# 40000009 tc-l 0 tc-w 0 tc-c 0 tc-w
;

\ Firmware that ran before us may have given up its rights. Then it depends
\ on whether an OS has set a password.
: tpm-clear ( -- error )
  h# 200 tp-prop h# 100 and if         \ the owner does not allow it
    TH-PLATFORM h# 127 tc-auth 0 tc-c tc-send drop
  then
  TH-PLATFORM h# 126 tc-auth tc-send 0= if 0 exit then
  TH-LOCKOUT h# 126 tc-auth tc-send
;

: tpm-change ( row -- )
  tp-version 0< if drop exit then
  tpm-kind nip TR-CLEAR <> if exit then
  false to tp-cleared? 0 to tp-error
  su-confirm? 0= if true to su-confirm? exit then
  false to su-confirm?
  " Clearing the TPM ..." tpm-busy
  tpm-clear dup to tp-error 0= to tp-cleared?
  tpm-look
;
