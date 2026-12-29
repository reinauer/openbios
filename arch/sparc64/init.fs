\ va>tte-data defer MMU virtual to physical address hook for Solaris
\ We need to make sure this is in the global wordlist
active-package 0 active-package!
defer va>tte-data
0 to va>tte-data
active-package!

:noname
  ."   Type 'help' for detailed information" cr
  \ ."   boot secondary slave cdrom: " cr
  \ ."    0 >  boot hd:2,\boot\vmlinuz root=/dev/hda2" cr
  ; DIAG-initializer

:noname
  set-defaults
; PREPOST-initializer

\ preopen device nodes (and store the ihandles under /chosen)
:noname
  " memory" " /memory" preopen

; SYSTEM-initializer

device-end

: rmap@    ( virt -- rmentry )
  drop 0
  ;

\ -------------------------------------------------------------------------
\ Device-tree probing and property setup (called from arch/sparc64/*.c)
\ -------------------------------------------------------------------------

: sparc64-probe-fw-cfg ( io-base -- )
  " /" find-device
  new-device
    0 encode-int " mmio?" property
    encode-int " io-base" property
    " fw_cfg" eval-fcode-module
  finish-device
  device-end
;

\ On a Sun, the alias cdrom means slice f. Boot blocks add a file name to
\ the path that they were started from, so the slice has to be part of it.
: sparc64-cdrom-alias ( -- )
  " /aliases" find-dev 0= if exit then >r
  " cdrom" r@ get-package-property 0= if
    decode-string 2swap 2drop          ( path-str path-len  R: phandle )
    2dup [char] : strchr 0= if
      " :f" 2swap here h# 200 + tmpstrcat drop
      encode-string " cdrom" r@ (property)
    else
      2drop
    then
  then
  r> drop
;

\ Psycho, schizo and tomatillo have two PCI busses, that are nodes below the
\ root. Their properties are as in an Ultra 60, a Blade 1000 and a Blade 1500.

: +int ( addr len n -- addr' len' ) encode-int encode+ ;

: +reg ( addr len hi lo size -- addr' len' )
  >r >r +int r> +int 0 +int r> +int
;

: +range ( addr len space hi lo size-hi size-lo -- addr' len' )
  2>r 2>r d# 24 lshift +int 0 +int 0 +int
  2r> >r +int r> +int 2r> >r +int r> +int
;

\ Each pin of a device or slot has its own interrupt of the bridge
0 value map-unit
0 value map-ino

: map-pins ( addr len unit #pins ino -- addr' len' )
  to map-ino swap to map-unit 0 ?do
    map-unit +int 0 +int 0 +int i 1+ +int
    my-self ihandle>phandle +int map-ino i + +int
  loop
;

: end-map ( addr len -- )
  " interrupt-map" property
  0 0 encode-bytes h# fff800 +int 0 +int 0 +int 7 +int
  " interrupt-map-mask" property
;

: new-pci-bus ( first-bus -- )
  new-device
  " pci" device-name
  " pci" device-type
  0 0 encode-bytes rot dup >r +int r> +int " bus-range" property
  0 0 encode-bytes h# c0000000 +int h# 20000000 +int " virtual-dma" property
  1 encode-int " #virtual-dma-size-cells" property
  1 encode-int " #virtual-dma-addr-cells" property
;

: finish-pci-bus ( -- )
  " pci" eval-fcode-module
  finish-device
;

\ The third entry of "reg" is for the whole bridge. The interrupts are for PCI
\ errors, two kinds of memory errors, a power failure, a spare one, and power
\ management.
: psycho-bus ( bus-a? -- )
  dup h# 80 and new-pci-bus >r
  " SUNW,psycho" model
  " pci108e,8000" encode-string " pciclass,060000" encode-string encode+
  " compatible" property
  h# 1f encode-int " upa-portid" property
  0 0 encode-bytes
  h# 1fe r@ if h# 2000 else h# 4000 then h# 2000 +reg
  h# 1fe h# 01000000 h# 100 +reg
  h# 1fe 0 h# d000 +reg " reg" property
  0 0 encode-bytes
  0 h# 1fe h# 01000000 0 h# 01000000 +range
  1 h# 1fe r@ if h# 02000000 else h# 02010000 then 0 h# 10000 +range
  2 h# 1ff r@ if 0 else h# 80000000 then 0 h# 80000000 +range
  " ranges" property
  0 0 encode-bytes r@ if h# 7f0 else h# 7f1 then +int
  h# 7ee +int h# 7ef +int h# 7e5 +int h# 7e8 +int h# 7f2 +int
  " interrupts" property
  0 0 encode-bytes r> if
    h# 800800 4 0 map-pins h# 801000 4 4 map-pins
  else
    h# 800 1 h# 21 map-pins h# 1000 4 h# 10 map-pins
    h# 1800 1 h# 20 map-pins h# 2000 4 h# 18 map-pins
    h# 2800 4 h# 1c map-pins
  then
  end-map finish-pci-bus
;

: schizo-bus ( bus-a? -- )
  0 new-pci-bus >r
  " pci108e,8001" encode-string " compatible" property
  8 encode-int " portid" property
  h# 2a encode-int " implementation#" property
  3 encode-int " version#" property
  0 0 encode-bytes
  h# 400 r@ if h# 04600000 else h# 04700000 then h# 18000 +reg
  h# 400 h# 04410000 h# 50 +reg
  h# 7ff r@ if h# ec000000 else h# ee000000 then h# 100 +reg " reg" property
  0 0 encode-bytes
  0 h# 7ff r@ if h# ec000000 else h# ee000000 then 0 h# 01000000 +range
  1 h# 7ff r@ if h# ed000000 else h# ef000000 then 0 h# 01000000 +range
  2 r@ if h# 7fd else h# 7fe then 0 1 0 +range " ranges" property
  0 0 encode-bytes r@ if h# 32 else h# 33 then +int
  h# 30 +int h# 31 +int h# 34 +int r@ if h# 27 else h# 26 then +int
  " interrupts" property
  0 0 encode-bytes r> if
    h# 800 4 0 map-pins h# 2000 4 4 map-pins
  else
    h# 800 4 h# c map-pins h# 1000 4 h# 10 map-pins h# 1800 4 h# 14 map-pins
    h# 2800 4 h# 1c map-pins h# 3000 4 h# 18 map-pins
  then
  end-map finish-pci-bus
;

\ Each bus is a chip of its own for the system. The fourth entry of "reg" is
\ for the registers that wait until DMA has reached the memory.
: tomatillo-bus ( second? -- )
  0 new-pci-bus >r
  " pci108e,a801" encode-string " compatible" property
  r@ if h# 1f else h# 1e then encode-int " portid" property
  h# 23 encode-int " implementation#" property
  4 encode-int " version#" property
  0 0 " no-streaming-cache" property
  0 0 encode-bytes
  h# 400 r@ if h# 0ff00000 else h# 0f600000 then h# b000 +reg
  h# 400 r@ if h# 0fc10000 else h# 0f410000 then h# 7020 +reg
  r@ if h# 7f6 else h# 7fe then 0 h# 100 +reg
  h# 400 r@ if h# 0ff80000 else h# 0f780000 then h# 10000 +reg
  " reg" property
  0 0 encode-bytes
  0 r@ if h# 7f6 else h# 7fe then 0 0 h# 01000000 +range
  1 r@ if h# 7f6 else h# 7fe then h# 01000000 0 h# 01000000 +range
  2 r@ if h# 7f7 else h# 7ff then 0 1 0 +range " ranges" property
  0 0 encode-bytes r@ if h# 33 else h# 32 then +int
  h# 30 +int h# 31 +int h# 34 +int r@ if h# 23 else h# 21 then +int
  " interrupts" property
  0 0 encode-bytes r> if
    h# 1000 4 h# 1c map-pins h# 1800 4 h# 14 map-pins
  else
    h# 800 4 0 map-pins h# 1000 4 h# 10 map-pins h# 1800 4 h# c map-pins
    h# 2000 4 8 map-pins h# 2800 4 4 map-pins
  then
  end-map finish-pci-bus
;

: sabre-bus ( -- )
  new-device
    " pci" device-name
    " pci" device-type
    " pci" eval-fcode-module
  finish-device
;

\ The devices of the board come first
: sparc64-probe-pci ( device-id -- )
  " /" find-device
  " /" open-dev to my-self
  case
    h# 8000 of false psycho-bus true psycho-bus endof
    h# 8001 of false schizo-bus true schizo-bus endof
    h# a801 of false tomatillo-bus true tomatillo-bus endof
    sabre-bus
  endcase
  0 to my-self
  sparc64-cdrom-alias
;
