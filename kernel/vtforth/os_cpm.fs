\ os_cpm.fs - CP/M 2.2 BDOS OS overrides (layered on os_noposix.fs)

: CPM-RAW-EMIT (: c:int -- ) 255 AND 2 BDOS DROP ;
: CPM-EMIT     (: c:int -- )
  DUP 10 = IF 13 CPM-RAW-EMIT THEN CPM-RAW-EMIT ;
: CPM-KEY      (: -- c:int ) 0 1 BDOS 255 AND ;
: CPM-BYE      (: -- ) 0 0 BDOS DROP ;
: CPM-TYPE     (: a:addr u:int -- ) 0 ?DO DUP I + C@ CPM-EMIT LOOP DROP ;

' CPM-EMIT IS NP-EMIT
' CPM-KEY  IS NP-KEY
' CPM-BYE  IS NP-BYE
' CPM-EMIT IS EMIT
' CPM-TYPE IS TYPE
