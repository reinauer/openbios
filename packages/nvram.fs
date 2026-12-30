\ tag: CHRP NVRAM partition manager and /nvram device package
\
\ Manages CHRP NVRAM partitions (16-byte aligned headers, 8-bit end-around
\ carry checksum, 0x70 "common" system config partition, 0x7f free space)
\ and provides the /nvram byte-stream device methods (open, close, size,
\ read, write, seek, update-nvram).
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS implementation:
\   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" nvram" device-name

h# c10 constant def-system-size
h# 70  constant nv-sig-system
h# 7f  constant nv-sig-free

: find-xt ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" nvram-load-configs"  find-xt value nv-load-cfg-xt
" nvram-store-configs" find-xt value nv-store-cfg-xt
" set-defaults"        find-xt value set-defaults-xt

: (call-arch-nv-size) ( -- size )
  " (arch-nvram-size)" find-xt ?dup if execute else 0 then
;

: (call-arch-nv-get) ( buf -- )
  " (arch-nvram-get)" find-xt ?dup if execute else drop then
;

: (call-arch-nv-put) ( buf -- )
  " (arch-nvram-put)" find-xt ?dup if execute else drop then
;

\ Shared 4-cell NVRAM backing state across /packages/nvram and /.../nvram:
\   [+0] data ptr, [+1 cell] total size,
\   [+2 cells] config hdr ptr, [+3 cells] config data size
0 value nv-state

: (get-nv-state) ( -- addr ) nv-state ;

: nv-data@     ( -- ptr )   nv-state @ ;
: nv-data!     ( ptr -- )   nv-state ! ;
: nv-size@     ( -- n )     nv-state cell+ @ ;
: nv-size!     ( n -- )     nv-state cell+ ! ;
: nv-cfg@      ( -- ptr )   nv-state 2 cells + @ ;
: nv-cfg!      ( ptr -- )   nv-state 2 cells + ! ;
: nv-cfgsz@    ( -- n )     nv-state 3 cells + @ ;
: nv-cfgsz!    ( n -- )     nv-state 3 cells + ! ;

\ Scratch values for partition creation / scan
0 value cp-sig
0 value cp-name
0 value cp-nlen
0 value cp-req
0 value nv-once?

\ Per-instance byte-stream cursor (isolated per open via IEEE 1275 instance)
0 instance value mark-lo
0 instance value mark-hi

\ -------------------------------------------------------------------------
\ CHRP NVRAM partition helpers (16-byte header)
\ -------------------------------------------------------------------------

\ 8-bit end-around-carry checksum of header byte 0 and bytes 2..15
: nvpart-checksum ( hdr -- csum )
  dup c@                               ( hdr val )
  d# 16 2 do
    over i + c@ +
    dup h# ff > if h# ff - then
  loop
  nip h# ff and
;

\ Partition byte size = ((len_hi << 8) | len_lo) * 16
: nvpart-size ( hdr -- bytes )
  dup 2 + c@ 8 lshift
  swap 3 + c@ or
  4 lshift
;

: nvpart-set-size ( bytes hdr -- )
  swap 4 rshift                        ( hdr units )
  dup 8 rshift h# ff and               ( hdr units hi )
  2 pick 2 + c!
  h# ff and swap 3 + c!
;

: create-free-part ( ptr size -- )
  2dup 0 fill
  over 4 + " 77777777777" rot swap move
  nv-sig-free 2 pick c!                ( ptr size )
  over nvpart-set-size                 ( ptr )
  dup nvpart-checksum swap 1+ c!
;

: create-nv-part ( sig name-str name-len size -- actual | -1 )
  to cp-req to cp-nlen to cp-name to cp-sig
  nv-data@                             ( p )
  nv-data@ nv-size@ +                  ( p end )
  -1 -rot                              ( res p end )
  begin 2dup u< 3 pick 0< and while    ( res p end )
    over nvpart-size                   ( res p end fs )
    dup 0= if
      drop drop dup                    \ invalid 0-length: terminate scan
    else
      2 pick c@ nv-sig-free = if       ( res p end fs )
        dup cp-req min                 ( res p end fs actual )
        cp-sig 4 pick c!
        3 pick 4 + d# 12 0 fill
        cp-name 4 pick 4 + cp-nlen d# 12 min move
        dup 4 pick nvpart-set-size
        3 pick dup nvpart-checksum swap 1+ c!
        \ Split trailing remainder into a free partition
        2dup > if
          3 pick over +                ( res p end fs actual tail )
          2 pick 2 pick -              ( res p end fs actual tail rem )
          create-free-part
        then
        nip                            ( res p end actual )
        >r rot drop r> -rot            ( actual p end )
        nip dup                        ( actual end end )
      else
        rot + swap                     ( res p+fs end )
      then
    then
  repeat
  2drop
;

: zap-nvram ( -- )
  nv-data@ nv-size@ create-free-part
  nv-sig-system " common" def-system-size create-nv-part drop
;

\ Scan CHRP partition table; returns true if valid and system config found.
: scan-nvram ( -- ok? )
  0 nv-cfg!
  0 nv-cfgsz!
  nv-data@                             ( p )
  nv-data@ nv-size@ +                  ( p end )
  true -rot                            ( ok? p end )
  begin 2dup u< 3 pick and while
    over nvpart-checksum 2 pick 1+ c@ <> if
      rot drop false -rot
    else
      over nvpart-size                 ( ok? p end plen )
      dup 0= if
        drop rot drop false -rot
      else
        2 pick over + 2 pick u> if
          drop rot drop false -rot
        else
          2 pick c@ nv-sig-system = if
            2 pick nv-cfg!
            dup h# 10 - nv-cfgsz!
            nv-once? 0= if
              true to nv-once?
              nv-cfg@ h# 10 + nv-cfgsz@
              nv-load-cfg-xt ?dup if execute else 2drop then
            then
          then
          rot + swap                   ( ok? p+plen end )
        then
      then
    then
  repeat
  = and
  nv-cfg@ 0<> and
;

\ QEMU makes the partition just large enough for the settings that it gets on
\ its command line. Take room for all of them from a free partition behind it.
0 value gr-next
0 value gr-end

: grow-config ( -- )
  nv-cfg@ nvpart-size dup def-system-size >= if drop exit then
  nv-cfg@ + to gr-next
  gr-next nv-data@ nv-size@ + u>= if exit then
  gr-next c@ nv-sig-free <> if exit then
  gr-next dup nvpart-size + to gr-end
  nv-cfg@ def-system-size + gr-end min ( end )
  gr-next over gr-next - 0 fill
  dup gr-end <> if
    dup gr-end over - create-free-part
  then
  nv-cfg@ -                            ( size )
  dup h# 10 - nv-cfgsz!
  nv-cfg@ nvpart-set-size
  nv-cfg@ dup nvpart-checksum swap 1+ c!
;

: (nvram-update) ( -- )
  nv-cfg@ 0= if exit then
  nv-cfg@ h# 10 + nv-cfgsz@
  nv-store-cfg-xt ?dup if execute else 2drop then
  " (keep-nvram?)" find-xt ?dup if execute if exit then then
  nv-data@ (call-arch-nv-put)
;

: (nvram-conf-init) ( -- )
  false to nv-once?
  0 nv-cfg!
  0 nv-cfgsz!
  (call-arch-nv-size) dup 0<= if drop exit then
  dup nv-size!
  nv-data@ 0= if
    dup alloc-mem nv-data!
  then
  drop
  nv-data@ 0= if exit then
  nv-data@ (call-arch-nv-get)

  \ Scan partitions; on corruption or missing "common" partition, zap and retry
  2 0 do
    scan-nvram if
      leave
    then
    \ The machine may still have the settings of its own firmware
    false " (foreign-nvram)" find-xt ?dup if
      nip nv-data@ nv-size@ rot execute
    then                               ( foreign? )
    dup 0= if ." nvram error detected, zapping pram" cr then
    zap-nvram
    nv-once? 0= if
      true to nv-once?
      set-defaults-xt ?dup if execute then
    then
    if " (import-nvram)" find-xt ?dup if execute then then
  loop
  nv-cfg@ if grow-config then
;

external

: open ( -- flag )
  0 to mark-lo
  0 to mark-hi
  true
;

: close ( -- )
;

: size ( -- n )
  nv-size@
;

\ ( pos.lo pos.hi -- status )
: seek ( pos.lo pos.hi -- status )
  to mark-hi
  to mark-lo
  mark-hi 0<> mark-lo nv-size@ u>= or if
    -1 exit
  then
  0
;

\ ( addr len -- actual )
: read ( addr len -- actual )
  nv-data@ 0= if 2drop 0 exit then
  mark-lo nv-size@ u>= if 2drop 0 exit then
  nv-size@ mark-lo - min               ( addr actual )
  dup 0<= if 2drop 0 exit then
  nv-data@ mark-lo + rot 2 pick move   ( actual )
  dup mark-lo + to mark-lo
;

\ ( addr len -- actual )
: write ( addr len -- actual )
  nv-data@ 0= if 2drop 0 exit then
  mark-lo nv-size@ u>= if 2drop 0 exit then
  nv-size@ mark-lo - min               ( addr actual )
  dup 0<= if 2drop 0 exit then
  tuck nv-data@ mark-lo + swap move    ( actual )
  dup mark-lo + to mark-lo
;

: update-nvram ( -- )
  (nvram-update)
;

headerless

\ Initialize or reuse shared NVRAM state and publish user words once
" (nvram-state)" $find if
  execute to nv-state
else
  2drop
  4 cells alloc-mem dup 4 cells 0 fill to nv-state
  " (nvram-state)" ['] (get-nv-state) (is-user-word)
  " (nvconf-init)" ['] (nvram-conf-init) (is-user-word)
  " (update-nvram)" ['] (nvram-update) (is-user-word)
then

end0
