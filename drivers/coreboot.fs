\ tag: coreboot firmware features FCode driver
\
\ Unified IEEE 1275 FCode driver for /firmware/coreboot and its subnodes:
\   /firmware/coreboot/framebuffer    - linear framebuffer display console
\   /firmware/coreboot/cbmem-console  - coreboot CBMEM ring-buffer log (R/W)
\   /firmware/coreboot/timestamps     - coreboot boot timestamp table
\   /firmware/coreboot/acpi           - ACPI RSDP handoff node
\
\ Also publishes global Forth diagnostic commands `cbmem-log` and
\ `cbmem-timestamps` when the corresponding coreboot tables are present.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

0 value cb-root-ph

\ Framebuffer state
0 value cbfb-addr
0 value cbfb-phys
0 value cbfb-width
0 value cbfb-height
0 value cbfb-depth
0 value cbfb-stride
0 value cbfb-open-count

\ CBMEM console ring-buffer state
\ struct cbmem_console: +0 u32 size, +4 u32 cursor (bit 31 = overflow), +8 body[]
0 value cbmc-addr
0 value cbmc-phys
h# 0fffffff constant cbmc-cursor-mask
h# 0000 h# 8000 wljoin constant cbmc-overflow-bit

\ Timestamps table state
\ struct timestamp_table: +0 u64 base, +8 u16 max, +10 u16 mhz, +12 u32 num, +16 entries[]
0 value cbts-addr
0 value cbts-phys

\ ACPI RSDP state
0 value cbacpi-addr
0 value cbacpi-phys

headerless

: (find-xt) ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

: (set-val) ( val str len -- )
  $find if
    " (to)" (find-xt) ?dup if execute else 2drop then
  else
    2drop drop
  then
;

" setup-video" (find-xt) value setup-video-xt
" find-dev"    (find-xt) value find-dev-xt
" (property)"  (find-xt) value property-xt

: le-w@ ( addr -- u16 )
  dup c@ swap 1+ c@ bwjoin
;

: le-l@ ( addr -- u32 )
  dup le-w@ swap 2 + le-w@ wljoin
;

: le-l! ( u32 addr -- )
  >r lbsplit                           ( b0 b1 b2 b3  R: addr )
  r@ 3 + c!
  r@ 2 + c!
  r@ 1+ c!
  r> c!
;

: my-int-prop ( name len -- val true | false )
  get-my-property if false exit then
  decode-int nip nip true
;

: copy-parent-prop ( name len ph -- )
  >r 2dup r> get-package-property if
    2drop
  else
    2swap property
  then
;

\ =========================================================================
\ CBMEM console helpers (ring-buffer read, write, and dump)
\ =========================================================================

: cbmc-cap ( -- size )
  cbmc-addr ?dup 0= if 0 exit then
  le-l@
;

: cbmc-raw-cursor ( -- raw )
  cbmc-addr ?dup 0= if 0 exit then
  4 + le-l@
;

: cbmc-overflow? ( -- flag )
  cbmc-raw-cursor cbmc-overflow-bit and 0<>
;

: cbmc-pos ( -- pos )
  cbmc-raw-cursor cbmc-cursor-mask and
  cbmc-cap min
;

: cbmc-len ( -- total-bytes )
  cbmc-cap dup 0= if exit then
  cbmc-overflow? if exit then
  cbmc-pos min
;

\ Map logical offset [0..cbmc-len-1] to byte in cbmem_console.body
: cbmc-byte@ ( log-off -- c )
  cbmc-overflow? if
    cbmc-pos + cbmc-cap u/mod drop
  then
  cbmc-addr 8 + + c@
;

\ Append one byte into the CBMEM console ring buffer
0 value cbmc-wr-ovf
: cbmc-putc ( c -- )
  cbmc-addr 0= if drop exit then
  cbmc-cap dup 0= if 2drop exit then   ( c cap )
  cbmc-raw-cursor                      ( c cap raw )
  dup cbmc-overflow-bit and to cbmc-wr-ovf
  cbmc-cursor-mask and                 ( c cap pos )
  2dup <= if
    drop 0 cbmc-overflow-bit to cbmc-wr-ovf
  then
  rot over cbmc-addr 8 + + c!          ( cap pos )
  1+ 2dup <= if
    2drop 0 cbmc-overflow-bit to cbmc-wr-ovf
  else
    nip
  then
  cbmc-wr-ovf or cbmc-addr 4 + le-l!
;

: cbmc-dump ( -- )
  cbmc-addr 0= if
    ." coreboot: no CBMEM console present" cr exit
  then
  cbmc-len dup 0= if
    drop ." coreboot: CBMEM console is empty" cr exit
  then
  0 ?do
    i cbmc-byte@
    dup h# 0a = if drop cr else emit then
  loop
  cr
;

0 value cbmc-rd-cur
: cbmc-do-read ( addr len cur -- actual )
  to cbmc-rd-cur
  cbmc-len cbmc-rd-cur - min
  dup 0<= if 2drop 0 exit then
  dup >r
  0 ?do
    cbmc-rd-cur i + cbmc-byte@
    over i + c!
  loop
  drop r>
;

: cbmc-do-write ( addr len -- actual )
  dup 0<= if 2drop 0 exit then
  dup >r
  0 ?do
    dup i + c@ cbmc-putc
  loop
  drop r>
;

\ =========================================================================
\ coreboot timestamps helper
\ =========================================================================

: cbts-dump ( -- )
  cbts-addr 0= if
    ." coreboot: no timestamp table present" cr exit
  then
  base @ >r decimal
  cbts-addr d# 10 + le-w@              ( tick-mhz )
  cbts-addr d# 12 + le-l@              ( tick-mhz num )
  ." coreboot timestamps (" dup . ." entries, " over . ." MHz):" cr
  0 ?do
    cbts-addr d# 16 + i d# 12 * +      ( tick-mhz ent )
    dup le-l@                          ( tick-mhz ent id )
    ."   id=" .
    4 + le-l@                          ( tick-mhz stamp-lo )
    over ?dup if u/mod nip ."  " . ." us" else ."  ticks=" . then
    cr
  loop
  drop
  r> base !
;

\ =========================================================================
\ Framebuffer child helpers
\ =========================================================================

: cbfb-driver-install ( -- )
  cbfb-open-count 0= if
    cbfb-addr 0<> if
      cbfb-addr to frame-buffer-adr
      default-font set-font
      cbfb-width cbfb-height
      over char-width / over char-height /
      fb8-install
    then
  then
  cbfb-open-count 1+ to cbfb-open-count
;

: cbfb-driver-remove ( -- )
  cbfb-open-count 1- 0 max to cbfb-open-count
;

: cbfb-selftest ( -- fail-code )
  cbfb-addr 0= if 1 exit then
  cbfb-addr rl@ >r
  h# 12345678 cbfb-addr rl!
  cbfb-addr rl@
  r> cbfb-addr rl!
  h# 12345678 = if 0 else 2 then
;

\ =========================================================================
\ Child node builders under /firmware/coreboot
\ =========================================================================

: init-framebuffer-child ( -- )
  " fb-address" my-int-prop 0= if exit then to cbfb-addr
  " fb-width"   my-int-prop 0= if exit then to cbfb-width
  " fb-height"  my-int-prop 0= if exit then to cbfb-height
  " fb-depth"   my-int-prop 0= if exit then to cbfb-depth
  " fb-linebytes" my-int-prop 0= if
    cbfb-width cbfb-depth 7 + 8 / *
  then to cbfb-stride
  " fb-phys-address" my-int-prop if to cbfb-phys else cbfb-addr to cbfb-phys then

  cbfb-addr 0= cbfb-width 0= or cbfb-height 0= or if exit then

  " (cbfb-selftest)" ['] cbfb-selftest (is-user-word)

  new-device
    " framebuffer" device-name
    " display" device-type
    " coreboot,framebuffer" encode-string " compatible" property
    cbfb-addr   encode-int " address" property
    cbfb-phys   encode-int " phys-address" property
    cbfb-width  encode-int " width" property
    cbfb-height encode-int " height" property
    cbfb-depth  encode-int " depth" property
    cbfb-stride encode-int " linebytes" property
    " fb-red-mask-pos"    cb-root-ph copy-parent-prop
    " fb-red-mask-size"   cb-root-ph copy-parent-prop
    " fb-green-mask-pos"  cb-root-ph copy-parent-prop
    " fb-green-mask-size" cb-root-ph copy-parent-prop
    " fb-blue-mask-pos"   cb-root-ph copy-parent-prop
    " fb-blue-mask-size"  cb-root-ph copy-parent-prop

    " external" evaluate
    " : color! 2drop 2drop ;" evaluate
    " : selftest (cbfb-selftest) ;" evaluate
    " headerless" evaluate

    setup-video-xt ?dup if execute then
    cbfb-addr   " openbios-video-addr"   (set-val)
    cbfb-width  " openbios-video-width"  (set-val)
    cbfb-height " openbios-video-height" (set-val)
    cbfb-depth  " depth-bits"            (set-val)
    cbfb-stride " line-bytes"            (set-val)
    cbfb-addr   to frame-buffer-adr

    ['] cbfb-driver-install is-install
    ['] cbfb-driver-remove  is-remove
  finish-device

  \ Register /aliases/screen -> /firmware/coreboot/framebuffer
  find-dev-xt 0<> property-xt 0<> and if
    " /aliases" find-dev-xt execute if
      >r
      " /firmware/coreboot/framebuffer" encode-string
      " screen" r> property-xt execute
    then
  then
;

: init-cbmem-console-child ( -- )
  " cbmem-console" my-int-prop 0= if exit then to cbmc-addr
  cbmc-addr 0= if exit then
  " cbmem-console-phys" my-int-prop if to cbmc-phys else cbmc-addr to cbmc-phys then

  " (cbmc-len)"   ['] cbmc-len      (is-user-word)
  " (cbmc-read)"  ['] cbmc-do-read  (is-user-word)
  " (cbmc-write)" ['] cbmc-do-write (is-user-word)
  " cbmem-log"    ['] cbmc-dump     (is-user-word)

  new-device
    " cbmem-console" device-name
    " coreboot,cbmem-console" encode-string " compatible" property
    cbmc-addr encode-int " address" property
    cbmc-phys encode-int " phys-address" property

    " 0 instance value cbmc-cur" evaluate
    " external" evaluate
    " : open 0 to cbmc-cur true ;" evaluate
    " : close ;" evaluate
    " : size (cbmc-len) ;" evaluate
    " : seek 0<> if drop -1 exit then dup (cbmc-len) u> if drop -1 exit then to cbmc-cur 0 ;" evaluate
    " : read cbmc-cur (cbmc-read) dup cbmc-cur + to cbmc-cur ;" evaluate
    " : write (cbmc-write) ;" evaluate
    " : dump-log cbmem-log ;" evaluate
    " headerless" evaluate
  finish-device
;

: init-timestamps-child ( -- )
  " timestamps" my-int-prop 0= if exit then to cbts-addr
  cbts-addr 0= if exit then
  " timestamps-phys" my-int-prop if to cbts-phys else cbts-addr to cbts-phys then

  " cbmem-timestamps" ['] cbts-dump (is-user-word)

  new-device
    " timestamps" device-name
    " coreboot,timestamps" encode-string " compatible" property
    cbts-addr encode-int " address" property
    cbts-phys encode-int " phys-address" property

    " external" evaluate
    " : open true ;" evaluate
    " : close ;" evaluate
    " : dump-timestamps cbmem-timestamps ;" evaluate
    " headerless" evaluate
  finish-device
;

: init-acpi-child ( -- )
  " acpi-rsdp" my-int-prop 0= if exit then to cbacpi-addr
  cbacpi-addr 0= if exit then
  " acpi-rsdp-phys" my-int-prop if to cbacpi-phys else cbacpi-addr to cbacpi-phys then

  new-device
    " acpi" device-name
    " coreboot,acpi" encode-string " compatible" property
    cbacpi-addr encode-int " address" property
    cbacpi-phys encode-int " phys-address" property

    " external" evaluate
    " : open true ;" evaluate
    " : close ;" evaluate
    " headerless" evaluate
  finish-device
;

\ Methods on /firmware/coreboot itself
external

: open ( -- true ) true ;
: close ( -- ) ;
: dump-log ( -- ) cbmc-dump ;
: dump-timestamps ( -- ) cbts-dump ;

headerless

: coreboot-init ( -- )
  my-self if
    my-self ihandle>phandle
  else
    " active-package" (find-xt) ?dup if execute else 0 then
  then
  to cb-root-ph

  init-framebuffer-child
  init-cbmem-console-child
  init-timestamps-child
  init-acpi-child
;

coreboot-init

end0
