\
\ Writing to FAT12, FAT16 and FAT32 volumes, a part of fat-file-system.fs
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\
\ Every method leaves a complete volume behind. Data is written first, then
\ the FAT, then the directory entry.
\

headerless

0 value v-write-xt
false value wr-err?

: put-le16 ( u addr -- )
  >r wbsplit r@ 1+ c! r> c!
;

: put-le32 ( u addr -- )
  >r lwsplit r@ 2+ put-le16 r> put-le16
;

: write-bytes ( buf len pos.lo pos.hi -- )
  v-seek-xt v-ih call-package 0< if
    2drop true to wr-err? exit
  then
  dup >r
  v-write-xt v-ih call-package
  r> <> if true to wr-err? then
;

\ -------------------------------------------------------------------------
\ FAT
\ -------------------------------------------------------------------------

0 value fat-dirty-start

: fat-flush ( -- )
  fat-dirty-end 0= if exit then
  bpb-mirror? if bpb-nfats else 1 then 0 do
    v-fat-buf fat-dirty-start +  fat-dirty-end fat-dirty-start -
    v-fat-sec i bpb-fatsz * + 0 v-bps d*u
    v-fat-off fat-dirty-start + 0 d+
    write-bytes
  loop
  0 to fat-dirty-end
;

' fat-flush to fat-flush-xt

: fat-dirty ( ptr len -- )
  swap v-fat-buf - tuck +               ( start end )
  fat-dirty-end 0= if
    to fat-dirty-end to fat-dirty-start
  else
    fat-dirty-end max to fat-dirty-end
    fat-dirty-start min to fat-dirty-start
  then
;

: fat! ( value clus -- )
  v-fat-bits d# 12 = if
    dup dup 1 rshift + fat-ensure       ( value clus ptr )
    dup 0= if 3drop true to wr-err? exit then
    >r 1 and if
      4 lshift r@ get-le16 h# f and or
    else
      h# fff and r@ get-le16 h# f000 and or
    then
    r@ put-le16 r> 2 fat-dirty exit
  then
  v-fat-bits d# 16 = if
    1 lshift fat-ensure dup 0= if 2drop true to wr-err? exit then
    tuck put-le16 2 fat-dirty exit
  then
  2 lshift fat-ensure dup 0= if 2drop true to wr-err? exit then
  \ The upper four bits are reserved and must stay
  >r r@ 3 + c@ h# f0 and                ( value top )
  swap r@ put-le32
  r@ 3 + c@ h# f and or r@ 3 + c!
  r> 4 fat-dirty
;

: valid-clus? ( clus -- flag )
  dup 2 u>= swap bpb-nclus 2+ u< and
;

2 value al-hint                         \ where to look for a free cluster
0 value al-delta                        \ clusters allocated since begin-write

: eof-clus ( -- value ) v-eof-mark 7 or ;

: alloc-clus ( -- clus | 0 )
  al-hint
  bpb-nclus 0 do
    dup valid-clus? 0= if drop 2 then
    dup fat@ 0= if
      eof-clus over fat!
      dup 1+ to al-hint
      al-delta 1+ to al-delta
      unloop exit
    then
    1+
  loop
  drop 0
;

: free-chain ( clus -- )
  begin dup valid-clus? while
    dup next-cluster 0 rot fat!
    al-delta 1- to al-delta
  repeat
  drop
;

\ -------------------------------------------------------------------------
\ Directory entries, addressed by directory and offset
\ -------------------------------------------------------------------------

0 value ds-dir                          \ the sector in wk-sec-buf
-1 value ds-off                         \ -1 = none
0 value ds-lo
0 value ds-hi

: dir-pos ( dir off -- pos.lo pos.hi ok? )
  over 0= if                            \ root of FAT12 and FAT16
    nip dup v-root-ents 5 lshift u>= if drop 0 0 false exit then
    v-root-sec 0 v-bps d*u rot 0 d+ true exit
  then
  v-bpc u/mod rot swap                  ( rem clus n )
  0 ?do next-cluster loop
  dup valid-clus? 0= if 2drop 0 0 false exit then
  0 clus>sec v-bps d*u rot 0 d+ true
;

: slot ( dir off -- addr | 0 )
  dup v-bps 1- invert and               ( dir off base )
  dup ds-off <> 3 pick ds-dir <> or if
    -1 to ds-off
    2 pick over dir-pos 0= if 2drop 3drop 0 exit then
    2dup to ds-hi to ds-lo
    wk-sec-buf v-bps 2swap read-bytes 0= if 3drop 0 exit then
    dup to ds-off
    2 pick to ds-dir
  then
  - nip wk-sec-buf +
;

: slot! ( addr -- )
  dup wk-sec-buf - ds-lo ds-hi rot 0 d+ ( addr pos.lo pos.hi )
  d# 32 -rot write-bytes
;

: entry-cluster! ( clus ent -- )
  >r lwsplit                            ( lo hi )
  v-fat-bits d# 32 = if r@ d# 20 + put-le16 else drop then
  r> d# 26 + put-le16
;

\ Write what we know about the open file to its entry
: update-entry ( -- )
  file-off 0< if exit then
  file-dir file-off slot dup 0= if drop true to wr-err? exit then
  file-attr over d# 11 + c!
  file-time over d# 22 + put-le16
  file-date over d# 24 + put-le16
  file-clus over entry-cluster!
  file-size over d# 28 + put-le32
  slot!
;

\ -------------------------------------------------------------------------
\ Begin and end of a change
\ -------------------------------------------------------------------------

: begin-read ( -- ok? )
  load-inst-vol
  0 to bpb-vol-buf
  mount-fat 0= if false exit then
  -1 to ds-off
  alloc-walk dup 0= if free-walk then
;

: begin-write ( -- ok? )
  begin-read 0= if false exit then
  " write" v-ih ihandle>phandle find-method 0= if
    free-walk false exit
  then
  to v-write-xt
  false to wr-err?
  0 to fat-dirty-end
  0 to al-delta
  true
;

: read-fsinfo ( -- ok? )
  bpb-fsinfo 0= if false exit then
  -1 to ds-off
  bpb-fsinfo 0 wk-sec-buf read-vol-sec 0= if false exit then
  wk-sec-buf get-le32 h# 41615252 =
  wk-sec-buf h# 1e4 + get-le32 h# 61417272 = and
;

\ The number of free clusters in the FSInfo sector, if it makes sense
: fsinfo-free ( -- n true | false )
  read-fsinfo 0= if false exit then
  wk-sec-buf h# 1e8 + get-le32
  dup bpb-nclus u> if drop false else true then
;

: end-write ( -- ok? )
  fat-flush
  al-delta if
    fsinfo-free if
      al-delta - wk-sec-buf h# 1e8 + put-le32
      al-hint wk-sec-buf h# 1ec + put-le32
      wk-sec-buf h# 200 bpb-fsinfo 0 v-bps d*u write-bytes
    then
  then
  free-walk
  fat-gen 1+ to fat-gen
  wr-err? 0=
;

\ -------------------------------------------------------------------------
\ File data
\ -------------------------------------------------------------------------

\ Make cur-clus the cluster with this number, and the file long enough
: to-cluster ( cidx -- ok? )
  file-clus valid-clus? 0= if
    alloc-clus dup to file-clus to cur-clus
    0 to cur-cidx
    file-clus 0= if drop false exit then
  then
  dup cur-cidx u< cur-clus valid-clus? 0= or if
    0 to cur-cidx  file-clus to cur-clus
  then
  begin cur-cidx over u< while
    cur-clus next-cluster dup valid-clus? 0= if
      drop
      cur-clus 1+ to al-hint
      alloc-clus dup 0= if 2drop false exit then
      dup cur-clus fat!
    then
    to cur-clus
    cur-cidx 1+ to cur-cidx
  repeat
  drop true
;

0 value ww-src
0 value ww-rem
0 value ww-got
0 value ww-cnt

\ Consecutive clusters are written at once
0 value wp-buf
0 value wp-len
0 value wp-lo
0 value wp-hi

: flush-run ( -- )
  wp-len if
    wp-buf wp-len wp-lo wp-hi write-bytes
    0 to wp-len
  then
;

: add-run ( pos.lo pos.hi -- )
  wp-len if
    2dup wp-lo wp-hi wp-len 0 d+        ( lo hi lo hi lo' hi' )
    rot = -rot = and if
      2drop wp-len ww-cnt + to wp-len exit
    then
    flush-run
  then
  to wp-hi to wp-lo
  ww-src to wp-buf
  ww-cnt to wp-len
;

external

: write ( buf len -- actual )
  is-dir? if 2drop 0 exit then
  to ww-rem to ww-src
  0 to ww-got
  begin-write 0= if 0 exit then
  0 to wp-len
  begin ww-rem 0<> wr-err? 0= and while
    file-pos v-bpc u/mod                ( coff cidx )
    to-cluster if
      v-bpc over - ww-rem 2dup u> if nip else drop then to ww-cnt
      cur-clus 0 clus>sec v-bps d*u rot 0 d+ add-run
      ww-src ww-cnt + to ww-src
      ww-rem ww-cnt - to ww-rem
      ww-got ww-cnt + to ww-got
      file-pos ww-cnt + to file-pos
    else
      drop 0 to ww-rem                  \ the volume is full
    then
  repeat
  flush-run
  file-pos file-size u> if file-pos to file-size then
  file-size 0= if
    file-clus free-chain
    0 to file-clus  0 to cur-clus
  then
  fat-flush
  update-entry
  end-write if ww-got else 0 then
;

\ Make the open file shorter
: truncate ( size -- ok? )
  is-dir? if drop false exit then
  dup file-size u>= if file-size = exit then
  begin-write 0= if drop false exit then
  dup to file-size
  file-size file-pos u< if file-size to file-pos then
  ?dup if
    1- v-bpc / to-cluster if
      cur-clus next-cluster
      eof-clus cur-clus fat!
    else
      0
    then
  else
    file-clus 0 to file-clus
  then                                  ( clusters to free )
  \ The entry must not point to free clusters
  update-entry
  free-chain
  0 to cur-cidx  file-clus to cur-clus
  end-write
;

\ Set DOS attributes, date and time
: set-file-info ( attr date time -- ok? )
  to file-time to file-date
  h# 27 and is-dir? if attr-dir or then to file-attr
  begin-write 0= if false exit then
  update-entry
  end-write
;

headerless

\ -------------------------------------------------------------------------
\ New names
\ -------------------------------------------------------------------------

d# 32 buffer: ne-ent                    \ the new entry, begins with its 8.3 name
0 value ne-name
0 value ne-len
0 value ne-dir
0 value ne-nlfn
0 value ne-off
0 value ne-base                         \ length of the 8.3 name before the dot
0 value ne-dot
false value ne-lossy?                   \ the 8.3 name is not the complete name
false value ne-lower?
0 value ne-old-dir                      \ this entry is about to be renamed
-1 value ne-old-off

: sfn-char? ( c -- flag )
  dup h# 41 h# 5a between over h# 30 h# 39 between or if drop true exit then
  " !#$%&'()-@^_`{}~" bounds do
    i c@ over = if drop true unloop exit then
  loop
  drop false
;

\ Convert characters of the name. Leaves out dots and blanks.
: sfn-part ( from to dst max -- actual )
  2swap swap                            ( dst max to from )
  0 -rot ?do                            ( dst max n )
    ne-name i + c@
    dup h# 2e = over h# 20 = or if
      drop true to ne-lossy?
    else
      dup h# 61 h# 7a between if h# 20 - true to ne-lower? then
      dup sfn-char? 0= if drop h# 5f true to ne-lossy? then
      2 pick 2 pick u> if               ( dst max n c )
        3 pick 2 pick + c! 1+
      else
        drop true to ne-lossy?
      then
    then
  loop
  nip nip
;

: make-sfn ( -- )
  ne-ent d# 11 h# 20 fill
  false to ne-lossy?  false to ne-lower?
  ne-len to ne-dot
  ne-len 1 ?do ne-name i + c@ h# 2e = if i to ne-dot then loop
  0 ne-dot ne-ent 8 sfn-part to ne-base
  ne-base 0= if
    h# 5f ne-ent c! 1 to ne-base true to ne-lossy?
  then
  ne-dot ne-len u< if
    ne-dot 1+ ne-len ne-ent 8 + 3 sfn-part 0= if true to ne-lossy? then
  then
;

: sfn-tail ( n -- )
  base @ >r d# 10 base !
  <# u#s h# 7e hold u#>                 ( str len )
  r> base !
  8 over - ne-base min                  ( str len pos )
  ne-ent over + 8 2 pick - h# 20 fill
  ne-ent + swap move
;

: sfn-exists? ( -- flag )
  0
  begin ne-dir over slot dup while      ( off ent )
    dup c@ 0= if 2drop false exit then
    dup c@ h# e5 <> over d# 11 + c@ attr-volid and 0= and
    ne-dir ne-old-dir = 3 pick ne-old-off = and 0= and if
      d# 11 ne-ent d# 11 str=? if drop true exit then
    else
      drop
    then
    d# 32 +
  repeat
  2drop false
;

\ Put a hash of the long name behind the first two characters
: hash-sfn ( -- )
  0 ne-len 0 ?do
    d# 31 * ne-name i + c@ + h# ffff and
  loop
  ne-base 2 min to ne-base
  4 0 do                                ( hash )
    dup h# f and dup d# 10 u< if h# 30 else h# 37 then +
    ne-ent ne-base + c!
    ne-base 1+ to ne-base
    4 rshift
  loop
  drop
;

: unique-sfn ( -- ok? )
  make-sfn
  ne-lossy? 0= if sfn-exists? 0= if true exit then then
  true to ne-lossy?
  \ Many similar names would need many tries
  5 1 do
    i sfn-tail
    sfn-exists? 0= if true unloop exit then
  loop
  hash-sfn
  d# 100000 1 do
    i sfn-tail
    sfn-exists? 0= if true unloop exit then
  loop
  false
;

: zero-clus ( clus -- )
  -1 to ds-off
  wk-sec-buf v-bps 0 fill
  v-spc 0 do
    wk-sec-buf v-bps 2 pick i clus>sec v-bps d*u write-bytes
  loop
  drop
;

: extend-dir ( -- ok? )
  ne-dir 0= if false exit then          \ the root has a fixed size
  ne-dir begin dup next-cluster dup valid-clus? while nip repeat drop
  dup 1+ to al-hint
  alloc-clus dup 0= if 2drop false exit then
  dup zero-clus
  swap fat! true
;

0 value sl-need
0 value sl-run
false value sl-end?                     \ found the end of the directory

: find-slots ( n -- off | -1 )
  to sl-need
  0 to sl-run
  false to sl-end?
  0
  begin sl-run sl-need u< while         ( off )
    dup h# 200000 u>= if drop -1 exit then
    ne-dir over slot ?dup if
      c@ dup 0= if true to sl-end? then
      h# e5 = sl-end? or if sl-run 1+ else 0 then to sl-run
      d# 32 +
    else
      \ The end of the clusters, or a read error?
      ne-dir over dir-pos nip nip if drop -1 exit then
      extend-dir 0= if drop -1 exit then
    then
  repeat
  sl-need 5 lshift -
;

: lfn-char ( n -- char )
  dup ne-len u< if ne-name + c@ exit then
  ne-len = if 0 else h# ffff then
;

: write-lfn ( ordinal ent -- )
  dup d# 32 0 fill
  h# f over d# 11 + c!
  ne-ent sfn-checksum over d# 13 + c!
  over dup ne-nlfn = if h# 40 or then over c!
  d# 13 0 do                            ( ordinal ent )
    over 1- d# 13 * i + lfn-char
    i 5 < if
      i 2* 1+
    else
      i d# 11 < if i 2* 4 + else i 2* 6 + then
    then
    2 pick + put-le16
  loop
  nip slot!
;

\ Add ne-ent to ne-dir under a new name
: add-entry ( -- ok? )
  unique-sfn 0= if false exit then
  ne-lossy? ne-lower? or if ne-len d# 12 + d# 13 / else 0 then to ne-nlfn
  0 ne-ent d# 12 + c!
  ne-nlfn 1+ find-slots dup to ne-off 0< if false exit then
  ne-nlfn 0 ?do
    ne-nlfn i -
    ne-dir ne-off i 5 lshift + slot dup 0= if
      2drop false unloop exit
    then
    write-lfn
  loop
  sl-end? if
    \ The entries behind the old end can have any contents
    ne-dir ne-off ne-nlfn 1+ 5 lshift + slot ?dup if
      dup c@ if 0 over c! slot! else drop then
    then
  then
  ne-off ne-nlfn 5 lshift + to ne-off
  ne-dir ne-off slot dup 0= if exit then
  ne-ent over d# 32 move slot!
  true
;

: new-name ( name len dir -- )
  to ne-dir to ne-len to ne-name
;

0 value ne-new                          \ first cluster of a new directory

\ Write "." or ".."
: put-dots ( clus off #dots -- )
  -rot ne-new swap slot dup 0= if 3drop true to wr-err? exit then
  ne-ent over d# 32 move                ( #dots clus ent )
  dup d# 11 h# 20 fill
  dup 3 pick h# 2e fill
  tuck entry-cluster! slot! drop
;

\ Entries for the root have cluster 0
: parent-clus ( clus -- clus' )
  dup v-root-clus = if drop 0 then
;

: new-directory ( -- ok? )
  alloc-clus dup to ne-new 0= if false exit then
  ne-new zero-clus
  ne-new 0 1 put-dots
  file-clus parent-clus d# 32 2 put-dots
  ne-new ne-ent entry-cluster!
  true
;

: dir-empty? ( -- flag )
  0
  begin file-clus over slot dup while   ( off ent )
    dup c@ 0= if 2drop true exit then
    dup c@ dup h# e5 = swap h# 2e = or
    swap d# 11 + c@ attr-volid and or 0= if drop false exit then
    d# 32 +
  repeat
  2drop true
;

\ Mark the entry of the open file and those of its long name as free
: delete-entry ( -- )
  file-nlfn 1+ 0 do
    file-dir file-off i 5 lshift - slot ?dup if
      h# e5 over c! slot!
    else
      true to wr-err?
    then
  loop
;

external

\ Add an empty file or directory to the open directory. The name must be
\ new, without a path, and in ASCII.
: create-file ( name len attr date time -- ok? )
  is-dir? 0= if 2drop 3drop false exit then
  begin-write 0= if 2drop 3drop false exit then
  ne-ent d# 32 0 fill
  dup ne-ent d# 14 + put-le16  ne-ent d# 22 + put-le16
  dup ne-ent d# 16 + put-le16  dup ne-ent d# 18 + put-le16
  ne-ent d# 24 + put-le16
  dup h# 37 and ne-ent d# 11 + c!       ( name len attr )
  -rot file-clus new-name
  -1 to ne-old-off
  0 to ne-new
  attr-dir and if new-directory else true then
  dup if drop add-entry then
  dup 0= if ne-new free-chain then
  end-write and
;

\ Delete the open file or empty directory. Only close may follow.
: remove-file ( -- ok? )
  file-off 0< if false exit then
  begin-write 0= if false exit then
  is-dir? if
    dir-empty? 0= if end-write drop false exit then
  then
  delete-entry
  file-clus free-chain
  0 to file-clus  0 to file-size  -1 to file-off
  end-write
;

\ Give the open file a new name in the directory that begins at dir
: rename-file ( name len dir -- ok? )
  file-off 0< if 3drop false exit then
  begin-write 0= if 3drop false exit then
  new-name
  file-dir to ne-old-dir  file-off to ne-old-off
  file-dir file-off slot dup if ne-ent d# 32 move true then
  dup if drop add-entry then
  0= if end-write drop false exit then
  delete-entry
  is-dir? ne-dir file-dir <> and if
    file-clus d# 32 slot ?dup if
      ne-dir parent-clus over entry-cluster! slot!
    then
  then
  ne-dir to file-dir  ne-off to file-off  ne-nlfn to file-nlfn
  end-write
;

\ Identifies an open file, also if it was opened with its short name
: file-id ( -- dir off )
  file-dir file-off
;

: first-cluster ( -- clus )
  file-clus
;

: free-bytes ( -- n.lo n.hi )
  begin-read 0= if 0 0 exit then
  fsinfo-free 0= if
    0 bpb-nclus 0 do i 2+ fat@ 0= if 1+ then loop
  then
  v-bpc um*
  free-walk
;

headerless
