\ tag: Google security chip on an I2C bus
\
\ The Cr50 and its successors are TPMs with the FIFO interface, but with
\ register numbers of their own. After each address or write the chip needs
\ time. It has an interrupt for when it is ready, and coreboot tells in which
\ I/O port we can see it. Without that, we wait for as long as it takes at
\ most. The parent provides i2c-transfer.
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

" iol@" (find-xt) value iol@-xt
" iol!" (find-xt) value iol!-xt

d# 20 constant READY-MS
0 value ready-port
0 value ready-mask                     \ 0 if we cannot see it
0 value ready-end
d# 64 buffer: gsc-buf

: my-target ( -- n )
  " reg" get-my-property if 0 exit then decode-int nip nip
;

: gsc-transfer ( waddr wlen raddr rlen -- ok? )
  my-target " i2c-transfer" $call-parent
;

: firmware-int ( name$ -- n | 0 )
  " find-dev" (find-xt) dup 0= if 3drop 0 exit then
  " /firmware/coreboot" rot execute 0= if 2drop 0 exit then
  get-package-property if 0 exit then
  decode-int nip nip
;

: find-ready ( -- )
  iol@-xt 0= iol!-xt 0= or if exit then
  " tpm-ready-port" firmware-int to ready-port
  " tpm-ready-mask" firmware-int to ready-mask
;

: ready? ( -- flag ) ready-port iol@-xt execute ready-mask and 0<> ;

\ Writing the bit clears it. Do that before each transfer.
: expect-ready ( -- )
  ready-mask if ready-mask ready-port iol!-xt execute then
;

: wait-ready ( -- )
  ready-mask 0= if READY-MS ms exit then
  get-msecs READY-MS + 1+ to ready-end
  begin
    ready? if exit then
    get-msecs ready-end - 0>
  until
;

\ The chip does not answer when it sleeps, but wakes up
: gsc-send ( n -- ok? )
  3 0 do
    gsc-buf over 0 0 gsc-transfer if drop true unloop exit then
    1 ms
  loop
  drop false
;

: tpm-read ( addr len reg -- ok? )
  gsc-buf c!
  expect-ready
  1 gsc-send 0= if 2drop false exit then
  wait-ready
  0 0 2swap gsc-transfer
;

: tpm-write ( addr len reg -- ok? )
  gsc-buf c!
  dup >r gsc-buf 1+ swap move
  expect-ready
  r> 1+ gsc-send
  wait-ready
;

\ All that it offers has to be read at once
: first-chunk ( burst -- n ) ;

\ The address of the register counts as well
: next-chunk ( burst -- n ) d# 63 min 1- 1 max ;

fload tpm-fifo.fs

4 buffer: gsc-id

: gsc-probe ( -- )
  " tpm" device-name
  " google,cr50" encode-string " compatible" property
  find-ready
  gsc-id 4 REG-ID tpm-read 0= if exit then
  gsc-id c@ gsc-id 1+ c@ bwjoin dup encode-int " vendor-id" property
  gsc-id 2+ c@ gsc-id 3 + c@ bwjoin encode-int " device-id" property
  dup h# 1ae0 = swap h# 6666 = or 0= if exit then
  tpm-init
;

gsc-probe

end0
