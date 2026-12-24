\ tag: VirtIO 1.0 PCI input driver (virtio-input: keyboard, mouse, tablet)
\
\ Shared FCode driver for QEMU virtio-keyboard-pci, virtio-mouse-pci, and
\ virtio-tablet-pci devices (1af4:1052). Inspects VIRTIO_INPUT_CFG_EV_BITS
\ to classify keyboard vs pointing devices, exposes IEEE 1275 keyboard read
\ (with US QWERTY + Shift/Ctrl/CapsLock + ANSI arrow/F12 escape sequences),
\ and exposes get-event ( ms -- dx dy buttons true | false ) matching
\ drivers/usbmouse.fs for mice and tablets.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

\ VirtIO 1.0 common_cfg register offsets
h# 00 constant vpci-dfselect
h# 04 constant vpci-df
h# 08 constant vpci-gfselect
h# 0c constant vpci-gf
h# 14 constant vpci-status
h# 16 constant vpci-q-select
h# 18 constant vpci-q-size
h# 1c constant vpci-q-enable
h# 1e constant vpci-q-noff
h# 20 constant vpci-q-desclo
h# 24 constant vpci-q-deschi
h# 28 constant vpci-q-availlo
h# 2c constant vpci-q-availhi
h# 30 constant vpci-q-usedlo
h# 34 constant vpci-q-usedhi

h# 01 constant vstat-ack
h# 02 constant vstat-driver
h# 04 constant vstat-driver-ok
h# 08 constant vstat-features-ok
h# 80 constant vstat-failed

h# 02 constant vring-desc-f-write
h# 01 constant vring-used-f-no-notify

\ VirtIO Input config & Linux evdev constants
h# 11 constant vinp-cfg-ev-bits
0     constant ev-syn
1     constant ev-key
2     constant ev-rel
3     constant ev-abs

d# 32   constant vinp-evt-cnt
d# 32   constant vinp-max-qsize
d# 8    constant vinp-evt-sz
d# 4096 constant vring-align
d# 64   constant kbd-fifo-sz

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" find-dev"         (find-xt) value find-dev-xt
" active-package"   (find-xt) value active-pkg-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt
" QUIESCE-add"      (find-xt) value quiesce-add-xt

: host-bigendian? ( -- flag )
  2 alloc-mem 1 over rw! dup rb@ 0= swap 2 free-mem
;
host-bigendian? constant cpu-be?

: u32-mask ( -- mask )
  h# ffff h# ffff wljoin
;

: cell-split ( x -- lo32 hi32 )
  dup u32-mask and swap d# 16 rshift d# 16 rshift
;

: le-rw@ ( addr -- u16 )
  rw@ cpu-be? if wbflip then h# ffff and
;

: le-rw! ( u16 addr -- )
  swap h# ffff and cpu-be? if wbflip then swap rw!
;

: le-rl@ ( addr -- u32 )
  rl@ cpu-be? if lbflip then u32-mask and
;

: le-rl! ( u32 addr -- )
  swap u32-mask and cpu-be? if lbflip then swap rl!
;

: buf-le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: buf-le-w! ( u16 addr -- )
  swap wbsplit 2 pick 1+ c! swap c!
;

: buf-le-l@ ( addr -- u32 )
  dup buf-le-w@ swap 2+ buf-le-w@ wljoin
;

: buf-le-l! ( u32 addr -- )
  swap lbsplit 4 pick 3 + c! 3 pick 2 + c! 2 pick 1+ c! swap c!
;

: buf-le-x! ( lo32 hi32 addr -- )
  dup >r 4 + buf-le-l! r> buf-le-l!
;

: s32-extend ( u32 -- n )
  dup h# 80000000 and if
    u32-mask invert or
  then
;

: cur-phandle ( -- ph | 0 )
  my-self ?dup if ihandle>phandle exit then
  active-pkg-xt ?dup if execute else 0 then
;

: prop-int? ( str len -- val true | false )
  cur-phandle ?dup 0= if 2drop false exit then
  get-package-property if false exit then
  dup 4 >= if decode-int nip nip true else 2drop false then
;

0 value pa-hi

: prop-addr? ( str len -- addr true | false )
  2dup prop-int? 0= if 2drop false exit then
  to pa-hi
  cur-phandle get-package-property if pa-hi true exit then
  8 = if
    4 + 4 decode-int nip nip
    h# ffffffff 1 cells 8 = if d# 32 lshift d# 32 rshift then and
    pa-hi d# 16 lshift d# 16 lshift or
  else
    drop pa-hi
  then
  true
;

: parent-method? ( str len -- xt true | false )
  my-self 0= if 2drop false exit then
  my-parent 0= if 2drop false exit then
  my-parent ihandle>phandle find-method
;

: do-dma-alloc ( size -- virt )
  " dma-alloc" parent-method? if my-parent call-package else alloc-mem then
;

: do-dma-free ( virt size -- )
  " dma-free" parent-method? if my-parent call-package else free-mem then
;

: do-dma-map-in ( virt size -- devaddr )
  " dma-map-in" parent-method? if >r 0 r> my-parent call-package else drop then
;

: do-dma-map-out ( virt devaddr size -- )
  " dma-map-out" parent-method? if my-parent call-package else 3drop then
;

: do-dma-sync ( virt devaddr size -- )
  " dma-sync" parent-method? if my-parent call-package else 3drop then
;

\ -------------------------------------------------------------------------
\ Linux evdev keycode -> US QWERTY ASCII tables (codes 0..63)
\ -------------------------------------------------------------------------

create ev-map-normal
  \ 0..15: none, ESC, 1..0, -, =, BS, TAB
  0 c, h# 1b c, h# 31 c, h# 32 c, h# 33 c, h# 34 c, h# 35 c, h# 36 c,
  h# 37 c, h# 38 c, h# 39 c, h# 30 c, h# 2d c, h# 3d c, h# 08 c, h# 09 c,
  \ 16..31: q..p, [, ], ENTER, LCTRL, a, s
  h# 71 c, h# 77 c, h# 65 c, h# 72 c, h# 74 c, h# 79 c, h# 75 c, h# 69 c,
  h# 6f c, h# 70 c, h# 5b c, h# 5d c, h# 0d c, 0 c, h# 61 c, h# 73 c,
  \ 32..47: d..l, ;, ', `, LSHIFT, \, z..v
  h# 64 c, h# 66 c, h# 67 c, h# 68 c, h# 6a c, h# 6b c, h# 6c c, h# 3b c,
  h# 27 c, h# 60 c, 0 c, h# 5c c, h# 7a c, h# 78 c, h# 63 c, h# 76 c,
  \ 48..63: b, n, m, ,, ., /, RSHIFT, KP*, LALT, SPACE, CAPS, F1..F5
  h# 62 c, h# 6e c, h# 6d c, h# 2c c, h# 2e c, h# 2f c, 0 c, h# 2a c,
  0 c, h# 20 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,

create ev-map-shift
  \ 0..15
  0 c, h# 1b c, h# 21 c, h# 40 c, h# 23 c, h# 24 c, h# 25 c, h# 5e c,
  h# 26 c, h# 2a c, h# 28 c, h# 29 c, h# 5f c, h# 2b c, h# 08 c, h# 09 c,
  \ 16..31
  h# 51 c, h# 57 c, h# 45 c, h# 52 c, h# 54 c, h# 59 c, h# 55 c, h# 49 c,
  h# 4f c, h# 50 c, h# 7b c, h# 7d c, h# 0d c, 0 c, h# 41 c, h# 53 c,
  \ 32..47
  h# 44 c, h# 46 c, h# 47 c, h# 48 c, h# 4a c, h# 4b c, h# 4c c, h# 3a c,
  h# 22 c, h# 7e c, 0 c, h# 7c c, h# 5a c, h# 58 c, h# 43 c, h# 56 c,
  \ 48..63
  h# 42 c, h# 4e c, h# 4d c, h# 3c c, h# 3e c, h# 3f c, 0 c, h# 2a c,
  0 c, h# 20 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,

\ -------------------------------------------------------------------------
\ Device & eventq (VQ 0) state
\ -------------------------------------------------------------------------

0 value v-common-cfg
0 value v-device-cfg
0 value v-notify-base
4 value v-notify-mult
false value v-configured?
false value is-mouse?

0 value eq-num
0 value eq-desc
0 value eq-avail
0 value eq-used
0 value eq-ring-mem
0 value eq-alloc-mem
0 value eq-ring-sz
0 value eq-ring-iova
0 value eq-used-idx
0 value eq-noff
0 value eq-pool
0 value eq-pool-iova
0 value eq-posted

\ Keyboard FIFO & modifier state
kbd-fifo-sz buffer: kbd-fifo
0 value kbd-head
0 value kbd-tail
0 value kbd-shift?
0 value kbd-ctrl?
0 value kbd-caps?

\ Mouse / tablet state
0 value ms-dx
0 value ms-dy
0 value ms-btns
0 value ms-abs-x
0 value ms-abs-y
false value ms-abs-valid?
false value ms-dirty?

: vinp-read-props ( -- )
  " common-cfg" prop-addr? if to v-common-cfg then
  " device-cfg" prop-addr? if to v-device-cfg then
  " notify-base" prop-addr? if to v-notify-base then
  " notify-mult" prop-int? if to v-notify-mult then
;

: vinp-ev-bits-size ( ev-type -- size )
  v-device-cfg 0= if drop 0 exit then
  vinp-cfg-ev-bits v-device-cfg rb!
  v-device-cfg 1+ rb!
  v-device-cfg 2 + rb@
;

: vinp-detect-kind ( -- )
  false to is-mouse?
  ev-rel vinp-ev-bits-size 0> if true to is-mouse? exit then
  ev-abs vinp-ev-bits-size 0> if true to is-mouse? exit then
;

: eq-notify ( -- )
  eq-noff v-notify-mult * v-notify-base +
  0 swap le-rw!
;

: eq-post-slot ( slot -- )
  dup vinp-evt-sz * eq-pool-iova +
  over d# 16 * eq-desc + >r
  cell-split r@ buf-le-x!
  vinp-evt-sz r@ 8 + buf-le-l!
  vring-desc-f-write r@ d# 12 + buf-le-w!
  0 r> d# 14 + buf-le-w!

  eq-avail 2 + buf-le-w@
  dup eq-num mod 2* eq-avail 4 + +
  rot swap buf-le-w!
  1+ h# ffff and eq-avail 2 + buf-le-w!
;

: vinp-setup-eq ( -- ok? )
  0 v-common-cfg vpci-q-select + le-rw!
  v-common-cfg vpci-q-size + le-rw@ dup 0= if drop false exit then
  dup vinp-max-qsize > if
    drop vinp-max-qsize dup v-common-cfg vpci-q-size + le-rw!
  then
  to eq-num
  v-common-cfg vpci-q-noff + le-rw@ to eq-noff

  eq-num d# 16 * 6 + eq-num 2* +
  vring-align 1- + vring-align 1- invert and   ( uoff )
  dup 6 + eq-num 8 * + vring-align + to eq-ring-sz

  eq-ring-sz do-dma-alloc dup 0= if 2drop false exit then
  dup vring-align 1- + vring-align 1- invert and
  dup to eq-ring-mem
  eq-ring-sz vring-align - do-dma-map-in to eq-ring-iova
  to eq-alloc-mem                              ( uoff )

  eq-ring-mem to eq-desc
  eq-ring-mem eq-num d# 16 * + to eq-avail
  eq-ring-mem + to eq-used

  eq-ring-mem eq-ring-sz vring-align - 0 fill
  vring-used-f-no-notify eq-used buf-le-w!
  0 to eq-used-idx

  eq-ring-iova cell-split
  v-common-cfg vpci-q-deschi + le-rl! v-common-cfg vpci-q-desclo + le-rl!

  eq-ring-iova eq-num d# 16 * + cell-split
  v-common-cfg vpci-q-availhi + le-rl! v-common-cfg vpci-q-availlo + le-rl!

  eq-ring-iova eq-used eq-ring-mem - + cell-split
  v-common-cfg vpci-q-usedhi + le-rl! v-common-cfg vpci-q-usedlo + le-rl!

  1 v-common-cfg vpci-q-enable + le-rw!
  true
;

: vinp-configure ( -- ok? )
  v-configured? if true exit then
  vinp-read-props
  v-common-cfg 0= v-notify-base 0= or if false exit then

  0 v-common-cfg vpci-status + rb!
  vstat-ack vstat-driver or v-common-cfg vpci-status + rb!

  0 v-common-cfg vpci-dfselect + le-rl!
  0 v-common-cfg vpci-gfselect + le-rl!
  0 v-common-cfg vpci-gf + le-rl!

  1 v-common-cfg vpci-dfselect + le-rl!
  1 v-common-cfg vpci-gfselect + le-rl!
  v-common-cfg vpci-df + le-rl@ 3 and
  v-common-cfg vpci-gf + le-rl!

  vstat-ack vstat-driver or vstat-features-ok or v-common-cfg vpci-status + rb!

  vinp-setup-eq 0= if
    vstat-failed v-common-cfg vpci-status + rb!
    false exit
  then

  vinp-evt-cnt vinp-evt-sz * do-dma-alloc dup 0= if drop false exit then
  dup to eq-pool
  vinp-evt-cnt vinp-evt-sz * do-dma-map-in to eq-pool-iova

  vstat-ack vstat-driver or vstat-features-ok or vstat-driver-ok or
  v-common-cfg vpci-status + rb!

  eq-num vinp-evt-cnt min to eq-posted
  eq-posted 0 ?do i eq-post-slot loop
  eq-ring-mem eq-ring-iova eq-ring-sz vring-align - do-dma-sync
  eq-notify

  0 to kbd-head 0 to kbd-tail
  0 to kbd-shift? 0 to kbd-ctrl? 0 to kbd-caps?
  0 to ms-dx 0 to ms-dy 0 to ms-btns
  false to ms-abs-valid? false to ms-dirty?
  true to v-configured?
  true
;

\ -------------------------------------------------------------------------
\ Event Decoding (Keyboard & Mouse/Tablet)
\ -------------------------------------------------------------------------

: kbd-push ( ch -- )
  kbd-head 1+ kbd-fifo-sz 1- and
  dup kbd-tail = if 2drop exit then
  swap kbd-fifo kbd-head + c!
  to kbd-head
;

: kbd-push-csi ( ch -- )
  h# 1b kbd-push h# 5b kbd-push kbd-push
;

: handle-kbd-key ( code val -- )
  \ Track modifier keys on press (1/2) and release (0)
  over d# 42 = 2 pick d# 54 = or if    \ LSHIFT / RSHIFT
    0<> to kbd-shift? drop exit
  then
  over d# 29 = 2 pick d# 97 = or if    \ LCTRL / RCTRL
    0<> to kbd-ctrl? drop exit
  then
  over d# 58 = if                      \ CAPSLOCK
    1 = if kbd-caps? 0= to kbd-caps? then
    drop exit
  then

  \ Ignore key-up events for non-modifiers
  0= if drop exit then

  \ Special navigation & function keys (ANSI CSI sequences)
  case
    d# 103 of h# 41 kbd-push-csi exit endof  \ Up    -> ESC [ A
    d# 108 of h# 42 kbd-push-csi exit endof  \ Down  -> ESC [ B
    d# 106 of h# 43 kbd-push-csi exit endof  \ Right -> ESC [ C
    d# 105 of h# 44 kbd-push-csi exit endof  \ Left  -> ESC [ D
    d# 102 of h# 48 kbd-push-csi exit endof  \ Home  -> ESC [ H
    d# 107 of h# 46 kbd-push-csi exit endof  \ End   -> ESC [ F
    d# 111 of h# 7f kbd-push     exit endof  \ Delete
    d# 96  of h# 0d kbd-push     exit endof  \ Keypad Enter
    d# 88  of                                \ F12   -> ESC [ 2 4 ~
      h# 1b kbd-push h# 5b kbd-push h# 32 kbd-push h# 34 kbd-push h# 7e kbd-push
      exit
    endof
    dup d# 64 < if
      dup kbd-shift? if ev-map-shift else ev-map-normal then + c@
      dup 0<> if
        kbd-caps? if
          dup h# 61 h# 7a between if h# 20 - else
          dup h# 41 h# 5a between if h# 20 + then then
        then
        kbd-ctrl? if h# 1f and then
        kbd-push
      else
        drop
      then
    then
  endcase
;

: handle-mouse-evt ( type code val -- )
  rot case
    ev-rel of
      swap case
        0 of s32-extend ms-dx + to ms-dx true to ms-dirty? endof
        1 of s32-extend ms-dy + to ms-dy true to ms-dirty? endof
        swap drop
      endcase
    endof
    ev-abs of
      swap case
        0 of
          d# 5 rshift                  \ scale 0..32767 -> 0..1023
          ms-abs-valid? if dup ms-abs-x - ms-dx + to ms-dx true to ms-dirty? then
          to ms-abs-x
        endof
        1 of
          d# 5 rshift
          ms-abs-valid? if dup ms-abs-y - ms-dy + to ms-dy true to ms-dirty? then
          to ms-abs-y
          true to ms-abs-valid?
        endof
        swap drop
      endcase
    endof
    ev-key of
      swap case
        h# 110 of if ms-btns 1 or else ms-btns 1 invert and then to ms-btns true to ms-dirty? endof
        h# 111 of if ms-btns 2 or else ms-btns 2 invert and then to ms-btns true to ms-dirty? endof
        h# 112 of if ms-btns 4 or else ms-btns 4 invert and then to ms-btns true to ms-dirty? endof
        swap drop
      endcase
    endof
    2drop
  endcase
;

0 value ev-slot
0 value ev-ptr

: vinp-poll ( -- )
  v-configured? 0= if exit then
  eq-ring-mem eq-ring-iova eq-ring-sz vring-align - do-dma-sync
  begin
    eq-used 2 + buf-le-w@ eq-used-idx <>
  while
    eq-used-idx eq-num mod 8 * eq-used 4 + + buf-le-l@ to ev-slot
    eq-used-idx 1+ h# ffff and to eq-used-idx

    eq-pool ev-slot vinp-evt-sz * + to ev-ptr
    ev-ptr eq-pool-iova ev-slot vinp-evt-sz * + vinp-evt-sz do-dma-sync

    ev-ptr buf-le-w@                   ( type )
    ev-ptr 2 + buf-le-w@               ( type code )
    ev-ptr 4 + buf-le-l@               ( type code val )
    is-mouse? if
      handle-mouse-evt
    else
      rot ev-key = if handle-kbd-key else 2drop then
    then

    ev-slot eq-post-slot
  repeat
  eq-ring-mem eq-ring-iova eq-ring-sz vring-align - do-dma-sync
  eq-notify
;

\ -------------------------------------------------------------------------
\ Public IEEE 1275 Keyboard & Mouse Methods
\ -------------------------------------------------------------------------

external

: open ( -- flag )
  vinp-configure
;

: close ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
  eq-pool ?dup if
    eq-pool-iova vinp-evt-cnt vinp-evt-sz * do-dma-map-out
    eq-pool vinp-evt-cnt vinp-evt-sz * do-dma-free
    0 to eq-pool 0 to eq-pool-iova
  then
  eq-alloc-mem ?dup if
    eq-ring-mem eq-ring-iova eq-ring-sz vring-align - do-dma-map-out
    eq-ring-sz do-dma-free
    0 to eq-alloc-mem 0 to eq-ring-mem 0 to eq-ring-iova
  then
;

0 value rd-cnt

: read ( addr len -- actual )
  v-configured? 0= if 2drop -1 exit then
  vinp-poll
  0 to rd-cnt
  begin
    rd-cnt over <
    kbd-tail kbd-head <> and
  while
    kbd-fifo kbd-tail + c@
    2 pick rd-cnt + c!
    kbd-tail 1+ kbd-fifo-sz 1- and to kbd-tail
    rd-cnt 1+ to rd-cnt
  repeat
  2drop rd-cnt
;

: install-abort ( -- ) ;
: remove-abort  ( -- ) ;

\ Mouse / tablet event polling matching drivers/usbmouse.fs. 0 ms means no
\ limit.
: get-event ( ms -- dx dy buttons true | false )
  v-configured? 0= if drop false exit then
  ?dup 0= if begin vinp-poll ms-dirty? until 1 then
  get-msecs +                          ( deadline )
  begin
    vinp-poll
    ms-dirty? if
      drop
      ms-dx ms-dy ms-btns
      0 to ms-dx 0 to ms-dy false to ms-dirty?
      true exit
    then
    get-msecs over - 0>=
  until
  drop false
;

: quiesce ( -- )
  v-configured? if
    0 v-common-cfg vpci-status + rb!
    false to v-configured?
  then
;

headerless

0 value va-aph

: vinp-register-alias ( -- )
  cur-phandle ?dup 0= if exit then
  get-pkg-path-xt 0= find-dev-xt 0= or (property)-xt 0= or if drop exit then
  get-pkg-path-xt execute
  " /aliases" find-dev-xt execute 0= if 2drop exit then
  to va-aph
  is-mouse? if " mouse" else " keyboard" then
  2dup va-aph get-package-property if
    2swap encode-string 2swap va-aph (property)-xt execute
  else
    2drop 2drop 2drop
  then
;

: virtio-input-init ( -- )
  vinp-read-props
  vinp-detect-kind
  is-mouse? if
    " mouse" device-name
    " mouse" device-type
  else
    " keyboard" device-name
    " keyboard" device-type
  then
  quiesce-add-xt ?dup if
    cur-phandle ?dup if swap execute else drop then
  then
  vinp-register-alias
;

virtio-input-init

end0
