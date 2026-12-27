\ tag: Shared VirtIO 1.0 PCI capability discovery and BAR mapping
\
\ Included via fload by VirtIO 1.0 PCI FCode drivers (virtio-blk, virtio-net,
\ virtio-scsi, virtio-gpu, virtio-input, virtio-rng). Discovers common-cfg,
\ notify-cfg, and device-cfg PCI vendor capabilities via standard IEEE 1275
\ parent methods (config-b@/w@/l@/w!, pci-map-in) and enables memory space
\ and bus mastering on the device.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

0 value v-common-cfg
0 value v-device-cfg
0 value v-notify-base
4 value v-notify-mult

0 value vp-cap
0 value vp-bar
0 value vp-off
0 value vp-type
0 value vp-found
0 value vp-reg
0 value vp-lo
0 value vp-mid
0 value vp-hi
0 value vp-sz

: vp-cfg-b@ ( reg -- b )     my-space + " config-b@" $call-parent ;
: vp-cfg-w@ ( reg -- w )     my-space + " config-w@" $call-parent ;
: vp-cfg-l@ ( reg -- l )     my-space + " config-l@" $call-parent ;
: vp-cfg-w! ( w reg -- )     my-space + " config-w!" $call-parent ;

: vp-map-bar ( bar# -- virt true | false )
  4 * h# 10 + to vp-reg
  " assigned-addresses" get-my-property if false exit then
  begin dup d# 20 >= while
    decode-phys to vp-hi to vp-mid to vp-lo
    decode-int drop decode-int         ( prop' len' sz )
    vp-hi h# ff and vp-reg = if
      to vp-sz 2drop
      vp-lo vp-mid vp-hi vp-sz " pci-map-in" $call-parent
      true exit
    then
    drop
  repeat
  2drop false
;

: virtio-pci-probe ( -- ok? )
  v-common-cfg 0<> v-notify-base 0<> and if true exit then
  \ Check PCI Status Capabilities List bit (bit 4)
  h# 06 vp-cfg-w@ h# 10 and 0= if false exit then
  0 to vp-found
  h# 34 vp-cfg-b@ h# fc and to vp-cap
  begin vp-cap 0<> while
    vp-cap vp-cfg-b@ 9 = if            \ PCI_CAP_ID_VNDR
      vp-cap 3 + vp-cfg-b@ to vp-type
      vp-cap 4 + vp-cfg-b@ to vp-bar
      vp-cap 8 + vp-cfg-l@ to vp-off
      vp-bar 6 < if
        vp-type dup 1 = over 2 = or swap 4 = or if
          vp-bar vp-map-bar if
            vp-off +
            vp-type case
              1 of to v-common-cfg  vp-found 1 or to vp-found endof
              2 of
                to v-notify-base
                vp-cap d# 16 + vp-cfg-l@ to v-notify-mult
                vp-found 2 or to vp-found
              endof
              4 of to v-device-cfg  vp-found 4 or to vp-found endof
              drop
            endcase
          then
        then
      then
    then
    vp-cap 1+ vp-cfg-b@ h# fc and to vp-cap
  repeat
  vp-found 3 and 3 <> if false exit then
  \ Enable PCI Memory Space (bit 1) and Bus Master (bit 2)
  h# 04 vp-cfg-w@ 6 or h# 04 vp-cfg-w!
  true
;

\ A device can be open more than once, like a disk that load has left open and
\ that UEFI opens again. Only the last close may reset it.
0 value v-opens

: v-opened ( -- )  v-opens 1+ to v-opens ;

: v-last-close? ( -- flag )
  v-opens 1- 0 max dup to v-opens 0=
;
