\ tag: Graphical OS boot picker and firmware password lock screen
\
\ Provides an Open Firmware graphical boot picker (boot-menu / multi-boot /
\ mac-boot) with automatic block/partition/filesystem discovery and a sleek
\ dark graphical firmware password lock screen integrated with IEEE 1275
\ security-mode / security-password. Falls back cleanly to text mode on
\ serial consoles.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

fcode-version3

" boot-menu" device-name

\ ---------------------------------------------------------------------------
\ Core Forth dictionary hook resolution
\ ---------------------------------------------------------------------------

: find-xt ( str len -- xt | 0 )
  $find if exit then 2drop 0
;

" (stdout-display?)"  find-xt value stdout-disp-xt
" stdout"             find-xt value stdout-xt
" depth-bits"         find-xt value depth-bits-xt
" depth-bytes"        find-xt value depth-bytes-xt
" line-bytes"         find-xt value line-bytes-xt
" fb8-fillrect"       find-xt value fillrect-xt
" fb8-blitmask"       find-xt value blitmask-xt
" fb8-reset-screen"   find-xt value reset-scr-xt
" fb8-erase-screen"   find-xt value erase-scr-xt
" (after-gui)"        find-xt value after-gui-xt
" (rgb>pixel)"        find-xt value rgb>pix-xt
" (fb-pix24!)"        find-xt value pix24!-xt
" (romfont-8x16)"     find-xt value font16-xt
" (romfont-16x32)"    find-xt value font32-xt
" (romfont-8x8)"      find-xt value font8-xt
" find-fcode-module"  find-xt value find-mod-xt
" get-package-path"   find-xt value pkg-path-xt
" open-dev"           find-xt value open-dev-xt
" close-dev"          find-xt value close-dev-xt
" find-dev"           find-xt value find-dev-xt
" parent"             find-xt value parent-xt
" key?"               find-xt value key?-xt
" screen-direction"   find-xt value direction-xt
" turn-screen"        find-xt value turn-screen-xt
" (turn-sideways?)"   find-xt value turn-sideways-xt
" (follow-direction)" find-xt value follow-xt
" tablet-mode?"      find-xt value tablet-xt
" (to)"               find-xt value to-xt
" line#"              find-xt value line#-xt
" column#"            find-xt value col#-xt
" security-password"  find-xt value sec-pw-xt
" security-verified?" find-xt value sec-ver-xt
" (inc-badlogins)"    find-xt value inc-bad-xt
" comp-nocase"        find-xt value comp-nc-xt
" (efi-boot)"         find-xt value efi-boot-xt
" probe-usb"          find-xt value probe-usb-xt
" (boot-choice)"      find-xt value boot-choice-xt
" (boot-default)"     find-xt value boot-default-xt
" auto-boot-timeout"  find-xt value boot-timeout-xt
" boot-device"        find-xt value boot-device-xt
" netboot-url"        find-xt value netboot-url-xt
" (attended)"         find-xt value attended-xt
" wifi-network"       find-xt value wifi-network-xt
" wifi-count"         find-xt value wifi-count-xt
" (wifi-look)"        find-xt value wifi-look-xt
" (wifi-row)"         find-xt value wifi-row-xt
" (wifi-usable?)"     find-xt value wifi-usable-xt
" (wifi-join)"        find-xt value wifi-join-xt
" (wifi-error$)"      find-xt value wifi-error-xt

: disp-ih ( -- ih )
  stdout-xt ?dup if execute @ else 0 then
;

: disp-depth ( -- bits )
  depth-bits-xt ?dup if execute else 0 then
;

: disp-dbytes ( -- bytes )
  depth-bytes-xt ?dup if execute else 1 then
;

: disp-stride ( -- bytes )
  line-bytes-xt ?dup if execute else 0 then
;

: has-key? ( -- flag )
  key?-xt ?dup if execute else false then
;

: gui-ready? ( -- flag )
  stdout-disp-xt ?dup 0= if false exit then
  execute 0= if false exit then
  frame-buffer-adr 0= if false exit then
  disp-ih 0= if false exit then
  disp-depth d# 8 < if false exit then
  screen-width d# 320 >= screen-height d# 200 >= and
;

: be-w@ ( addr -- u16 )
  dup c@ d# 8 lshift swap 1+ c@ or
;

: be-l@ ( addr -- u32 )
  dup be-w@ d# 16 lshift swap d# 2 + be-w@ or
;

: $= ( a1 l1 a2 l2 -- eq? )
  rot over <> if 2drop drop false exit then
  comp 0=
;

: $ieq= ( a1 l1 a2 l2 -- eq? )
  rot over <> if 2drop drop false exit then
  dup 0= if 2drop drop true exit then
  comp-nc-xt ?dup if execute 0= else comp 0= then
;

: lower-ch ( ch -- ch' )
  dup h# 41 h# 5a between if h# 20 + then
;

\ Case-insensitive substring search
: $icontains? ( hay-a hay-l ndl-a ndl-l -- flag )
  dup 0<= if 2drop 2drop true exit then
  2 pick over < if 2drop 2drop false exit then
  \ ( hay-a hay-l ndl-a ndl-l )
  2 pick over - 1+ 0 do
    true
    over 0 do
      \ outer j is haystack offset, inner i is needle offset
      4 pick j + i + c@ lower-ch
      3 pick i + c@ lower-ch <> if
        drop false leave
      then
    loop
    if 2drop 2drop true unloop exit then
  loop
  2drop 2drop false
;

\ ---------------------------------------------------------------------------
\ UI Palette (indices 16..31) + Embedded OBIC Icon Pack (indices 32..191)
\ ---------------------------------------------------------------------------

d# 16 constant COL-BG          \ #b8b8b8 modern neutral light-gray canvas
d# 17 constant COL-CARD        \ #c6c6c8 subtle selected card fill
d# 18 constant COL-BORDER      \ #ffffff crisp white selection border / arrow
d# 19 constant COL-SHADOW      \ #9a9a9e subtle outer rim / divider
d# 20 constant COL-TEXT        \ #1c1c1e crisp primary label text
d# 21 constant COL-SUBTEXT     \ #4c4c50 secondary path / fstype caption
d# 22 constant COL-HINT        \ #5c5c60 bottom shortcut hint text
d# 23 constant COL-ARROW-BG    \ #a4a4a8 circular up-arrow button fill
d# 24 constant COL-LOCK-BG     \ #000000 pure black firmware lock screen
d# 25 constant COL-PILL-BG     \ #323234 dark charcoal rounded pill input
d# 26 constant COL-PILL-RIM    \ #58585c subtle pill outline & submit circle
d# 27 constant COL-PILL-ERR    \ #d94848 red error outline on bad password
d# 28 constant COL-BULLET      \ #e8e8ec bright password bullet & arrow fg
d# 29 constant COL-LOCK-SUB    \ #707074 subtle muted lock screen caption
d# 30 constant COL-LOCK-ERR    \ #e86060 error caption on wrong password
d# 31 constant COL-PILL-OK     \ #74c476 subtle unlock confirmation ring

d# 240 constant COL-PTR         \ three colors of the mouse pointer
d# 243 constant COL-BATT-OK     \ #2e9e3c level of a full battery
d# 244 constant COL-PANEL       \ #d4d4d6 rows of the setup screen
d# 245 constant COL-ROW-SEL     \ #eeeef0 the selected row
d# 246 constant COL-LOG-ERR     \ #b02020 errors in the log
d# 247 constant COL-LOG-WARN    \ #8a5200 warnings in the log
d# 248 constant COL-DIM         \ #98989c what cannot be changed now

\ Icon IDs matching packages/boot-icons.bin (64x64 hardware media + overlays)
0  constant ICON-HDD
1  constant ICON-CDROM
2  constant ICON-USB
3  constant ICON-NET
4  constant ICON-SHELL
5  constant ICON-LOCK

\ 24x24 corner circular OS badge overlay IDs (0 = none)
0  constant BADGE-NONE
6  constant BADGE-EFI
7  constant BADGE-LINUX
8  constant BADGE-MACOS
9  constant BADGE-BSD
10 constant BADGE-WIN
11 constant ICON-WIFI
12 constant ICON-SETUP
13 constant ICON-STARTUP               \ the pages of the setup screen

\ 16 UI palette entries (R, G, B triples for indices 16..31)
create ui-theme-rgb
  d# 184 c, d# 184 c, d# 184 c,  \ 16 COL-BG
  d# 198 c, d# 198 c, d# 200 c,  \ 17 COL-CARD
  d# 255 c, d# 255 c, d# 255 c,  \ 18 COL-BORDER
  d# 154 c, d# 154 c, d# 158 c,  \ 19 COL-SHADOW
  d# 28  c, d# 28  c, d# 30  c,  \ 20 COL-TEXT
  d# 76  c, d# 76  c, d# 80  c,  \ 21 COL-SUBTEXT
  d# 92  c, d# 92  c, d# 96  c,  \ 22 COL-HINT
  d# 164 c, d# 164 c, d# 168 c,  \ 23 COL-ARROW-BG
  d# 0   c, d# 0   c, d# 0   c,  \ 24 COL-LOCK-BG
  d# 50  c, d# 50  c, d# 52  c,  \ 25 COL-PILL-BG
  d# 88  c, d# 88  c, d# 92  c,  \ 26 COL-PILL-RIM
  d# 217 c, d# 72  c, d# 72  c,  \ 27 COL-PILL-ERR
  d# 232 c, d# 232 c, d# 236 c,  \ 28 COL-BULLET
  d# 112 c, d# 112 c, d# 116 c,  \ 29 COL-LOCK-SUB
  d# 232 c, d# 96  c, d# 96  c,  \ 30 COL-LOCK-ERR
  d# 116 c, d# 196 c, d# 118 c,  \ 31 COL-PILL-OK

create batt-ok-rgb                     \ and the colors behind it
  d#  46 c, d# 158 c, d#  60 c,
  d# 212 c, d# 212 c, d# 214 c,
  d# 238 c, d# 238 c, d# 240 c,
  d# 176 c, d#  32 c, d#  32 c,
  d# 138 c, d#  82 c, d#   0 c,
  d# 152 c, d# 152 c, d# 156 c,

\ Runtime graphics state (allocated on enter, freed on leave)
0 value saved-pal       \ 768 bytes (256 * 3)
0 value cur-pal         \ 768 bytes (256 * 3)
0 value pix-lut         \ 256 cells (native pixel values)
0 value icon-idx-buf    \ 64*64 bytes (decoded palette indices)
0 value icon-pix-buf    \ 64*64*4 bytes (native pixel blit buffer)
0 value icon-pix-size   \ its real size
0 value icon-big-buf    \ 128*128 bytes (indices of a large icon)

\ Parsed OBIC icon pack metadata
0 value obic-addr
0 value obic-len
0 value obic-w
0 value obic-h
0 value obic-cnt
0 value obic-ncol
0 value obic-base
0 value obic-pal
0 value obic-offs
false value obic-ok?

\ Active font for UI text rendering
0 value ui-font
0 value ui-large-font                  \ or 0
0 value ui-fw
0 value ui-fh

\ On a screen with many pixels, the picker is drawn twice as large
1 value ui-max-scale
1 value ui-scale

: px ( n -- n' ) ui-scale * ;

: ui-set-scale ( n -- )
  ui-fw ui-scale / over * to ui-fw
  ui-fh ui-scale / over * to ui-fh
  to ui-scale
;

: load-obic-info ( -- )
  false to obic-ok?
  find-mod-xt 0= if exit then
  " boot-icons" find-mod-xt execute 0= if exit then
  dup d# 12 < if 2drop exit then
  to obic-len to obic-addr
  obic-addr c@ h# 4f =
  obic-addr 1+ c@ h# 42 = and
  obic-addr d# 2 + c@ h# 49 = and
  obic-addr d# 3 + c@ h# 43 = and 0= if exit then
  obic-addr d# 4 + be-w@ to obic-w
  obic-addr d# 6 + be-w@ to obic-h
  obic-addr d# 8 + c@ to obic-cnt
  obic-addr d# 9 + c@ to obic-ncol
  obic-addr d# 10 + c@ to obic-base
  obic-w d# 64 <> obic-h d# 64 <> or if exit then
  obic-cnt 0<= obic-ncol 0<= or if exit then
  obic-base d# 16 < obic-base obic-ncol + d# 255 > or if exit then
  d# 12 obic-ncol d# 3 * + obic-cnt d# 4 * + obic-len > if exit then
  obic-addr d# 12 + to obic-pal
  obic-pal obic-ncol d# 3 * + to obic-offs
  true to obic-ok?
;

: ui-select-font ( -- )
  screen-height d# 400 >= font16-xt 0<> and if
    font16-xt execute to ui-font
    d# 8 to ui-fw
    d# 16 to ui-fh
  else
    font8-xt ?dup if execute else 0 then to ui-font
    d# 8 to ui-fw
    d# 8 to ui-fh
  then
  1 to ui-scale
  font32-xt ?dup if execute else 0 then to ui-large-font
  screen-width screen-height max d# 1600 >= ui-fh d# 16 = and
  ui-large-font 0<> and if 2 else 1 then
  to ui-max-scale
;



: ui-build-lut ( -- )
  pix-lut 0= cur-pal 0= or if exit then
  d# 256 0 do
    disp-depth d# 8 = if
      i
    else
      cur-pal i d# 3 * +
      dup c@ over 1+ c@ rot d# 2 + c@
      rgb>pix-xt ?dup if execute else 2drop drop 0 then
    then
    pix-lut i cells + !
  loop
;

: ui-enter-gui ( -- ok? )
  gui-ready? 0= if false exit then
  load-obic-info
  ui-select-font

  d# 768 alloc-mem dup 0= if exit then to saved-pal
  d# 768 alloc-mem dup 0= if
    saved-pal d# 768 free-mem 0 to saved-pal exit
  then to cur-pal
  d# 256 cells alloc-mem dup 0= if
    cur-pal d# 768 free-mem 0 to cur-pal
    saved-pal d# 768 free-mem 0 to saved-pal exit
  then to pix-lut
  d# 4096 alloc-mem dup 0= if
    pix-lut d# 256 cells free-mem 0 to pix-lut
    cur-pal d# 768 free-mem 0 to cur-pal
    saved-pal d# 768 free-mem 0 to saved-pal exit
  then to icon-idx-buf
  d# 16384 ui-max-scale dup * * to icon-pix-size
  icon-pix-size alloc-mem dup 0= if
    icon-idx-buf d# 4096 free-mem 0 to icon-idx-buf
    pix-lut d# 256 cells free-mem 0 to pix-lut
    cur-pal d# 768 free-mem 0 to cur-pal
    saved-pal d# 768 free-mem 0 to saved-pal exit
  then to icon-pix-buf
  ui-max-scale 1 > if
    d# 16384 alloc-mem dup to icon-big-buf
    0= if 1 to ui-max-scale then
  then

  \ Snapshot active 256-color palette so we restore console cleanly on exit
  saved-pal 0 d# 256 " get-colors" disp-ih $call-method
  saved-pal cur-pal d# 768 move

  \ Install UI theme colors [16..31]
  ui-theme-rgb cur-pal d# 16 d# 3 * + d# 16 d# 3 * move
  ui-theme-rgb d# 16 d# 16 " set-colors" disp-ih $call-method

  batt-ok-rgb cur-pal COL-BATT-OK d# 3 * + d# 18 move
  batt-ok-rgb COL-BATT-OK 6 " set-colors" disp-ih $call-method

  \ Install OBIC icon palette [obic-base .. obic-base + obic-ncol - 1]
  obic-ok? if
    obic-pal cur-pal obic-base d# 3 * + obic-ncol d# 3 * move
    obic-pal obic-base obic-ncol " set-colors" disp-ih $call-method
  then

  ui-build-lut
  true
;

: ui-free-gui ( -- )
  saved-pal ?dup if
    0 d# 256 " set-colors" disp-ih $call-method
    saved-pal d# 768 free-mem 0 to saved-pal
  then
  cur-pal      ?dup if d# 768 free-mem 0 to cur-pal then
  pix-lut      ?dup if d# 256 cells free-mem 0 to pix-lut then
  icon-idx-buf ?dup if d# 4096 free-mem 0 to icon-idx-buf then
  icon-pix-buf ?dup if icon-pix-size free-mem 0 to icon-pix-buf then
  icon-big-buf ?dup if d# 16384 free-mem 0 to icon-big-buf then

  reset-scr-xt ?dup if execute then
  line#-xt ?dup if 0 swap to-xt ?dup if execute else 2drop then then
  col#-xt  ?dup if 0 swap to-xt ?dup if execute else 2drop then then
;

: ui-leave-gui ( -- )
  ui-free-gui
  erase-scr-xt ?dup if execute then
  after-gui-xt ?dup if execute then
;

\ ---------------------------------------------------------------------------
\ 2D Drawing Primitives (8 / 15 / 16 / 24 / 32 bpp)
\ ---------------------------------------------------------------------------

\ Integer square root: floor(sqrt(n)), exact for all small UI radii
: isqrt ( n -- root )
  dup 0<= if drop 0 exit then
  0
  begin
    1+ dup dup * 2 pick >
  until
  1- nip
;

\ Clipped solid rectangle fill using palette index
0 value ur-col
0 value ur-x
0 value ur-y
0 value ur-w
0 value ur-h

: ui-rect ( col x y w h -- )
  fillrect-xt 0= if 2drop 2drop drop exit then
  to ur-h to ur-w to ur-y to ur-x to ur-col
  ur-x 0< if
    ur-w ur-x + to ur-w
    0 to ur-x
  then
  ur-y 0< if
    ur-h ur-y + to ur-h
    0 to ur-y
  then
  ur-w 0<= ur-h 0<= or if exit then
  ur-x screen-width >= ur-y screen-height >= or if exit then
  ur-w screen-width ur-x - min to ur-w
  ur-h screen-height ur-y - min to ur-h
  ur-w 0<= ur-h 0<= or if exit then
  ur-col ur-x ur-y ur-w ur-h fillrect-xt execute
;

\ Horizontal span (clipped to left/right screen edges)
: ui-hline ( col x y w -- )
  dup 0<= if 2drop 2drop exit then
  over 0< 2 pick screen-height >= or if 2drop 2drop exit then
  2 pick 0< if
    2 pick +                           \ w' = w + x
    dup 0<= if 2drop 2drop exit then
    rot drop 0 -rot                    \ x' = 0
  then
  2 pick screen-width >= if 2drop 2drop exit then
  screen-width 3 pick - min
  1 ui-rect
;

\ Half-width of circle of radius r at vertical offset dy (0 <= |dy| <= r)
: circle-dx ( r dy -- dx )
  dup * swap dup * swap -
  dup 0< if drop 0 exit then
  isqrt
;

\ Filled circle centered at (cx, cy) with radius r
0 value ci-col
0 value ci-cx
0 value ci-cy
0 value ci-r
0 value ci-dx
0 value ci-di

: ui-fill-circle ( col cx cy r -- )
  to ci-r to ci-cy to ci-cx to ci-col
  ci-r 0< if exit then
  ci-r 1+ ci-r negate do
    ci-r i circle-dx to ci-dx
    ci-col
    ci-cx ci-dx -
    ci-cy i +
    ci-dx d# 2 * 1+
    ui-hline
  loop
;

\ Crisp stroked circle ring (outer radius r, stroke thickness t)
0 value sr-ri

: ui-stroke-circle ( col cx cy r thick -- )
  over swap - 0 max to sr-ri
  to ci-r to ci-cy to ci-cx to ci-col
  ci-r 1+ ci-r negate do
    ci-r i circle-dx to ci-dx
    i abs sr-ri < if
      sr-ri i circle-dx to ci-di
      ci-dx ci-di > if
        \ Left arc segment: [cx - dx .. cx - di]
        ci-col ci-cx ci-dx - ci-cy i + ci-dx ci-di - 1+ ui-hline
        \ Right arc segment: [cx + di .. cx + dx]
        ci-col ci-cx ci-di + ci-cy i + ci-dx ci-di - 1+ ui-hline
      then
    else
      \ Top/bottom solid cap rows
      ci-col ci-cx ci-dx - ci-cy i + ci-dx d# 2 * 1+ ui-hline
    then
  loop
;

\ Filled rounded rectangle
0 value rr-col
0 value rr-x
0 value rr-y
0 value rr-w
0 value rr-h
0 value rr-r
0 value rr-in

: ui-fill-rrect ( col x y w h r -- )
  to rr-r to rr-h to rr-w to rr-y to rr-x to rr-col
  rr-w 0<= rr-h 0<= or if exit then
  rr-r rr-w 2/ min rr-h 2/ min 0 max to rr-r
  \ Middle solid band
  rr-h rr-r d# 2 * > if
    rr-col rr-x rr-y rr-r + rr-w rr-h rr-r d# 2 * - ui-rect
  then
  \ Top & bottom rounded corner caps
  rr-r 0 ?do
    rr-r rr-r i - circle-dx
    rr-r swap - to rr-in
    \ Top scanline at y + i
    rr-col rr-x rr-in + rr-y i + rr-w rr-in d# 2 * - ui-hline
    \ Bottom scanline at y + h - 1 - i
    rr-col rr-x rr-in + rr-y rr-h + 1- i - rr-w rr-in d# 2 * - ui-hline
  loop
;

0 value cr-bcol
0 value cr-fcol
0 value cr-x
0 value cr-y
0 value cr-w
0 value cr-h
0 value cr-r
0 value cr-t

: ui-bordered-rrect ( bcol fcol x y w h r thick -- )
  to cr-t to cr-r to cr-h to cr-w to cr-y to cr-x to cr-fcol to cr-bcol
  cr-bcol cr-x cr-y cr-w cr-h cr-r ui-fill-rrect
  cr-fcol
  cr-x cr-t +
  cr-y cr-t +
  cr-w cr-t d# 2 * -
  cr-h cr-t d# 2 * -
  cr-r cr-t - 0 max
  ui-fill-rrect
;

\ Circular up-arrow indicator (modern macOS/OpenCore style) below active tile
0 value ar-cx
0 value ar-cy

: ui-draw-up-arrow ( cx cy -- )
  to ar-cy to ar-cx
  COL-ARROW-BG ar-cx ar-cy d# 13 px ui-fill-circle
  COL-BORDER   ar-cx ar-cy d# 13 px 2 px ui-stroke-circle
  \ Crisp white vertical stem (2px wide)
  COL-BORDER ar-cx 1 px - ar-cy 4 px - 2 px d# 11 px ui-rect
  \ Crisp white triangular chevron arrowhead pointing up
  6 px 0 do
    COL-BORDER
    ar-cx i -
    ar-cy 6 px - i +
    i d# 2 * 1+
    ui-hline
  loop
;

\ Circular right-arrow submit icon inside right end of password pill
: ui-draw-right-arrow ( cx cy fg bg rim -- )
  >r >r >r to ar-cy to ar-cx
  r> r> r>                             ( fg bg rim )
  rot >r                               ( bg rim  R: fg )
  swap ar-cx ar-cy 9 px ui-fill-circle
  ar-cx ar-cy 9 px 1 px ui-stroke-circle
  r>                                   ( fg )
  \ Horizontal shaft
  dup ar-cx 4 px - ar-cy 8 px 1 px ui-rect
  \ Arrowhead chevron pointing right
  4 px 0 do
    dup ar-cx 4 px + i - ar-cy i - 1 px ui-hline
    dup ar-cx 4 px + i - ar-cy i + 1 px ui-hline
  loop
  drop
;

\ Draw a single ROM-font character at arbitrary pixel (x, y)
0 value ch-fg
0 value ch-bg

: ui-draw-char ( ch x y fg bg -- )
  to ch-bg to ch-fg
  ui-font 0= blitmask-xt 0= or if 2drop drop exit then
  dup 0< over ui-fh + screen-height > or if 2drop drop exit then
  over 0< 2 pick ui-fw + screen-width > or if 2drop drop exit then
  disp-stride * frame-buffer-adr +
  swap disp-dbytes * +                 ( ch fbaddr )
  swap h# ff and ui-fh * ui-scale *    ( fbaddr offset )
  ui-scale 1 > if ui-large-font else ui-font then +  ( fbaddr glyph )
  ui-fw ui-fh ch-fg ch-bg              ( fbaddr glyph w h fg bg )
  blitmask-xt execute
;

\ Draw text string at pixel (x, y)
0 value tx-x
0 value tx-y
0 value tx-fg
0 value tx-bg

: ui-draw-text ( str len x y fg bg -- )
  to tx-bg to tx-fg to tx-y to tx-x
  bounds ?do
    i c@ tx-x tx-y tx-fg tx-bg ui-draw-char
    tx-x ui-fw + to tx-x
  loop
;

\ Draw horizontally centered text at (cx, y)
: ui-draw-text-center ( str len cx y fg bg -- )
  >r >r >r                             ( str len cx  R: bg fg y )
  over ui-fw * 2/ -                    ( str len x )
  r> r> r>
  ui-draw-text
;

\ ---------------------------------------------------------------------------
\ OBIC PackBits RLE Icon Decoder & Blitter
\ ---------------------------------------------------------------------------

0 value dec-src
0 value dec-end
0 value dec-dst
0 value dec-rem

: obic-decode-icon ( icon# -- ok? )
  obic-ok? 0= icon-idx-buf 0= or if drop false exit then
  dup 0< over obic-cnt >= or if drop false exit then
  d# 4 * obic-offs + be-l@
  obic-addr + to dec-src
  obic-addr obic-len + to dec-end
  icon-idx-buf to dec-dst
  d# 4096 to dec-rem

  begin dec-rem 0> dec-src dec-end u< and while
    dec-src c@
    dec-src 1+ to dec-src
    dup h# 80 < if
      1+ dec-rem min                   ( count )
      dec-src over + dec-end u> if drop false exit then
      dec-src dec-dst 2 pick move
      dup dec-src + to dec-src
      dup dec-dst + to dec-dst
      dec-rem swap - to dec-rem
    else
      d# 257 swap - dec-rem min        ( count )
      dec-src dec-end u>= if drop false exit then
      dec-src c@
      dec-src 1+ to dec-src            ( count val )
      dec-dst 2 pick rot fill
      dup dec-dst + to dec-dst
      dec-rem swap - to dec-rem
    then
  repeat
  dec-rem 0=
;

\ Overlay a corner OS badge (icon# 6..10) onto icon-idx-buf where non-zero
: obic-overlay-badge ( badge# -- )
  dup 0<= if drop exit then
  obic-ok? 0= icon-idx-buf 0= or if drop exit then
  dup obic-cnt >= if drop exit then
  d# 4 * obic-offs + be-l@
  obic-addr + to dec-src
  obic-addr obic-len + to dec-end
  icon-idx-buf to dec-dst
  d# 4096 to dec-rem

  begin dec-rem 0> dec-src dec-end u< and while
    dec-src c@
    dec-src 1+ to dec-src
    dup h# 80 < if
      1+ dec-rem min                   ( count )
      dec-src over + dec-end u> if drop exit then
      dup 0 ?do
        dec-src i + c@ ?dup if
          dec-dst i + c!
        then
      loop
      dup dec-src + to dec-src
      dup dec-dst + to dec-dst
      dec-rem swap - to dec-rem
    else
      d# 257 swap - dec-rem min        ( count )
      dec-src dec-end u>= if drop exit then
      dec-src c@
      dec-src 1+ to dec-src            ( count val )
      ?dup if
        dec-dst 2 pick rot fill
      then
      dup dec-dst + to dec-dst
      dec-rem swap - to dec-rem
    then
  repeat
;

\ Blit decoded 64x64 hardware icon + optional corner OS badge at (x, y)
0 value ic-bg
0 value ic-x
0 value ic-y
0 value ic-badge
0 value ic-idx
0 value ic-size

: enlarge-icon ( -- )
  d# 64 0 do
    icon-idx-buf i 6 lshift +
    icon-big-buf i 8 lshift +          ( from to )
    dup >r
    d# 64 0 do
      over i + c@ 2dup swap c! over 1+ c! 2 +
    loop
    2drop
    r> dup d# 128 + d# 128 move
  loop
;

: ui-draw-icon ( icon# badge# x y bg-col -- )
  to ic-bg to ic-y to ic-x to ic-badge
  obic-decode-icon 0= if exit then
  ic-badge obic-overlay-badge
  icon-pix-buf 0= pix-lut 0= or if exit then

  icon-idx-buf to ic-idx  d# 64 to ic-size
  ui-scale 1 > if
    enlarge-icon
    icon-big-buf to ic-idx  d# 128 to ic-size
  then

  \ Replace transparent pixels (0) with bg-col and expand to native bpp
  icon-pix-buf
  disp-depth case
    d# 8 of
      ic-idx ic-size dup * bounds do
        i c@ ?dup 0= if ic-bg then
        over c! 1+
      loop
    endof
    d# 15 of
      ic-idx ic-size dup * bounds do
        i c@ ?dup 0= if ic-bg then
        cells pix-lut + @ over w! d# 2 +
      loop
    endof
    d# 16 of
      ic-idx ic-size dup * bounds do
        i c@ ?dup 0= if ic-bg then
        cells pix-lut + @ over w! d# 2 +
      loop
    endof
    d# 24 of
      ic-idx ic-size dup * bounds do
        i c@ ?dup 0= if ic-bg then
        cells pix-lut + @ over pix24!-xt execute d# 3 +
      loop
    endof
    d# 32 of
      ic-idx ic-size dup * bounds do
        i c@ ?dup 0= if ic-bg then
        cells pix-lut + @ over l! d# 4 +
      loop
    endof
  endcase
  drop
  icon-pix-buf ic-x ic-y ic-size dup " draw-rectangle" disp-ih $call-method
;

\ ---------------------------------------------------------------------------
\ Keyboard Input Decoder (ANSI CSI arrows, F12, Escape, Enter, Backspace)
\ ---------------------------------------------------------------------------

h# 101 constant KEY-UP
h# 102 constant KEY-DOWN
h# 103 constant KEY-RIGHT
h# 104 constant KEY-LEFT
h# 105 constant KEY-F12
h# 106 constant KEY-ESC
h# 107 constant KEY-ENTER
h# 108 constant KEY-BS
h# 109 constant KEY-PICK       \ mouse click on another entry
h# 10b constant KEY-NETWORKS   \ click on the button for networks
h# 10a constant KEY-RESCAN     \ a USB device was plugged in or removed
h# 10c constant KEY-TURNED     \ the picture has another size

: wait-next-key? ( -- flag )
  d# 6 0 do
    has-key? if true unloop exit then
    d# 4 ms
  loop
  false
;

: read-csi-key ( -- kcode )
  wait-next-key? 0= if KEY-ESC exit then
  key case
    h# 41 of KEY-UP    exit endof      \ A
    h# 42 of KEY-DOWN  exit endof      \ B
    h# 43 of KEY-RIGHT exit endof      \ C
    h# 44 of KEY-LEFT  exit endof      \ D
    h# 32 of                           \ 2 4 ~ (F12)
      wait-next-key? if
        key h# 34 = if
          wait-next-key? if key drop then
          KEY-F12 exit
        then
      then
      0 exit
    endof
  endcase
  \ Drain remaining CSI bytes until final 0x40..0x7e
  begin
    wait-next-key?
  while
    key h# 40 h# 7e between if 0 exit then
  repeat
  0
;

: read-ui-key ( -- kcode )
  key case
    h# 0d of KEY-ENTER exit endof
    h# 0a of KEY-ENTER exit endof
    h# 08 of KEY-BS    exit endof
    h# 7f of KEY-BS    exit endof
    h# 1b of
      wait-next-key? 0= if KEY-ESC exit then
      key case
        h# 5b of read-csi-key exit endof  \ ESC [
        h# 4f of                          \ ESC O
          wait-next-key? 0= if KEY-ESC exit then
          key case
            h# 41 of KEY-UP    exit endof
            h# 42 of KEY-DOWN  exit endof
            h# 43 of KEY-RIGHT exit endof
            h# 44 of KEY-LEFT  exit endof
          endcase
          0 exit
        endof
      endcase
      KEY-ESC exit
    endof
    dup                                \ preserve unmatched ASCII char across endcase
  endcase
;

\ ---------------------------------------------------------------------------
\ Graphical Firmware Password Lock Screen
\ ---------------------------------------------------------------------------

d# 64 constant PW-MAX
PW-MAX buffer: gui-pw-buf
0 value gui-pw-len
0 value lock-cx
0 value lock-cy
0 value pill-x
0 value pill-y
: PILL-W ( -- n ) d# 204 px ;
: PILL-H ( -- n ) d# 28 px ;
: PILL-R ( -- n ) d# 14 px ;

0 value pw-px
0 value pw-rim
COL-LOCK-BG value pill-canvas          \ behind the field

: draw-pw-pill ( x-off rim-col -- )
  to pw-rim
  pill-x + to pw-px
  \ Erase a wider band, so that shaking leaves nothing behind
  pill-canvas pill-x d# 10 px - pill-y 2 px - PILL-W d# 20 px + PILL-H 4 px + ui-rect
  \ Draw bordered rounded pill box (crisp outline)
  pw-rim COL-PILL-BG pw-px pill-y PILL-W PILL-H PILL-R 1 px ui-bordered-rrect
  \ Draw circular right-arrow submit badge inside right end of pill
  pw-px PILL-W + d# 15 px - pill-y PILL-H 2/ +
  COL-BULLET COL-PILL-BG pw-rim ui-draw-right-arrow
  \ Draw masked bullet dots for entered password characters
  gui-pw-len d# 16 min 0 ?do
    COL-BULLET
    pw-px d# 16 px + i d# 10 px * +
    pill-y PILL-H 2/ +
    3 px
    ui-fill-circle
  loop
;

: shake-pw-pill ( -- )
  -6 px COL-PILL-ERR draw-pw-pill d# 28 ms
   6 px COL-PILL-ERR draw-pw-pill d# 28 ms
  -4 px COL-PILL-ERR draw-pw-pill d# 28 ms
   4 px COL-PILL-ERR draw-pw-pill d# 28 ms
   0 COL-PILL-ERR draw-pw-pill
;

: draw-lock-canvas ( demo? -- )
  ui-max-scale ui-set-scale
  screen-width 2/ to lock-cx
  screen-height 2/ to lock-cy
  lock-cx PILL-W 2/ - to pill-x
  lock-cy d# 32 px + to pill-y

  \ Pure black background
  COL-LOCK-BG 0 0 screen-width screen-height ui-rect

  \ Centered anti-aliased padlock icon
  ICON-LOCK BADGE-NONE lock-cx d# 32 px - lock-cy d# 56 px - COL-LOCK-BG ui-draw-icon

  \ Password pill input
  0 COL-PILL-RIM draw-pw-pill

  \ Subtle optional caption in demo mode (no firmware password set)
  if
    " Enter password (demo mode - press Enter or Esc)"
    lock-cx pill-y d# 46 px + COL-LOCK-SUB COL-LOCK-BG ui-draw-text-center
  then
;

: cur-sec-password ( -- str len )
  sec-pw-xt ?dup if execute else 0 0 then
;

0 value pw-strict?

: run-password-screen ( strict? -- ok? )
  to pw-strict?
  ui-enter-gui 0= if false exit then
  0 to gui-pw-len
  gui-pw-buf PW-MAX 0 fill
  pw-strict? 0= cur-sec-password nip 0= and
  draw-lock-canvas
  pw-strict? 0= cur-sec-password nip 0<> and if
    " Enter Done   Esc Cancel"
    screen-width 2/ screen-height ui-fh - 8 px - COL-LOCK-SUB COL-LOCK-BG
    ui-draw-text-center
  then

  begin
    read-ui-key case
      KEY-ENTER of
        cur-sec-password nip 0= if
          \ No password set: allow exit in preview/demo mode
          0 COL-PILL-OK draw-pw-pill d# 80 ms
          gui-pw-buf PW-MAX 0 fill
          0 to gui-pw-len
          ui-leave-gui true exit
        then
        gui-pw-buf gui-pw-len cur-sec-password $= if
          0 COL-PILL-OK draw-pw-pill d# 80 ms
          gui-pw-buf PW-MAX 0 fill
          0 to gui-pw-len
          sec-ver-xt ?dup if
            true swap to-xt ?dup if execute else 2drop then
          then
          ui-leave-gui true exit
        then
        \ Wrong password: clear buffer, increment bad logins, shake pill
        gui-pw-buf PW-MAX 0 fill
        0 to gui-pw-len
        inc-bad-xt ?dup if execute then
        shake-pw-pill
        " Incorrect password"
        lock-cx pill-y d# 46 px + COL-LOCK-ERR COL-LOCK-BG ui-draw-text-center
      endof
      KEY-BS of
        gui-pw-len 0> if
          gui-pw-len 1- to gui-pw-len
          0 gui-pw-buf gui-pw-len + c!
          0 COL-PILL-RIM draw-pw-pill
        then
      endof
      KEY-ESC of
        pw-strict? 0= if
          gui-pw-buf PW-MAX 0 fill
          0 to gui-pw-len
          ui-leave-gui false exit
        then
      endof
      dup h# 20 h# 7e between if
        gui-pw-len PW-MAX < if
          dup gui-pw-buf gui-pw-len + c!
          gui-pw-len 1+ to gui-pw-len
          \ Clear any previous error text
          COL-LOCK-BG 0 pill-y d# 44 px + screen-width ui-fh 4 px + ui-rect
          0 COL-PILL-RIM draw-pw-pill
        then
      then
    endcase
  again
;

\ ---------------------------------------------------------------------------
\ Boot Volume Discovery Engine
\ ---------------------------------------------------------------------------

d# 16  constant MAX-ENTRIES
d# 192 constant ENT-PATH-MAX
d# 32  constant ENT-LBL-MAX
d# 24  constant ENT-SUB-MAX

\ Entry record layout (296 bytes per slot, 8-byte aligned fields)
0   constant E-PATH
192 constant E-PLEN
200 constant E-LBL
232 constant E-LLEN
240 constant E-SUB
264 constant E-SLEN
272 constant E-ICON
280 constant E-BADGE
288 constant E-FLAGS
296 constant ENT-STRIDE

1 constant FLAG-SHELL
2 constant FLAG-EJECT
4 constant FLAG-NET
8 constant FLAG-EFI
h# 10 constant FLAG-ROOT                \ holds a system, but no boot loader for UEFI
h# 40 constant FLAG-WIFI
h# 20 constant FLAG-RAW                 \ no file system that we know
h# 80 constant FLAG-SETUP
h# 100 constant FLAG-WEB                \ from the internet
h# 200 constant FLAG-ANDROID            \ Android boot partitions

0 constant MEDIA-HDD
1 constant MEDIA-CD
2 constant MEDIA-USB

0 value entries-buf
0 value num-entries
0 value cur-sel
0 value scroll-off

d# 256 buffer: probe-buf
0 value probe-len

: ent-addr ( idx -- addr )
  ENT-STRIDE * entries-buf +
;

: ent-path ( idx -- str len )
  ent-addr dup E-PATH + swap E-PLEN + @
;

: ent-label ( idx -- str len )
  ent-addr dup E-LBL + swap E-LLEN + @
;

: ent-sub ( idx -- str len )
  ent-addr dup E-SUB + swap E-SLEN + @
;

: ent-icon ( idx -- icon# )
  ent-addr E-ICON + @
;

: ent-badge ( idx -- badge# )
  ent-addr E-BADGE + @
;

: ent-flags ( idx -- flags )
  ent-addr E-FLAGS + @
;

: set-label ( str len idx -- )
  ent-addr >r ENT-LBL-MAX 1- min dup r@ E-LLEN + ! r> E-LBL + swap move
;

: trim-str ( str len -- str' len' )
  begin dup 0> if over c@ bl <= else false then while
    1- swap 1+ swap
  repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while
    1-
  repeat
;

0 value ae-flags
0 value ae-badge
0 value ae-icon

: add-entry ( path-a path-l lbl-a lbl-l sub-a sub-l icon badge flags -- )
  to ae-flags to ae-badge to ae-icon
  num-entries MAX-ENTRIES >= if
    2drop 2drop 2drop exit
  then
  num-entries ent-addr >r
  r@ ENT-STRIDE 0 fill
  ae-flags r@ E-FLAGS + !
  ae-badge r@ E-BADGE + !
  ae-icon  r@ E-ICON + !
  ENT-SUB-MAX 1- min dup r@ E-SLEN + !
  r@ E-SUB + swap move
  ENT-LBL-MAX 1- min dup r@ E-LLEN + !
  r@ E-LBL + swap move
  ENT-PATH-MAX 1- min dup r@ E-PLEN + !
  r@ E-PATH + swap move
  r> drop
  num-entries 1+ to num-entries
;

: safe-open-dev ( str len -- ih | 0 )
  open-dev-xt 0= if 2drop 0 exit then
  open-dev-xt catch if 2drop 0 then
;

: safe-close-dev ( ih -- )
  ?dup 0= if exit then
  close-dev-xt ?dup if catch if drop then else drop then
;

: probe-reset ( -- )
  0 to probe-len
;

: probe-cat ( str len -- )
  d# 250 probe-len - min dup 0<= if 2drop exit then
  dup >r probe-buf probe-len + swap move
  probe-len r> + to probe-len
;

: probe-cat-num ( n -- )
  dup d# 10 >= if
    dup d# 10 / recurse
    d# 10 mod
  then
  h# 30 + probe-buf probe-len + c!
  probe-len 1+ to probe-len
;

: probe-cat-ch ( ch -- )
  probe-len d# 250 < if
    probe-buf probe-len + c!
    probe-len 1+ to probe-len
  else
    drop
  then
;

: has-colon? ( str len -- flag )
  bounds ?do
    i c@ h# 3a = if true unloop exit then
  loop
  false
;

\ Probe whether a relative file/directory exists on volume (bp-a bp-l)
\ rel-a rel-l uses '/' which is translated to '\' for OpenBIOS FS packages.
: vol-has-file? ( bp-a bp-l rel-a rel-l -- flag )
  2swap probe-reset
  2dup has-colon? 0= >r
  probe-cat
  r> if h# 3a probe-cat-ch then
  h# 2c probe-cat-ch                   \ ','
  bounds ?do
    i c@ dup h# 2f = if drop h# 5c then
    probe-cat-ch
  loop
  probe-buf probe-len safe-open-dev ?dup if
    safe-close-dev true
  else
    false
  then
;

\ Classify hardware icon, OS corner badge, detected OS name, and boot mode
\ (both native Open Firmware `boot` and UEFI `efi-boot`)
0 value cl-media
0 value cl-icon
0 value cl-badge
0 value cl-flags
0 value cl-bp-a
0 value cl-bp-l
0 value cl-lbl-a
0 value cl-lbl-l
0 value cl-fs-a
0 value cl-fs-l
0 value cl-os-a
0 value cl-os-l
0 value efi-has-boot?

d# 24 buffer: cl-sub-buf
0 value cl-sub-len

: set-os-id ( name-a name-l badge -- )
  to cl-badge to cl-os-l to cl-os-a
;

: probe-efi-os ( -- efi? )
  cl-bp-a cl-bp-l " /EFI" vol-has-file? 0= if false exit then
  \ Check for standard removable-media EFI boot binaries or vendor loaders
  cl-bp-a cl-bp-l " /EFI/BOOT/BOOTX64.EFI"     vol-has-file?
  cl-bp-a cl-bp-l " /EFI/BOOT/BOOTAA64.EFI"    vol-has-file? or
  cl-bp-a cl-bp-l " /EFI/BOOT/BOOTRISCV64.EFI" vol-has-file? or
  cl-bp-a cl-bp-l " /EFI/BOOT/BOOTIA32.EFI"    vol-has-file? or
  cl-bp-a cl-bp-l " /EFI/BOOT"                 vol-has-file? or
  to efi-has-boot?
  \ Identify specific OS from vendor EFI directory if present
  cl-bp-a cl-bp-l " /EFI/debian"    vol-has-file? if " Debian"     BADGE-LINUX set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/ubuntu"    vol-has-file? if " Ubuntu"     BADGE-LINUX set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/fedora"    vol-has-file? if " Fedora"     BADGE-LINUX set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/arch"      vol-has-file? if " Arch Linux" BADGE-LINUX set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/opensuse"  vol-has-file? if " openSUSE"   BADGE-LINUX set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/FreeBSD"   vol-has-file? if " FreeBSD"    BADGE-BSD   set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/NetBSD"    vol-has-file? if " NetBSD"     BADGE-BSD   set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/OpenBSD"   vol-has-file? if " OpenBSD"    BADGE-BSD   set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/Microsoft" vol-has-file? if " Windows"    BADGE-WIN   set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/Apple"     vol-has-file? if " macOS"      BADGE-MACOS set-os-id true exit then
  cl-bp-a cl-bp-l " /EFI/GRUB"      vol-has-file? if " GRUB"       BADGE-LINUX set-os-id true exit then
  efi-has-boot? if
    " EFI Boot" BADGE-EFI set-os-id
    true exit
  then
  false
;

: probe-of-os ( -- )
  \ Mac OS X / Classic Mac OS
  cl-bp-a cl-bp-l " /System/Library/CoreServices/BootX" vol-has-file? if
    " Mac OS X" BADGE-MACOS set-os-id exit
  then
  cl-bp-a cl-bp-l " /Mac OS ROM" vol-has-file? if
    " Mac OS" BADGE-MACOS set-os-id exit
  then
  cl-fs-a cl-fs-l " HFS+" $ieq=
  cl-fs-a cl-fs-l " HFS"  $ieq= or if
    " Mac OS" BADGE-MACOS set-os-id exit
  then

  \ Linux / GRUB / Live ISO
  cl-bp-a cl-bp-l " /casper/vmlinuz" vol-has-file? if
    " Ubuntu Live" BADGE-LINUX set-os-id exit
  then
  cl-bp-a cl-bp-l " /live/vmlinuz" vol-has-file? if
    " Debian Live" BADGE-LINUX set-os-id exit
  then
  cl-bp-a cl-bp-l " /boot/grub/grub.cfg"  vol-has-file?
  cl-bp-a cl-bp-l " /boot/grub2/grub.cfg" vol-has-file? or if
    " Linux (GRUB)" BADGE-LINUX set-os-id exit
  then
  cl-bp-a cl-bp-l " /boot/vmlinuz" vol-has-file?
  cl-bp-a cl-bp-l " /vmlinuz"      vol-has-file? or
  cl-bp-a cl-bp-l " /boot/yaboot"  vol-has-file? or
  cl-bp-a cl-bp-l " /ppc/bootinfo.txt" vol-has-file? or
  cl-bp-a cl-bp-l " /isolinux/isolinux.bin" vol-has-file? or if
    " Linux" BADGE-LINUX set-os-id exit
  then

  \ BSD
  cl-bp-a cl-bp-l " /boot/loader" vol-has-file? if
    " FreeBSD" BADGE-BSD set-os-id exit
  then
  cl-bp-a cl-bp-l " /netbsd" vol-has-file? if
    " NetBSD" BADGE-BSD set-os-id exit
  then
  cl-bp-a cl-bp-l " /ofwboot" vol-has-file?
  cl-bp-a cl-bp-l " /bsd"     vol-has-file? or if
    " OpenBSD" BADGE-BSD set-os-id exit
  then

  \ Filesystem-based fallback identification
  cl-fs-a cl-fs-l " EXT2" $ieq=
  cl-fs-a cl-fs-l " EXT3" $ieq= or
  cl-fs-a cl-fs-l " EXT4" $ieq= or if
    " Linux" BADGE-LINUX set-os-id exit
  then
  cl-fs-a cl-fs-l " UFS" $ieq= if
    " BSD" BADGE-BSD set-os-id exit
  then
  cl-fs-a cl-fs-l " NTFS" $ieq= if
    " Windows" BADGE-WIN set-os-id exit
  then
;

: build-vol-sub ( -- str len )
  0 to cl-sub-len
  cl-flags FLAG-EFI and if
    " EFI" dup to cl-sub-len cl-sub-buf swap move
    cl-os-l 0> cl-os-a cl-os-l " EFI Boot" $= 0= and if
      " /" dup >r cl-sub-buf cl-sub-len + swap move
      cl-sub-len r> + to cl-sub-len
      cl-os-a cl-os-l d# 22 cl-sub-len - min dup >r
      cl-sub-buf cl-sub-len + swap move
      cl-sub-len r> + to cl-sub-len
    then
  else
    cl-os-l 0> if
      cl-os-a cl-os-l d# 14 min dup to cl-sub-len cl-sub-buf swap move
      cl-fs-l 0> if
        " /" dup >r cl-sub-buf cl-sub-len + swap move
        cl-sub-len r> + to cl-sub-len
        cl-fs-a cl-fs-l d# 22 cl-sub-len - min dup >r
        cl-sub-buf cl-sub-len + swap move
        cl-sub-len r> + to cl-sub-len
      then
    else
      cl-fs-a cl-fs-l d# 22 min dup to cl-sub-len cl-sub-buf swap move
    then
  then
  cl-sub-buf cl-sub-len
;

: classify-volume ( path-a path-l lbl-a lbl-l fs-a fs-l media -- )
  to cl-media
  to cl-fs-l to cl-fs-a
  to cl-lbl-l to cl-lbl-a
  to cl-bp-l to cl-bp-a
  0 to cl-flags
  BADGE-NONE to cl-badge
  0 to cl-os-a 0 to cl-os-l

  \ Hardware icon strictly follows the physical boot device
  \ (ISO9660 on non-USB drives is optical CD/DVD media)
  cl-media MEDIA-HDD = cl-fs-a cl-fs-l " ISO9660" $ieq= and if
    MEDIA-CD to cl-media
  then
  ICON-HDD to cl-icon
  cl-media MEDIA-CD = if
    ICON-CDROM to cl-icon
    FLAG-EJECT to cl-flags
  then
  cl-media MEDIA-USB = if
    ICON-USB to cl-icon
  then

  \ Detect UEFI (efi-boot) vs native Open Firmware (boot) payloads
  cl-fs-a cl-fs-l " FAT" $icontains?
  cl-fs-a cl-fs-l " ISO9660" $ieq= or if
    probe-efi-os if
      cl-flags FLAG-EFI or to cl-flags
    else
      probe-of-os
    then
  else
    probe-of-os
  then

  cl-flags FLAG-EFI and 0= if
    cl-fs-a cl-fs-l " EXT"  $icontains?
    cl-fs-a cl-fs-l " NTFS" $ieq= or if
      cl-flags FLAG-ROOT or to cl-flags
    then
  then

  \ Prefer volume label, falling back to detected OS name or device type
  cl-lbl-a cl-lbl-l trim-str
  dup 0= if
    2drop
    cl-os-l 0> if
      cl-os-a cl-os-l
    else
      cl-media MEDIA-CD = if
        " CD-ROM"
      else
        cl-media MEDIA-USB = if " USB Drive" else " Hard Disk" then
      then
    then
  then
  >r >r
  cl-bp-a cl-bp-l
  r> r>
  build-vol-sub
  cl-icon cl-badge cl-flags add-entry
;

\ Query volume-name and get-fstype from an opened filesystem ihandle
d# 48 buffer: tmp-lbl
0 value tmp-lbl-len
d# 24 buffer: tmp-fs
0 value tmp-fs-len
0 value probe-ih

0 value ins-media

: inspect-fs-ih ( bootpath-a bootpath-l ih media -- added? )
  to ins-media to probe-ih
  " get-fstype" probe-ih ihandle>phandle find-method 0= if
    2drop false exit
  then
  probe-ih call-package                ( bp-a bp-l fs-a fs-l )
  d# 20 min dup to tmp-fs-len
  tmp-fs swap move

  0 to tmp-lbl-len
  " volume-name" probe-ih ihandle>phandle find-method if
    probe-ih call-package
    d# 40 min dup to tmp-lbl-len
    tmp-lbl swap move
  then

  tmp-lbl tmp-lbl-len tmp-fs tmp-fs-len ins-media classify-volume
  true
;

d# 224 buffer: cur-devpath
0 value cur-devlen
d# 240 buffer: part-path
0 value part-plen
0 value cur-media
0 value dev-found

: make-part-path ( part# -- str len )
  cur-devpath part-path cur-devlen move
  cur-devlen to part-plen
  dup 0>= if
    h# 3a part-path part-plen + c!     \ ':'
    part-plen 1+ to part-plen
    dup d# 10 >= if
      dup d# 10 / h# 30 + part-path part-plen + c!
      part-plen 1+ to part-plen
      d# 10 mod
    then
    h# 30 + part-path part-plen + c!
    part-plen 1+ to part-plen
  else
    drop
  then
  part-path part-plen
;

0 value cur-blk-ph
0 value cur-try-ih
0 value cur-raw-ih
0 value cur-ptable    \ 0=none, 1=MBR, 2=APM, 3=GPT
d# 512 buffer: blk0-buf

: probe-one-part ( part# -- found? )
  make-part-path                       ( bp-a bp-l )
  probe-reset 2dup probe-cat
  h# 2c probe-cat-ch                   \ ','
  h# 5c probe-cat-ch                   \ '\'
  probe-buf probe-len safe-open-dev ?dup if
    dup to cur-try-ih
    cur-media inspect-fs-ih
    cur-try-ih safe-close-dev
  else
    2drop false
  then
;

\ What the menu wants to know about the partitions of a GPT
d# 128 constant GPT-MAX
GPT-MAX buffer: gpt-parts              \ 0=empty, 1=used, 2=EFI system partition
false value android?

create esp-guid
  h# 28 c, h# 73 c, h# 2a c, h# c1 c, h# 1f c, h# f8 c, h# d2 c, h# 11 c,
  h# ba c, h# 4b c, h# 00 c, h# a0 c, h# c9 c, h# 3e c, h# c9 c, h# 3b c,

: raw-read ( buf len pos -- ok? )
  " seek" cur-raw-ih ihandle>phandle find-method 0= if 3drop false exit then
  0 swap cur-raw-ih call-package drop
  " read" cur-raw-ih ihandle>phandle find-method 0= if 2drop false exit then
  over >r cur-raw-ih call-package r> =
;

\ Android has the parts of its boot image in partitions with fixed names
: vendor-boot? ( entry -- flag )
  d# 56 + " vendor_boot_a" 0 do        ( utf16 str )
    2dup i + c@ swap i 2* + c@ <> if 2drop false unloop exit then
  loop
  2drop true
;

: gpt-kind ( entry -- 0 | 1 | 2 )
  0 d# 16 0 do over i + c@ or loop 0= if drop 0 exit then
  esp-guid d# 16 comp if 1 else 2 then
;

\ Without a table that we can read, try the first ones
: read-gpt ( -- )
  gpt-parts GPT-MAX 0 fill  gpt-parts 8 1 fill
  false to android?
  d# 512
  " block-size" cur-raw-ih ihandle>phandle find-method if
    cur-raw-ih call-package d# 4096 = if drop d# 4096 then
  then                                 ( blksize )
  GPT-MAX d# 128 * alloc-mem swap      ( buf blksize )
  2dup d# 512 swap raw-read if
    over " EFI PART" comp 0= if
      2dup 2* GPT-MAX d# 128 * swap raw-read if
        GPT-MAX 0 do
          over i d# 128 * +
          dup gpt-kind gpt-parts i + c!
          vendor-boot? if true to android? then
        loop
      then
    then
  then
  drop GPT-MAX d# 128 * free-mem
;

\ To look into a partition takes a while, and there can be many of them. The
\ boot loader is in an EFI system partition, wherever that is.
: try-part? ( part# -- flag )
  1- dup gpt-parts + c@
  dup 2 = if 2drop true exit then
  0<> swap 8 < and
;

: detect-ptable ( ih -- )
  0 to cur-ptable
  to cur-raw-ih
  blk0-buf d# 512 0 fill
  " seek" cur-raw-ih ihandle>phandle find-method if
    0 0 rot cur-raw-ih call-package drop
  then
  " read" cur-raw-ih ihandle>phandle find-method 0= if exit then
  blk0-buf d# 512 rot cur-raw-ih call-package d# 512 < if exit then

  \ Apple Partition Map ("ER" driver descriptor or "PM" partition map)
  blk0-buf c@ h# 45 = blk0-buf 1+ c@ h# 52 = and
  blk0-buf c@ h# 50 = blk0-buf 1+ c@ h# 4d = and or if
    2 to cur-ptable exit
  then

  \ MBR / GPT protective signature 0x55 0xAA at offset 510
  blk0-buf d# 510 + c@ h# 55 =
  blk0-buf d# 511 + c@ h# aa = and if
    \ Protective GPT entry (type 0xEE in any primary slot)?
    d# 4 0 do
      blk0-buf d# 446 + i d# 16 * + d# 4 + c@ h# ee = if
        3 to cur-ptable read-gpt unloop exit
      then
    loop
    \ Distinguish real MBR from FAT boot sector (which also ends in 55 AA)
    \ by verifying at least one partition slot has non-zero type & sector count
    d# 4 0 do
      blk0-buf d# 446 + i d# 16 * + >r
      r@ d# 4 + c@ 0<>
      r@ d# 12 + c@ r@ d# 13 + c@ or r@ d# 14 + c@ or r> d# 15 + c@ or 0<>
      and if
        1 to cur-ptable unloop exit
      then
    loop
  then
;

\ Return true if phandle or any of its ancestors has device_type = "usb"
: usb-ancestor? ( phandle -- flag )
  parent-xt 0= if drop false exit then
  begin parent-xt execute ?dup while
    " device_type" 2 pick get-package-property 0= if
      decode-string 2swap 2drop
      " usb" $= if drop true exit then
    then
  repeat
  false
;

\ A disk that boots through its EFI system partition: do not offer the
\ partitions its systems are installed on, they cannot be started directly.
\ first is the first entry of the disk.
: drop-root-entries ( first -- )
  efi-boot-xt 0= if drop exit then
  false over num-entries swap ?do
    i ent-flags FLAG-EFI and or
  loop
  0= if drop exit then
  dup num-entries swap ?do             ( dest )
    i ent-flags FLAG-ROOT and 0= if
      i ent-addr over ent-addr ENT-STRIDE move
      1+
    then
  loop
  to num-entries
;

0 value dev-first

: probe-block-dev ( phandle -- )
  pkg-path-xt 0= if drop exit then
  dup to cur-blk-ph
  pkg-path-xt execute                  ( path-a path-l )
  dup 0<= if 2drop exit then
  d# 220 min dup to cur-devlen
  cur-devpath swap move

  \ Determine hardware media type
  MEDIA-HDD to cur-media
  cur-devpath cur-devlen " cd" $icontains?
  cur-devpath cur-devlen " atapi" $icontains? or if
    MEDIA-CD to cur-media
  else
    cur-devpath cur-devlen " usb" $icontains?
    cur-blk-ph usb-ancestor? or if
      MEDIA-USB to cur-media
    then
  then
  " cdrom" cur-blk-ph get-package-property 0= if
    2drop MEDIA-CD to cur-media
  then

  \ Verify medium is present, check block-size (2048 -> CD), and inspect block 0
  cur-devpath cur-devlen safe-open-dev dup 0= if drop exit then
  " #blocks" 2 pick ihandle>phandle find-method if
    over call-package 0= if
      safe-close-dev exit
    then
  then
  " block-size" 2 pick ihandle>phandle find-method if
    over call-package d# 2048 = cur-media MEDIA-HDD = and if
      MEDIA-CD to cur-media
    then
  then
  dup detect-ptable
  safe-close-dev

  0 to dev-found
  num-entries to dev-first

  \ Fast scheme-aware partition probing
  cur-ptable 1 = if
    \ MBR: primary partitions 1..4 (only probe populated slots!)
    d# 4 0 do
      num-entries MAX-ENTRIES >= if leave then
      blk0-buf d# 446 + i d# 16 * + d# 4 + c@ 0<> if
        i 1+ probe-one-part if dev-found 1+ to dev-found then
      then
    loop
  else
    cur-ptable 2 = if
      \ Apple Partition Map: partitions 1..8
      d# 9 1 do
        num-entries MAX-ENTRIES >= if leave then
        i probe-one-part if dev-found 1+ to dev-found then
      loop
    then
    cur-ptable 3 = if
      GPT-MAX 1+ 1 do
        num-entries MAX-ENTRIES >= if leave then
        i try-part? if
          i probe-one-part if dev-found 1+ to dev-found then
        then
      loop
      android? " (boot-android)" find-xt 0<> and
      num-entries MAX-ENTRIES < and if
        cur-devpath cur-devlen " Android" " Boot Partitions"
        cur-media MEDIA-USB = if ICON-USB else ICON-HDD then
        BADGE-NONE FLAG-ANDROID add-entry
        dev-found 1+ to dev-found
      then
    then
  then

  dev-found 0> if dev-first drop-root-entries exit then

  \ No partitioned filesystems found: probe whole-disk filesystem (<dev>:,\)
  probe-reset cur-devpath cur-devlen probe-cat
  h# 3a probe-cat-ch                   \ ':'
  h# 2c probe-cat-ch                   \ ','
  h# 5c probe-cat-ch                   \ '\'
  probe-buf probe-len safe-open-dev ?dup if
    dup to cur-try-ih
    cur-devpath cur-devlen rot cur-media inspect-fs-ih if
      dev-found 1+ to dev-found
    then
    cur-try-ih safe-close-dev
  then

  dev-found 0> if exit then

  \ Fallback: include non-empty raw disk/CD-ROM device directly
  cur-devpath cur-devlen
  cur-media MEDIA-CD = if
    " CD-ROM"    " Optical"  ICON-CDROM BADGE-NONE FLAG-EJECT
  else
    cur-media MEDIA-USB = if
      " USB Drive" " Raw Disk" ICON-USB   BADGE-NONE FLAG-RAW
    else
      " Hard Disk" " Raw Disk" ICON-HDD   BADGE-NONE FLAG-RAW
    then
  then
  add-entry
;

: wifi-node? ( phandle -- flag )
  " connect-stored" rot find-method dup if nip then
  wifi-join-xt 0<> and
;

: wifi-name ( -- str len )
  wifi-network-xt ?dup if execute else 0 0 then
  dup 0= if 2drop " Wireless" then
;

: probe-net-dev ( phandle -- )
  pkg-path-xt 0= if drop exit then
  \ Without a driver, the card cannot be used
  " read" 2 pick find-method if drop else drop exit then
  dup pkg-path-xt execute              ( phandle path len )
  dup 0<= if 3drop exit then
  \ A wireless card has the name of its network
  2 pick wifi-node? if
    wifi-name " Wi-Fi Boot" ICON-WIFI BADGE-NONE FLAG-NET FLAG-WIFI or
  else
    " Network Boot" " Netboot" ICON-NET BADGE-NONE FLAG-NET
  then
  add-entry drop
;

: scan-tree-node ( phandle -- )
  dup 0= if drop exit then
  num-entries MAX-ENTRIES >= if drop exit then

  " device_type" 2 pick get-package-property 0= if
    decode-string 2swap 2drop          ( ph dt-a dt-l )
    2dup " block" $= if
      2drop dup probe-block-dev
    else
      " network" $= if
        dup probe-net-dev
      then
    then
  then

  child begin ?dup while
    dup recurse
    peer
  repeat
;

\ The first wired network, or else the first wireless one
: net-entry ( -- idx true | false )
  num-entries 0 ?do
    i ent-flags FLAG-NET FLAG-WIFI or and FLAG-NET = if
      i true unloop exit
    then
  loop
  num-entries 0 ?do
    i ent-flags FLAG-NET and if i true unloop exit then
  loop
  false
;

: host-name ( url-a url-l -- str len )
  ascii / left-parse-string 2drop      ( /host/path )
  ascii / left-parse-string 2drop
  ascii / left-parse-string 2swap 2drop
  ascii : left-parse-string 2swap 2drop
  \ boot.netboot.xyz is better known as netboot.xyz
  2dup d# 5 min " boot." $= if d# 5 - swap d# 5 + swap then
;

\ A program to load from the internet, which UEFI has to start
: add-web-entry ( -- )
  netboot-url-xt 0= efi-boot-xt 0= or if exit then
  netboot-url-xt execute dup 0= if 2drop exit then
  net-entry 0= if 2drop exit then      ( url-a url-l idx )
  probe-reset ent-path probe-cat " :" probe-cat
  2dup probe-cat
  \ A slash would end the arguments of the device
  probe-buf probe-len + over -         ( url-a url-l copy )
  over 0 ?do
    dup i + dup c@ ascii / = if ascii \ swap c! else drop then
  loop
  drop
  host-name probe-buf probe-len 2swap " Internet"
  ICON-NET BADGE-NONE FLAG-WEB add-entry
;

: scan-boot-entries ( -- )
  0 to num-entries
  0 to cur-sel
  0 to scroll-off
  find-dev-xt ?dup if
    " /" rot execute if
      scan-tree-node
    then
  then
  add-web-entry
  \ The prompt and the settings are always there
  " " " OpenBIOS" " OF Prompt" ICON-SHELL BADGE-NONE FLAG-SHELL add-entry
  " " " Setup" " Settings" ICON-SETUP BADGE-NONE FLAG-SETUP add-entry
;

\ ---------------------------------------------------------------------------
\ Modern Clean Gray OS Boot Picker Renderer
\ ---------------------------------------------------------------------------

: TILE-STEP ( -- n ) d# 124 px ;
: CARD-SZ ( -- n ) d# 96 px ;
: CARD-R ( -- n ) d# 12 px ;
: CARD-THICK ( -- n ) 2 px ;

0 value vis-cnt
0 value row-x0
0 value card-y
0 value lbl-y
0 value arrow-y

: compute-layout ( -- )
  ui-max-scale ui-set-scale
  screen-width d# 80 - TILE-STEP / 1 max num-entries min to vis-cnt
  \ Keep selection visible inside [scroll-off .. scroll-off + vis-cnt - 1]
  cur-sel scroll-off < if cur-sel to scroll-off then
  cur-sel scroll-off vis-cnt + >= if
    cur-sel vis-cnt - 1+ 0 max to scroll-off
  then
  screen-width vis-cnt TILE-STEP * - 2/
  TILE-STEP CARD-SZ - 2/ + to row-x0
  screen-height 2/ d# 66 px - d# 24 max to card-y
  card-y CARD-SZ + d# 10 px + to lbl-y
  lbl-y ui-fh + d# 18 px + to arrow-y
;

0 value dt-ent
0 value dt-x
0 value dt-cx

\ Three dots in the corner of the tile open the list of networks
: NET-BTN-SZ ( -- n ) d# 24 px ;
: draw-net-button ( -- )
  COL-SHADOW COL-SHADOW dt-x CARD-SZ + NET-BTN-SZ - 3 px - card-y 3 px +
  NET-BTN-SZ d# 16 px 8 px ui-scale ui-bordered-rrect
  3 0 do
    COL-TEXT dt-x CARD-SZ + NET-BTN-SZ - 3 px + i 6 px * + card-y d# 11 px +
    2 px
    ui-fill-circle
  loop
;

: draw-tile ( slot-idx entry-idx -- )
  to dt-ent
  TILE-STEP * row-x0 + to dt-x
  dt-x CARD-SZ 2/ + to dt-cx

  \ Erase full tile column area (card + label + arrow zone)
  COL-BG dt-x d# 12 px - card-y 4 px - TILE-STEP 2 px +
  CARD-SZ d# 76 px + ui-rect

  dt-ent cur-sel = if
    \ Active tile: crisp white 2px rounded card with subtle lighter fill
    COL-BORDER COL-CARD dt-x card-y CARD-SZ CARD-SZ CARD-R CARD-THICK
    ui-bordered-rrect
    dt-ent ent-icon dt-ent ent-badge dt-x d# 16 px + card-y d# 16 px + COL-CARD
    ui-draw-icon
  else
    \ Inactive tile: clean icon directly on neutral gray canvas
    dt-ent ent-icon dt-ent ent-badge dt-x d# 16 px + card-y d# 16 px + COL-BG
    ui-draw-icon
  then

  dt-ent ent-flags FLAG-WIFI and if draw-net-button then

  \ Centered volume label (clamped to 14 chars so adjacent labels never overlap)
  dt-ent ent-label d# 14 min
  dt-cx lbl-y COL-TEXT COL-BG ui-draw-text-center

  \ Circular up-arrow indicator beneath the selected tile
  dt-ent cur-sel = if
    dt-cx arrow-y ui-draw-up-arrow
  then
;

d# 128 buffer: status-buf
0 value status-len

: build-status-line ( -- str len )
  0 to status-len
  cur-sel ent-sub dup 0> if
    d# 24 min dup >r status-buf swap move
    r> to status-len
  else
    2drop
  then
  cur-sel ent-path dup 0> if
    status-len 0> if
      "  - " dup >r status-buf status-len + swap move
      status-len r> + to status-len
    then
    d# 96 status-len - min dup 0> if
      dup >r status-buf status-len + swap move
      status-len r> + to status-len
    else
      2drop
    then
  else
    2drop
  then
  status-buf status-len
;

: wifi-entry? ( -- flag )              \ is there one?
  num-entries 0 ?do i ent-flags FLAG-WIFI and if true unloop exit then loop
  false
;

: draw-footer ( -- )
  \ Clear bottom info/hint strip
  COL-BG 0 screen-height ui-fh d# 2 * - d# 18 -
  screen-width ui-fh d# 2 * d# 18 + ui-rect

  \ Selected entry device path & filesystem caption
  build-status-line
  screen-width ui-fw / min
  screen-width 2/ screen-height ui-fh d# 2 * - d# 14 -
  COL-SUBTEXT COL-BG ui-draw-text-center

  \ Subtle keyboard shortcut bar
  " <-/-> Select   Enter Boot   R Rescan   E Eject   W Wi-Fi   Esc Prompt"
  wifi-entry? 0= if
    2drop " <-/-> Select   Enter Boot   R Rescan   E Eject   Esc Prompt"
  then
  screen-width 2/ screen-height ui-fh - d# 8 -
  COL-HINT COL-BG ui-draw-text-center
;

: draw-scroll-chevs ( -- )
  scroll-off 0> if
    " <" d# 18 px card-y CARD-SZ 2/ + ui-fh 2/ - COL-SUBTEXT COL-BG ui-draw-text
  else
    COL-BG d# 14 px card-y CARD-SZ 2/ + ui-fh 2/ - d# 16 px ui-fh ui-rect
  then
  scroll-off vis-cnt + num-entries < if
    " >" screen-width d# 26 px - card-y CARD-SZ 2/ + ui-fh 2/ -
    COL-SUBTEXT COL-BG ui-draw-text
  else
    COL-BG screen-width d# 30 px - card-y CARD-SZ 2/ + ui-fh 2/ -
    d# 16 px ui-fh ui-rect
  then
;

-1 value batt-shown                    \ flags and percentage on the screen

: draw-picker-screen ( -- )
  -1 to batt-shown
  compute-layout
  COL-BG 0 0 screen-width screen-height ui-rect
  vis-cnt 0 ?do
    i scroll-off i + draw-tile
  loop
  draw-scroll-chevs
  draw-footer
;

: redraw-picker-selection ( old-sel old-scroll -- )
  compute-layout
  scroll-off <> if
    drop draw-picker-screen exit
  then
  dup cur-sel = if drop exit then      \ drawing the same again flickers
  \ Fast incremental redraw: only old tile, new tile, and footer!
  dup scroll-off >= over scroll-off vis-cnt + < and if
    dup scroll-off - swap draw-tile
  else
    drop
  then
  cur-sel scroll-off - cur-sel draw-tile
  draw-footer
;

\ ---------------------------------------------------------------------------
\ Mouse Pointer
\ ---------------------------------------------------------------------------

d# 11 constant PTR-SZ                  \ in pixels of the image

\ After the pointer of AmigaOS 3.1, which is a sprite with three colors:
\ 1 = red, 2 = black, 3 = cream, 0 = transparent. The hot spot is at the
\ top left.
create ptr-image
  1 c, 3 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  2 c, 1 c, 3 c, 3 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 2 c, 1 c, 1 c, 3 c, 3 c, 0 c, 0 c, 0 c, 0 c, 0 c,
  0 c, 2 c, 1 c, 1 c, 1 c, 1 c, 3 c, 3 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 2 c, 1 c, 1 c, 1 c, 1 c, 1 c, 3 c, 3 c, 0 c,
  0 c, 0 c, 2 c, 1 c, 1 c, 1 c, 1 c, 1 c, 1 c, 1 c, 0 c,
  0 c, 0 c, 0 c, 2 c, 1 c, 1 c, 1 c, 3 c, 0 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 2 c, 1 c, 1 c, 2 c, 1 c, 3 c, 0 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 2 c, 1 c, 0 c, 2 c, 1 c, 3 c, 0 c,
  0 c, 0 c, 0 c, 0 c, 2 c, 1 c, 0 c, 0 c, 2 c, 1 c, 3 c,
  0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 0 c, 2 c, 1 c,

create ptr-rgb
  h# ee c, h# 44 c, h# 44 c,
  h# 00 c, h# 00 c, h# 00 c,
  h# ee c, h# ee c, h# cc c,

\ The pointing devices that are open. The touch screen reports positions,
\ the others movements.
3 constant #PTRS
1 constant PTR-PAD
2 constant PTR-TOUCH
#PTRS cells buffer: ptr-ihs
#PTRS cells buffer: ptr-buttons
#PTRS cells buffer: ptr-wheels         \ true if there is something to scroll with
false value ptr-on?

: ptr-ih ( slot -- addr ) cells ptr-ihs + ;

: ptr-alias ( slot -- str len )
  case
    0 of " mouse" endof
    1 of " touchpad" endof
    >r " touchscreen" r>
  endcase
;

: ptr-method ( slot -- str len )
  PTR-TOUCH = if " get-touch" else " get-event" then
;

: ptr-open-slot ( slot -- )
  dup ptr-alias safe-open-dev dup 0= if 2drop exit then
  over ptr-method 2 pick ihandle>phandle find-method 0= if
    safe-close-dev drop exit
  then
  drop                                 ( slot ih )
  " get-scroll" 2 pick ihandle>phandle find-method dup if nip then
  2 pick cells ptr-wheels + !
  swap ptr-ih !
  true to ptr-on?
;

0 value ptr-save                       \ screen contents behind the pointer
0 value ptr-pix
0 value ptr-scale
0 value ptr-buf-sz
0 value ptr-x
0 value ptr-y
0 value ptr-w                          \ visible part
0 value ptr-h
false value ptr-placed?
false value ptr-shown?

: pix! ( pixel addr -- )
  disp-dbytes case
    1 of c! endof
    2 of w! endof
    3 of pix24!-xt execute endof
    4 of l! endof
    nip nip
  endcase
;

: ptr-open ( -- )
  false to ptr-on?
  ptr-ihs #PTRS cells erase
  ptr-buttons #PTRS cells erase
  ptr-wheels #PTRS cells erase
  #PTRS 0 do i ptr-open-slot loop
  ptr-on? 0= if exit then
  \ As large on a 4K screen as on one with half of its width. The longer side
  \ counts, so that it does not change when a tablet is turned.
  screen-width screen-height max
  dup d# 640 < if drop 1 else d# 640 / 2 max then to ptr-scale
  PTR-SZ ptr-scale * dup * 4 * to ptr-buf-sz
  ptr-buf-sz alloc-mem to ptr-save
  ptr-buf-sz alloc-mem to ptr-pix
  ptr-placed? 0= if
    screen-width 2/ to ptr-x
    screen-height 3 * 4 / to ptr-y
    true to ptr-placed?
  then
  false to ptr-shown?
  ptr-rgb cur-pal COL-PTR 3 * + 9 move
  ptr-rgb COL-PTR 3 " set-colors" disp-ih $call-method
  ui-build-lut
;

: ptr-close ( -- )
  ptr-on? 0= if exit then
  #PTRS 0 do
    i ptr-ih @ ?dup if safe-close-dev then
  loop
  false to ptr-on?
  ptr-save ptr-buf-sz free-mem 0 to ptr-save
  ptr-pix  ptr-buf-sz free-mem 0 to ptr-pix
;

: ptr-hide ( -- )
  ptr-shown? 0= if exit then
  ptr-save ptr-x ptr-y ptr-w ptr-h " draw-rectangle" disp-ih $call-method
  false to ptr-shown?
;

: ptr-show ( -- )
  ptr-shown? if exit then
  PTR-SZ ptr-scale * dup
  screen-width ptr-x - min to ptr-w
  screen-height ptr-y - min to ptr-h
  ptr-save ptr-x ptr-y ptr-w ptr-h " read-rectangle" disp-ih $call-method
  ptr-save ptr-pix ptr-w ptr-h * disp-dbytes * move
  ptr-pix
  ptr-h 0 ?do
    ptr-w 0 ?do                        ( addr )
      j ptr-scale / PTR-SZ * i ptr-scale / + ptr-image + c@
      ?dup if
        1- COL-PTR + cells pix-lut + @ over pix!
      then
      disp-dbytes +
    loop
  loop
  drop
  ptr-pix ptr-x ptr-y ptr-w ptr-h " draw-rectangle" disp-ih $call-method
  true to ptr-shown?
;

0 value click-sel

\ Entry of the tile below the pointer. The arrow button belongs to the
\ selected tile.
: ptr-tile? ( -- entry true | false )
  vis-cnt 0 ?do
    ptr-x i TILE-STEP * row-x0 + - 0 CARD-SZ 1- between if
      i scroll-off +
      ptr-y card-y
      2 pick cur-sel = if arrow-y d# 14 px + else lbl-y ui-fh + then
      between if true else drop false then
      unloop exit
    then
  loop
  false
;

\ A click on the selected tile boots it, one on another tile selects that
: ptr-click ( -- kcode | 0 )
  ptr-tile? if
    dup ent-flags FLAG-WIFI and if
      ptr-y card-y NET-BTN-SZ + <
      over scroll-off - TILE-STEP * row-x0 + CARD-SZ + d# 32 px - ptr-x < and if
        to click-sel KEY-NETWORKS exit
      then
    then
    dup cur-sel = if drop KEY-ENTER else to click-sel KEY-PICK then exit
  then
  ptr-y card-y card-y CARD-SZ + between 0= if 0 exit then
  ptr-x d# 36 px < scroll-off 0> and if
    scroll-off 1- to click-sel KEY-PICK exit
  then
  ptr-x screen-width d# 36 px - >= scroll-off vis-cnt + num-entries < and if
    scroll-off vis-cnt + to click-sel KEY-PICK exit
  then
  0
;

\ What a click means on the screen that is shown
' ptr-click value ptr-click-xt

0 value pm-x
0 value pm-y

: ptr-move ( -- )
  pm-x ptr-x = pm-y ptr-y = and if exit then
  ptr-hide
  pm-x to ptr-x pm-y to ptr-y
  ptr-show
;

0 value ptr-slot

\ The touch screen does not know that the picture is turned. Its positions
\ are from 0 to ffff in both directions.
: touch-turned ( x y -- x' y' )
  direction-xt ?dup 0= if exit then
  execute case
    1 of swap h# ffff swap - endof
    2 of h# ffff swap - swap h# ffff swap - swap endof
    3 of h# ffff swap - swap endof
  endcase
;

: ptr-position ( x y | dx dy -- )
  ptr-slot PTR-TOUCH = if
    touch-turned
    screen-height 1- * d# 16 rshift swap
    screen-width  1- * d# 16 rshift
  else
    pm-y + swap pm-x +
  then                                 ( y x )
  0 max screen-width 1- min to pm-x
  0 max screen-height 1- min to pm-y
;

\ Handle the reports that a device has, up to a click
\ The touchpad of a tablet is on the back, below the fingers
false value pad-off?
0 value pad-poll-at

: ptr-ignored? ( -- flag )
  ptr-slot PTR-PAD <> tablet-xt 0= or if false exit then
  pad-poll-at get-msecs - 0<= if
    get-msecs d# 300 + to pad-poll-at
    tablet-xt execute to pad-off?
  then
  pad-off?
;

\ Scrolling: with the wheel of a mouse, two fingers on a touchpad, or one that
\ is moved on the touch screen
h# 10e constant KEY-SCROLL             \ by scroll-n lines
0 value scroll-h                       \ pixels of a line. 0: nothing to scroll
0 value scroll-n
0 value scroll-rest                    \ in 1/16 of a pixel

: scroll+ ( n -- ) scroll-rest + to scroll-rest ;

: scroll-lines ( -- n )                \ whole lines, the rest is kept
  scroll-h 0= if 0 to scroll-rest 0 exit then
  scroll-rest abs scroll-h 4 lshift /
  scroll-rest 0< if negate then
  dup scroll-h * 4 lshift negate scroll+
;

: ptr-wheel ( -- )
  ptr-slot cells ptr-wheels + @ 0= if exit then
  " get-scroll" ptr-slot ptr-ih @ $call-method
  ptr-ignored? if drop else scroll-h * scroll+ then
;

false value drag-down?
false value drag-moved?
0 value drag-from
0 value drag-y

\ Whether a finger on the touch screen moves the page or was a tap is known when
\ it is lifted
: ptr-drag ( was-down? down? -- click? )
  if
    0= if
      pm-y to drag-from pm-y to drag-y
      true to drag-down? false to drag-moved? false exit
    then
    drag-down? if
      pm-y drag-from - abs scroll-h 2/ > if true to drag-moved? then
      drag-moved? if drag-y pm-y - d# 16 * scroll+ pm-y to drag-y then
    then
    false
  else
    drag-down? and drag-moved? 0= and
    false to drag-down?
  then
;

: ptr-click? ( was-down? down? -- click? )
  ptr-slot PTR-TOUCH = scroll-h 0<> and if ptr-drag else swap 0= and then
;

: ptr-poll-slot ( slot -- kcode | 0 )
  to ptr-slot
  2                                    ( ms )
  begin ptr-slot ptr-method ptr-slot ptr-ih @ $call-method while
    1 and 0<>
    ptr-slot cells ptr-buttons + dup @ >r over swap !
    ptr-ignored? if 3drop 0 0 false then >r
    ptr-position
    r> r> swap ptr-click? if ptr-move ptr-click-xt execute exit then
    1                                  \ 0 would wait for an event
  repeat
  ptr-wheel
  0
;

: ptr-poll ( -- kcode | 0 )
  ptr-x to pm-x ptr-y to pm-y
  #PTRS 0 do
    i ptr-ih @ if
      i ptr-poll-slot ?dup if unloop exit then
    then
  loop
  ptr-move
  scroll-lines dup if to scroll-n KEY-SCROLL then
;

\ ---------------------------------------------------------------------------
\ Battery
\ ---------------------------------------------------------------------------

: batt-charge ( -- percent flags true | false )
  " battery" safe-open-dev dup 0= if exit then
  >r
  " get-charge" r@ ihandle>phandle find-method if
    drop " get-charge" r@ $call-method
  else
    false
  then
  r> safe-close-dev
;

\ The symbol has 30 x 14 pixels, or twice as many on large screens
d# 27 constant BATT-W                  \ without the contact
d# 14 constant BATT-H
d# 90 constant BATT-FULL               \ percent
d# 15 constant BATT-LOW

\ A lightning bolt, 7 pixels wide
create batt-bolt
  h# 06 c, h# 0c c, h# 18 c, h# 3e c, h# 0c c, h# 18 c, h# 30 c, h# 20 c,

0 value batt-scale
0 value batt-x
0 value batt-y

\ A rectangle in pixels of the symbol
: batt-rect ( col x y w h -- )
  batt-scale * >r batt-scale * >r
  batt-scale * batt-y + >r batt-scale * batt-x +
  r> r> r> ui-rect
;

: draw-bolt ( col x y -- )
  8 0 do
    7 0 do                             ( col x y )
      batt-bolt j + c@ h# 40 i rshift and if
        3dup j + swap i + swap 1 1 batt-rect
      then
    loop
  loop
  3drop
;

: batt-color ( percent flags -- col )
  h# 10 and 0<> over BATT-LOW <= or if drop COL-PILL-ERR exit then
  BATT-FULL >= if COL-BATT-OK else COL-SUBTEXT then
;

: draw-battery ( -- )
  batt-charge 0= if exit then
  2dup bwjoin batt-shown = if 2drop exit then
  2dup bwjoin to batt-shown
  ptr-hide
  screen-width d# 1200 < if 1 else 2 then to batt-scale
  screen-width d# 40 batt-scale * - to batt-x
  d# 10 batt-scale * to batt-y
  COL-BG 0 0 BATT-W 3 + BATT-H batt-rect
  COL-SUBTEXT COL-BG batt-x batt-y BATT-W batt-scale * BATT-H batt-scale *
  3 batt-scale * batt-scale ui-bordered-rrect
  COL-SUBTEXT BATT-W 1+ 4 2 6 batt-rect
  \ Something of the level is always visible
  2dup batt-color 2 2                  ( percent flags col x y )
  4 pick BATT-W 4 - * d# 99 + d# 100 / 1 max BATT-H 4 - batt-rect
  \ The lightning is for external power. A full battery is not charging then,
  \ and some machines even use it for a while.
  nip 9 and if
    \ The outline is visible on every color of the level, and without it
    COL-TEXT  9 3 draw-bolt  COL-TEXT d# 11 3 draw-bolt
    COL-TEXT d# 10 2 draw-bolt  COL-TEXT d# 10 4 draw-bolt
    COL-BORDER d# 10 3 draw-bolt
  then
;

d# 1000 constant USB-POLL-MS
0 value usb-poll-at

\ Look for new USB devices from time to time
: usb-changed? ( -- flag )
  usb-poll-at get-msecs - 0> if false exit then
  draw-battery
  probe-usb-xt ?dup if execute else false then
  get-msecs USB-POLL-MS + to usb-poll-at
;

\ The picture is only turned sideways while the menu waits for something
0 value turn-poll-at

: turned? ( -- flag )
  turn-poll-at get-msecs - 0> if false exit then
  get-msecs d# 500 + to turn-poll-at
  turn-sideways-xt ?dup 0= if false exit then
  execute 0= if false exit then
  ptr-hide
  follow-xt execute
  ptr-x screen-width 1- min to ptr-x
  ptr-y screen-height 1- min to ptr-y
  true
;

: not-sideways ( -- )
  direction-xt ?dup 0= if exit then
  execute 1 and if 0 turn-screen-xt execute then
;

\ Wait for a key, a click or a new device. The pointer is hidden outside of this word, so
\ nothing else has to care about it.
: read-ui-event ( -- kcode )
  draw-battery
  get-msecs USB-POLL-MS + to usb-poll-at
  begin
    ptr-on? if ptr-show then
    has-key? if ptr-hide read-ui-key exit then
    ptr-on? if ptr-poll ?dup if ptr-hide exit then else 4 ms then
    turned? if KEY-TURNED exit then
    usb-changed? if ptr-hide KEY-RESCAN exit then
  again
;

\ ---------------------------------------------------------------------------
\ Boot Execution & Eject Helpers
\ ---------------------------------------------------------------------------

d# 240 buffer: boot-eval-buf
0 value boot-eval-len

: strip-part-suffix ( str len -- str len' )
  over >r
  0 -rot bounds ?do
    i c@ h# 3a = if leave then
    1+
  loop
  r> swap
;

false value boot-quiet?

\ The user should learn why it did not work
: .boot-error ( exception -- )
  case
    -1 of endof                        \ has said why
    -2 of endof
    d# -15 of ." Out of memory" cr endof
    d# -22 of ." There is no such device" cr endof
    ." Error " dup base @ >r decimal . r> base ! cr
  endcase
;

: boot-selected ( -- )
  cur-sel ent-path dup 0<= if 2drop exit then

  cur-sel ent-flags FLAG-ANDROID and if
    0 0 " (boot-android)" find-xt catch ?dup if .boot-error 2drop 2drop then
    exit
  then

  \ Launch EFI volumes via efi-boot when UEFI support is enabled
  cur-sel ent-flags FLAG-EFI and 0<> efi-boot-xt 0<> and if
    strip-part-suffix
    boot-quiet? 0= if
      ." EFI booting " cur-sel ent-label type
      ."  (" 2dup type ." )..." cr
    then
    efi-boot-xt catch ?dup if .boot-error 2drop then
  else
    \ Build "boot <path>" for native Open Firmware / ELF / bzImage / Mac boot
    " boot " dup to boot-eval-len boot-eval-buf swap move
    d# 230 boot-eval-len - min dup >r
    boot-eval-buf boot-eval-len + swap move
    boot-eval-len r> + to boot-eval-len

    boot-quiet? 0= if
      ." Booting " cur-sel ent-label type
      ."  (" cur-sel ent-path type ." )..." cr
    then

    boot-eval-buf boot-eval-len ['] evaluate catch ?dup if
      .boot-error 2drop
    then

    \ The EFI boot image of a CD is not in its file system, so the scan does
    \ not see it. Try it when nothing else on the disc has started.
    cur-sel ent-flags FLAG-EJECT and 0<> efi-boot-xt 0<> and if
      cur-sel ent-path strip-part-suffix
      efi-boot-xt catch if 2drop then
    then
  then
;

: boot-failed ( -- )
  cr ." Boot failed. Press any key to return to boot menu..." cr
  key drop
;

: try-boot-selected ( -- booted? )
  cur-sel ent-flags FLAG-SHELL and if false exit then
  cur-sel ent-path nip 0<= if false exit then
  boot-selected boot-failed true
;

: try-eject-selected ( -- )
  cur-sel ent-flags FLAG-EJECT and 0= if exit then
  cur-sel ent-path dup 0<= if 2drop exit then
  strip-part-suffix
  safe-open-dev ?dup if
    " eject" 2 pick ihandle>phandle find-method if
      over call-package
    then
    safe-close-dev
  then
;

\ ---------------------------------------------------------------------------
\ Wireless Networks
\ ---------------------------------------------------------------------------

0 value wn-ih                          \ the card
0 value wn-sel
0 value wn-top                         \ first one that is shown
0 value wn-rows
0 value wn-x
0 value wn-y
0 value wn-w
0 value wn-h                           \ height of a line
false value wn-pass?                   \ is a password being entered?

: wn-count ( -- n ) wifi-count-xt execute ;
: wn-row ( i -- name len channel signal security ) wifi-row-xt execute ;
: wn-usable? ( i -- flag ) wn-row >r 2drop 2drop r> wifi-usable-xt execute ;

: wn-layout ( -- )
  ui-max-scale ui-set-scale
  screen-width d# 40 px - ui-fw d# 44 * d# 60 px + min to wn-w
  screen-width wn-w - 2/ to wn-x
  ui-fh d# 14 px + to wn-h
  screen-height d# 280 px - wn-h / 1 max d# 12 min to wn-rows
  screen-height wn-rows wn-h * - 2/ to wn-y
  screen-width PILL-W - 2/ to pill-x
  wn-y wn-rows wn-h * + d# 18 px + to pill-y
;

d# 64 buffer: wn-msg                   \ the message, to draw it again
0 value wn-msg-len
0 value wn-msg-col

: wn-draw-message ( -- )
  COL-LOCK-BG 0 pill-y PILL-H + 8 px + screen-width ui-fh 6 px + ui-rect
  wn-msg wn-msg-len
  screen-width 2/ pill-y PILL-H + d# 10 px + wn-msg-col COL-LOCK-BG
  ui-draw-text-center
;

: wn-message ( str len col -- )
  to wn-msg-col
  d# 64 min dup to wn-msg-len wn-msg swap move
  wn-draw-message
;

: wn-bars ( x y signal -- )            \ four of them for a strong signal
  dup d# 56 < if drop 4 else
    dup d# 68 < if drop 3 else d# 80 < if 2 else 1 then then
  then
  4 0 do                               ( x y level )
    dup i > if COL-BULLET else COL-PILL-RIM then
    3 pick i 7 px * +  3 pick ui-fh + i 1+ ui-fh * 4 / -
    5 px i 1+ ui-fh * 4 / ui-rect
  loop
  3drop
;

: wn-lock ( x y -- )
  COL-LOCK-SUB 2 pick 6 px + 2 pick ui-fh 2/ + 1 px - 5 px 2 px ui-stroke-circle
  COL-LOCK-SUB -rot ui-fh 2/ + d# 12 px ui-fh 2/ 2 px - ui-rect
;

: wn-draw-row ( slot -- )
  dup wn-h * wn-y +                    ( slot y )
  swap wn-top + swap                   ( i y )
  over wn-sel = if
    COL-LOCK-BG wn-x 2 pick wn-w wn-h ui-rect
    COL-PILL-RIM COL-PILL-BG wn-x 3 pick 1+ wn-w wn-h 2 - 6 px 1 px ui-bordered-rrect
    COL-PILL-BG
  else
    COL-LOCK-BG wn-x 2 pick wn-w wn-h ui-rect
    COL-LOCK-BG
  then to dt-x                         ( i y )
  over wn-count >= if 2drop exit then
  7 px +                               ( i y )
  over wn-row                          ( i y name len channel signal security )
  swap >r nip                          ( i y name len security  R: signal )
  wn-x wn-w + d# 48 px - 4 pick r> wn-bars          ( i y name len security )
  if wn-x wn-w + d# 76 px - 3 pick wn-lock then     ( i y name len )
  d# 32 min wn-x d# 14 px + 3 pick        ( i y name len x y )
  5 pick wn-usable? if COL-BULLET else COL-LOCK-SUB then
  dt-x ui-draw-text                    ( i y )
  2drop
;

: wn-draw-list ( -- )
  wn-sel wn-top < if wn-sel to wn-top then
  wn-sel wn-top wn-rows + >= if wn-sel wn-rows - 1+ to wn-top then
  wn-rows 0 ?do i wn-draw-row loop
;

: wn-draw-pill ( -- )
  wn-pass? if 0 COL-PILL-RIM draw-pw-pill else
    COL-LOCK-BG pill-x d# 10 px - pill-y 2 px - PILL-W d# 20 px + PILL-H 4 px + ui-rect
  then
;

: wn-draw-hint ( -- )
  COL-LOCK-BG 0 screen-height ui-fh - d# 14 px - screen-width ui-fh d# 14 px + ui-rect
  wn-pass? if
    " Enter Connect   Esc Back to the list"
  else
    " Up/Down Select   Enter Connect   R Rescan   Esc Back"
  then
  screen-width 2/ screen-height ui-fh - 8 px - COL-LOCK-SUB COL-LOCK-BG
  ui-draw-text-center
;

: wn-forget ( -- ) gui-pw-buf PW-MAX 0 fill 0 to gui-pw-len ;

false value wn-looking?

: wn-heading ( -- )
  COL-LOCK-BG 0 wn-y ui-fh - d# 10 px - screen-width ui-fh ui-rect
  wn-looking? if " Looking for wireless networks" else
    wn-count if " Choose a wireless network" else " No wireless networks found" then
  then
  screen-width 2/ wn-y ui-fh - d# 10 px - COL-BULLET COL-LOCK-BG
  ui-draw-text-center
;

: wn-canvas ( -- )
  COL-LOCK-BG 0 0 screen-width screen-height ui-rect
  ICON-WIFI BADGE-NONE screen-width 2/ d# 32 px - wn-y d# 64 px - ui-fh - d# 18 px -
  COL-LOCK-BG ui-draw-icon
  wn-heading
;

\ Look for networks, and begin with the stored one
: wn-look ( -- )
  false to wn-pass? wn-forget 0 to wn-sel 0 to wn-top 0 to wn-msg-len
  true to wn-looking? wn-canvas
  wn-ih wifi-look-xt execute
  wn-count 0 ?do
    i wn-row 3drop wifi-name $= if i to wn-sel then
  loop
  false to wn-looking? wn-heading
  wn-draw-list wn-draw-hint
;

\ The same on a screen with another size
: wn-again ( -- )
  wn-layout 0 to wn-top
  wn-canvas wn-draw-list wn-draw-pill wn-draw-hint wn-draw-message
;

: wn-click ( -- kcode | 0 )
  ptr-y screen-height ui-fh - d# 14 px - >= if KEY-ESC exit then
  wn-pass? ptr-y pill-y pill-y PILL-H + between and
  ptr-x pill-x PILL-W + d# 34 px - pill-x PILL-W + between and if
    KEY-ENTER exit
  then
  ptr-x wn-x wn-x wn-w + between 0=  ptr-y wn-y < or if 0 exit then
  ptr-y wn-y - wn-h / dup wn-rows < if
    wn-top + dup wn-count < if to click-sel KEY-PICK exit then
  then
  drop 0
;

: wn-key ( -- kcode )
  begin
    ptr-on? if ptr-show then
    has-key? if ptr-hide read-ui-key exit then
    turned? if KEY-TURNED exit then
    ptr-on? if ptr-poll ?dup if ptr-hide exit then else 4 ms then
  again
;

\ Connect to the selected network, with the password that was entered
: wn-connect ( -- ok? )
  " Connecting..." COL-BULLET wn-message
  wn-sel gui-pw-buf gui-pw-len wifi-join-xt execute
  wn-forget
  dup 0= if drop true exit then
  wn-pass? if shake-pw-pill then
  wifi-error-xt execute COL-LOCK-ERR wn-message
  false
;

\ A network was chosen from the list
: wn-choose ( -- ok? )
  wn-count 0= if false exit then
  wn-sel wn-usable? 0= if
    " This kind of security is not supported" COL-LOCK-ERR wn-message
    false exit
  then
  wn-sel wn-row >r 2drop 2drop r> 0= if wn-connect exit then
  true to wn-pass? wn-forget wn-draw-pill wn-draw-hint
  " Password" COL-LOCK-SUB wn-message
  false
;

: wn-leave-pass ( -- )
  false to wn-pass? wn-forget wn-draw-pill wn-draw-hint
  " " COL-LOCK-SUB wn-message
;

: wn-move ( n -- )
  wn-pass? wn-count 0= or if drop exit then
  wn-sel + 0 max wn-count 1- min
  dup wn-sel = if drop exit then
  to wn-sel wn-draw-list
;

\ Characters of a password, and commands while there is no password field
: wn-char ( char -- )
  wn-pass? if
    gui-pw-len PW-MAX < if
      gui-pw-buf gui-pw-len + c!  gui-pw-len 1+ to gui-pw-len
      0 COL-PILL-RIM draw-pw-pill
    else drop then
    exit
  then
  dup h# 72 = swap h# 52 = or if wn-look then    \ r, R
;

: wn-loop ( -- connected? )
  begin
    wn-key case
      KEY-TURNED of wn-again endof
      KEY-UP   of -1 wn-move endof
      KEY-DOWN of 1 wn-move endof
      KEY-PICK of
        wn-pass? if wn-leave-pass then
        click-sel to wn-sel wn-draw-list
        wn-choose if true exit then
      endof
      KEY-ENTER of
        wn-pass? if gui-pw-len if wn-connect else false then else wn-choose then
        if true exit then
      endof
      KEY-ESC of
        wn-pass? 0= if false exit then
        wn-leave-pass
      endof
      KEY-BS of
        gui-pw-len if
          gui-pw-len 1- to gui-pw-len
          0 gui-pw-buf gui-pw-len + c!
          0 COL-PILL-RIM draw-pw-pill
        then
      endof
      dup bl h# 7e between if dup wn-char then
    endcase
  again
;

\ Let the user choose a network for the card
: run-wifi-screen ( ih -- connected? )
  to wn-ih wn-layout
  ['] wn-click to ptr-click-xt
  wn-look wn-loop
  wn-forget
  ['] ptr-click to ptr-click-xt
;

\ The card of the selected entry, only for looking around
: wifi-open ( -- ih | 0 )
  probe-reset
  cur-sel ent-path probe-cat " :scan" probe-cat
  probe-buf probe-len safe-open-dev
;

0 value wifi-held                      \ keeps the connection for booting

: wifi-release ( -- )
  wifi-held ?dup if safe-close-dev 0 to wifi-held then
;

\ Connect before we boot. Without a network, or if that does not work, there
\ is the list.
: wifi-connect ( -- ok? )
  wifi-open dup to wifi-held 0= if false exit then
  " connect-stored" wifi-held $call-method 0= if true exit then
  wifi-held run-wifi-screen
  dup 0= if wifi-release then
;

\ The button and the key for the list
: choose-network ( -- )
  cur-sel ent-flags FLAG-WIFI and 0= if
    num-entries 0 ?do i ent-flags FLAG-WIFI and if i to cur-sel leave then loop
  then
  cur-sel ent-flags FLAG-WIFI and 0= if exit then
  wifi-open ?dup if dup run-wifi-screen drop safe-close-dev then
  wifi-name cur-sel set-label
;

fload boot-setup.fs

\ ---------------------------------------------------------------------------
\ What can be started without the password
\ ---------------------------------------------------------------------------

" boot-command"       find-xt value boot-command-xt

: other-boot-device? ( -- flag )
  boot-device-xt 0= if false exit then
  boot-device-xt execute " disk" $= 0=
;

: disk-device ( -- phandle true | false )
  find-dev-xt 0= if false exit then
  " /aliases" find-dev-xt execute 0= if false exit then
  >r " disk" r> get-package-property if false exit then
  decode-string 2swap 2drop            ( path-str path-len )
  find-dev-xt execute
;

: on-device? ( idx path len -- flag )
  rot ent-path                         ( path len entry-path entry-len )
  2 pick <= if 3drop false exit then   ( path len entry-path )
  2dup + c@ h# 3a <> if 3drop false exit then
  swap comp 0=
;

\ The system that start-os takes: the first one on the disk
: usual-system? ( idx -- flag )
  boot-command-xt 0= if drop false exit then
  boot-command-xt execute " start-os" $= 0= other-boot-device? or
  if drop false exit then
  disk-device 0= if drop false exit then
  pkg-path-xt execute                  ( idx path len )
  num-entries 0 ?do
    2dup i -rot on-device? if
      i ent-flags FLAG-ROOT FLAG-RAW or FLAG-WEB or and 0= if
        2drop i = unloop exit
      then
    then
  loop
  3drop false
;

\ With the password only for changes, everybody can start the usual system,
\ but not another one. The prompt and the settings ask themselves.
: needs-password? ( idx -- flag )
  sec-mode 1 <> password-set? 0= or if drop false exit then
  sec-ver-xt if sec-ver-xt execute if drop false exit then then
  dup ent-flags FLAG-SHELL FLAG-SETUP or and if drop false exit then
  usual-system? 0=
;

: start-allowed? ( -- flag )
  cur-sel needs-password? 0= if true exit then
  ['] su-click to ptr-click-xt
  su-layout
  COL-BG 0 0 screen-width screen-height ui-rect
  su-allowed?
  COL-LOCK-BG to pill-canvas
  ['] ptr-click to ptr-click-xt
;

: text-start-allowed? ( -- flag )
  cur-sel needs-password? 0= if true exit then
  ask-password-xt if true ask-password-xt execute else false then
;

\ ---------------------------------------------------------------------------
\ Text-Mode Fallback Boot Picker (for -nographic serial consoles)
\ ---------------------------------------------------------------------------

: run-text-picker ( -- )
  attended-xt ?dup if execute then
  begin
    scan-boot-entries
    cr ." === OpenBIOS Boot Menu ===" cr
    num-entries 0 ?do
      ."   " i 1+ dup d# 10 < if bl emit then .
      i ent-label type
      i ent-sub dup 0> if ."  [" type ." ]" else 2drop then
      i ent-path dup 0> if ."  (" type ." )" else 2drop then
      cr
    loop
    ." Select [1-" num-entries . ." ], R=Rescan, Q=Prompt: "
    key dup emit cr
    dup h# 72 = over h# 52 = or if
      drop probe-usb-xt ?dup if execute drop then
    else
      dup h# 71 = over h# 51 = or over h# 1b = or if
        drop exit
      else
        h# 31 - dup 0>= over num-entries < and if
          to cur-sel
          cur-sel ent-flags FLAG-SHELL and if exit then
          cur-sel ent-flags FLAG-SETUP and if
            run-text-setup
          else
            text-start-allowed? if try-boot-selected drop then
          then
        else
          drop
        then
      then
    then
  again
;

\ ---------------------------------------------------------------------------
\ Graphical Boot Picker Event Loop
\ ---------------------------------------------------------------------------

: picker-enter ( -- ok? )
  ui-enter-gui dup if ptr-open then
;

: picker-leave ( -- )
  ptr-close not-sideways ui-leave-gui
;

\ Nothing but a clock on the screen, while we look for systems to boot
: draw-clock ( -- )
  COL-BG 0 0 screen-width screen-height ui-rect
  screen-width d# 1200 < if 1 else 2 then >r
  COL-LOCK-SUB screen-width 2/ screen-height 2/ d# 17 r@ * 2 r@ * ui-stroke-circle
  \ The hands show three o'clock
  COL-LOCK-SUB screen-width 2/ r@ - screen-height 2/ d# 11 r@ * -
  2 r@ * d# 12 r@ * ui-rect
  COL-LOCK-SUB screen-width 2/ r@ - screen-height 2/ r@ -
  d# 9 r@ * 2 r> * ui-rect
;

: draw-starting ( name len -- )
  ui-max-scale ui-set-scale
  COL-BG 0 0 screen-width screen-height ui-rect
  probe-reset
  " Starting " probe-cat d# 60 min probe-cat
  probe-buf probe-len
  screen-width 2/ screen-height ui-fh d# 2 * - d# 14 -
  COL-SUBTEXT COL-BG ui-draw-text-center
;

\ Start the selected entry without a message, unless it fails. Returns false
\ for the prompt, and true with the menu on the screen again.
: boot-from-gui ( -- menu? )
  cur-sel ent-flags FLAG-SETUP and if
    run-setup-screen draw-picker-screen true exit
  then
  cur-sel ent-flags FLAG-SHELL and cur-sel ent-path nip 0<= or if
    picker-leave false exit
  then
  start-allowed? 0= if draw-picker-screen true exit then
  cur-sel ent-flags FLAG-WIFI and if
    cur-sel ent-label draw-starting
    wifi-connect 0= if draw-picker-screen true exit then
    wifi-name cur-sel set-label
  then
  not-sideways
  cur-sel ent-label draw-starting
  ptr-close ui-free-gui
  true to boot-quiet?
  boot-selected
  false to boot-quiet?
  wifi-release
  boot-failed
  picker-enter dup if draw-picker-screen then
;

\ The mouse may be new as well, or gone
: rescan-boot-entries ( -- )
  draw-clock
  probe-usb-xt ?dup if execute drop then
  ptr-close ptr-open
  scan-boot-entries
  draw-picker-screen
;

: run-gui-picker ( -- )
  picker-enter 0= if run-text-picker exit then
  draw-clock
  scan-boot-entries
  draw-picker-screen

  begin
    read-ui-event case
      KEY-NETWORKS of
        click-sel to cur-sel choose-network draw-picker-screen
      endof
      h# 77 of choose-network draw-picker-screen endof         \ w
      h# 57 of choose-network draw-picker-screen endof         \ W
      h# 73 of run-setup-screen draw-picker-screen endof       \ s
      h# 53 of run-setup-screen draw-picker-screen endof       \ S
      KEY-PICK of
        cur-sel scroll-off
        click-sel to cur-sel
        redraw-picker-selection
      endof
      KEY-LEFT of
        cur-sel scroll-off
        cur-sel 0> if cur-sel 1- else num-entries 1- then to cur-sel
        redraw-picker-selection
      endof
      KEY-RIGHT of
        cur-sel scroll-off
        cur-sel 1+ num-entries mod to cur-sel
        redraw-picker-selection
      endof
      h# 09 of                         \ Tab -> next entry
        cur-sel scroll-off
        cur-sel 1+ num-entries mod to cur-sel
        redraw-picker-selection
      endof
      h# 68 of                         \ 'h' -> left
        cur-sel scroll-off
        cur-sel 0> if cur-sel 1- else num-entries 1- then to cur-sel
        redraw-picker-selection
      endof
      h# 6c of                         \ 'l' -> right
        cur-sel scroll-off
        cur-sel 1+ num-entries mod to cur-sel
        redraw-picker-selection
      endof
      h# 72 of                         \ 'r' -> rescan
        rescan-boot-entries
      endof
      h# 52 of                         \ 'R' -> rescan
        rescan-boot-entries
      endof
      KEY-TURNED of draw-picker-screen endof
      KEY-RESCAN of
        rescan-boot-entries
      endof
      h# 65 of                         \ 'e' -> eject optical
        try-eject-selected
        scan-boot-entries
        draw-picker-screen
      endof
      h# 45 of                         \ 'E' -> eject optical
        try-eject-selected
        scan-boot-entries
        draw-picker-screen
      endof
      KEY-ESC of
        picker-leave exit
      endof
      h# 71 of                         \ 'q' -> prompt
        picker-leave exit
      endof
      KEY-ENTER of
        boot-from-gui 0= if exit then
      endof
      bl of                            \ Space -> boot
        boot-from-gui 0= if exit then
      endof
    endcase
  again
;

\ ---------------------------------------------------------------------------
\ Start the installed system
\ ---------------------------------------------------------------------------

\ Results of boot-choice-xt
0 constant CHOICE-NONE
1 constant CHOICE-PROMPT
2 constant CHOICE-MENU
3 constant CHOICE-START

\ The first system on the disk. Other disks might be there only by chance,
\ and it takes time to look at them.
: find-installed ( -- idx true | false )
  0 to num-entries
  0 to scroll-off
  disk-device 0= if false exit then
  probe-block-dev
  num-entries 0 ?do
    i ent-flags FLAG-ROOT FLAG-RAW or and 0= if i true unloop exit then
  loop
  false
;

: ptr-pressed? ( -- flag )
  ptr-on? 0= if false exit then
  #PTRS 0 do
    i to ptr-slot
    ptr-slot ptr-ih @ if
      begin 1 ptr-slot ptr-method ptr-slot ptr-ih @ $call-method while
        nip nip 1 and ptr-ignored? 0= and if true unloop exit then
      repeat
    then
  loop
  false
;

\ The finger must not touch the entry that is about to appear below it
: ptr-wait-release ( -- )
  get-msecs d# 1500 +
  begin dup get-msecs - 0> while
    d# 20 ptr-slot ptr-method ptr-slot ptr-ih @ $call-method if
      nip nip 1 and 0= if drop exit then
    then
  repeat
  drop
;

: wait-choice ( ms -- choice )
  get-msecs +
  begin
    boot-choice-xt ?dup if execute else CHOICE-NONE then
    ?dup if nip exit then
    ptr-pressed? if drop ptr-wait-release CHOICE-MENU exit then
    ptr-on? 0= if 4 ms then
    dup get-msecs - 0<=
  until
  drop CHOICE-NONE
;

: start-timeout ( -- ms )
  boot-timeout-xt ?dup if execute 0 max else 0 then
;

: start-name ( -- str len )
  other-boot-device? if boot-device-xt execute else cur-sel ent-label then
;

: hint-y ( -- y ) screen-height ui-fh - d# 8 - ;

\ The hint is only there as long as the keys work
: start-gui ( -- choice )
  start-name draw-starting
  start-timeout dup if
    " Esc Prompt   F4 Choose system"
    screen-width 2/ hint-y COL-HINT COL-BG ui-draw-text-center
  then
  wait-choice
  COL-BG 0 hint-y screen-width ui-fh ui-rect
;

: start-text ( -- choice )
  ." Starting " start-name type
  ." . Press O for the Open Firmware prompt, C to choose a system." cr
  start-timeout wait-choice
;

: (start-os) ( -- menu? )
  gui-ready? >r
  other-boot-device? 0= if
    find-installed if
      to cur-sel
    else
      r> if scan-boot-entries num-entries 1 > exit then
      1 wait-choice
      dup CHOICE-MENU = if drop true exit then
      CHOICE-PROMPT <> if boot-default-xt ?dup if execute then then
      false exit
    then
  then
  r@ if
    ui-enter-gui 0= if r> drop true exit then
    ptr-open start-gui ptr-close
    dup CHOICE-PROMPT <> if
      ui-free-gui                      \ the text stays, or the menu is next
    else
      ui-leave-gui
    then
  else
    start-text
  then
  dup CHOICE-PROMPT = if r> 2drop false exit then
  CHOICE-MENU = if r> drop true exit then
  other-boot-device? if
    boot-default-xt ?dup if execute then
  else
    r@ to boot-quiet?
    boot-selected
    false to boot-quiet?
  then
  r> if
    boot-failed true
  else
    ." Boot failed." cr false
  then
;

\ ---------------------------------------------------------------------------
\ External Package Methods & Global Forth Hook Registration
\ ---------------------------------------------------------------------------

\ All instances share the list of systems. The question for the password opens
\ another one while the menu is there.
0 value #open

: alloc-entries ( -- ok? )
  entries-buf 0= if
    MAX-ENTRIES ENT-STRIDE * alloc-mem to entries-buf
  then
  entries-buf 0<>
;

external

: open ( -- flag )
  alloc-entries dup if #open 1+ to #open then
;

: close ( -- )
  #open 1- 0 max to #open
  #open if exit then
  entries-buf ?dup if
    MAX-ENTRIES ENT-STRIDE * free-mem
    0 to entries-buf
  then
;

: boot-menu ( -- )
  alloc-entries 0= if exit then
  gui-ready? if
    run-gui-picker
  else
    run-text-picker
  then
;

: setup ( -- )
  gui-ready? 0= if run-text-setup exit then
  picker-enter 0= if exit then
  run-setup-screen
  picker-leave
;

\ Start the system on the disk. Returns if the user prefers something else;
\ the flag tells whether that is the boot menu.
: start-os ( -- menu? )
  alloc-entries 0= if true exit then
  (start-os)
;

\ Ask for security-password. 0: no display, 1: it was right, 2: Esc
: verify-password ( esc? -- result )
  gui-ready? 0= if drop 0 exit then
  dup 0= run-password-screen if drop 1 exit then
  if 2 else 0 then
;

\ Interactive password lock screen (works in demo mode if no password set).
: password-screen ( -- )
  gui-ready? if
    false run-password-screen drop
  else
    ." Graphical display not active." cr
  then
;

headerless

\ Helper to invoke a method on /packages/boot-menu from global Forth words
: (call-boot-menu) ( meth-a meth-l -- )
  " " " boot-menu" find-package if
    open-package ?dup if
      >r r@ $call-method
      r> close-package
    else
      2drop
    then
  else
    2drop 2drop
  then
;

: (gui-boot-menu) ( -- )
  " boot-menu" (call-boot-menu)
;

: (gui-setup) ( -- )
  " setup" (call-boot-menu)
;

: (menu-start-os) ( -- menu? )
  " " " boot-menu" find-package if
    open-package ?dup if
      >r " start-os" r@ $call-method
      r> close-package
    else
      true
    then
  else
    2drop true
  then
;

: (gui-pw-screen) ( -- )
  " password-screen" (call-boot-menu)
;

: (gui-verify-pw) ( esc? -- result )
  " " " boot-menu" find-package if
    open-package ?dup if
      >r " verify-password" r@ $call-method
      r> close-package
    else
      drop 0
    then
  else
    2drop drop 0
  then
;

\ Wire deferred hooks in core Forth dictionary if present
['] (gui-boot-menu) " (boot-menu-xt)" find-xt ?dup if
  to-xt ?dup if execute else 2drop then
else
  drop
then

['] (gui-setup) " (setup-xt)" find-xt ?dup if
  to-xt ?dup if execute else 2drop then
else
  drop
then

['] (menu-start-os) " (start-os-xt)" find-xt ?dup if
  to-xt ?dup if execute else 2drop then
else
  drop
then

['] (gui-pw-screen) " (password-screen-xt)" find-xt ?dup if
  to-xt ?dup if execute else 2drop then
else
  drop
then

['] (gui-verify-pw) " (gui-verify-password)" find-xt ?dup if
  to-xt ?dup if execute else 2drop then
else
  drop
then

end0
