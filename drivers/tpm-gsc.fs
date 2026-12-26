\ tag: Google security chip on an I2C bus
\
\ The Cr50 and its successors are TPMs with the FIFO interface, but with
\ register numbers of their own. After each address or write the chip needs
\ time. It has an interrupt for when it is ready; we wait for as long as it
\ takes at most instead. The parent provides i2c-transfer.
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

0 constant REG-ACCESS
1 constant REG-STS
5 constant REG-FIFO
6 constant REG-ID

d# 20 constant READY-MS
d# 62 constant max-chunk               \ and the address, in 63 bytes
d# 64 buffer: gsc-buf

: my-target ( -- n )
  " reg" get-my-property if 0 exit then decode-int nip nip
;

: gsc-transfer ( waddr wlen raddr rlen -- ok? )
  my-target " i2c-transfer" $call-parent
;

: tpm-read ( addr len reg -- ok? )
  gsc-buf c!
  gsc-buf 1 0 0 gsc-transfer 0= if 2drop false exit then
  READY-MS ms
  0 0 2swap gsc-transfer
;

: tpm-write ( addr len reg -- ok? )
  gsc-buf c!
  dup >r gsc-buf 1+ swap move
  gsc-buf r> 1+ 0 0 gsc-transfer
  READY-MS ms
;

\ All that it offers has to be read at once
: first-chunk ( burst -- n ) ;

fload tpm-fifo.fs

4 buffer: gsc-id

: gsc-probe ( -- )
  " tpm" device-name
  " google,cr50" encode-string " compatible" property
  gsc-id 4 REG-ID tpm-read 0= if exit then
  gsc-id c@ gsc-id 1+ c@ bwjoin dup encode-int " vendor-id" property
  gsc-id 2+ c@ gsc-id 3 + c@ bwjoin encode-int " device-id" property
  dup h# 1ae0 = swap h# 6666 = or 0= if exit then
  tpm-init
;

gsc-probe

end0
