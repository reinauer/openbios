\ tag: Secure Boot in the setup screen
\
\ With Secure Boot, only programs start that are signed with a known key. The
\ keys can come from files in the CBFS of coreboot, so that they are not a
\ part of OpenBIOS. utils/gen-secureboot-keys.py makes these files.
\
\ This is a part of boot-setup.fs.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

false value sc-ok?                     \ do the variables work?
0 value sc-pk                          \ entries in each list
0 value sc-kek
0 value sc-db
0 value sc-dbx
false value sc-stored?                 \ do they survive a reset?
false value sc-started?                \ has a program been started?
false value sc-enforced?               \ then this stays until a reset
false value sc-files?                  \ are there keys to install?
0 value sc-asked                       \ row that has to be confirmed
0 value sc-done                        \ row of the last action
false value sc-failed?

: secure-there? ( -- flag ) " (secure-state)" find-xt 0<> ;

: sc-wanted? ( -- flag )
  " secure-boot?" find-xt ?dup if execute 0<> else false then
;

: key-file ( name$ -- addr len true | false )
  " cbfs-file" find-xt ?dup if execute else 2drop false then
;

: sc-files ( -- pk$ kek$ db$ dbx$ true | false )
  " secureboot/PK" key-file 0= if false exit then
  " secureboot/KEK" key-file 0= if 2drop false exit then
  " secureboot/db" key-file 0= if 2drop 2drop false exit then
  \ Not everybody has revoked something
  " secureboot/dbx" key-file 0= if 0 0 then
  true
;

: sc-read ( -- )
  " (secure-state)" find-xt execute dup to sc-ok? if
    to sc-enforced? to sc-started? to sc-stored?
    to sc-dbx to sc-db to sc-kek to sc-pk
  then
  sc-files dup to sc-files? if 2drop 2drop 2drop 2drop then
;

: secure-look ( -- )
  -1 to sc-asked -1 to sc-done
  sc-read
;

0 constant SC-SWITCH
1 constant SC-STATE
2 constant SC-INSTALL
3 constant SC-REMOVE
4 constant SC-HEAD

: #secure ( -- n ) sc-ok? if 9 else 1 then ;
: secure-head? ( row -- flag ) SC-HEAD = sc-ok? and ;

\ Could the variables not be read?
: sc-lost? ( -- flag ) sc-pk -2 = ;

: sc-state$ ( -- str len )
  sc-wanted? if
    sc-pk 0= if " No keys, everything can start" exit then
    sc-started? sc-enforced? 0= and if " On after a restart" exit then
    sc-lost? if " No keys, nothing can start" exit then
    " Only signed programs can start" exit
  then
  sc-enforced? if " Off after a restart" else " Everything can start" then
;

: sc-action$ ( row -- str len )
  su-confirm? over sc-asked = and if drop " Press again to confirm" exit then
  sc-done = if sc-failed? if " Failed" else " Done" then else 0 0 then
;

: sc-count$ ( n -- str len )
  dup -2 = if drop " Can not be read" exit then
  dup 0< if drop " Damaged" exit then
  dup 0= if drop " None" exit then
  probe-reset dup probe-cat-num
  1 = if "  entry" else "  entries" then probe-cat
  probe-buf probe-len
;

: secure-row ( row -- )
  sc-ok? 0= if
    drop " The UEFI variables do not work." 0 0 ROW-INFO true row! exit
  then
  case
    SC-SWITCH of
      sc-wanted? to row-true?
      " Secure Boot" row-true? if " On" else " Off" then
      ROW-SWITCH sc-pk 0<> row-true? or row!
    endof
    SC-STATE of " State" sc-state$ ROW-INFO true row! endof
    SC-INSTALL of
      " Install the standard keys" SC-INSTALL sc-action$
      sc-files? 0= if 2drop " Not in this ROM" then
      ROW-ACTION sc-files? sc-lost? 0= and row!
    endof
    SC-REMOVE of
      " Remove all keys" SC-REMOVE sc-action$
      ROW-ACTION sc-pk sc-kek or sc-db or sc-dbx or 0<> sc-lost? 0= and row!
    endof
    SC-HEAD of " Keys" 0 0 ROW-HEAD false row! endof
    5 of " Owner of the machine (PK)" sc-pk sc-count$ ROW-INFO true row! endof
    6 of " May change the keys (KEK)" sc-kek sc-count$ ROW-INFO true row! endof
    7 of " Allowed programs (db)" sc-db sc-count$ ROW-INFO true row! endof
    8 of " Revoked programs (dbx)" sc-dbx sc-count$ ROW-INFO true row! endof
  endcase
;

: secure-help ( row -- str len )
  sc-ok? 0= if drop 0 0 exit then
  case
    SC-SWITCH of
      sc-pk 0= sc-wanted? 0= and if " This needs keys first." exit then
      sc-lost? if
        " The flash with the keys can not be read. Try a restart. As long as "
        probe-reset probe-cat
        " Secure Boot is on, nothing starts." probe-cat
        probe-buf probe-len exit
      then
      " Only programs start that are signed with a known key. "
      probe-reset probe-cat
      " Open Firmware programs do not have signatures." probe-cat
      probe-buf probe-len exit
    endof
    SC-INSTALL of
      sc-files? 0= if
        " There are no files secureboot/PK, KEK and db in the CBFS." exit
      then
      " All keys are replaced with the ones in this ROM."
      probe-reset probe-cat
      sc-stored? 0= if
        "  There is no place in the flash for them, so they are lost at the "
        probe-cat " next start." probe-cat
      then
      probe-buf probe-len exit
    endof
    SC-REMOVE of
      " Also the ones that an operating system or you have added. Without "
      probe-reset probe-cat " keys, every program starts." probe-cat
      probe-buf probe-len exit
    endof
  endcase
  0 0
;

: install-keys ( -- ok? )
  sc-files if " (secure-install)" find-xt execute else false then
;

: secure-change ( row -- )
  sc-ok? 0= if drop exit then
  dup SC-SWITCH = if
    drop sc-wanted? if " false" else " true" then " secure-boot?" set-var
    false to su-confirm? sc-read exit
  then
  dup SC-INSTALL = over SC-REMOVE = or 0= if drop exit then
  su-confirm? over sc-asked = and 0= if
    to sc-asked -1 to sc-done true to su-confirm? exit
  then
  false to su-confirm?
  dup to sc-done
  SC-INSTALL = if install-keys else " (secure-clear)" find-xt execute then
  0= to sc-failed?
  sc-read
;
