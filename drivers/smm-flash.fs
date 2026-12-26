\ tag: flash that coreboot writes to
\
\ coreboot can protect the flash, so that only its code in system management
\ mode writes to it, and only to the region SMMSTORE. That code reads, writes
\ and erases blocks of the region through a buffer in memory. After a lock it
\ only adds records to the region SMMSTORE_APPEND, until the next reset.
\
\ This driver is only of use if the regions for our settings are a part of
\ SMMSTORE. Otherwise the one for the flash chip does the work.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" get-msecs" (find-xt) value get-msecs-xt
" (smi)" (find-xt) value smi-xt
" (virt>phys)" (find-xt) value virt>phys-xt
" (elf-map)" (find-xt) value map-xt

5 constant CMD-READ
6 constant CMD-WRITE
7 constant CMD-ERASE
8 constant CMD-LOCK

h# 10000 value /block
0 value st-offset                      \ of SMMSTORE in the chip
0 value st-size
0 value st-phys                        \ the buffer
0 value st-buffer
0 value st-command
0 value window                         \ the end of the chip in memory
0 value window-offset
0 value window-size
false value locked?

d# 16 buffer: params

\ A processor that has not left SMM yet after the last call can make the
\ request get lost. Then we get our command back.
: smm-call ( command -- ok? )
  8 lshift st-command or
  d# 100 0 do
    params virt>phys-xt execute over smi-xt execute   ( request result )
    2dup <> if nip h# ff and 0= unloop exit then
    drop 1 ms
  loop
  drop false
;

: in-store? ( offset len -- flag )
  over st-offset u>= >r + st-offset st-size + u<= r> and
;

: in-window? ( offset len -- flag )
  over window-offset u>= >r + window-offset window-size + u<= r> and
;

: in-block ( offset -- offset' ) st-offset - /block 1- and ;

\ The position in the buffer is the one in the block
: >buffer ( offset -- addr ) in-block st-buffer + ;

: part ( offset len -- offset len part )
  over in-block /block swap - over min
;

: transfer ( offset part command -- ok? )
  >r params l!
  dup in-block params 4 + l!
  st-offset - /block / params 8 + l!
  r> smm-call
;

: chip-read ( addr offset len -- ok? )
  2dup in-store? 0= if
    2dup in-window? 0= if 3drop false exit then
    >r window-offset - window + swap r> move true exit
  then
  begin dup while
    part >r                            ( addr offset len  R: part )
    over r@ CMD-READ transfer 0= if r> 2drop 2drop false exit then
    over >buffer 3 pick r@ move
    r@ - rot r@ + rot r> + rot
  repeat
  3drop true
;

: chip-program ( addr offset len -- ok? )
  2dup in-store? 0= if 3drop false exit then
  begin dup while
    part >r
    2 pick 2 pick >buffer r@ move
    over r@ CMD-WRITE transfer 0= if r> 2drop 2drop false exit then
    r@ - rot r@ + rot r> + rot
  repeat
  3drop true
;

: chip-erase ( offset -- ok? )
  dup /block in-store? 0= if drop false exit then
  st-offset - /block / params l!
  CMD-ERASE smm-call
;

: chip-unlock ( -- ok? ) locked? 0= ;
: chip-lock ( -- ) ;

\ 4: like here, with the command and the place of SMMSTORE in blocks
: chip-efi ( -- buffer type )
  st-phys
  st-offset /block / d# 16 lshift st-command 8 lshift or 4 or
;

fload nor-flash.fs

0 value ap-offset
0 value ap-size

\ Where the records of the operating system are
: append-region ( -- offset size ) ap-offset ap-size ;

\ Before something else gets the machine
: flash-lock ( -- )
  locked? if exit then
  CMD-LOCK smm-call to locked?
;

\ A region can have only one block here
: find-part ( name name-len -- offset size true | false )
  fmap-areas 0 ?do
    2dup fmap /fmap-head + i /fmap-area * + dup >r area-name? if
      2drop r@ le-l@ r> 4 + le-l@ true unloop exit
    then
    r> drop
  loop
  2drop false
;

: own-region? ( name name-len -- flag )
  find-region if in-store? else false then
;

: smm-probe ( -- )
  smi-xt 0= get-msecs-xt 0= or if exit then
  find-dev-xt 0= if exit then
  " /firmware/coreboot" find-dev-xt execute 0= if exit then to cb-ph
  " smmstore-command" cb-int to st-command
  " smmstore-buffer-phys" cb-int dup to st-phys 0= if exit then
  " smmstore-block-size" cb-int to /block
  " flash-window" cb-int dup to window 0= if exit then
  " flash-window-offset" cb-int to window-offset
  " flash-window-size" cb-int to window-size
  st-phys map-xt execute to st-buffer
  coreboot-fmap 0= if exit then

  " SMMSTORE" find-part 0= if 0 to fmap exit then
  to st-size to st-offset
  " OPENBIOS_NVRAM" own-region? " OPENBIOS_EFIVARS" own-region? and
  0= if exit then
  nor-flash-init
  " SMMSTORE_APPEND" find-part if
    to ap-size to ap-offset
    " (efi-append)" ['] append-region (is-user-word)
    " (flash-lock)" ['] flash-lock (is-user-word)
  then
;

smm-probe

end0
