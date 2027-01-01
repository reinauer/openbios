\ tag: SCSI tape drives
\
\ For the node of a tape drive below a SCSI controller that has the methods of
\ the recommended practice for SCSI-3: set-address, set-timeout,
\ retry-command, dma-alloc, dma-free and max-transfer.
\
\ A tape has files that end with a filemark. They consist of records, all with
\ the same length or each with its own, which depends on the drive and on how
\ the tape has been written.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

h# 2800 constant /write-record          \ 20 blocks with 512 bytes, like tar
h# 7fffffff constant nowhere

0 instance value record                 \ the buffer, as large as a transfer
0 instance value /buffer
0 instance value /record                \ the longest one that we can read
0 instance value /block                 \ 0 for records of any length
0 instance value /out                   \ for writing
0 instance value in-record              \ number of bytes
0 instance value used
0 instance value file#                  \ where the tape is
0 instance value position               \ in the file, behind what was read
false instance value eof?
false instance value writing?

d# 12 instance buffer: cdb

: command ( buf len read? -- 0 | hw-err? stat | sense 0 stat )
  cdb 6 d# 10 " retry-command" $call-parent
;

: done? ( 0 | hw-err? stat | sense 0 stat -- ok? )
  dup if drop 0= if drop then false else 0= then
;

\ A command with a number of 24 bits and no data. Winding takes minutes.
: count! ( n -- )
  lbsplit drop cdb 2+ c! cdb 3 + c! cdb 4 + c!
;
: no-data ( n b1 opcode -- ok? )
  cdb d# 12 erase  cdb c!  cdb 1+ c!  count!
  d# 300000 " set-timeout" $call-parent
  0 0 false command done?
  d# 60000 " set-timeout" $call-parent
;

: rewind ( -- ok? ) 0 0 1 no-data ;
: skip-files ( n -- ok? ) ?dup if 1 h# 11 no-data else true then ;
: write-filemark ( -- ok? ) 1 0 h# 10 no-data ;

: 3b@ ( addr -- n ) dup 2+ c@ over 1+ c@ rot c@ 0 bljoin ;

\ The length of the blocks is in the mode of the drive
: get-block-size ( -- )
  0 to /block
  cdb d# 12 erase  h# 1a cdb c!  d# 12 cdb 4 + c!
  record d# 12 true command done? if
    record 3 + c@ 8 >= if record 9 + 3b@ to /block then
  then
;

\ How much was missing, in bytes, or -1 for an error
0 value sense

: residue ( sense -- n )
  to sense
  sense 2+ c@                           ( flags )
  dup h# 80 and if true to eof? then
  h# f and ?dup if
    8 <> if -1 exit then
    true to eof? /record exit           \ the end of what is written
  then
  sense c@ h# 80 and 0= if 0 exit then
  sense 4 + 3b@ sense 3 + c@ d# 24 lshift or
  dup h# 80000000 and if drop -1 exit then   \ the record is longer
  /block ?dup if * then
;

: read-record ( -- error? )
  0 to used  0 to in-record
  cdb d# 12 erase  8 cdb c!
  /record /block ?dup if / 1 cdb 1+ c! then count!
  record /record true command           ( 0 | hw-err? stat | sense 0 stat )
  dup if
    drop if true exit then
    residue dup 0< if drop true exit then
  then
  /record swap - to in-record
  false
;

: write-record ( -- error? )
  used 0= if false exit then
  /block ?dup if                        \ fill the last block
    used over 1- + over / * used
    begin 2dup > while 0 over record + c! 1+ repeat
    drop to used
  then
  cdb d# 12 erase  h# a cdb c!
  used /block ?dup if / 1 cdb 1+ c! then count!
  record used false command done? 0=
  0 to used
;

: end-writing ( -- error? )
  writing? 0= if false exit then
  false to writing?
  write-record write-filemark 0= or
  file# 1+ to file#  0 to position  false to eof?
;

: at-file ( n -- error? )
  0 to used  0 to in-record  0 to position  false to eof?
  dup file# <= if rewind 0= if drop true exit then 0 to file# then
  dup file# - skip-files if to file# false else drop true then
;

: alloc-record ( -- ok? )
  " max-transfer" $call-parent
  begin dup /write-record u>= while
    dup " dma-alloc" $call-parent ?dup if
      to record  dup to /buffer to /record  true exit
    then
    1 rshift
  repeat
  drop false
;
: free-record ( -- ) record /buffer " dma-free" $call-parent ;

external

: read ( addr len -- actual )
  writing? if 2drop -1 exit then
  tuck                                  ( len addr left )
  begin dup while
    in-record used - 0= if
      eof? if nip - exit then
      read-record if nip - ?dup 0= if -1 then exit then
      in-record 0= if
        eof? if nip - exit then
      then
    then
    2dup in-record used - min           ( len addr left addr n )
    record used + -rot dup >r move r>   ( len addr left n )
    dup used + to used  dup position + to position
    tuck - >r + r>
  repeat
  2drop
;

: write ( addr len -- actual )
  writing? 0= if
    true to writing?  0 to used
  then
  tuck                                  ( len addr left )
  begin dup while
    2dup /out used - min       ( len addr left addr n )
    record used + swap dup >r move r>   ( len addr left n )
    dup used + to used
    tuck - >r + r>
    used /out = if
      write-record if 3drop -1 exit then
    then
  repeat
  2drop
;

: seek ( pos.lo file# -- error? )
  end-writing if 2drop true exit then
  2dup or 0= if 2drop nowhere to file# 0 at-file exit then
  2dup file# <> swap position u< or if
    at-file if drop true exit then
  else drop then
  begin position over u< while          ( pos )
    in-record used - ?dup 0= if
      eof? if drop true exit then
      read-record if drop true exit then
    else
      over position - min
      dup used + to used  position + to position
    then
  repeat
  drop false
;

: open ( -- ok? )
  my-unit " (sd-probe-unit)" my-parent ihandle>phandle find-method if
    drop swap 7 and 3 lshift or " (sd-probe-unit)" $call-parent 0= if
      false exit
    then
  else 2drop then
  my-unit " set-address" $call-parent
  d# 60000 " set-timeout" $call-parent
  alloc-record 0= if false exit then
  get-block-size
  /write-record
  /block if
    /record /block / /block * to /record
    /block / 1 max /block *
  then to /out
  nowhere to file#
  my-args base @ >r decimal $number if 0 then r> base !   ( file# )
  at-file dup if free-record then 0=
;

: close ( -- )
  end-writing drop free-record
;

: load ( addr -- len )
  0                                     ( addr len )
  begin 2dup + /record read dup 0> while + repeat
  drop nip
;

end0
