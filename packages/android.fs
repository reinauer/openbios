\ tag: Android boot images
\
\ Starts Android from the partitions boot, init_boot and vendor_boot of a disk
\ with a GPT, for images with header version 3 or 4. The kernel is a UEFI
\ program. It gets its command line and its RAM disk through UEFI, so this is
\ the same for all architectures.
\
\ Written from the documentation of Android: boot image header, vendor boot
\ partitions, bootconfig, bootloader message and Android Verified Boot.
\
\ The configuration variable android-key locks the boot loader: it has the
\ SHA-256 digest of the public key that must have signed the vbmeta partition,
\ as hexadecimal digits. Then all boot images have to be as they were signed,
\ and Android learns that the boot loader is locked, with a key that the user
\ has chosen (verified boot state "yellow"). To find out the digest, set the
\ variable to anything else: the message has it.
\
\ Without a key nothing is verified, and Android learns that the boot loader is
\ unlocked ("orange"). There is no protection against old images that were
\ signed with the same key: that needs a place to keep the rollback index.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headers

" android" device-name

headerless

: find-xt ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" open-dev"            find-xt value open-dev-xt
" close-dev"           find-xt value close-dev-xt
" parse"               find-xt value parse-xt
" load-base"           find-xt value load-base-xt
" !load-size"          find-xt value set-size-xt
" (property)"          find-xt value property-xt
" go"                  find-xt value go-xt

\ These come from C code that starts after the packages
0 value init-program-xt
0 value initrd-xt
0 value dtb-xt
0 value sha256-xt
0 value rsa-xt

: find-efi ( -- ok? )
  " (efi-init-program)" find-xt to init-program-xt
  " (efi-initrd)" find-xt to initrd-xt
  " (efi-dtb)" find-xt to dtb-xt
  " (rsa-verify)" find-xt to rsa-xt
  " (sha256)" find-xt dup to sha256-xt
  0<> initrd-xt 0<> and dtb-xt 0<> and init-program-xt 0<> and
;

d# 4096 constant /page                 \ of a boot image
h# 4000 constant /cmdline
h# 40000 constant /vbmeta

\ ---------------------------------------------------------------------------
\ Bytes and strings
\ ---------------------------------------------------------------------------

\ Not every tokenizer and system has this one
: /string ( str len n -- str' len' ) tuck - -rot + swap ;

: le-w@ ( addr -- u16 ) dup c@ swap 1+ c@ bwjoin ;
: le-l@ ( addr -- u32 ) dup le-w@ swap 2 + le-w@ wljoin ;
: le-x@ ( addr -- u ) dup le-l@ swap 4 + le-l@ d# 32 lshift or ;
: be-w@ ( addr -- u16 ) dup 1+ c@ swap c@ bwjoin ;
: be-l@ ( addr -- u32 ) dup 2 + be-w@ swap be-w@ wljoin ;
: be-x@ ( addr -- u ) dup 4 + be-l@ swap be-l@ d# 32 lshift or ;

: le-l! ( u32 addr -- )
  4 0 do 2dup i + swap i 3 lshift rshift h# ff and swap c! loop 2drop
;

: $= ( a1 l1 a2 l2 -- same? )
  rot over <> if 3drop false exit then
  comp 0=
;

: begins? ( str len prefix plen -- flag )
  2 pick over < if 2drop 2drop false exit then
  rot drop tuck $=
;

\ The length of a string that ends with a zero, or fills its field
: field$ ( addr max -- addr len )
  over + over                          ( addr end p )
  begin 2dup > if dup c@ 0<> else false then while 1+ repeat
  nip over -
;

: round-up ( n unit -- n' ) 1- tuck + swap invert and ;

\ Say what is wrong, and give up
: refuse ( str len -- ) ." Android: " type cr -1 throw ;

\ ---------------------------------------------------------------------------
\ The disk and its partitions
\ ---------------------------------------------------------------------------

0 value disk-str   0 value disk-len
0 value table      0 value /table   0 value #entries   0 value /entry
0 value /sector
0 value part-ih
0 value part-entry                     \ of the partition that is open
\ An image that was verified is in memory, and is not read again
0 value image      0 value /image

d# 256 buffer: path-buf
d# 72 buffer: name-buf
d# 512 buffer: sector-buf

: open-disk ( args alen -- ih | 0 )
  disk-str path-buf disk-len move
  h# 3a path-buf disk-len + c!
  tuck path-buf disk-len + 1+ swap move
  path-buf swap disk-len + 1+ open-dev-xt execute
;

: close-part ( -- )
  0 to image
  part-ih ?dup if close-dev-xt execute 0 to part-ih then
;

: read-at ( buf len pos -- ok? )
  image if
    2dup + /image u> over /image u> or if 3drop false exit then
    image + -rot move true exit
  then
  0 " seek" part-ih $call-method 0< if 2drop false exit then
  tuck " read" part-ih $call-method =
;

: must-read ( buf len pos -- )
  read-at 0= if " Cannot read the disk" refuse then
;

: find-table ( -- ok? )
  false
  2 0 do
    dup 0= if
      i if d# 4096 else d# 512 then to /sector
      sector-buf d# 512 /sector read-at if
        sector-buf 8 " EFI PART" $= if drop true then
      then
    then
  loop
;

: free-table ( -- )
  table ?dup if /table free-mem 0 to table then
;

: read-table ( -- )
  free-table
  " 0" open-disk ?dup 0= if " Cannot open the disk" refuse then to part-ih
  find-table 0= if " There is no GPT on the disk" refuse then
  sector-buf h# 50 + le-l@ d# 1024 min to #entries
  sector-buf h# 54 + le-l@ d# 128 max d# 4096 min to /entry
  #entries /entry * to /table
  /table alloc-mem to table
  table /table sector-buf h# 48 + le-x@ /sector * must-read
  close-part
;

: name-is? ( name nlen entry -- flag )
  over d# 36 > if 3drop false exit then
  h# 38 +                              ( name nlen utf16 )
  over d# 36 < if 2dup swap 2* + le-w@ if 3drop false exit then then
  true swap rot 0 ?do                  ( name flag utf16 )
    dup i 2* + le-w@ 3 pick i + c@ <> if nip false swap then
  loop
  drop nip
;

: part-number ( name len -- n | 0 )
  #entries 0 ?do
    2dup table i /entry * + name-is? if
      2drop i 1+ unloop exit
    then
  loop
  2drop 0
;

: (.d) ( u -- str len ) base @ >r d# 10 base ! (u.) r> base ! ;

: open-part ( name len -- ok? )
  close-part
  part-number ?dup 0= if false exit then
  dup 1- /entry * table + to part-entry
  (.d) open-disk dup to part-ih 0<>
;

: /part ( -- bytes )
  part-entry h# 28 + le-x@ part-entry h# 20 + le-x@ - 1+ /sector *
;

\ ---------------------------------------------------------------------------
\ Which system, and what for: the partition misc
\ ---------------------------------------------------------------------------

h# 800 constant slots-pos              \ struct bootloader_control
d# 32 constant /slots

/slots buffer: slots
d# 32 buffer: command

0 value slot                           \ 0 for a, 1 for b
false value recovery?

: slot$ ( name len -- name_a len' )
  tuck name-buf swap move
  dup name-buf + h# 5f over c! 1+ h# 61 slot + swap c!
  name-buf swap 2 +
;

\ With a locked boot loader, these have to be verified first
false value locked?
false value verified?
3 constant #images
#images /n* buffer: image-addrs
#images /n* buffer: image-sizes

: image-name ( i -- str len )
  case
    0 of " boot" endof
    1 of " init_boot" endof
    2 of " vendor_boot" endof
    >r " " r>
  endcase
;

: image# ( name len -- i | -1 )
  #images 0 do
    2dup i image-name $= if 2drop i unloop exit then
  loop
  2drop -1
;

: use-image ( i -- )
  /n* dup image-addrs + @ dup 0= if
    " A boot partition is not on the signed list" refuse
  then
  to image image-sizes + @ to /image
;

: open-slot ( name len -- ok? )
  2dup slot$ open-part 0= if 2drop false exit then
  verified? if image# dup 0< if drop else use-image then else 2drop then
  true
;

h# ffff h# ffff wljoin constant u32-mask
h# 8320 h# edb8 wljoin constant crc32-poly

: crc32 ( addr len -- crc )
  u32-mask -rot bounds ?do
    i c@ xor
    8 0 do dup 1 and if 1 rshift crc32-poly xor else 1 rshift then loop
  loop
  u32-mask xor
;

: slots-valid? ( -- flag )
  slots 4 + 4 " BCAB" $= 0= if false exit then
  slots d# 28 crc32 slots d# 28 + le-l@ =
;

: slot-info ( n -- addr ) 2* slots + d# 12 + ;
: slot-priority ( n -- u ) slot-info c@ h# f and ;
: slot-tries ( n -- u ) slot-info c@ 4 rshift 7 and ;
: slot-good? ( n -- flag ) slot-info c@ h# 80 and 0<> ;

: slot-usable? ( n -- flag )
  dup slot-priority 0= if drop false exit then
  dup slot-info 1+ c@ 1 and if drop false exit then
  dup slot-good? swap slot-tries 0<> or
;

: write-at ( buf len pos -- )
  0 " seek" part-ih $call-method 0< if
    2drop true
  else
    tuck " write" part-ih $call-method <>
  then
  if ." Android: cannot write to misc" cr then
;

\ A new system has a few tries to say that it works. After that, the other one
\ is used again.
: use-try ( -- )
  slot slot-good? if exit then
  slot slot-info dup c@ h# 10 - swap c!
  slots d# 28 crc32 slots d# 28 + le-l!
  slots /slots slots-pos write-at
;

: choose-slot ( -- )
  slots /slots slots-pos must-read
  slots-valid? 0= if exit then
  -1
  slots 9 + c@ 7 and 2 min 0 ?do
    i slot-usable? if
      dup 0< if
        drop i
      else
        dup slot-priority i slot-priority < if drop i then
      then
    then
  loop
  dup 0< if drop " No system can be started, all tries are used up" refuse then
  to slot
  use-try
;

: read-misc ( -- )
  0 to slot  false to recovery?
  " misc" open-part 0= if exit then
  command d# 32 0 must-read
  command d# 32 field$ " bootonce-bootloader" begins? if
    command d# 32 0 fill
    command d# 32 0 write-at
    " restarted for the boot loader" refuse
  then
  command d# 32 field$ 2dup " boot-recovery" begins? >r
  " boot-fastboot" begins? r> or to recovery?
  choose-slot
;

\ ---------------------------------------------------------------------------
\ Command line and boot configuration
\ ---------------------------------------------------------------------------

0 value cmdline     0 value cmdline-len
0 value kernel      0 value /kernel
0 value initrd      0 value initrd-end
false value bootconfig?
0 value config                         \ start of the boot configuration

: cmd+ ( str len -- )
  dup cmdline-len + /cmdline >= if " The command line is too long" refuse then
  tuck cmdline cmdline-len + swap move
  cmdline-len + to cmdline-len
;

: cmd-word+ ( str len -- )
  dup 0= if 2drop exit then
  cmdline-len if "  " cmd+ then cmd+
;

: has-word? ( word wlen -- flag )
  cmdline cmdline-len
  begin dup while                      ( word wlen str len )
    bl left-parse-string               ( word wlen rest rlen str len )
    5 pick 5 pick $= if 2drop 2drop true exit then
  repeat
  2drop 2drop false
;

: ramdisk+ ( str len -- )
  tuck initrd-end swap move initrd-end + to initrd-end
;

\ Before Android 12 all of this was in the command line
: param ( value vlen key klen -- )
  bootconfig? if
    ramdisk+ " =""" ramdisk+ ramdisk+ " """(0a)" ramdisk+
  else
    cmd-word+ " =" cmd+ cmd+
  then
;

: finish-config ( -- )
  bootconfig? 0= if exit then
  initrd-end config - >r
  0 initrd-end config ?do i c@ + loop
  r> initrd-end le-l!
  initrd-end 4 + le-l!
  initrd-end 8 + to initrd-end
  " #BOOTCONFIG"(0a)" ramdisk+
;

0 value header                         \ of the image that is being read

\ ---------------------------------------------------------------------------
\ Verified boot
\ ---------------------------------------------------------------------------

0 value vbmeta      0 value vbmeta-len
0 value vbmeta-flags
d# 32 buffer: digest
d# 64 buffer: digest-hex

: hex-digit ( n -- c ) dup d# 9 > if h# 57 else h# 30 then + ;

: digest$ ( -- str len )
  d# 32 0 do
    digest i + c@ dup 4 rshift hex-digit digest-hex i 2* + c!
    h# f and hex-digit digest-hex i 2* + 1+ c!
  loop
  digest-hex d# 64
;

\ The structure has a header, the signature, and then what is signed as well
: auth-size ( hdr -- len ) d# 12 + be-x@ ;
: aux-size ( hdr -- len ) d# 20 + be-x@ ;
: aux ( hdr -- addr ) dup auth-size + d# 256 + ;
: vbmeta-size ( hdr -- len ) dup auth-size swap aux-size + d# 256 + ;

\ A field has offset and length of a part. Is that inside of a block?
: inside? ( field size -- flag )
  over be-x@ over u> if 2drop false exit then
  over be-x@ -                         ( field left )
  swap 8 + be-x@ u< 0=
;

: sane? ( hdr -- flag )
  dup d# 64 + over aux-size inside?    \ the key
  over d# 48 + 2 pick auth-size inside? and \ the signature
  swap dup d# 96 + swap aux-size inside? and \ the descriptors
;

\ Read the structure at pos of the partition that is open
: read-vbmeta ( pos -- hdr | 0 )
  header d# 256 2 pick read-at 0= if drop 0 exit then
  header 4 " AVB0" $= 0= if drop 0 exit then
  header auth-size /vbmeta u> header aux-size /vbmeta u> or if drop 0 exit then
  header sane? 0= if drop 0 exit then
  header vbmeta-size                   ( pos len )
  dup vbmeta-len + /vbmeta u> if 2drop 0 exit then
  vbmeta vbmeta-len + swap rot         ( hdr len pos )
  2 pick 2 pick rot read-at 0= if 2drop 0 exit then
  over header d# 256 tuck $= 0= if 2drop 0 exit then
  vbmeta-len + to vbmeta-len
;

\ Other partitions have theirs at a place that is in their last 64 bytes
: footer-pos ( -- pos true | false )
  header d# 64 /part d# 64 - read-at 0= if false exit then
  header 4 " AVBf" $= 0= if false exit then
  header d# 20 + be-x@ true
;

: key$ ( hdr -- addr len )
  dup aux over d# 64 + be-x@ + swap d# 72 + be-x@
;

: signature$ ( hdr -- addr len )
  dup d# 256 + over d# 48 + be-x@ + swap d# 56 + be-x@
;

0 value /signature
false value sha512?

: algorithm ( hdr -- ok? )
  d# 28 + be-l@ dup 1 < over 6 > or if drop false exit then
  1- 3 /mod 0<> to sha512?
  d# 256 swap lshift to /signature
  true
;

: signed? ( hdr buf len -- flag )
  2 pick algorithm 0= if 3drop false exit then
  2 pick signature$ /signature <> if 2drop 2drop false exit then
  3 pick key$ /signature 2* 8 + <> if 3drop 2drop false exit then
  dup be-l@ /signature 8 * <> if 3drop 2drop false exit then
  8 + /signature sha512? rsa-xt execute nip
;

\ Header and signed block have to be in one piece for that
: must-be-signed ( hdr -- )
  dup aux-size d# 256 + dup alloc-mem  ( hdr len buf )
  2 pick over d# 256 move
  2 pick aux over d# 256 + 3 pick d# 256 - move
  rot over 3 pick signed?              ( len buf flag )
  -rot swap free-mem
  0= if " The signature is wrong" refuse then
;

: find-key ( -- str len )
  " android-key" find-xt dup if execute else 0 then
;

: check-key ( hdr -- )
  key$ digest sha256-xt execute
  digest$ find-key $= if exit then
  ." Android: android-key is not the digest of this key:" cr
  digest$ type cr
  " Signed with another key" refuse
;

\ The images are behind the place for the kernel and the RAM disk, which are
\ made from parts of them
0 value image-end

: first-image ( -- addr )
  kernel h# 100000 +
  #images 0 do
    i image-name slot$ open-part if /part + then
  loop
  /page round-up
;

0 value desc

: desc-l@ ( offset -- u ) desc + be-l@ ;

\ The digest is of the salt and the image, so have them behind each other
: load-image ( desc i -- )
  swap to desc
  desc d# 24 + d# 32 field$ " sha256" $= d# 64 desc-l@ d# 32 = and 0= if
    " Only SHA-256 digests are supported" refuse
  then
  desc d# 132 + d# 56 desc-l@ + d# 60 desc-l@  ( i salt slen )
  2dup image-end swap move
  desc d# 16 + be-x@                   ( i salt slen size )
  dup /part u> if " A signed image is too large" refuse then
  2dup swap image-end + swap 0 must-read
  image-end 2 pick 2 pick + digest sha256-xt execute
  2 pick 2 pick + d# 32 digest d# 32 $= 0= if
    ." Android: " 3 pick image-name type
    ."  is not what was signed" cr -1 throw
  then
  rot drop swap image-end +            ( i size addr )
  dup 3 pick /n* image-addrs + !
  over 3 pick /n* image-sizes + !
  + /page round-up to image-end drop
;

\ A partition with a list of its own can only have itself on it
: check-hash ( desc owner olen -- )
  2 pick d# 132 + 3 pick d# 56 + be-l@ ( desc owner olen name len )
  2dup image# dup 0< if drop 2drop 2drop drop exit then
  >r
  2 pick if
    2over 2over $= 0= if " An image is on the wrong list" refuse then
  then
  2swap 2drop
  open-slot 0= if " A signed partition is missing" refuse then
  r> load-image
;

\ The key for the other partition is in the descriptor
: check-chained ( desc hdr -- )
  tuck key$                            ( hdr desc key klen )
  2 pick d# 92 + 3 pick d# 20 + be-l@ + 3 pick d# 24 + be-l@
  $= 0= if " A partition is signed with another key" refuse then
  drop must-be-signed
;

: chain-name ( desc -- name len ) dup d# 92 + swap d# 20 + be-l@ ;

: chained-list ( desc -- hdr | 0 )
  dup chain-name 2 pick d# 28 + be-l@
  1 and if open-part else open-slot then
  if footer-pos 0= if 0 then read-vbmeta else 0 then
  locked? 0= if nip exit then
  dup 0= if " A signature is missing" refuse then
  tuck check-chained
;

: descriptors ( hdr -- end start )
  dup aux over d# 96 + be-x@ + swap d# 104 + be-x@ bounds
;

: walk-list ( owner olen end desc -- )
  begin 2dup d# 16 + u> while
    dup 8 + be-x@ 2 pick 2 pick - d# 16 - u> if
      " A signed list is damaged" refuse
    then
    dup be-x@ 2 = locked? and if dup 4 pick 4 pick check-hash then
    dup be-x@ 4 = 3 pick 0= and if
      dup chained-list ?dup if over chain-name rot descriptors recurse then
    then
    dup 8 + be-x@ + d# 16 +
  repeat
  2drop 2drop
;

\ Read all of the lists, and all that they are for
: read-lists ( -- )
  0 to vbmeta-len  0 to vbmeta-flags  false to verified?
  image-addrs #images /n* 0 fill
  find-key nip 0<> to locked?
  " vbmeta" open-slot if 0 read-vbmeta else 0 then
  ?dup 0= if
    locked? if " There is no signature" refuse then exit
  then
  dup d# 120 + be-l@ to vbmeta-flags
  locked? if
    rsa-xt 0= if " Cannot verify signatures" refuse then
    dup check-key dup must-be-signed
    vbmeta-flags 3 and if " Verification is turned off in the image" refuse then
    first-image to image-end
  then
  0 0 rot descriptors walk-list
  locked? if
    ." Verified, the key is " find-key drop 8 type cr
    true to verified?
  then
;

: vbmeta-params ( -- )
  locked? if " yellow" else " orange" then
  " androidboot.verifiedbootstate" param
  locked? if " locked" else " unlocked" then
  " androidboot.vbmeta.device_state" param
  vbmeta-len 0= if exit then
  vbmeta-flags 3 and if
    " disabled"
  else
    " enforcing"
  then " androidboot.veritymode" param
  vbmeta-flags 2 and if exit then
  vbmeta vbmeta-len digest sha256-xt execute
  vbmeta-len (.d) " androidboot.vbmeta.size" param
  " sha256" " androidboot.vbmeta.hash_alg" param
  digest$ " androidboot.vbmeta.digest" param
;

\ ---------------------------------------------------------------------------
\ The images
\ ---------------------------------------------------------------------------

0 value vendor-version

: ramdisk-at ( len pos -- )
  over 0= if 2drop exit then
  initrd-end 2 pick rot must-read
  initrd-end + to initrd-end
;

: check-boot ( name len -- )
  2dup open-slot 0= if
    ." Android: there is no partition " slot$ type cr -1 throw
  then
  2drop
  header /page 0 must-read
  header 8 " ANDROID!" $= 0= if " This is not a boot image" refuse then
  header d# 40 + le-l@ dup 3 < swap 4 > or if
    " Only boot images of version 3 and 4 are supported" refuse
  then
;

: read-kernel ( -- )
  " boot" check-boot
  header 8 + le-l@ to /kernel
  kernel /kernel /page must-read
  kernel le-w@ h# 5a4d <> if
    " The kernel is compressed, or no UEFI program" refuse
  then
  kernel /kernel + /page round-up dup to initrd to initrd-end
;

: vendor-page ( -- u ) header d# 12 + le-l@ ;
: vendor-size ( -- u ) header d# 24 + le-l@ ;
: vendor-start ( -- pos ) header d# 2096 + le-l@ vendor-page round-up ;

: vendor-table ( -- pos )
  vendor-start vendor-size vendor-page round-up +
  header d# 2100 + le-l@ vendor-page round-up +
;

\ The parts for the recovery system are only needed there
: vendor-parts ( -- )
  header d# 2120 + le-l@ dup alloc-mem ( size buf )
  header d# 2116 + le-l@ 0 ?do
    2dup swap dup i * vendor-table + must-read
    dup 8 + le-l@ 2 = recovery? 0= and 0= if
      dup le-l@ over 4 + le-l@ vendor-start + ramdisk-at
    then
  loop
  swap free-mem
;

: read-vendor ( -- )
  " vendor_boot" open-slot 0= if " There is no partition vendor_boot" refuse then
  header /page 0 must-read
  header 8 " VNDRBOOT" $= 0= if " This is not a vendor boot image" refuse then
  header 8 + le-l@ to vendor-version
  vendor-version dup 3 < swap 4 > or if
    " Only vendor boot images of version 3 and 4 are supported" refuse
  then
  header d# 28 + d# 2048 field$ cmd-word+
  vendor-version 4 = if vendor-parts else vendor-size vendor-start ramdisk-at then
;

\ The generic RAM disk has to be the last one
: read-generic ( -- )
  " init_boot" slot$ part-number if " init_boot" else " boot" then check-boot
  header d# 12 + le-l@
  header 8 + le-l@ /page round-up /page + ramdisk-at
  " boot" check-boot
  header d# 44 + d# 1536 field$ cmd-word+
;

: start-config ( -- )
  vendor-version 4 = if " bootconfig" has-word? else false then to bootconfig?
  bootconfig? 0= if exit then
  initrd-end to config
  " vendor_boot" open-slot drop
  header /page 0 must-read
  header d# 2124 + le-l@
  vendor-table header d# 2112 + le-l@ vendor-page round-up +
  ramdisk-at
  initrd-end config > if
    initrd-end 1- c@ h# 0a <> if " "(0a)" ramdisk+ then
  then
;

\ ---------------------------------------------------------------------------

d# 36 buffer: uuid-buf
0 value uuid-pos

: uuid-byte ( b -- )
  uuid-pos dup d# 8 = over d# 13 = or over d# 18 = or swap d# 23 = or if
    h# 2d uuid-buf uuid-pos + c! uuid-pos 1+ to uuid-pos
  then
  dup 4 rshift hex-digit uuid-buf uuid-pos + c!
  h# f and hex-digit uuid-buf uuid-pos + 1+ c!
  uuid-pos 2 + to uuid-pos
;

create uuid-order 3 c, 2 c, 1 c, 0 c, 5 c, 4 c, 7 c, 6 c,
  8 c, 9 c, d# 10 c, d# 11 c, d# 12 c, d# 13 c, d# 14 c, d# 15 c,

: uuid$ ( guid -- str len )
  0 to uuid-pos
  d# 16 0 do uuid-order i + c@ over + c@ uuid-byte loop drop
  uuid-buf d# 36
;

: contains? ( str len word wlen -- flag )
  begin 3 pick 3 pick 3 pick 3 pick begins? 0= while
    2 pick 0= if 2drop 2drop false exit then
    2swap 1 /string 2swap
  repeat
  2drop 2drop true
;

\ Android finds its disk by the partition that we have started, and then it
\ ignores androidboot.boot_devices. That does not work for virtio disks, so
\ somebody who has set this knows better.
: disk-named? ( args alen -- flag )
  " androidboot.boot_devices=" contains?
  bootconfig? if
    config initrd-end over - " androidboot.boot_devices" contains? or
  then
  cmdline cmdline-len " androidboot.boot_devices=" contains? or
;

: system-params ( args alen -- )
  slot if " _b" else " _a" then " androidboot.slot_suffix" param
  recovery? 0= if " 1" " androidboot.force_normal_boot" param then
  disk-named? if exit then
  " boot" open-slot if
    part-entry d# 16 + uuid$ " androidboot.boot_part_uuid" param
  then
;

\ What starts with androidboot. belongs into the boot configuration
: user-params ( args alen -- )
  begin dup while
    bl left-parse-string               ( rest rlen word wlen )
    2dup " androidboot." begins? if
      h# 3d left-parse-string param
    else
      cmd-word+
    then
  repeat
  2drop
;

: set-chosen ( str len name nlen -- )
  2swap encode-string 2swap
  " /chosen" find-package 0= if 2drop 2drop exit then
  property-xt execute
;

: (load-android) ( args alen -- )
  load-base-xt execute to kernel
  0 to cmdline-len  0 to vendor-version
  read-table
  read-misc
  ." Loading Android" recovery? if ."  recovery" then
  ."  from slot " slot h# 61 + emit cr
  read-lists
  read-kernel
  read-vendor
  read-generic
  start-config
  2dup system-params
  vbmeta-params
  user-params
  finish-config
  cmdline cmdline-len " bootargs" set-chosen
  disk-str disk-len " bootpath" set-chosen
;

: load-android ( args alen -- ok? )
  /page alloc-mem to header
  /cmdline alloc-mem to cmdline
  /vbmeta alloc-mem to vbmeta
  ['] (load-android) catch if 2drop false else true then
  close-part free-table
  vbmeta /vbmeta free-mem
  cmdline /cmdline free-mem
  header /page free-mem
;

\ The arguments are for the kernel, after its own
: start-android ( disk dlen args alen -- )
  2swap dup d# 200 > find-efi 0= or if 2drop 2drop exit then
  to disk-len to disk-str
  load-android 0= if exit then
  initrd initrd-end over - initrd-xt execute 0= if
    ." Android: no memory for the RAM disk" cr exit
  then
  \ Google's kernels for ARM do not know ACPI
  dtb-xt execute
  /kernel set-size-xt execute
  init-program-xt execute
  go-xt execute
;

\ boot-android [device] [arguments for the kernel]
: boot-android ( "line<cr>" -- )
  h# 0a parse-xt execute
  begin dup if over c@ bl <= else false then while 1 /string repeat
  begin dup if 2dup + 1- c@ bl <= else false then while 1- repeat
  bl left-parse-string dup 0= if 2drop " disk" then
  2swap start-android
;

" boot-android" ['] boot-android (is-user-word)
" (boot-android)" ['] start-android (is-user-word)

end0
