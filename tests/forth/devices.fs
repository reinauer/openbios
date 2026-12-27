\ Test the device interface and the user interface of IEEE 1275-1994
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\

hex

testing numeric output
\ The column after printing has the number of characters
: t-width ( ... xt -- n ) >r cr r> execute #out @ ;
{ 5 3 ' .r t-width 12345 3 ' .r t-width -> 3 5 }
{ -1 5 ' .r t-width 5 4 ' u.r t-width -> 5 4 }
{ 10 ' .d t-width 10 ' .h t-width 10 ' s. t-width -> 3 3 3 }
{ 100 ' .d t-width -> 4 }
{ -1 ' s. t-width -> 3 }
{ (cr #out @ -> 0 }
{ 0 #line ! cr cr #line @ -> 2 }

testing time
\ The emulator may stop for a while, so that one of the waits has to be right
: ms-time  ( -- n )
  7fffffff 0a 0 do  get-msecs 14 ms get-msecs swap - min  loop
;
{ ms-time 13 40 within -> true }
0 value t-ticks
: t-alarm t-ticks 1+ to t-ticks ;
: t-wait ( -- ) get-msecs begin 1 ms t-ticks 2 > over get-msecs swap - d# 5000 > or until drop ;
{ ' t-alarm 5 alarm t-wait ' t-alarm 0 alarm t-ticks 2 > -> true }
{ t-ticks 20 ms t-ticks = -> true }

testing making packages
" /" find-device
new-device
  " test-bus" device-name
  2 encode-int " #address-cells" property
  1 encode-int " #size-cells" property
  external
  : open true ;
  : close ;
  : decode-unit parse-2int ;
  : encode-unit swap <# u#s drop ascii , hold u#s u#> ;
  : map-in ( phys.lo phys.hi size -- virt ) drop + ;
  : map-out 2drop ;
finish-device
device-end
{ 0 0 " 12,34" " /test-bus" begin-package -> }
{ my-address my-space -> 34 12 }
{ my-args nip -> 0 }
{ 1 2 encode-phys nip -> 8 }
{ 1 2 encode-phys decode-phys 2swap nip -> 1 2 0 }
{ my-address my-space 100 reg -> }
{ " reg" get-my-property -rot decode-int >r decode-int >r decode-int >r 2drop r> r> r> -> false 100 34 12 }
{ 1000 8 map-low -> 1012 }
{ " test-dev" device-name -> }
: open ." opened " true ;
: close ;
: my-place my-unit ;
: selftest 0 ;
{ end-package -> }
{ my-self active-package -> 0 0 }
0 value t-ih
{ " /test-bus/test-dev" open-dev to t-ih t-ih 0<> -> true }
{ " my-place" t-ih $call-method -> 34 12 }
{ " my-place" t-ih ihandle>phandle find-method nip -> true }
{ t-ih close-dev -> }
{ " /test-bus/test-dev@56,78" open-dev to t-ih " my-place" t-ih $call-method t-ih close-dev -> 78 56 }
{ " /test-bus" find-package drop child peer -> 0 }
{ test /test-bus/test-dev
  -> }
{ : t-static 5 ; " t-user" ' t-static (is-user-word) t-user -> 5 }
{ " /test-bus/test-dev" find-package drop 0 0 rot open-package dup 0<> swap close-package -> true }

testing user interface of the device tree
{ dev /test-bus/test-dev
  ' pwd t-width 0<> device-end -> true }

testing aliases in nonvolatile memory
{ nvalias t-nv1 /test-bus
  -> }
{ " t-nv1" find-device active-package " /test-bus" find-package drop = device-end -> true }
{ nvramrc nip 0> -> true }
{ use-nvramrc? -> true }
{ " t-nv1" " /test-bus/test-dev" $nvalias nvramrc nip -> 22 }
{ nvunalias t-nv1
  nvramrc nip -> 0 }
{ " false" " use-nvramrc?" $setenv use-nvramrc? -> false }
{ set-default use-nvramrc?
  use-nvramrc? -> false }
{ set-default nvramrc
  nvramrc nip -> 0 }

testing other configuration variables
{ diag-switch? diagnostic-mode? = -> true }
{ " true" " diag-switch?" $setenv diagnostic-mode? -> true }
{ set-default diag-switch?
  diagnostic-mode? -> false }
{ fcode-debug? -> false }
{ security-mode security-#badlogins -> 0 0 }
{ selftest-#megs 0>= -> true }
{ oem-banner? oem-logo? -> false false }
{ boot-command nip 0> output-device nip 0> input-device nip 0> -> true true true }
{ screen-#columns 0> screen-#rows 0> -> true true }

testing callbacks without a client
{ 0 " x" ' $callback catch 0<> -rot 2drop nip -> true }
{ ' false ' sym>value behavior = -> true }
{ " /openprom/client-services" find-device 5 3 " set-symbol-lookup" active-package find-method drop execute device-end -> }
{ ' false ' sym>value behavior = -> false }
{ " /openprom/client-services" find-device 0 0 " set-symbol-lookup" active-package find-method drop execute device-end -> }
{ ' false ' sym>value behavior = ' false ' value>sym behavior = -> true true }

testing memory
{ 1000 alloc-mem dup 1000 erase dup 7ff + c@ swap 1000 free-mem -> 0 }

testing fonts
{ default-font set-font -> }
{ char-width char-height 1- 7 and -> 8 0 }
{ fontbytes -> 1 }
{ ascii A >font ascii B >font swap - char-height 1- = -> true }
{ ascii A >font char-height 1- 0 -rot bounds do i c@ or loop 0<> -> true }
\ A font of two characters, 9 by 3 pixels, that starts at A
create t-font 80 c, 80 c, ff c, 80 c, 0 c, 0 c, ff c, 0 c,
{ t-font 9 3 2 ascii A 2 set-font char-width char-height fontbytes -> 9 3 2 }
{ ascii A >font t-font - ascii B >font t-font - -> 0 4 }
{ ascii @ >font t-font - ascii z >font t-font - -> 0 0 }

testing the 8-bit frame buffer
100 constant t-w
80 constant t-h
t-w t-h * alloc-mem value t-fb
{ t-fb t-w t-h * ff fill -> }
" /" find-device
new-device
  " test-display" device-name
  : t-install
    t-font 9 3 2 ascii A 2 set-font
    t-fb to frame-buffer-adr
    t-w t-h 10 4 fb8-install
  ;
  0 value removed?
  : t-remove true to removed? ;
  : t-check 0 ;
  ' t-install is-install
  ' t-remove is-remove
  ' t-check is-selftest
finish-device
device-end
{ " /test-display" find-package drop " open" rot find-method nip -> true }
{ " /test-display" " selftest" execute-device-method -> 0 true }
frame-buffer-adr value t-old-fb
0 value t-ds
{ " /test-display" open-dev to t-ds t-ds 0<> -> true }
t-ds to my-self
{ frame-buffer-adr t-fb = -> true }
{ screen-width screen-height -> 100 80 }
{ #columns #lines -> 10 4 }
\ In the middle of the screen
{ window-left window-top -> 38 3a }
{ line# column# inverse? inverse-screen? -> 0 0 false false }
\ Number of pixels in the foreground, in a character cell
: t-pixel ( x y -- c ) t-w * + t-fb + c@ ;
: t-cell ( column line -- n )
  3 * window-top + swap 9 * window-left +
  0 3 0 do 9 0 do over i + 3 pick j + t-pixel foreground-color = if 1+ then loop loop
  nip nip ;
{ erase-screen 0 0 t-cell 9 3 t-cell -> 0 0 }
{ ascii A draw-character 0 0 t-cell 1 0 t-cell -> b 0 }
{ window-left window-top 2dup t-pixel -rot 1+ t-pixel = -> true }
{ 1 to column# ascii B draw-character 1 0 t-cell 0 to column# -> 8 }
{ 1 insert-characters 0 0 t-cell 1 0 t-cell 2 0 t-cell -> 0 b 8 }
{ 1 delete-characters 0 0 t-cell 1 0 t-cell 9 0 t-cell -> b 8 0 }
{ 1 insert-lines 0 0 t-cell 0 1 t-cell -> 0 b }
{ 1 delete-lines 0 0 t-cell 0 1 t-cell -> b 0 }
{ true to inverse-screen? 1 insert-lines 0 0 t-cell 0 1 t-cell -> 1b b }
{ false to inverse-screen? 1 delete-lines 0 0 t-cell 0 3 t-cell -> b 0 }
{ toggle-cursor 0 0 t-cell toggle-cursor 0 0 t-cell -> 7 b }
{ invert-screen 0 0 t-cell invert-screen 0 0 t-cell -> 10 b }
{ true to inverse? ascii A draw-character 0 0 t-cell false to inverse? -> 10 }
{ ascii A draw-character blink-screen 0 0 t-cell -> b }
{ reset-screen 0 0 t-cell -> b }
{ " xy" " write" t-ds $call-method -> 2 }
{ column# 0> -> true }
0 to my-self
{ t-ds close-dev t-old-fb to frame-buffer-adr -> }
