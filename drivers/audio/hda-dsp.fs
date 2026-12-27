\ tag: sound of Intel laptop chips with an audio DSP
\
\ On the 100 and 200 series laptop chips, the High Definition Audio controller
\ can hand its streams to a signal processor, which is the only way to
\ speakers behind an I2S port. The processor needs a firmware from Intel; it is
\ loaded from coreboot's CBFS. We make one pipeline out of two copiers: one
\ takes the stream from memory, the other gives it to the I2S port.
\
\ The settings of the port are in the ACPI table NHLT. The amplifiers behind
\ it are devices of their own, with the aliases amplifier0, amplifier1, ...
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload ../net/pci-nic.fs
fload hda-stream.fs

" (acpi-rsdp)"  (find-xt) value acpi-rsdp-xt
" cbfs-file"    (find-xt) value cbfs-file-xt
" open-dev"     (find-xt) value open-dev-xt
" close-dev"    (find-xt) value close-dev-xt

\ -------------------------------------------------------------------------
\ Registers of the DSP
\ -------------------------------------------------------------------------

h# 04 constant adspcs                  \ power, reset and stall of the cores
h# 40 constant hipct                   \ message from the DSP
h# 48 constant hipci                   \ message to the DSP
h# 4c constant hipcie                  \ ... and its second half
h# 80 constant cl-ctl                  \ stream that loads the firmware
h# 88 constant cl-cbl
h# 8c constant cl-lvi
h# 98 constant cl-bdl
h# a4 constant cl-spbfcctl
h# a8 constant cl-spib
h# 8000 constant fw-status
h# a000 constant to-dsp                \ parameters of a message

h# 80000000 constant msg-busy
h# 40000000 constant msg-done

0 value dsp

: dsp@ ( reg -- u32 ) dsp + rl@ ;
: dsp! ( u32 reg -- ) dsp + rl! ;

: dsp-set   ( mask reg -- ) dup dsp@ rot or swap dsp! ;
: dsp-clear ( mask reg -- ) dup dsp@ rot invert and swap dsp! ;

\ Wait until (reg AND mask) = value
: dsp-wait ( mask value reg ms -- ok? )
  0 ?do
    dup dsp@ 3 pick and 2 pick = if 3drop true unloop exit then
    1 ms
  loop
  3drop false
;

: config-clear ( mask reg -- )
  my-space + dup >r " config-l@" $call-parent
  swap invert and r> " config-l!" $call-parent
;
: config-set ( mask reg -- )
  my-space + dup >r " config-l@" $call-parent
  or r> " config-l!" $call-parent
;

\ -------------------------------------------------------------------------
\ The controller has a list of its extra features. One of them, with the
\ number 3, decouples the streams from the HD Audio link.
\ -------------------------------------------------------------------------

0 value ppcap

: find-ppcap ( -- ok? )
  h# 14 nic-w@
  d# 16 0 do
    dup 0= if leave then
    dup nic-l@ dup d# 16 rshift h# fff and 3 = if
      drop to ppcap true unloop exit
    then
    nip h# ffff and
  loop
  drop false
;

: stream-index ( -- n ) sd h# 80 - h# 20 / ;

\ The processing pipe is a switch for the DSP and one for each stream
: decouple ( -- )
  h# 40000000 1 stream-index lshift or
  ppcap 4 + dup nic-l@ rot or swap nic-l!
;

: couple ( -- )
  ppcap if
    ppcap 4 + dup nic-l@
    h# 40000000 1 stream-index lshift or invert and swap nic-l!
  then
;

\ -------------------------------------------------------------------------
\ Starting the processor
\ -------------------------------------------------------------------------

: core-off ( -- )
  h# 100 adspcs dsp-set                \ stall
  1 adspcs dsp-set                     \ reset
  1 1 adspcs d# 50 dsp-wait drop
  h# 10000 adspcs dsp-clear
  h# 1000000 0 adspcs d# 50 dsp-wait drop
;

: core-on ( -- ok? )
  h# 10000 adspcs dsp-set
  h# 1000000 dup adspcs d# 50 dsp-wait 0= if false exit then
  1 adspcs dsp-clear
  1 0 adspcs d# 50 dsp-wait 0= if false exit then
  h# 100 adspcs dsp-clear
  true
;

0 value fw-adr
0 value fw-len
0 value copier-id                      \ number of the module

\ The names of the modules are in the header of the firmware
: find-copier ( -- ok? )
  fw-adr h# 284 +
  dup " $AM1" comp if drop false exit then
  dup 4 + desc-l@ +
  d# 64 0 do
    dup " $AME" comp if leave then
    dup 4 + " COPIER" comp 0= if
      drop i to copier-id true unloop exit
    then
    d# 116 +
  loop
  drop false
;

: find-firmware ( -- ok? )
  cbfs-file-xt 0= if false exit then
  " dsp_fw_kbl" cbfs-file-xt execute 0= if
    ." Sound: no firmware for the DSP in the boot flash" cr false exit
  then
  to fw-len to fw-adr
  \ This part is not for the DSP
  fw-adr " $AE1" comp 0= if
    fw-adr 4 + desc-l@ fw-len min
    fw-len over - to fw-len  fw-adr + to fw-adr
  then
  fw-len h# 1000 /ring between 0= if false else find-copier then
  dup 0= if ." Sound: this is not a firmware file" cr then
;

\ The ring is empty at this time, and larger than the firmware
h# 400 constant cl-list
h# 20000 constant /cl-part

: loader-setup ( -- )
  fw-adr dma-base ring + fw-len move
  ring dma-lo      dma-base cl-list + desc-l!
  ring dma-hi      dma-base cl-list + 4 + desc-l!
  fw-len /cl-part min  dma-base cl-list + 8 + desc-l!
  0                dma-base cl-list + h# c + desc-l!
  ring /cl-part + dma-lo dma-base cl-list + h# 10 + desc-l!
  ring /cl-part + dma-hi dma-base cl-list + h# 14 + desc-l!
  fw-len /cl-part - 0 max dma-base cl-list + h# 18 + desc-l!
  0                dma-base cl-list + h# 1c + desc-l!
  0 ring /ring + nic-sync
  2 cl-ctl dsp-clear
  2 0 cl-ctl d# 10 dsp-wait drop
  cl-list dma-lo cl-bdl dsp!  cl-list dma-hi cl-bdl 4 + dsp!
  fw-len cl-cbl dsp!
  fw-len /cl-part > if 1 else 0 then cl-lvi dsp!
  h# 100000 cl-ctl dsp-set             \ stream number 1
;

: loader-stop ( -- )
  2 cl-ctl dsp-clear
  1 cl-spbfcctl dsp-clear  0 cl-spib dsp!
;

: load-firmware ( -- ok? )
  core-off
  core-on 0= if ." Sound: the DSP does not start" cr false exit then
  loader-setup
  h# f 1 fw-status d# 300 dsp-wait 0= if
    ." Sound: the ROM of the DSP does not answer" cr false exit
  then
  1 cl-spbfcctl dsp-set  fw-len cl-spib dsp!
  2 cl-ctl dsp-set
  h# f h# f fw-status d# 1000 dsp-wait
  loader-stop
  dup 0= if
    ." Sound: the firmware of the DSP does not start, "
    fw-status dsp@ u. fw-status 4 + dsp@ u. cr
  then
;

\ -------------------------------------------------------------------------
\ Messages to the firmware. The answer has the same form, and the firmware
\ also reports events.
\ -------------------------------------------------------------------------

: answer ( -- u32 true | false )
  hipct dsp@ dup msg-busy and 0= if drop false exit then
  msg-busy hipct dsp!
  dup d# 24 rshift h# 1f and h# 1b = if drop false else true then
;

: dsp-msg ( extension primary -- ok? )
  begin hipct dsp@ msg-busy and while answer if drop then repeat
  swap hipcie dsp!
  msg-busy or hipci dsp!
  d# 500 0 do
    answer if
      msg-done hipcie dsp!
      h# ffffff and dup if ." Sound: error of the DSP " dup u. cr then
      0= unloop exit
    then
    1 ms
  loop
  ." Sound: the DSP does not answer" cr false
;

\ -------------------------------------------------------------------------
\ Settings of the I2S port from the ACPI tables
\ -------------------------------------------------------------------------

0 value port                           \ number of the port
0 value blob
0 value /blob

\ An endpoint: length, type, port, ..., direction at offset 17, the size of
\ its own data at 19, and then the formats: a WAVEFORMATEXTENSIBLE of 40
\ bytes each, and the settings
: use-endpoint ( endpoint -- ok? )
  dup 4 + c@ 3 <> over d# 17 + c@ 0<> or if drop false exit then
  dup 5 + c@ to port
  d# 19 + dup desc-l@ + 4 +            ( formats )
  dup 1+ swap c@ 0 ?do                 ( format )
    dup d# 40 + desc-l@                ( format size )
    over 2+ desc-w@ 2 = 2 pick 4 + desc-l@ d# 48000 = and
    2 pick d# 14 + desc-w@ d# 16 = and
    over h# 200 <= and if
      to /blob d# 44 + to blob true unloop exit
    then
    d# 44 + +
  loop
  drop false
;

: use-nhlt ( table -- ok? )
  dup d# 37 + swap d# 36 + c@ 0 ?do    ( endpoint )
    dup use-endpoint if drop true unloop exit then
    dup desc-l@ +
  loop
  drop false
;

: find-port ( -- ok? )
  acpi-rsdp-xt 0= if false exit then
  acpi-rsdp-xt execute ?dup 0= if false exit then
  h# 10 + desc-l@ ?dup 0= if false exit then
  dup 4 + desc-l@ h# 24 ?do            ( rsdt )
    dup i + desc-l@
    dup " NHLT" comp 0= if nip use-nhlt unloop exit then
    drop
  4 +loop
  drop false
;

\ -------------------------------------------------------------------------
\ The pipeline. The sound has 16 bits for each sample. The port wants each of
\ them in 32 bits, so a millisecond is 192 bytes in memory and 384 there.
\ -------------------------------------------------------------------------

0 value msg-pos

: m, ( u32 -- ) msg-pos dsp! msg-pos 4 + to msg-pos ;

: format, ( container -- )
  d# 48000 m,  ( container ) m,
  h# ffffff10 m,                       \ left is channel 0, right is 1
  1 m,                                 \ stereo
  0 m,                                 \ left and right take turns
  h# 1002 m,                           \ 2 channels, 16 bits are valid
;

: copier-start ( node-id container -- )
  to-dsp to msg-pos
  d# 100000 m,                         \ cycles for each millisecond
  d# 192 m,  dup d# 12 * m,  0 m,
  d# 16 format,  dup format,
  0 m,
  swap ( node-id ) m,
  ( container ) d# 24 * m,             \ its buffer has two milliseconds
;

: copier-create ( instance -- ok? )
  d# 16 lshift copier-id or h# 40000000 or
  msg-pos to-dsp - 2 rshift swap       \ one core, pipeline 0
  dsp-msg
;

: pipeline-state ( state -- ok? ) h# 13000000 or 0 swap dsp-msg ;

: make-pipeline ( -- ok? )
  0 h# 11000006 dsp-msg 0= if false exit then       \ 6 pages of memory
  stream-tag 1- d# 16 copier-start
  1 m, 0 m,
  0 copier-create 0= if false exit then
  port 4 lshift h# c00 or d# 32 copier-start
  /blob 2 rshift m,
  /blob 0 ?do blob i + desc-l@ m, 4 +loop
  1 copier-create 0= if false exit then
  copier-id h# 10000 or  copier-id h# 45000000 or dsp-msg 0= if false exit then
  3 pipeline-state 0= if false exit then
  4 pipeline-state
;

\ -------------------------------------------------------------------------
\ Amplifiers
\ -------------------------------------------------------------------------

2 constant #amps
create amps #amps cells allot
amps #amps cells erase

: amp-name ( n -- str len ) if " amplifier1" else " amplifier0" then ;

: amps-on ( -- )
  open-dev-xt 0= if exit then
  #amps 0 do
    i amp-name open-dev-xt execute amps i cells + !
  loop
;

: amps-off ( -- )
  close-dev-xt 0= if exit then
  #amps 0 do
    amps i cells + dup @ ?dup if close-dev-xt execute then off
  loop
;

: sound-stop ( -- )
  amps-off
  dsp if core-off then
  couple
;

: (sound-start) ( -- ok? )
  dsp 0= if false exit then
  find-port 0= if ." Sound: no settings of the port" cr false exit then
  find-firmware 0= if false exit then
  find-ppcap 0= if false exit then
  \ Nothing may switch off while we use it
  h# 42 h# 48 config-clear  4 h# 44 config-set
  h# 1030 nic-l@ h# 2000 invert and h# 1030 nic-l!
  decouple
  load-firmware 0= if false exit then
  stream-setup
  make-pipeline
;

: sound-start ( -- ok? )
  (sound-start) dup if amps-on else sound-stop then
;

fload hda-methods.fs

: hda-init ( -- )
  h# 10 h# 4000 nic-map-bar to nic-regs
  h# 20 h# 10000 nic-map-bar to dsp
  sound-setup
;

hda-init

end0
