\ tag: High Definition Audio driver
\
\ For the sound of most PCs: a controller with codec chips behind it. The
\ codec tells which parts it is made of. We look for the outputs that go to
\ speakers, line out and headphones, and connect them to a converter.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

headerless

fload ../net/pci-nic.fs
fload hda-stream.fs

\ -------------------------------------------------------------------------
\ Commands go to the codecs through one ring, and answers come back through
\ another
\ -------------------------------------------------------------------------

h# 400 constant corb
h# 800 constant rirb

0 value codec
0 value corb-pos
0 value rirb-pos

: codec-rings ( -- )
  0 h# 4c nic-b!  0 h# 5c nic-b!  1 ms
  corb dma-lo h# 40 nic-l!  corb dma-hi h# 44 nic-l!
  rirb dma-lo h# 50 nic-l!  rirb dma-hi h# 54 nic-l!
  2 h# 4e nic-b!  2 h# 5e nic-b!       \ 256 entries
  h# 8000 h# 4a nic-w!  1 ms  0 h# 4a nic-w!
  0 h# 48 nic-w!
  h# 8000 h# 58 nic-w!
  h# ff h# 5a nic-w!
  0 to corb-pos  0 to rirb-pos
  2 h# 4c nic-b!  2 h# 5c nic-b!
;

\ Only one command at a time. No answer is the answer 0.
: codec-cmd ( command node -- answer )
  d# 20 lshift or codec d# 28 lshift or
  corb-pos 1+ h# ff and to corb-pos
  corb corb-pos 4 * + dup >r dma-base + desc-l!
  r> 4 nic-sync
  corb-pos h# 48 nic-w!
  rirb-pos 1+ h# ff and to rirb-pos
  d# 100 0 do
    h# 58 nic-w@ h# ff and rirb-pos = if
      5 h# 5d nic-b!
      rirb rirb-pos 8 * + dup 4 nic-sync dma-base + desc-l@
      unloop exit
    then
    1 ms
  loop
  0
;

: param@ ( parameter node -- n ) swap h# f0000 or swap codec-cmd ;
: verb ( payload verb node -- ) >r 8 lshift or r> codec-cmd drop ;

\ -------------------------------------------------------------------------
\ The parts of a codec
\ -------------------------------------------------------------------------

0 value group                          \ the audio function group

: children ( node -- last+1 first ) 
  4 swap param@ dup h# ff and swap d# 16 rshift h# ff and bounds
;
: caps ( node -- n ) 9 swap param@ ;
: node-type ( node -- n ) caps d# 20 rshift h# f and ;

\ The step of an amplifier that is neither louder nor quieter
: normal-gain ( parameter node -- n )
  dup caps 8 and 0= if drop group then param@ h# 7f and
;

: unmute-out ( node -- )
  dup caps 4 and 0= if drop exit then
  h# 12 over normal-gain h# 3b000 or swap codec-cmd drop
;

: unmute-in ( index node -- )
  dup caps 2 and 0= if 2drop exit then
  h# d over normal-gain rot 8 lshift or h# 37000 or swap codec-cmd drop
;

: #inputs ( node -- n )
  dup caps h# 100 and if h# e swap param@ h# 7f and else drop 0 then
;

: node-input ( index node -- node' )
  h# e over param@ h# 80 and if
    over 1 invert and h# f0200 or swap codec-cmd
    swap 1 and d# 16 * rshift h# 7fff and
  else
    over 3 invert and h# f0200 or swap codec-cmd
    swap 3 and 8 * rshift h# 7f and
  then
;

defer connect ( depth node -- ok? )

: use-converter ( node -- ok? )
  dup caps h# 200 and if drop false exit then       \ digital
  stream-format h# 20000 or over codec-cmd drop
  stream-tag 4 lshift h# 706 2 pick verb
  unmute-out true
;

\ Find a way from this node back to a converter
: (connect) ( depth node -- ok? )
  dup node-type
  dup 0= if drop nip use-converter exit then
  1 = 2 pick 0= or if 2drop false exit then
  dup #inputs 0 ?do                    ( depth node )
    over 1- i 2 pick node-input connect if
      nip
      dup node-type 2 <> over #inputs 1 > and if i h# 701 2 pick verb then
      i over unmute-in
      unmute-out
      true unloop exit
    then
  loop
  2drop false
;
' (connect) to connect

: output? ( node -- flag )
  dup node-type 4 <> if drop false exit then
  h# c over param@ h# 10 and 0= if drop false exit then
  h# f1c00 swap codec-cmd
  dup d# 30 rshift 1 = if drop false exit then      \ nothing connected
  d# 20 rshift h# f and 3 <            \ line out, speaker, headphones
;

: use-output ( node -- ok? )
  5 over connect 0= if drop false exit then
  h# c over param@
  dup 8 and if h# c0 else h# 40 then h# 707 3 pick verb
  h# 10000 and if 2 h# 70c 2 pick verb then
  drop true
;

: use-group ( node -- found? )
  5 over param@ h# 7f and 1 <> if drop false exit then
  dup to group
  0 h# 705 2 pick verb  d# 10 ms
  false swap children ?do
    i caps h# 400 and if 0 h# 705 i verb then
    i output? if i use-output or then
  loop
;

: sound-start ( -- ok? )
  codec-rings
  h# e nic-w@ false                    ( mask found? )
  d# 15 0 do
    over 1 i lshift and if
      i to codec
      0 children ?do i use-group or loop
    then
  loop
  nip
;

: sound-stop ( -- ) 0 h# 4c nic-b!  0 h# 5c nic-b! ;

fload hda-methods.fs

: hda-init ( -- )
  h# 10 h# 4000 nic-map-bar to nic-regs
  sound-setup
;

hda-init

end0
