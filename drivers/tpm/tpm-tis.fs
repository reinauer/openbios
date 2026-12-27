\ tag: TPM with memory mapped registers
\
\ The node has the property "address", which says where they are.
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

0 value tis

h# 00 constant REG-ACCESS
h# 18 constant REG-STS
h# 24 constant REG-FIFO
h# 30 constant REG-INTERFACE
h# f00 constant REG-ID

\ The FIFO is one address, the other registers have one for each byte
: tpm-read ( addr len reg -- ok? )
  dup REG-FIFO = if
    drop bounds ?do tis REG-FIFO + rb@ i c! loop
  else
    tis + swap 0 ?do 2dup i + rb@ swap i + c! loop 2drop
  then
  true
;

\ Only the first byte of the status can be written
: tpm-write ( addr len reg -- ok? )
  dup REG-FIFO = if
    drop bounds ?do i c@ tis REG-FIFO + rb! loop
  else
    nip tis + swap c@ swap rb!
  then
  true
;

: first-chunk ( burst -- n ) d# 10 min ;
: next-chunk ( burst -- n ) ;

fload tpm-fifo.fs

\ A TPM can also have a command buffer in its place (CRB), which is type 1
: tis-there? ( -- flag )
  tis REG-ID + rl@ dup 0= swap h# ffffffff = or if false exit then
  tis rb@ dup h# ff = swap ACC-VALID and 0= or if false exit then
  tis REG-INTERFACE + rl@ h# f and 1 <>
;

: tis-probe ( -- )
  " address" get-my-property if exit then
  decode-int nip nip to tis
  tis-there? 0= if exit then
  " tcg,tpm-tis-mmio" encode-string " compatible" property
  tis REG-ID + rl@ lwsplit
  swap encode-int " vendor-id" property
  encode-int " device-id" property
  tpm-init
;

tis-probe

end0
