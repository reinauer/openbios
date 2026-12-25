\ tag: Driver for a disk that only knows blocks
\
\ FCode driver for the namespaces of NVMe controllers, eMMC chips and SD
\ cards. The parent node has the methods:
\   unit-info   ( unit -- blocks block-size max-transfer )
\   unit-rw     ( addr len block count write? unit -- error? )
\   unit-flush  ( unit -- )
\   unit-alias  ( -- str len )         the alias without its number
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

" find-dev"         (find-xt) value find-dev-xt
" active-package"   (find-xt) value active-pkg-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" (load-dev)"       (find-xt) value (load-dev)-xt

: cur-phandle ( -- ph | 0 )
  my-self ?dup if
    ihandle>phandle exit
  then
  active-pkg-xt ?dup if execute else 0 then
;

0 value unit
0 value blocks                         \ all ones if it does not fit in a cell
d# 512 value /block
0 value /transfer
false value dirty?

0 instance value deblk-ih

0 value rw-write?
0 value rw-addr
0 value rw-block
0 value rw-left

: get-info ( -- )
  unit " unit-info" $call-parent
  to /transfer to /block to blocks
;

: rw-blocks ( addr block count write? -- actual )
  to rw-write?
  over blocks u< 0= if 3drop 0 exit then
  blocks 2 pick - over u< if drop blocks over - then
  dup to rw-left
  swap to rw-block swap to rw-addr     ( count )
  begin rw-left while
    rw-left /transfer /block / min     ( count chunk )
    rw-addr over /block * rw-block 3 pick rw-write? unit
    " unit-rw" $call-parent if
      drop rw-left - exit
    then
    rw-left over - to rw-left
    rw-block over + to rw-block
    /block * rw-addr + to rw-addr
  repeat
;

external

: block-size ( -- n )
  /block
;

: #blocks ( -- u )
  blocks
;

: max-transfer ( -- n )
  /transfer
;

: read-blocks ( addr block# #blocks -- #read )
  false rw-blocks
;

: write-blocks ( addr block# #blocks -- #written )
  true to dirty?
  true rw-blocks
;

: open ( -- ok? )
  blocks 0= if get-info then
  blocks 0= if false exit then
  0 0 " deblocker" $open-package dup 0= if exit then
  to deblk-ih
  " disk-label" find-package if
    my-args rot interpose
  then
  true
;

: close ( -- )
  deblk-ih ?dup if
    close-package
    0 to deblk-ih
  then
  dirty? if
    unit " unit-flush" $call-parent
    false to dirty?
  then
;

: read ( addr len -- actual )
  " read" deblk-ih $call-method
;

: write ( addr len -- actual )
  " write" deblk-ih $call-method
;

: seek ( pos.lo pos.hi -- status )
  " seek" deblk-ih $call-method
;

: tell ( -- pos.lo pos.hi )
  " tell" deblk-ih $call-method
;

: load ( addr -- size )
  (load-dev)-xt ?dup if my-self swap execute else drop 0 then
;

: selftest ( -- error? )
  get-info blocks 0=
;

headerless

0 value aliases-ph
create name-buf d# 12 allot
0 value /name

: alias? ( name len -- flag )
  aliases-ph get-package-property if false else 2drop true then
;

: add-alias ( path len name len -- )
  2dup alias? if 2drop 2drop exit then
  2swap encode-string 2swap aliases-ph (property)-xt execute
;

: unit-name ( n -- str len )
  " unit-alias" $call-parent           ( n str len )
  8 min dup to /name name-buf swap move
  base @ >r decimal
  <# u#s u#>
  r> base !
  4 min dup >r name-buf /name + swap move
  name-buf /name r> +
;

: add-aliases ( -- )
  find-dev-xt 0= get-pkg-path-xt 0= or (property)-xt 0= or if exit then
  " /aliases" find-dev-xt execute 0= if exit then
  to aliases-ph
  0 begin dup unit-name alias? while 1+ repeat
  cur-phandle get-pkg-path-xt execute  ( n path len )
  2dup 4 roll unit-name add-alias
  2dup " hd" add-alias " disk" add-alias
;

: disk-init ( -- )
  " reg" cur-phandle get-package-property if exit then
  decode-int to unit 2drop
  " disk" device-name
  " block" device-type
  get-info
  add-aliases
;

disk-init

end0
