\ tag: coreboot firmware features FCode driver
\
\ Unified IEEE 1275 FCode driver for /firmware/coreboot and its subnodes:
\   /firmware/coreboot/framebuffer    - linear framebuffer display console
\   /firmware/coreboot/cbmem-console  - coreboot CBMEM ring-buffer log (R/W)
\   /firmware/coreboot/timestamps     - coreboot boot timestamp table
\   /firmware/coreboot/acpi           - ACPI RSDP handoff node
\
\ Also publishes global Forth diagnostic commands `cbmem-log` and
\ `cbmem-timestamps` when the corresponding coreboot tables are present,
\ and `fmap` and `cbfs`, which list the contents of the boot flash.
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
\ Flash map and CBFS, read from the memory window of the boot flash
\ =========================================================================

0 value fl-window                      \ virtual address, or 0
0 value fl-start                       \ the part of the flash that it shows
0 value fl-size
0 value fl-map                         \ address of the flash map

: be-w@ ( addr -- u16 ) dup 1+ c@ swap c@ bwjoin ;
: be-l@ ( addr -- u32 )
  dup 2+ be-w@ swap be-w@ wljoin
;

\ Address of a part of the flash, or 0 when it is not in the window
: flash>window ( offset size -- addr | 0 )
  over fl-start u< if 2drop 0 exit then
  over + fl-start - fl-size u> if drop 0 exit then
  fl-start - fl-window +
;

: init-flash-window ( -- )
  " flash-window" my-int-prop 0= if exit then to fl-window
  " flash-window-offset" my-int-prop 0= if exit then to fl-start
  " flash-window-size" my-int-prop 0= if exit then to fl-size
  " fmap-offset" my-int-prop 0= if exit then
  d# 56 flash>window ?dup if
    dup " __FMAP__" comp 0= if to fl-map else drop then
  then
;

\ Strings here end with a zero or at the end of their field
: type-field ( addr max -- )
  bounds ?do
    i c@ dup if emit else drop leave then
  loop
;

: .hex8 ( u -- ) base @ >r hex 8 u.r r> base ! ;

: fmap-area ( index -- addr ) d# 42 * d# 56 + fl-map + ;
: #fmap-areas ( -- n ) fl-map d# 54 + le-w@ ;

: fmap-dump ( -- )
  fl-map 0= if ." coreboot: no flash map" cr exit then
  ."   offset     size  name" cr
  #fmap-areas 0 ?do
    i fmap-area
    dup le-l@ .hex8 space
    dup 4 + le-l@ .hex8 2 spaces
    8 + d# 32 type-field cr
  loop
;

: .cbfs-type ( type -- )
  case
    h# 01 of " bootblock" endof
    h# 02 of " cbfs header" endof
    h# 10 of " legacy stage" endof
    h# 11 of " stage" endof
    h# 20 of " payload" endof
    h# 21 of " fit payload" endof
    h# 30 of " option rom" endof
    h# 40 of " bootsplash" endof
    h# 50 of " raw" endof
    h# 53 of " microcode" endof
    h# 60 of " fsp" endof
    h# 61 of " mrc" endof
    h# 70 of " struct" endof
    h# aa of " cmos default" endof
    h# ab of " spd" endof
    h# ac of " mrc cache" endof
    h# 1aa of " cmos layout" endof
    " unknown" rot
  endcase
  type
;

\ Size after decompression, from the attributes of a file
: cbfs-unpacked ( file -- size true | false )
  dup d# 16 + le-l@ 0= if drop false exit then
  dup d# 20 + be-l@ over + swap        ( end file )
  dup d# 16 + be-l@ +                  ( end attribute )
  begin 2dup 8 + u> while
    dup be-l@ h# 42435a4c = if         \ "BCZL": compression
      dup 8 + be-l@ if d# 12 + be-l@ nip true else 2drop false then
      exit
    then
    dup 4 + be-l@ dup 8 < if 3drop false exit then
    +
  repeat
  2drop false
;

0 value fs-start
0 value fs-end

: .cbfs-file ( file -- )
  dup d# 12 + le-l@ dup 0= swap h# ffff dup wljoin = or if drop exit then
  dup fs-start - .hex8 space
  dup 8 + be-l@ .hex8 space
  dup cbfs-unpacked if .hex8 else 8 spaces then 2 spaces
  dup d# 24 + over d# 16 + be-l@ ?dup if else over d# 20 + be-l@ then
  d# 24 - 0 max d# 128 min type-field
  ."  (" d# 12 + be-l@ .cbfs-type ." )" cr
;

: cbfs-area? ( area -- flag )
  dup le-l@ swap 4 + le-l@ tuck flash>window ( size start )
  dup 0= if nip exit then
  dup " LARCHIVE" comp if 2drop false exit then
  dup to fs-start + to fs-end true
;

\ Call a word for each file: ( file -- )
: cbfs-files ( xt -- )
  fs-start
  begin dup d# 24 + fs-end u<= while   ( xt file )
    dup " LARCHIVE" comp 0= if
      2dup swap execute
      dup d# 20 + be-l@ over 8 + be-l@ +
      \ A wrong length must not send us backwards or out of the window
      dup 0= over fs-end fs-start - u> or if 3drop exit then
      + d# 63 + d# 63 invert and
    else
      d# 64 +
    then
  repeat
  2drop
;

: cbfs-list ( area -- )
  dup cbfs-area? 0= if drop exit then
  ." CBFS in " 8 + d# 32 type-field cr
  ."   offset     size unpacked  name" cr
  ['] .cbfs-file cbfs-files
;

0 value find-name
0 value find-len
0 value found-file
0 value found-end

: match-file ( file -- )
  dup d# 24 + find-name find-len comp if drop exit then
  dup d# 24 + find-len + c@ if drop exit then
  to found-file fs-end to found-end
;

\ Where a file is in the window. Its data is as stored, not unpacked.
: cbfs-find ( name len -- addr size true | false )
  to find-len to find-name 0 to found-file
  fl-map 0= if false exit then
  #fmap-areas 0 ?do
    i fmap-area cbfs-area? if ['] match-file cbfs-files then
  loop
  found-file dup 0= if exit then
  dup d# 20 + be-l@ over + swap 8 + be-l@
  2dup + found-end u> if 2drop false else true then
;

: cbfs-dump ( -- )
  fl-map 0= if ." coreboot: no flash map" cr exit then
  #fmap-areas 0 ?do i fmap-area cbfs-list loop
;

\ =========================================================================
\ Vital product data of Chromebooks: names and values, in two areas
\ =========================================================================

h# 600 constant vpd-offset             \ where the list starts in its area

0 value vpd-ptr
0 value vpd-end
0 value vpd-xt
0 value key-adr
0 value key-len

: find-area ( name len -- area true | false )
  fl-map 0= if 2drop false exit then
  #fmap-areas 0 ?do                    ( name len )
    2dup i fmap-area 8 + swap comp 0= if
      dup i fmap-area 8 + + c@ 0= if
        2drop i fmap-area true unloop exit
      then
    then
  loop
  2drop false
;

\ Lengths have 7 bits in each byte, and bit 7 when there are more. An area
\ has less than 16 MB, so what is longer than 4 bytes is wrong.
: vpd-length ( -- n true | false )
  0 4 0 do                             ( n )
    vpd-ptr vpd-end u>= if drop false unloop exit then
    7 lshift vpd-ptr c@ h# 7f and or
    vpd-ptr c@ vpd-ptr 1+ to vpd-ptr   ( n byte )
    h# 80 and 0= if true unloop exit then
  loop
  drop false
;

: vpd-string ( -- addr len true | false )
  vpd-length 0= if false exit then     ( len )
  dup vpd-end vpd-ptr - u> if drop false exit then
  vpd-ptr swap                         ( addr len )
  2dup + to vpd-ptr true
;

\ Call a word for each entry: ( value len -- ), with the name in key-adr
: vpd-entries ( area xt -- )
  to vpd-xt
  dup le-l@ swap 4 + le-l@ tuck flash>window  ( size addr )
  dup 0= if 2drop exit then
  swap 2dup + to vpd-end drop vpd-offset + to vpd-ptr
  begin
    vpd-ptr vpd-end u< if vpd-ptr c@ else 0 then
    dup 1 = over h# fe = or
  while                                ( type )
    vpd-ptr 1+ to vpd-ptr
    vpd-string 0= if drop exit then to key-len to key-adr
    vpd-string 0= if drop exit then    ( type value len )
    rot 1 = if vpd-xt execute else 2drop then
  repeat
  drop
;

: in-key? ( str len -- flag )
  key-len over - 1+ 0 max 0 ?do
    2dup key-adr i + swap comp 0= if 2drop true unloop exit then
  loop
  2drop false
;

\ The secret of the machine and its registration codes are nobody's business
: secret? ( -- flag )
  " secret" in-key? if true exit then
  " bind_attribute" in-key?
;

: text? ( addr len -- flag )
  bounds ?do
    i c@ h# 20 h# 7e between 0= if false unloop exit then
  loop
  true
;

: .vpd-entry ( value len -- )
  2 spaces key-adr key-len 2dup text? if type else 2drop ." ?" then ."  = "
  secret? if
    ." (hidden, " base @ >r decimal (.) type r> base ! ."  bytes)" drop cr
    exit
  then
  2dup text? if
    type
  else
    base @ >r hex bounds ?do i c@ 0 <# # # #> type loop r> base !
  then
  cr
;

: .vpd-area ( name len -- )
  2dup find-area if                    ( name len area )
    -rot type ." :" cr
    ['] .vpd-entry vpd-entries
  else
    2drop
  then
;

: vpd-dump ( -- )
  " RO_VPD" find-area dup if nip then
  " RW_VPD" find-area dup if nip then
  or 0= if ." This machine has no VPD" cr exit then
  " RO_VPD" .vpd-area " RW_VPD" .vpd-area
;

0 value vpd-value
0 value vpd-len

: vpd-match ( value len -- )
  vpd-value 0= key-len find-len = and if
    key-adr find-name find-len comp 0=
  else
    false
  then if
    to vpd-len to vpd-value
  else
    2drop
  then
;

: vpd-find ( name len -- value len true | false )
  to find-len to find-name 0 to vpd-value
  " RO_VPD" find-area if ['] vpd-match vpd-entries then
  vpd-value dup if vpd-len true then
;

\ This is the number on the case. Take it if the tables have another one.
: init-vpd ( -- )
  " serial_number" vpd-find 0= if exit then
  find-dev-xt 0= property-xt 0= or if 2drop exit then
  encode-string                        ( prop len )
  " /" find-dev-xt execute 0= if 2drop exit then
  >r " serial-number" r> property-xt execute
;

\ =========================================================================
\ Framebuffer child helpers
\ =========================================================================

: cbfb-set-mode ( -- )
  cbfb-addr   " openbios-video-addr"   (set-val)
  cbfb-width  " openbios-video-width"  (set-val)
  cbfb-height " openbios-video-height" (set-val)
  cbfb-depth  " depth-bits"            (set-val)
  cbfb-stride " line-bytes"            (set-val)
  cbfb-addr   to frame-buffer-adr
;

: cbfb-driver-install ( -- )
  cbfb-open-count 0= if
    cbfb-addr 0<> if
      cbfb-set-mode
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
    cbfb-set-mode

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

\ The files in the ROM as a device, with the alias "rom". Some names have a
\ slash in them, which would end the arguments of a device in a path, so \
\ can be written for it.
d# 128 constant /rom-name
/rom-name buffer: rom-name

: rom-open ( str len -- addr size true | false )
  begin dup while
    over c@ dup [char] , = swap [char] \ = or
  while 1- swap 1+ swap repeat then
  dup 0= if true exit then             \ only for dir
  /rom-name min tuck rom-name swap move
  rom-name over bounds ?do i c@ [char] \ = if [char] / i c! then loop
  rom-name swap cbfs-find
;

: init-rom-child ( -- )
  fl-map 0= if exit then
  " (rom-open)" ['] rom-open (is-user-word)
  new-device
    " rom" device-name
    " coreboot,cbfs" encode-string " compatible" property

    " 0 instance value rom-adr 0 instance value rom-size" evaluate
    " 0 instance value rom-pos" evaluate
    " external" evaluate
    " : open my-args (rom-open) dup if -rot to rom-size to rom-adr then ;"
    evaluate
    " : close ;" evaluate
    " : size rom-size 0 ;" evaluate
    " : seek 0<> over rom-size u> or if drop -1 else to rom-pos 0 then ;"
    evaluate
    " : read rom-size rom-pos - min rom-adr rom-pos + -rot dup rom-pos + to rom-pos dup >r move r> ;"
    evaluate
    " : load rom-adr swap rom-size move rom-size ;" evaluate
    " : dir 2drop cbfs ;" evaluate
    " headerless" evaluate

    " /aliases" " find-dev" (find-xt) ?dup if execute else 2drop false then if
      " active-package" (find-xt) execute " get-package-path" (find-xt) execute
      encode-string rot " rom" rot " (property)" (find-xt) execute
    then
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

  init-flash-window
  " fmap" ['] fmap-dump (is-user-word)
  " cbfs" ['] cbfs-dump (is-user-word)
  " cbfs-file" ['] cbfs-find (is-user-word)
  " vpd" ['] vpd-dump (is-user-word)
  " vpd-find" ['] vpd-find (is-user-word)
  init-vpd
  init-framebuffer-child
  init-cbmem-console-child
  init-timestamps-child
  init-acpi-child
  init-rom-child
;

coreboot-init

end0
