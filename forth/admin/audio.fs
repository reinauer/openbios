\ tag: play sound files
\
\ play reads Sun audio files (.au), and stop-sound ends it. The sound goes on
\ while the prompt waits for a key: an alarm converts the next part of the
\ file to what the sound device takes, 16-bit stereo at 48 kHz.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

[IFDEF] CONFIG_SOUND

s" 50"       s" sound-volume"         int-config    \ percent

0 value snd-dev
0 value snd-pos                        \ next frame in the file
0 value snd-end
0 value snd-coding
0 value snd-width                      \ bytes for each sample
0 value snd-channels
0 value snd-rate                       \ in units of 4 Hz
0 value snd-phase                      \ time since the last frame
0 value snd-gain
-1 value snd-volume                    \ set with the keys, -1 if not
false value snd-mute?
0 value snd-silence                    \ to write behind the end
0 value snd-start                      \ first sample in memory
0 value snd-out                        \ bytes the device took since then

\ Two frames of the file, we are between them
0 value left-0
0 value right-0
0 value left-1
0 value right-1

1000 constant /snd-buf
create snd-buf /snd-buf allot
0 value snd-left                       \ in snd-buf, not written yet

: (snd-gain!) ( -- )
  snd-mute? if 0 else
    snd-volume dup 0< if drop sound-volume then 0 max d# 100 min
  then to snd-gain
;

: (ulaw>) ( byte -- n )
  invert ff and
  dup f and 3 lshift 84 + over 4 rshift 7 and lshift 84 -
  swap 80 and if negate then
;

: (alaw>) ( byte -- n )
  55 xor
  dup f and 4 lshift 8 +
  over 4 rshift 7 and ?dup if 1- swap 100 + swap lshift then
  swap 80 and 0= if negate then
;

: (sample@) ( addr -- n )
  snd-coding case
    1 of c@ (ulaw>) endof
    2 of c@ 80 xor 80 - 8 lshift endof
    3 of dup c@ 8 lshift swap 1+ c@ or 8000 xor 8000 - endof
    1b of c@ (alaw>) endof
    nip 0 swap
  endcase
  snd-gain * d# 100 /
;

: (snd-next) ( -- )
  left-1 to left-0  right-1 to right-0
  snd-pos snd-width snd-channels * + snd-end > if
    0 to left-1 0 to right-1 exit
  then
  snd-pos (sample@) dup to left-1
  snd-channels 1 > if drop snd-pos snd-width + (sample@) then to right-1
  snd-pos snd-width snd-channels * + to snd-pos
;

: (snd-between) ( n0 n1 -- n )
  over - snd-phase * d# 12000 / +
;

: (snd-frame!) ( addr -- )
  left-0 left-1 (snd-between) over c! 
  left-0 left-1 (snd-between) 8 rshift over 1+ c!
  right-0 right-1 (snd-between) over 2 + c!
  right-0 right-1 (snd-between) 8 rshift swap 3 + c!
;

: (snd-convert) ( -- )
  snd-buf /snd-buf bounds do
    i (snd-frame!)
    snd-phase snd-rate +
    begin dup d# 12000 >= while d# 12000 - (snd-next) repeat
    to snd-phase
  4 +loop
  /snd-buf to snd-left
;

: snd-ended? ( -- flag )
  snd-pos snd-width snd-channels * + snd-end >
;

defer (snd-poll)

: stop-sound ( -- )
  ['] (snd-poll) 0 alarm
  snd-dev ?dup if 0 to snd-dev close-dev then
;

: (snd-fill) ( -- )
  \ Not too much in one go: somebody may be typing
  10 0 do
    snd-left 0= if
      snd-ended? if
        snd-silence 0= if
          " queued" snd-dev $call-method 4000 < if stop-sound then
          leave
        then
        snd-silence 1- to snd-silence
      then
      (snd-convert)
    then
    snd-buf /snd-buf + snd-left - snd-left
    " write" snd-dev $call-method
    dup 0< if drop stop-sound leave then
    dup snd-out + to snd-out
    snd-left swap - to snd-left
    snd-left if leave then
  loop
;

:noname ( -- ) snd-dev if (snd-fill) then ; to (snd-poll)

\ The device has the next seconds with the old volume. Take back what it has
\ not played yet, and go to that place in the file.
: (snd-again) ( -- )
  snd-dev 0= if exit then
  4000 " rewind" snd-dev $call-method
  snd-out swap - 0 max to snd-out
  snd-out 2 rshift snd-rate d# 12000 */ snd-width snd-channels * *
  snd-start + snd-end min to snd-pos
  0 to snd-phase 0 to snd-left 10 to snd-silence
  (snd-next) (snd-next)
  (snd-fill)
;

\ The keys change the volume until the next start, also while a file plays
: sound-louder ( n -- )
  false to snd-mute?
  snd-volume dup 0< if drop sound-volume then
  + 0 max d# 100 min to snd-volume (snd-gain!) (snd-again)
;

: sound-mute ( -- ) snd-mute? 0= to snd-mute? (snd-gain!) (snd-again) ;

: (au-l@) ( addr -- u32 )
  dup c@ d# 24 lshift over 1+ c@ d# 16 lshift or
  over 2 + c@ 8 lshift or swap 3 + c@ or
;

: (play) ( addr len -- )
  stop-sound
  dup 18 < if 2drop ." This is not a sound file" cr exit then
  over (au-l@) 2e736e64 <> if 2drop ." This is not a sound file" cr exit then
  over + to snd-end                    ( addr )
  dup c + (au-l@) to snd-coding
  dup 10 + (au-l@) 2 rshift to snd-rate
  dup 14 + (au-l@) to snd-channels
  snd-coding 3 = if 2 else 1 then to snd-width
  snd-coding dup 1 3 between swap 1b = or 0=
  snd-rate 0= or snd-rate d# 48000 > or snd-channels 1 8 between 0= or if
    drop ." The format of this sound file is not supported" cr exit
  then
  dup 4 + (au-l@) over + to snd-pos    ( addr )
  \ The size may be missing
  8 + (au-l@) snd-end snd-pos - 2dup u> if swap then drop
  snd-pos + to snd-end
  snd-pos snd-end u>= if ." There is no sound in this file" cr exit then
  (snd-gain!)
  snd-pos to snd-start 0 to snd-out
  0 to left-1 0 to right-1 0 to snd-phase 0 to snd-left
  10 to snd-silence
  (snd-next) (snd-next)
  s" sound" open-dev dup to snd-dev 0= if
    ." There is no sound device" cr exit
  then
  ['] (snd-poll) d# 50 alarm
;

: $play ( str len -- )
  0 !load-size
  $load load-size if load-base load-size (play) then
;

: play ( "file<cr>" -- )
  linefeed parse dup 0= if
    2drop ." Usage: play <file>" cr exit
  then
  $play
;

\ Mitch Bradley's song about Open Firmware, if somebody has put it into the
\ ROM
: ofw-song ( -- )
  " cbfs-file" $find if
    " ofwsong.au" rot execute if (play) exit then
  else 2drop then
  ." There is no song in this ROM" cr
;

: mitch ( -- ) ofw-song ;

: (mitch?) ( str len -- flag )
  5 - 1+ 0 max bounds ?do
    true 5 0 do
      j i + c@ 20 or " mitch" drop i + c@ = and
    loop
    if true unloop exit then
  loop
  false
;

\ "thank you mitch", and other ways to say it
: thank ( "text<cr>" -- )
  linefeed parse (mitch?) if ofw-song else ." You are welcome." cr then
;
: thanks ( "text<cr>" -- ) thank ;

[THEN]
