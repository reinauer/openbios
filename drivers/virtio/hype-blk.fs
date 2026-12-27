\ tag: OF Hype virtio-mmio block controller
\
\ The PC board traps MMIO. Cooperative guests provide register words.
\ Split queues are little-endian on every board.
\ Use one synchronous request and the shared block-disk package.
\ See COPYING for license details.

fcode-version3
headerless

0 value regs
0 value ring
0 value idx
false value ready?

: reg@ ( offset -- n )
  regs if regs + rl@ else
    " (hype-reg@)" $find if execute else 2drop drop 0 then
  then
;
: reg! ( n offset -- )
  regs if regs + rl! else
    " (hype-reg!)" $find if execute else 2drop 2drop then
  then
;
: slot ( offset -- addr ) ring + ;
: le16! ( w addr -- ) >r dup r@ c! 8 rshift r> 1+ c! ;
: le16@ ( addr -- w ) dup c@ swap 1+ c@ 8 lshift or ;
: ring! ( n offset -- )
  slot >r dup r@ le16! d# 16 rshift r> 2 + le16!
;
: addr! ( addr offset -- ) >r dup r@ reg! d# 32 rshift r> 4 + reg! ;

\ Eight direct descriptors, available ring at 80, used ring at a0.
\ Entries 0, 1 and 2 hold the header, payload and status respectively.
: configure ( -- ok? )
  ready? if true exit then
  0 h# 70 reg!
  h# 70 reg@ if false exit then
  3 h# 70 reg!
  1 h# 14 reg!
  h# 10 reg@ 1 and 0= if false exit then
  1 h# 24 reg! 1 h# 20 reg!       \ VIRTIO_F_VERSION_1
  h# b h# 70 reg!
  h# 70 reg@ h# b <> if false exit then
  0 h# 30 reg!
  h# 34 reg@ 8 u< if false exit then
  ring 0= if
    h# 130 alloc-mem dup 0= if exit then
    h# f + h# f invert and to ring
  then
  ring h# 120 0 fill
  0 to idx
  h# 100 slot 0 ring! d# 16 8 ring! h# 10001 h# c ring!
  h# 110 slot h# 20 ring! 1 h# 28 ring! 2 h# 2c ring!
  1 h# 80 slot le16!                  \ poll, no interrupt
  8 h# 38 reg!
  ring h# 80 addr!
  h# 80 slot h# 90 addr!
  h# a0 slot h# a0 addr!
  1 h# 44 reg!
  h# f h# 70 reg!
  h# 70 reg@ h# f = dup to ready?
;

: submit ( -- error? )
  h# ff h# 110 slot c!
  idx 1+ h# ffff and to idx
  idx h# 82 slot le16!
  0 h# 50 reg!
  \ The hypervisor completes a request before resuming this CPU.
  h# a2 slot le16@ idx <> if false to ready? true exit then
  h# 110 slot c@ 0<>
;

external
: open true ;
: close ;
: unit-alias " vda" ;
: unit-flush drop ;
: unit-info ( unit -- blocks block-size max-transfer )
  drop h# 100 reg@ h# 104 reg@ d# 32 lshift or d# 512 d# 4096
;

: unit-rw ( addr len block count write? unit -- error? )
  drop swap drop                   ( addr len block write? )
  configure 0= if 2drop 2drop true exit then
  if 1 h# 20001 else 0 h# 20003 then
  h# 1c ring! h# 100 ring!
  dup h# 108 ring! d# 32 rshift h# 10c ring!
  h# 18 ring! h# 10 ring!
  submit
;

: decode-unit ( str len -- unit )
  base @ >r hex $number if 0 then r> base !
;

: encode-unit ( unit -- str len )
  base @ >r hex <# u#s u#> r> base !
;

headerless
: probe-disk ( -- )
  " reg" get-my-property if exit then
  decode-int to regs 2drop
  0 reg@ h# 74726976 <> if exit then
  4 reg@ 2 <> 8 reg@ 2 <> or if exit then
  1 encode-int " #address-cells" property
  0 encode-int " #size-cells" property
  new-device
    0 encode-int " reg" property
    " $eval-fcode-module" $find if
      " block-disk" rot execute drop
    else 2drop then
  finish-device
;

probe-disk
end0
