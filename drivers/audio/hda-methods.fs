\ tag: methods all sound devices have in common
\
\ The device plays 16-bit little-endian samples, left and right, at 48 kHz.
\ write takes as much as there is room for and returns at once.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

external

: open ( -- flag )
  nic-open? nic-regs 0= or if false exit then
  nic-bus-master
  /sound-mem nic-alloc 0= if false exit then
  hda-reset if
    find-stream stream-setup sound-start
  else
    false
  then
  dup to nic-open?
  dup 0= if stream-stop nic-free then
;

: quiesce ( -- )
  nic-open? 0= if exit then
  stream-stop sound-stop
  8 nic-l@ 1 invert and 8 nic-l!
  false to nic-open?
;

: close ( -- ) quiesce nic-free ;

overload
: write ( addr len -- actual )
  nic-open? 0= if 2drop -1 exit then
  ring-write
  playing? 0= if
    true to playing?  sd-ctl@ 2 or sd-ctl!
  then
;

\ Bytes that have not been played yet
: queued ( -- n ) ring-update ring-count ;

\ Forget what has been written last, and leave about "keep" bytes to play
: rewind ( keep -- #forgotten )
  nic-open? 0= if drop 0 exit then
  3 invert and queued swap - 0 max 3 invert and ring-forget
;

headerless

: sound-setup ( -- )
  " sound" device-name
  " sound" device-type
  " sound" nic-alias
  quiesce-add-xt ?dup if cur-phandle swap execute then
;
