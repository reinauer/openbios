\ tag: Display device management
\ 
\ this code implements IEEE 1275-1994 ch. 5.3.6
\ 
\ Copyright (C) 2003-2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

hex 

\ 
\ 5.3.6.1 Terminal emulator routines
\ 

\ The following values are used and set by the terminal emulator
\ defined and described in 3.8.4.2
0 value line# ( -- line# )
0 value column# ( -- column# )
0 value inverse? ( -- white-on-black? )
0 value inverse-screen? ( -- black? )
0 value #lines ( -- rows )
0 value #columns ( -- columns )

\ The following values are used internally by both the 1-bit and the 
\ 8-bit frame-buffer support routines.
  
0 value frame-buffer-adr ( -- addr )
0 value screen-height    ( -- height )
0 value screen-width     ( -- width )
0 value window-top       ( -- border-height )
0 value window-left      ( -- border-width )
0 value char-height      ( -- height )
0 value char-width       ( -- width )
0 value fontbytes        ( -- bytes )

\ these values are used internally and do not represent any
\ official open firmware words
0 value char-min
0 value char-num
0 value font

0 value foreground-color
0 value background-color
ff value default-fg-color
0 value default-bg-color
1 value logo-color

\ While the machine starts by itself, the screen has the color of the boot menu
false value boot-colors?
0 value prompt-bg-color
create color-palette 100 cells allot

[IFDEF] CONFIG_SPARC32
\ The display ROMs that come with QEMU for the TCX and the CG3 find these values
\ by name, and expect the data in the cell after the execution token. So the
\ code starts with a branch over that cell.
: rom-value ( x "name< >" -- )
  parse-word 0 mk-hdr >r
  align here dup r@ hdr-xt + !
  30800002 ,                            \ ba,a .+8
  here dup r> hdr-body + ! rot ,        ( xt body )
  jit-dp @ here jit-dp !                ( xt body jit-dp )
  true b-packed ! swap hook-emit-value drop false b-packed !
  jit-dp @ dp ! align jit-dp !
  here over - ob-jit-flush
;
[ELSE]
: rom-value ( x "name< >" -- ) value ;
[THEN]

0 rom-value depth-bits
0 rom-value line-bytes
0 value display-ih

0 rom-value openbios-video-height
0 rom-value openbios-video-width

\ The following wordset is called the "defer word interface" of the 
\ terminal-emulator support package. It gets overloaded by fb1-install
\ or fb8-install (initiated by the framebuffer fcode driver)

defer draw-character    ( char -- )
defer reset-screen      ( -- )
defer toggle-cursor     ( -- )
defer erase-screen      ( -- )
defer blink-screen      ( -- )
defer invert-screen     ( -- )
defer insert-characters ( n -- )
defer delete-characters ( n -- )
defer insert-lines ( n -- )
defer delete-lines ( n -- )
defer draw-logo ( line# addr width height -- )

defer fb-emit ( x -- )

: depth-bytes ( -- bytes )
  depth-bits 1+ 8 /
;

\ 
\ 5.3.6.2 Frame-buffer support routines
\ 

\ For screens with 4K: 32x64, made from the 16x32 font
0 value (double-font)

: (double-byte) ( bits to -- )         \ each pixel becomes 2 x 2
  >r
  0 8 0 do                             ( bits line )
    over 1 i lshift and if 3 i 2* lshift or then
  loop
  nip
  dup 8 rshift dup r@ c! r@ 4 + c!
  ff and dup r@ 1+ c! r> 5 + c!
;

: (make-double-font) ( -- ok? )
  (double-font) if true exit then
  (romfont-16x32) dup 0= if exit then  ( font )
  10000 ['] alloc-mem catch if 2drop false exit then
  to (double-font)
  4000 0 do                            \ two bytes in each line
    dup i + c@
    i 2/ 8 * i 1 and 2* + (double-font) + (double-byte)
  loop
  drop true
;

\ The largest font that has 120 characters in a line, which is enough for
\ the banner. Smaller screens have fewer characters.
: (select-romfont) ( -- )
  openbios-video-width d# 640 >=
  openbios-video-height d# 480 >= and 0= if
    (romfont-8x8) to (romfont)
    d# 8 to (romfont-width)
    d# 8 to (romfont-height)
    exit
  then
  openbios-video-width d# 3840 >= if
    (make-double-font) if
      (double-font) to (romfont)
      d# 32 to (romfont-width)
      d# 64 to (romfont-height)
      exit
    then
  then
  openbios-video-width d# 120 / 2/ 2* 8 max d# 16 min
  dup (romfont-wide) 0= if drop 8 then
  dup (romfont-wide) to (romfont)
  dup to (romfont-width)
  2* to (romfont-height)
  ;

\ The last scan line of a character is always empty and not a part of the
\ font, so the height is one more than the number of lines in the font.
: default-font ( -- addr width height advance min-char #glyphs )
  (select-romfont)
  (romfont) (romfont-width) (romfont-height) 1+ (romfont-width) 7 + 8 / 0 100
  ;

: set-font ( addr width height advance min-char #glyphs -- )
  to char-num
  to char-min
  to fontbytes
  to char-height
  to char-width
  to font
  ;

: >font ( char -- addr )
  char-min -
  dup char-num u< 0= if drop 0 then
  char-height 1- * fontbytes *
  font +
  ;

: (fb-color@) ( col-ind -- val )
  h# ff and
  depth-bits d# 8 = if exit then
  cells color-palette + @
  depth-bits case
    d# 15 of
      dup d# 9 rshift h# 7c00 and
      over d# 6 rshift h# 03e0 and or
      swap d# 3 rshift h# 001f and or
    endof
    d# 16 of
      dup d# 8 rshift h# f800 and
      over d# 5 rshift h# 07e0 and or
      swap d# 3 rshift h# 001f and or
    endof
  endcase
  ;

: (fb-pix24!) ( rgb addr -- )
  bigendian? if
    over d# 16 rshift over c!
    over d# 8 rshift over 1+ c!
    swap h# ff and swap 2 + c!
  else
    over h# ff and over c!
    over d# 8 rshift over 1+ c!
    swap d# 16 rshift swap 2 + c!
  then
  ;

: (fb-pix24@) ( addr -- rgb )
  bigendian? if
    dup c@ d# 16 lshift
    over 1+ c@ d# 8 lshift or
    swap 2 + c@ or
  else
    dup 2 + c@ d# 16 lshift
    over 1+ c@ d# 8 lshift or
    swap c@ or
  then
  ;

: (fb8-color-store!) ( r g b index -- )
  dup 0 h# ff between if
    >r
    h# ff and
    swap h# ff and d# 8 lshift or
    swap h# ff and d# 16 lshift or
    r> cells color-palette + !
  else
    2drop 2drop
  then
  ;

: (fb8-color!) ( r g b index drv-xt -- )
  >r
  3 pick 3 pick 3 pick 3 pick (fb8-color-store!)
  r> ?dup if
    execute
  else
    2drop 2drop
  then
  ;

: fb8-color@ ( index -- r g b )
  dup 0 h# ff between if
    cells color-palette + @
    dup d# 16 rshift h# ff and
    over d# 8 rshift h# ff and
    rot h# ff and
  else
    drop 0 0 0
  then
  ;

: fb8-get-colors ( addr index #indices -- )
  dup 0<= if 3drop exit then
  0 do
    dup i + fb8-color@
    rot 4 pick c!
    swap 3 pick 1+ c!
    2 pick 2 + c!
    swap 3 + swap
  loop
  2drop
  ;

0 value (fb8-color!-xt)

: fb8-set-colors ( addr index #indices -- )
  dup 0<= if 3drop exit then
  my-self if
    s" color!" my-self ihandle>phandle find-method 0= if 0 then
  else
    0
  then to (fb8-color!-xt)
  0 do
    over dup c@
    over 1+ c@
    2 pick 2 + c@
    3 roll drop
    3 pick i +
    (fb8-color!-xt) ?dup if
      my-self call-package
    else
      (fb8-color-store!)
    then
    swap 3 + swap
  loop
  2drop
  ;

: (fb8-rect-setup) ( addr x y w h -- addr fb-addr row-bytes copy-bytes h true | false )
  frame-buffer-adr 0= line-bytes 0= or if
    2drop 2drop drop false exit
  then
  dup 0<= 2 pick 0<= or if
    2drop 2drop drop false exit
  then
  3 pick 0< 2 pick 0< or if
    2drop 2drop drop false exit
  then
  3 pick screen-width >= 2 pick screen-height >= or if
    2drop 2drop drop false exit
  then
  screen-height 3 pick - min >r
  dup depth-bytes * >r
  screen-width 3 pick - min
  depth-bytes *
  >r
  line-bytes * frame-buffer-adr +
  swap depth-bytes * +
  r> r> swap r>
  true
  ;

: fb8-draw-rectangle ( addr x y w h -- )
  (fb8-rect-setup) 0= if exit then
  0 do
    3 pick 3 pick 2 pick move
    >r >r
    line-bytes +
    swap r@ + swap
    r> r>
  loop
  2drop 2drop
  ;

: fb8-read-rectangle ( addr x y w h -- )
  (fb8-rect-setup) 0= if exit then
  0 do
    2 pick 4 pick 2 pick move
    >r >r
    line-bytes +
    swap r@ + swap
    r> r>
  loop
  2drop 2drop
  ;

\ 
\ 5.3.6.3 Display device support
\ 

\ 
\ 5.3.6.3.1 Frame-buffer package interface
\ 

\ The current instance is the one to draw with. Drivers may set up the screen
\ only when it is opened for the first time, but that instance can be closed
\ while others are still there.
: (set-display) ( -- )
  my-self to display-ih

  \ set /chosen display property
  my-self active-package 0 to my-self
  " /chosen" (find-dev) 0<> if
    active-package!
    display-ih encode-int " display" property
  then
  active-package! to my-self
;

\ All instances of a display share the state of its driver. If one of several
\ was closed, the driver would turn off the screen for the others, too: count
\ them and only let the last one do it.
: (display-opens) ( -- addr )
  s" (#opens)" active-package find-method 0= if
    s" variable (#opens)  0 (#opens) !" evaluate
    s" (#opens)" active-package find-method drop
  then
  execute
;

: (display-opened) ( addr -- )
  1 swap +!
  frame-buffer-adr if (set-display) then
;

: (display-close) ( xt addr -- )
  -1 over +!
  dup @ 0> if 2drop exit then
  0 swap ! execute
;

: is-install    ( xt -- )
  external
  \ Create open and other methods for this display device.
  \ Methods to be created: open, write, draw-logo, restore,
  \ color!, color@, get-colors, set-colors, draw-rectangle, read-rectangle
  (display-opens)
  s" open" is-func-begin
  swap compile,
  postpone literal
  ['] (display-opened) compile,
  -1 postpone literal
  is-func-end
  s" color!" active-package find-method 0= if 0 then
  overload
  s" color!" is-func-begin
  postpone literal
  ['] (fb8-color!) compile,
  is-func-end
  s" : write dup >r bounds ?do i c@ fb-emit loop r> ; " evaluate
  s" : draw-logo draw-logo ; " evaluate
  s" : restore reset-screen ; " evaluate
  s" : color@ fb8-color@ ; " evaluate
  s" : get-colors fb8-get-colors ; " evaluate
  s" : set-colors fb8-set-colors ; " evaluate
  s" : draw-rectangle fb8-draw-rectangle ; " evaluate
  s" : read-rectangle fb8-read-rectangle ; " evaluate
  s" dimensions" active-package find-method if
    drop
  else
    s" : dimensions screen-width screen-height ; " evaluate
  then
  ;

: is-remove    ( xt -- )
  external
  \ Create close method for this display device.
  (display-opens)
  s" close" is-func-begin
  swap postpone literal postpone literal
  ['] (display-close) compile,
  is-func-end
  ;
  
: is-selftest    ( xt -- )
  external
  \ Create selftest method for this display device.
  s" selftest" is-func-begin
  compile,
  is-func-end
  ;


\ 5.3.6.3.2 Generic one-bit frame-buffer support (optional)

\ The highest bit of a byte is the leftmost pixel. A set bit is black, the
\ color of the text. Characters can start at any bit, because fonts can be 10
\ or 12 pixels wide.

0 value f1-op                          \ 0: clear, 1: set, 2: invert
0 value f1-addr
0 value f1-src
0 value f1-step
0 value f1-x
0 value f1-w
0 value f1-xor
0 value f1-buf                         \ copy of one line
0 value f1-buf-size

: (fb1-mask!) ( mask addr -- )
  >r r@ c@ swap                        ( old mask )
  f1-op case
    0 of invert and endof
    1 of or endof
    >r xor r>
  endcase
  r> c!
;

\ Change pixels in one byte
: (fb1-part) ( count bit addr -- )
  >r >r h# ff00 swap rshift h# ff and r> rshift r> (fb1-mask!)
;

: (fb1-span) ( x width line-addr -- )
  to f1-addr to f1-w
  dup 3 rshift f1-addr + to f1-addr
  7 and ?dup if                        ( bit )
    8 over - f1-w min                  ( bit count )
    tuck swap f1-addr (fb1-part)
    f1-w swap - to f1-w
    f1-addr 1+ to f1-addr
  then
  f1-w 3 rshift ?dup if                ( #bytes )
    f1-op 2 = if
      f1-addr over bounds do i c@ h# ff xor i c! loop
    else
      f1-addr over f1-op if h# ff else 0 then fill
    then
    f1-addr + to f1-addr
  then
  f1-w 7 and ?dup if 0 f1-addr (fb1-part) then
;

: (fb1-fillrect) ( op x y width height -- )
  frame-buffer-adr 0= 2 pick 0<= or if 2drop 2drop drop exit then
  >r >r line-bytes * frame-buffer-adr + r> r>
  4 roll to f1-op                      ( x addr width height )
  0 ?do
    3dup swap (fb1-span)
    swap line-bytes + swap
  loop
  3drop
;

: (fb1-put) ( bits mask addr -- )
  >r invert r@ c@ and or r> c!
;

\ Write the upper count bits of a byte to any position
: (fb1-bits!) ( byte count x line-addr -- )
  over 3 rshift + to f1-addr           ( byte count x )
  7 and 8 swap - >r                    ( byte count  R: shift )
  h# ff00 swap rshift h# ff and        ( byte mask )
  tuck and r@ lshift swap r> lshift    ( bits16 mask16 )
  2dup 8 rshift swap 8 rshift swap f1-addr (fb1-put)
  h# ff and ?dup if                    ( bits16 mask )
    swap h# ff and swap f1-addr 1+ (fb1-put)
  else
    drop
  then
;

: (fb1-bits@) ( x line-addr -- byte )
  over 3 rshift +
  dup c@ 8 lshift swap 1+ c@ or        ( x bits16 )
  swap 7 and lshift 8 rshift h# ff and
;

\ Draw a picture. Its set bits are black, or white if black? is false.
0 value f1-line

: (fb1-blit) ( addr bytes/line x line-addr width height black? -- )
  if 0 else h# ff then to f1-xor
  >r to f1-w to f1-line to f1-x to f1-step to f1-src r>
  0 ?do
    f1-w 0 ?do
      f1-src i 3 rshift + c@ f1-xor xor
      f1-w i - 8 min
      f1-x i + f1-line (fb1-bits!)
    8 +loop
    f1-src f1-step + to f1-src
    f1-line line-bytes + to f1-line
  loop
;

\ Move pixels within one line
0 value f1-to

: (fb1-move) ( from to width line-addr -- )
  to f1-line to f1-w to f1-to to f1-x
  f1-line f1-buf line-bytes move
  f1-w 0 ?do
    f1-x i + f1-buf (fb1-bits@)
    f1-w i - 8 min
    f1-to i + f1-line (fb1-bits!)
  8 +loop
;

: (fb1-col>x) ( column -- x ) char-width * window-left + ;
: (fb1-line>y) ( line -- y ) char-height * window-top + ;
: (fb1-line>addr) ( line -- addr )
  (fb1-line>y) line-bytes * frame-buffer-adr +
;
: (fb1-paper) ( -- op ) inverse-screen? 1 and ;

: (fb1-move-chars) ( from to width -- )
  char-height 0 ?do
    3dup line# (fb1-line>addr) i line-bytes * + (fb1-move)
  loop
  3drop
;

: (fb1-clear-chars) ( column n -- )
  >r (fb1-paper) swap (fb1-col>x) line# (fb1-line>y)
  r> char-width * char-height (fb1-fillrect)
;

: (fb1-clear-lines) ( line n -- )
  >r (fb1-paper) window-left rot (fb1-line>y)
  #columns char-width * r> char-height * (fb1-fillrect)
;

: fb1-draw-character ( char -- )
  \ erase the line below the glyph
  inverse? 1 and column# (fb1-col>x) line# 1+ (fb1-line>y) 1-
  char-width 1 (fb1-fillrect)
  >font fontbytes column# (fb1-col>x) line# (fb1-line>addr)
  char-width char-height 1- inverse? 0= (fb1-blit)
;

: fb1-reset-screen ( -- )
  false to inverse?
  false to inverse-screen?
;

: fb1-toggle-cursor ( -- )
  2 column# (fb1-col>x) line# (fb1-line>y)
  char-width char-height 1- (fb1-fillrect)
;

: fb1-erase-screen ( -- )
  (fb1-paper) 0 0 screen-width screen-height (fb1-fillrect)
;

: fb1-invert-screen ( -- )
  2 0 0 screen-width screen-height (fb1-fillrect)
;

: fb1-blink-screen ( -- )
  fb1-invert-screen d# 50 ms
  fb1-invert-screen
;

: fb1-insert-characters ( n -- )
  #columns column# - min 0 max dup 0= if drop exit then
  >r column# (fb1-col>x) column# r@ + (fb1-col>x)
  #columns column# - r@ - char-width * (fb1-move-chars)
  column# r> (fb1-clear-chars)
;

: fb1-delete-characters ( n -- )
  #columns column# - min 0 max dup 0= if drop exit then
  >r column# r@ + (fb1-col>x) column# (fb1-col>x)
  #columns column# - r@ - char-width * (fb1-move-chars)
  #columns r@ - r> (fb1-clear-chars)
;

: fb1-insert-lines ( n -- )
  #lines line# - min 0 max dup 0= if drop exit then
  >r line# (fb1-line>addr) line# r@ + (fb1-line>addr)
  #lines line# - r@ - char-height * line-bytes * move
  line# r> (fb1-clear-lines)
;

: fb1-delete-lines ( n -- )
  #lines line# - min 0 max dup 0= if drop exit then
  >r line# r@ + (fb1-line>addr) line# (fb1-line>addr)
  #lines line# - r@ - char-height * line-bytes * move
  #lines r@ - r> (fb1-clear-lines)
;

: fb1-draw-logo ( line# addr width height -- )
  3 roll (fb1-line>addr) >r            ( addr width height  R: line-addr )
  over 7 + 3 rshift window-left 2swap  ( addr bytes/line x width height )
  r> -rot inverse-screen? 0= (fb1-blit)
;

: fb1-install ( width height #columns #lines -- )
  to #lines to #columns to screen-height to screen-width
  screen-width to openbios-video-width
  screen-height to openbios-video-height
  screen-width 7 + 3 rshift to line-bytes
  1 to depth-bits

  \ The copy needs one byte more, because pixels are read in pairs of bytes
  line-bytes 1+ f1-buf-size > if
    f1-buf ?dup if f1-buf-size free-mem then
    line-bytes 1+ dup to f1-buf-size alloc-mem to f1-buf
  then

  screen-width #columns char-width * - 2/ to window-left
  screen-height #lines char-height * - 2/ to window-top

  0 to column#
  0 to line#
  fb1-reset-screen
  (set-display)

  ['] fb1-draw-character to draw-character
  ['] fb1-toggle-cursor to toggle-cursor
  ['] fb1-erase-screen to erase-screen
  ['] fb1-blink-screen to blink-screen
  ['] fb1-invert-screen to invert-screen
  ['] fb1-insert-characters to insert-characters
  ['] fb1-delete-characters to delete-characters
  ['] fb1-insert-lines to insert-lines
  ['] fb1-delete-lines to delete-lines
  ['] fb1-draw-logo to draw-logo
  ['] fb1-reset-screen to reset-screen

  1 to default-fg-color
  0 to default-bg-color
  default-fg-color to foreground-color
  default-bg-color to background-color
  fb1-erase-screen
;

\ 5.3.6.3.3 Generic eight-bit frame-buffer support

\ Framebuffer blitters (8/15/16/24/32 bpp)
defer fb8-blitmask
defer fb8-fillrect
defer fb8-invertrect

0 value bm-fg
0 value bm-bg
0 value bm-w
0 value bm-h
0 value bm-xt
0 value bm-bpr

: (bm-bits-8) ( fb maskbyte nbits -- fb+nbits )
  0 ?do
    dup h# 80 and if bm-fg else bm-bg then
    2 pick c!
    2* swap 1+ swap
  loop
  drop
  ;

: (bm-bits-16) ( fb maskbyte nbits -- fb+2*nbits )
  0 ?do
    dup h# 80 and if bm-fg else bm-bg then
    2 pick w!
    2* swap 2 + swap
  loop
  drop
  ;

: (bm-bits-24) ( fb maskbyte nbits -- fb+3*nbits )
  0 ?do
    dup h# 80 and if bm-fg else bm-bg then
    2 pick (fb-pix24!)
    2* swap 3 + swap
  loop
  drop
  ;

: (bm-bits-32) ( fb maskbyte nbits -- fb+4*nbits )
  0 ?do
    dup h# 80 and if bm-fg else bm-bg then
    2 pick l!
    2* swap 4 + swap
  loop
  drop
  ;

: (bm-row) ( fb mask -- )
  bm-w >r
  begin r@ 0> while
    over over c@
    r@ d# 8 min
    dup >r bm-xt execute
    rot drop
    swap 1+
    r> r> swap - >r
  repeat
  r> drop 2drop
  ;

: (fb8-blitmask) ( fbaddr maskaddr width height fgcolor bgcolor -- )
  (fb-color@) to bm-bg
  (fb-color@) to bm-fg
  to bm-h
  to bm-w
  bm-w 0<= bm-h 0<= or if 2drop exit then
  depth-bits case
    d# 8  of ['] (bm-bits-8)  endof
    d# 15 of ['] (bm-bits-16) endof
    d# 16 of ['] (bm-bits-16) endof
    d# 24 of ['] (bm-bits-24) endof
    d# 32 of ['] (bm-bits-32) endof
    drop 2drop exit
  endcase to bm-xt
  bm-w d# 7 + d# 3 rshift to bm-bpr
  bm-w d# 8 = if
    depth-bits d# 8 = if
      bm-h 0 do
        dup c@ dup 0= if
          drop over d# 8 bm-bg fill
        else
          dup h# ff = if
            drop over d# 8 bm-fg fill
          else
            2 pick swap d# 8 (bm-bits-8) drop
          then
        then
        1+ swap line-bytes + swap
      loop
      2drop exit
    then
    bm-h 0 do
      2dup c@ d# 8 bm-xt execute drop
      1+ swap line-bytes + swap
    loop
    2drop exit
  then
  bm-h 0 do
    2dup (bm-row)
    bm-bpr + swap line-bytes + swap
  loop
  2drop
  ;

0 value fr-col
0 value fr-w
0 value fr-h
0 value fr-rbytes

: (fb8-fillrect) ( col-ind x y width height -- )
  display-ih 0= frame-buffer-adr 0= or if 2drop 2drop drop exit then
  to fr-h to fr-w
  fr-w 0<= fr-h 0<= or if 2drop drop exit then
  2dup 0< swap 0< or if 2drop drop exit then
  over fr-w + openbios-video-width >
  over fr-h + openbios-video-height > or if 2drop drop exit then
  line-bytes * frame-buffer-adr +
  swap depth-bytes * +
  swap (fb-color@) to fr-col
  fr-w depth-bytes * to fr-rbytes
  depth-bits d# 8 = if
    fr-h 0 do
      dup fr-rbytes fr-col fill
      line-bytes +
    loop
    drop exit
  then
  dup
  depth-bits case
    d# 15 of fr-w 0 do fr-col over w! 2 + loop endof
    d# 16 of fr-w 0 do fr-col over w! 2 + loop endof
    d# 24 of fr-w 0 do fr-col over (fb-pix24!) 3 + loop endof
    d# 32 of fr-w 0 do fr-col over l! 4 + loop endof
    2drop exit
  endcase drop
  dup line-bytes +
  fr-h 1- 0 ?do
    2dup fr-rbytes move
    line-bytes +
  loop
  2drop
  ;

0 value ir-fg
0 value ir-bg

: (fb8-invertrect) ( x y width height fgcolor bgcolor -- )
  display-ih 0= frame-buffer-adr 0= or if 2drop 2drop 2drop exit then
  (fb-color@) to ir-bg
  (fb-color@) to ir-fg
  to fr-h to fr-w
  fr-w 0<= fr-h 0<= or if 2drop exit then
  2dup 0< swap 0< or if 2drop exit then
  over fr-w + openbios-video-width >
  over fr-h + openbios-video-height > or if 2drop exit then
  line-bytes * frame-buffer-adr +
  swap depth-bytes * +
  depth-bits case
    d# 8 of
      fr-h 0 do
        dup fr-w 0 do
          dup c@
          dup ir-fg = if drop ir-bg over c!
          else ir-bg = if ir-fg over c! then then
          1+
        loop drop
        line-bytes +
      loop drop
    endof
    d# 15 of
      fr-h 0 do
        dup fr-w 0 do
          dup w@
          dup ir-fg = if drop ir-bg over w!
          else ir-bg = if ir-fg over w! then then
          2 +
        loop drop
        line-bytes +
      loop drop
    endof
    d# 16 of
      fr-h 0 do
        dup fr-w 0 do
          dup w@
          dup ir-fg = if drop ir-bg over w!
          else ir-bg = if ir-fg over w! then then
          2 +
        loop drop
        line-bytes +
      loop drop
    endof
    d# 24 of
      fr-h 0 do
        dup fr-w 0 do
          dup (fb-pix24@)
          dup ir-fg = if drop ir-bg over (fb-pix24!)
          else ir-bg = if ir-fg over (fb-pix24!) then then
          3 +
        loop drop
        line-bytes +
      loop drop
    endof
    d# 32 of
      fr-h 0 do
        dup fr-w 0 do
          dup l@
          dup ir-fg = if drop ir-bg over l!
          else ir-bg = if ir-fg over l! then then
          4 +
        loop drop
        line-bytes +
      loop drop
    endof
    drop
  endcase
  ;

['] (fb8-blitmask) to fb8-blitmask
['] (fb8-fillrect) to fb8-fillrect
['] (fb8-invertrect) to fb8-invertrect

: fb8-line2addr ( line -- addr )
  window-top +
  line-bytes *
  frame-buffer-adr + 
  window-left depth-bytes * +
;

: fb8-curpos2addr ( col line -- addr )
  char-height * fb8-line2addr
  swap char-width * depth-bytes * +
;

: fb8-copy-lines ( count from to -- )
  window-top + line-bytes * frame-buffer-adr + swap
  window-top + line-bytes * frame-buffer-adr + swap
  rot line-bytes * move
;

: fb8-clear-lines ( count line -- )
  inverse-screen? if foreground-color else background-color then window-left
  2 pick window-top +
  #columns char-width *
  5 pick
  fb8-fillrect
  2drop
;
  
0 value dc-fg
0 value dc-bg

: fb8-draw-character ( char -- )
  foreground-color background-color inverse? if swap then
  to dc-bg to dc-fg

  \ erase the line below the glyph
  dc-bg
  column# char-width * window-left +
  line# 1+ char-height * window-top + 1-
  char-width 1 fb8-fillrect

  >font column# line# fb8-curpos2addr swap      ( addr glyph )
  char-width 7 + 8 / fontbytes = if
    char-width char-height 1- dc-fg dc-bg fb8-blitmask
  else
    \ The lines of the font have padding
    char-height 1- 0 ?do
      2dup char-width 1 dc-fg dc-bg fb8-blitmask
      fontbytes + swap line-bytes + swap
    loop
    2drop
  then
  ;

: fb8-reset-screen ( -- )
  false to inverse?
  false to inverse-screen?
  default-fg-color to foreground-color
  default-bg-color to background-color
  ;

: fb8-toggle-cursor ( -- )
  column# char-width * window-left +
  line# char-height * window-top +
  char-width char-height 1-
  foreground-color background-color
  fb8-invertrect
  ;

: fb8-erase-screen ( -- )
  inverse-screen? if
    foreground-color
  else
    background-color
  then
  0 0 screen-width screen-height
  fb8-fillrect
  ;

: fb8-invert-screen ( -- )
  0 0 screen-width screen-height
  background-color foreground-color
  fb8-invertrect
  ;

: fb8-blink-screen ( -- )
  fb8-invert-screen d# 50 ms
  fb8-invert-screen
  ;
  
: fb8-insert-characters ( n -- )
  #columns column# - min 0 max
  dup 0= if drop exit then
  #columns column# - over - dup 0> if
    char-width * depth-bytes *         ( n numbytescopy )
    over column# + line# fb8-curpos2addr
    column# line# fb8-curpos2addr      ( n numbytescopy destaddr srcaddr )
    char-height 0 do
      3dup swap rot move
      line-bytes + swap line-bytes + swap
    loop
    3drop
  else
    drop
  then

  background-color
  column# char-width * window-left + line# char-height * window-top +
  3 pick char-width * char-height
  fb8-fillrect
  drop
  ;

: fb8-delete-characters ( n -- )
  #columns column# - min 0 max
  dup 0= if drop exit then
  #columns column# - over - dup 0> if
    char-width * depth-bytes *         ( n numbytescopy )
    over column# + line# fb8-curpos2addr
    column# line# fb8-curpos2addr swap ( n numbytescopy destaddr srcaddr )
    char-height 0 do
      3dup swap rot move
      line-bytes + swap line-bytes + swap
    loop
    3drop
  else
    drop
  then

  background-color
  over #columns swap - char-width * window-left + line# char-height * window-top +
  3 pick char-width * char-height
  fb8-fillrect
  drop
  ;

: fb8-insert-lines ( n -- )
  #lines line# - min 0 max
  dup 0= if drop exit then
  #lines line# - over - dup 0> if
    char-height *                      ( n numlinescopy )
    line# char-height *                ( n numlinescopy from )
    2 pick char-height * over +        ( n numlinescopy from to )
    fb8-copy-lines
  else
    drop
  then

  char-height * line# char-height *
  fb8-clear-lines
  ;

: fb8-delete-lines ( n -- )
  #lines line# - min 0 max
  dup 0= if drop exit then
  #lines line# - over - dup 0> if
    char-height *                      ( n numlinescopy )
    over line# + char-height *         ( n numlinescopy from )
    line# char-height *                ( n numlinescopy from to )
    fb8-copy-lines
  else
    drop
  then

  #lines over - char-height *
  dup #lines char-height * swap - swap
  fb8-clear-lines
  drop
;


\ Cards of Sun have a logo of their own. They draw it instead of the logo that
\ they get when that is the one of Sun, which they know by these four bytes.
\ So the banner gives them this copy of our logo.
0 value (signed-logo)

: (sign-logo) ( -- addr )
  (signed-logo) 0= if
    200 alloc-mem to (signed-logo)
    (romlogo-64x64) (signed-logo) 200 move
    bfdfdfe7 lbsplit (signed-logo) 92 + 4 bounds do i c! loop
  then
  (signed-logo)
;

: fb8-draw-logo ( line# addr width height -- )
  \ The card does not want its own, so use the logo without the four bytes
  2 pick (signed-logo) = if rot drop (romlogo-64x64) -rot then
  >r >r >r
  char-height * window-top +
  line-bytes *
  window-left depth-bytes * +
  frame-buffer-adr +
  r> r> r>
  inverse-screen? if
    default-bg-color default-fg-color
  else
    logo-color default-bg-color
  then
  fb8-blitmask
;

\ Did the card replace the function that draws the logo?
: (card-logo?) ( -- flag )
  ['] draw-logo behavior
  dup ['] fb8-draw-logo <> swap ['] fb1-draw-logo <> and
;

0 value cl-ih
0 value cl-pal
0 value cl-pix
0 value cl-w
0 value cl-h
0 value cl-nc
0 value cl-base
0 value cl-buf
0 value cl-lut
0 value cl-bsize
0 value cl-y
0 value cl-big                         \ enlarged copy of the pixels

\ The logo is larger on a screen with many pixels. The boot menu has the
\ same limit.
: (logo-scale) ( -- n )
  openbios-video-width openbios-video-height max
  dup d# 3840 >= if drop 4 exit then
  d# 1600 >= if 2 else 1 then
;

: (rgb>pixel) ( r g b -- pix )
  depth-bits case
    d# 15 of
      rot d# 3 rshift d# 10 lshift
      rot d# 3 rshift d# 5 lshift or
      swap d# 3 rshift or
      exit
    endof
    d# 16 of
      rot d# 3 rshift d# 11 lshift
      rot d# 2 rshift d# 5 lshift or
      swap d# 3 rshift or
      exit
    endof
  endcase
  rot d# 16 lshift
  rot d# 8 lshift or
  swap or
;

: (enlarge-logo) ( -- )
  (logo-scale) dup 1 = if drop exit then
  cl-w cl-h * over dup * * ['] alloc-mem catch if 2drop exit then to cl-big
  cl-big                               ( scale to )
  cl-h 0 do
    cl-w 0 do
      cl-pix j cl-w * + i + c@         ( scale to pixel )
      >r 2dup swap r> fill
      over +
    loop
    \ The line is there once, copy it for the others
    over 1 ?do
      over cl-w * 2dup - over 3 pick swap move  ( scale to line-size )
      +
    loop
  loop
  drop
  cl-big to cl-pix
  dup cl-w * to cl-w  cl-h * to cl-h
;

\ Render the embedded 100x100 color boot logo at a specific text line# via stdout
\ display methods. On 8bpp, programs only [base..base+ncolors-1] (16..254) via
\ set-colors, preserving ISO 6429-1983 (0..15) and foreground 0xff; on
\ 15/16/24/32 bpp, expands indices to native pixels in RAM and blits via
\ draw-rectangle.
: (draw-color-logo) ( line# ih -- drawn? )
  depth-bits d# 8 < if 2drop false exit then
  swap 0 max char-height * window-top + to cl-y
  (color-logo-info) 0= if drop false exit then
  to cl-base to cl-nc to cl-h to cl-w to cl-pix to cl-pal to cl-ih
  (enlarge-logo)
  screen-width 0> if
    cl-w screen-width <= cl-y cl-h + screen-height <= and 0= if false exit then
  then
  s" draw-rectangle" cl-ih ihandle>phandle find-method 0= if
    false exit
  then drop
  depth-bits d# 8 = if
    s" set-colors" cl-ih ihandle>phandle find-method 0= if
      false exit
    then drop
    cl-pal cl-base cl-nc s" set-colors" cl-ih $call-method
    cl-pix window-left cl-y cl-w cl-h s" draw-rectangle" cl-ih $call-method
    true exit
  then
  depth-bits d# 15 <> depth-bits d# 16 <> and
  depth-bits d# 24 <> and depth-bits d# 32 <> and if
    false exit
  then
  cl-w cl-h * depth-bytes * to cl-bsize
  cl-bsize 0<= if false exit then
  cl-bsize ['] alloc-mem catch if drop false exit then to cl-buf
  cl-nc cells ['] alloc-mem catch if
    drop cl-buf cl-bsize free-mem false exit
  then to cl-lut
  cl-nc 0 do
    cl-pal i d# 3 * +
    dup c@ over 1+ c@ rot d# 2 + c@
    (rgb>pixel)
    cl-lut i cells + !
  loop
  cl-buf
  depth-bits case
    d# 15 of
      cl-pix cl-w cl-h * bounds do
        i c@ cl-base - 0 max cl-nc 1- min cells cl-lut + @
        over w! d# 2 +
      loop
    endof
    d# 16 of
      cl-pix cl-w cl-h * bounds do
        i c@ cl-base - 0 max cl-nc 1- min cells cl-lut + @
        over w! d# 2 +
      loop
    endof
    d# 24 of
      cl-pix cl-w cl-h * bounds do
        i c@ cl-base - 0 max cl-nc 1- min cells cl-lut + @
        over (fb-pix24!) d# 3 +
      loop
    endof
    d# 32 of
      cl-pix cl-w cl-h * bounds do
        i c@ cl-base - 0 max cl-nc 1- min cells cl-lut + @
        over l! d# 4 +
      loop
    endof
  endcase
  drop
  cl-buf window-left cl-y cl-w cl-h s" draw-rectangle" cl-ih $call-method
  cl-lut cl-nc cells free-mem
  cl-buf cl-bsize free-mem
  true
;

: fb8-draw-color-logo-at ( line# ih -- drawn? )
  0 to cl-big
  (draw-color-logo)
  cl-big if cl-big cl-w cl-h * free-mem then
;

: fb8-draw-color-logo ( ih -- drawn? )
  0 swap fb8-draw-color-logo-at
;

\ IEEE 1275 16-Color Text Extension (ISO 6429-1983) standard 16-color palette
create iso6429-palette
  000000 , 0000aa , 00aa00 , 00aaaa ,
  aa0000 , aa00aa , aa5500 , aaaaaa ,
  555555 , 5555ff , 55ff55 , 55ffff ,
  ff5555 , ff55ff , ffff55 , ffffff ,

: fb8-install ( width height #columns #lines -- )

  \ set state variables
  to #lines
  to #columns
  to screen-height
  to screen-width

  \ Our own drivers set these for other depths. The standard only knows 8 bits
  \ and lines without padding.
  screen-width openbios-video-width <> if
    screen-width to openbios-video-width
    screen-height to openbios-video-height
    screen-width to line-bytes
    d# 8 to depth-bits
  then

  \ Leave a clean workstation-style border margin if caller filled the full screen
  #columns char-width * d# 32 + screen-width > #columns d# 40 > and if
    #columns 4 - to #columns
  then
  #lines char-height * d# 32 + screen-height > #lines d# 16 > and if
    #lines 4 - to #lines
  then

  screen-width #columns char-width * - 2/ to window-left
  screen-height #lines char-height * - 2/ to window-top
  
  0 to column#
  0 to line#
  0 to inverse? 
  0 to inverse-screen?

  (set-display)

  \ set defer functions to 8bit versions

  ['] fb8-draw-character to draw-character
  ['] fb8-toggle-cursor to toggle-cursor
  ['] fb8-erase-screen to erase-screen
  ['] fb8-blink-screen to blink-screen
  ['] fb8-invert-screen to invert-screen
  ['] fb8-insert-characters to insert-characters
  ['] fb8-delete-characters to delete-characters
  ['] fb8-insert-lines to insert-lines
  ['] fb8-delete-lines to delete-lines
  ['] fb8-draw-logo to draw-logo
  ['] fb8-reset-screen to reset-screen

  \ setup base grayscale palette
  10101 color-palette 100 0 do
    dup 2 pick i * swap ! cell+
  loop 2drop

  \ populate ISO 6429-1983 16-color entries at indices 0..15
  iso6429-palette color-palette 10 cells move

  \ Recommended Practice: 16-Color Text Extension vs classic IEEE 1275 / Sun palette
  s" iso6429-1983-colors" get-my-property if
    \ Classic IEEE 1275 / Sun OBP: crisp white bg (0), indigo-blue logo (1), black fg (ff)
    ffffff color-palette 0 cells + !
    4b55a2 color-palette 1 cells + !
    000000 color-palette ff cells + !
    0 to default-bg-color
    ff to default-fg-color
    1 to logo-color
  else
    \ ISO 6429-1983: black fg (0), bright-white bg (15), blue logo (1)
    2drop
    d# 15 to default-bg-color
    0 to default-fg-color
    1 to logo-color
  then

  boot-colors? if
    default-bg-color to prompt-bg-color
    \ An entry of the palette that the menu does not change
    b8b8b8 color-palette f4 cells + !
    f4 to default-bg-color
  then

  default-fg-color to foreground-color
  default-bg-color to background-color

  \ load palette onto the hardware
  my-self if
    s" color!" my-self ihandle>phandle find-method 0= if 0 then
  else
    0
  then to (fb8-color!-xt)
  color-palette 100 0 do
    (fb8-color!-xt) if
      dup @ ff0000 and d# 16 rshift
      1 pick @ ff00 and d# 8 rshift
      2 pick @ ff and
      i
      (fb8-color!-xt) my-self call-package
    then
    cell+
  loop drop

  fb8-erase-screen
;

false value (fw-cfg-video?)
h# 8000 value (fw-cfg-w-key)
h# 8001 value (fw-cfg-h-key)
h# 8002 value (fw-cfg-d-key)

[IFDEF] CONFIG_QEMU
true to (fw-cfg-video?)
[THEN]

[IFDEF] CONFIG_SPARC32
h# 8001 to (fw-cfg-w-key)
h# 8002 to (fw-cfg-h-key)
h# 8000 to (fw-cfg-d-key)
[THEN]

\ The size is for machines where QEMU does not tell another one
: (setup-video) ( width height -- )
  to openbios-video-height
  dup to openbios-video-width
  to line-bytes
  d# 8 to depth-bits

  (fw-cfg-video?) if
    s" fw-cfg-read-i16" $find if
      >r
      (fw-cfg-w-key) r@ execute       ( w )
      (fw-cfg-h-key) r@ execute       ( w h )
      (fw-cfg-d-key) r> execute       ( w h d )
      2 pick 0<> 2 pick 0<> and over 0<> and if
        dup to depth-bits
        over to openbios-video-height
        2 pick to openbios-video-width
        nip d# 7 + d# 8 / * to line-bytes
      else
        3drop
      then
    else
      2drop
    then
  then

  (select-romfont)

  my-self active-package 0 to my-self
  s" /options" (find-dev) if
    active-package!
    base @ >r decimal
    openbios-video-width (romfont-width) /
    0 <# #s #> encode-string s" screen-#columns" property
    openbios-video-height (romfont-height) /
    0 <# #s #> encode-string s" screen-#rows" property
    r> base !
  then
  active-package! to my-self
;

: setup-video ( -- )
  d# 800 d# 600 (setup-video)
;
