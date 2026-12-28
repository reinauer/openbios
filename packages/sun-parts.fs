\ tag: Sun (SPARC32/64) disklabel partition support package
\
\ Parses Sun VTOC/disklabel partition tables (magic 0xDABE with 16-bit XOR
\ checksum, slices a..h / 0..7), including Solaris ufs-file-system
\ auto-interposition compatibility.
\
\ Copyright (C) 2004-2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS implementation:
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" sun-parts" device-name

\ Per-instance state (isolated per open via IEEE 1275 instance data)
0 instance value seek-xt
0 instance value read-xt
0 instance value write-xt
0 instance value tell-xt
0 instance value offs-lo
0 instance value offs-hi
0 instance value size-lo
0 instance value size-hi
0 instance value part-type
0 instance value filesystem-ph

\ Scratch instance state during open
0 instance value arg-str
0 instance value arg-len

: parent-method ( str len -- xt | 0 )
  my-parent ?dup 0= if 2drop 0 exit then
  ihandle>phandle find-method 0= if
    0
  then
;

\ Unaligned big-endian 16-bit and 32-bit unsigned fetches
: be-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ swap bwjoin
;

: be-l@ ( addr -- u32 )
  dup 3 + c@
  over 2 + c@
  2 pick 1+ c@
  3 pick c@
  bljoin nip
;

\ Unsigned double comparison: d1 > d2
: du> ( d1.lo d1.hi d2.lo d2.hi -- flag )
  rot swap                             ( d1.lo d2.lo d1.hi d2.hi )
  2dup <> if
    u> nip nip exit
  then
  2drop u>
;

\ Verify Sun disklabel magic (0xDABE at +508) and 16-bit XOR checksum
: has-sun-magic? ( buf -- flag )
  dup h# 1fc + be-w@ h# dabe <> if
    drop false exit
  then
  0 h# 200 0 do                        ( buf csum )
    over i + be-w@ xor
  2 +loop
  nip 0=
;

: digit? ( c -- flag )
  h# 30 - dup 0>= swap d# 9 <= and
;

: slice-letter? ( c -- flag )
  h# 61 - dup 0>= swap 7 <= and
;

\ Accepted argument syntax: [(id)][,][filespec], where id is [0-7] or [a-h].
\ Returns ( parnum arg-str arg-len ), where parnum = -1 if omitted.
: parse-args ( str len -- parnum arg-str arg-len )
  dup 0= if -1 -rot exit then
  over c@ dup digit? over slice-letter? or swap h# 2c = or if
    h# 2c left-parse-string            ( arg-str arg-len par-str par-len )
    dup 0> if
      drop c@                          ( arg-str arg-len ch )
      dup slice-letter? if
        h# 61 -
      else
        dup digit? if
          h# 30 -
        else
          drop -1
        then
      then
      -rot                             ( parnum arg-str arg-len )
    else
      2drop -1 -rot
    then
  else
    -1 -rot
  then
;

\ A boot block can bring its own package for a filesystem that we know, too.
\ It expects to be used from then on: take the latest package of that name.
: latest-package ( phandle -- phandle' )
  >r " name" r@ get-package-property if r> exit then
  decode-string 2swap 2drop            ( name-str name-len  R: phandle )
  find-package if r> drop else r> then
;

external

\ ( block0 -- flag )
: probe ( block0 -- flag )
  has-sun-magic?
;

\ ( -- flag )
: open ( -- flag )
  my-parent 0= if false exit then
  0 to filesystem-ph
  0 to part-type
  " read" parent-method to read-xt
  " seek" parent-method to seek-xt
  " write" parent-method to write-xt
  " tell" parent-method to tell-xt

  read-xt 0= seek-xt 0= or if
    false exit
  then

  my-args parse-args                   ( parnum arg-str arg-len )
  to arg-len to arg-str                ( parnum )
  dup 0< if drop 0 then
  dup 7 u> if drop false exit then     ( parnum )

  h# 200 alloc-mem dup 0= if
    nip exit
  then                                 ( parnum buf )

  0 0 seek-xt my-parent call-package drop
  dup h# 200 read-xt my-parent call-package h# 200 <> if
    h# 200 free-mem drop false exit
  then

  dup has-sun-magic? 0= if
    h# 200 free-mem drop false exit
  then

  \ Partition entry at +0x1bc + parnum*8: { u32 start_cyl; u32 num_sectors }
  over 3 lshift h# 1bc + over +        ( parnum buf entry )
  dup 4 + be-l@                        ( parnum buf entry nsects )
  dup 0= if
    2drop h# 200 free-mem drop false exit
  then
  h# 200 um* to size-hi to size-lo     ( parnum buf entry )

  \ offs = start_cyl * ntrks (+0x1b4) * nsect (+0x1b6) * 512
  be-l@                                ( parnum buf start_cyl )
  over h# 1b4 + be-w@ *                ( parnum buf start_cyl*ntrks )
  over h# 1b6 + be-w@ *                ( parnum buf start_lba )
  h# 200 um* to offs-hi to offs-lo     ( parnum buf )

  \ Partition info id at +0x8e + parnum*4
  tuck swap 2 lshift h# 8e + + be-w@ to part-type
  h# 200 free-mem

  \ Probe for a filesystem at this partition's offset
  offs-lo offs-hi my-parent " find-filesystem" $call-parent
  ?dup if
    dup to filesystem-ph
    arg-len 0> if
      latest-package arg-str arg-len rot interpose
    else
      drop
    then
  else
    \ Solaris FCode boot blocks assume that the disk-label package will always
    \ automatically interpose the "ufs-file-system" package if it exists.
    " ufs-file-system" find-package if
      arg-len 0> if
        arg-str arg-len rot interpose
      else
        drop
      then
    then
  then

  offs-lo offs-hi seek-xt my-parent call-package drop
  true
;

\ ( -- )
: close ( -- )
;

\ ( -- type offs.lo offs.hi size.lo size.hi )
: get-info ( -- type offs.lo offs.hi size.lo size.hi )
  part-type offs-lo offs-hi size-lo size-hi
;

\ ( -- block-size )
: block-size ( -- size )
  h# 200
;

\ ( d.rel -- d.abs )
: offset ( d.rel -- d.abs )
  offs-lo offs-hi d+
;

\ ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  2dup size-lo size-hi du> if
    2drop -1 exit
  then
  offs-lo offs-hi d+
  seek-xt my-parent call-package
;

\ ( -- pos.lo pos.hi )
: tell ( -- pos.lo pos.hi )
  tell-xt ?dup if
    my-parent call-package
    offs-lo offs-hi d-
  else
    0 0
  then
;

\ ( buf len -- actual )
: read ( buf len -- actual )
  read-xt my-parent call-package
;

\ ( buf len -- actual )
: write ( buf len -- actual )
  write-xt ?dup if
    my-parent call-package
  else
    2drop -1
  then
;

\ ( addr -- size )
: load ( addr -- size )
  " (load-dev)" $find if
    my-self swap execute
  else
    2drop drop 0
  then
;

\ ( path-str path-len -- )
: dir ( path-str path-len -- )
  filesystem-ph ?dup if
    " dir" rot find-method if
      my-self swap execute
      exit
    then
  then
  2drop ." sun-parts: Unable to determine filesystem" cr
;

headerless

" register-partition-package" $find if
  execute
else
  2drop
then

end0
