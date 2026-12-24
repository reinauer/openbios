\ tag: Apple UniNorth GMAC (SunGEM) Ethernet PCI driver
\
\ Sets Open Firmware device properties, registers the /aliases/enet alias for
\ the first built-in Ethernet controller, and reads the 6-byte Ethernet MAC
\ address from the GMAC register space in BAR0 (pci106b,21).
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

" active-package"   (find-xt) value active-pkg-xt
" find-dev"         (find-xt) value find-dev-xt
" get-package-path" (find-xt) value get-pkg-path-xt
" (property)"       (find-xt) value (property)-xt

create gem-mac 6 allot

0 value gem-lo
0 value gem-mid
0 value gem-hi

: host-bigendian? ( -- flag )
  2 alloc-mem
  1 over rw!
  dup rb@ 0=
  swap 2 free-mem
;

host-bigendian? constant cpu-be?

: le-rl@ ( addr -- u32 )
  rl@ cpu-be? if lbflip then
;

: cur-phandle ( -- ph | 0 )
  active-pkg-xt ?dup if execute ?dup if exit then then
  my-self ?dup if ihandle>phandle else 0 then
;

0 value gem-aph

\ The first one is the built-in Ethernet
: set-enet-alias ( -- )
  find-dev-xt 0= get-pkg-path-xt 0= or (property)-xt 0= or if exit then
  " /aliases" find-dev-xt execute 0= if exit then
  to gem-aph
  " enet" gem-aph get-package-property 0= if 2drop exit then
  cur-phandle get-pkg-path-xt execute
  encode-string " enet" gem-aph (property)-xt execute
;

: gem-map-bar0 ( -- virt | 0 )
  " assigned-addresses" get-my-property if 0 exit then
  begin dup d# 20 >= while
    decode-phys to gem-hi to gem-mid to gem-lo
    decode-int drop decode-int drop
    gem-hi h# ff and h# 10 = if
      2drop
      gem-lo gem-mid gem-hi h# 8000 " pci-map-in" $call-parent
      exit
    then
  repeat
  2drop 0
;

: sungem-init ( -- )
  " ethernet" device-name
  " network" device-type
  " gmac" encode-string " compatible" property
  set-enet-alias
  gem-map-bar0 ?dup if
    dup h# 6080 + le-rl@
    dup h# ff and       gem-mac 5 + c!
    8 rshift h# ff and  gem-mac 4 + c!
    dup h# 6084 + le-rl@
    dup h# ff and       gem-mac 3 + c!
    8 rshift h# ff and  gem-mac 2+  c!
    h# 6088 + le-rl@
    dup h# ff and       gem-mac 1+  c!
    8 rshift h# ff and  gem-mac     c!
    gem-mac 6 encode-bytes " local-mac-address" property
  then
;

sungem-init

end0
