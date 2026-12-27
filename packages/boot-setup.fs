\ tag: setup screen of the boot menu
\
\ The settings of the firmware, and what there is to know about the machine.
\ The pages are chosen like the systems in the boot menu, and the rows of the
\ page are below. Without a graphical display there is a list with numbers.
\
\ Every row comes from a word that describes it, so both kinds of display
\ show the same. All settings are configuration variables: whatever is
\ changed here can be changed with setenv as well.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

" auto-boot?"          find-xt value auto-boot-xt
" boot-command"        find-xt value boot-command-xt
" security-mode"       find-xt value sec-mode-xt
" security-#badlogins" find-xt value bad-logins-xt
" ($setenv)"           find-xt value set-var-xt
" $setenv"             find-xt value store-var-xt
" (flush-nvram)"       find-xt value flush-xt
" set-defaults"        find-xt value set-defaults-xt
" password"            find-xt value password-xt
" (ask-password)"      find-xt value ask-password-xt
0 value log-len-xt                     \ these are defined after this package
0 value log-read-xt
" (romfont)"           find-xt value con-font-xt
" (romfont-width)"     find-xt value con-width-xt
" (romfont-height)"    find-xt value con-height-xt
" (banner-machine)"    find-xt value machine-xt
" (banner-cpu-info)"   find-xt value cpu-info-xt
" (bn-cpu-cnt)"        find-xt value cpu-count-xt
" (bn-cpu-name)"       find-xt value cpu-name-xt
" (bn-cpu-nlen)"       find-xt value cpu-nlen-xt
" (bn-cpu-mhz)"        find-xt value cpu-mhz-xt
" (bn-has-speed?)"     find-xt value has-speed-xt
" (banner-memory-mib)" find-xt value memory-mib-xt
" (memory-property)"   find-xt value memory-prop-xt
" builtin-banner"      find-xt value version-xt
" (net-address)"       find-xt value net-address-xt

\ ---------------------------------------------------------------------------
\ Rows
\ ---------------------------------------------------------------------------

0 constant ROW-INFO
1 constant ROW-SWITCH
2 constant ROW-CHOICE
3 constant ROW-ACTION
4 constant ROW-HEAD                    \ the name of a group of rows

\ The row that was described last
0 value row-label
0 value row-label-len
0 value row-value
0 value row-value-len
0 value row-kind
false value row-on?                    \ can it be changed now?
false value row-true?                  \ position of a switch

: row! ( label$ value$ kind on? -- )
  to row-on? to row-kind
  to row-value-len to row-value to row-label-len to row-label
;

false value su-text?                   \ no graphical display
false value su-dirty?                  \ is something not stored yet?
false value su-confirm?                \ has to be confirmed with another key

: set-var ( value$ name$ -- )
  set-var-xt catch if 2drop 2drop then
  true to su-dirty?
;

: store-vars ( -- )
  su-dirty? if false to su-dirty? flush-xt execute then
;

\ Variables for the password take effect immediately
: store-var ( value$ name$ -- )
  store-var-xt catch if 2drop 2drop then
;

\ --- Startup ---

d# 80 buffer: own-command              \ what was there before
0 value own-command-len

: own-command$ ( -- str len ) own-command own-command-len ;

: remember-command ( -- )
  boot-command-xt execute d# 80 min
  dup to own-command-len own-command swap move
;

: known-command? ( str len -- flag )
  2dup " start-os" $= if 2drop true exit then
  2dup " boot" $= if 2drop true exit then
  " boot-menu" $=
;

: command-name ( -- str len )
  boot-command-xt execute
  2dup " start-os" $= if 2drop " First system on the disk" exit then
  2dup " boot" $= if 2drop " Open Firmware boot-device" exit then
  2dup " boot-menu" $= if 2drop " Boot menu" exit then
  d# 24 min
;

: next-command ( -- str len )
  boot-command-xt execute
  2dup " start-os" $= if 2drop " boot-menu" exit then
  2dup " boot-menu" $= if 2drop " boot" exit then
  " boot" $= own-command$ known-command? 0= and if own-command$ exit then
  " start-os"
;

: next-timeout ( ms -- ms' )
  dup d#  1000 < if drop d#  1000 exit then
  dup d#  2000 < if drop d#  2000 exit then
  dup d#  3000 < if drop d#  3000 exit then
  dup d#  5000 < if drop d#  5000 exit then
      d# 10000 < if d# 10000 else d# 1000 then
;

: timeout-name ( -- str len )
  probe-reset
  boot-timeout-xt execute 0 max
  dup d# 1000 mod if
    probe-cat-num "  ms"
  else
    d# 1000 / dup probe-cat-num 1 = if "  second" else "  seconds" then
  then
  probe-cat probe-buf probe-len
;

: auto-boot? ( -- flag ) auto-boot-xt execute 0<> ;

4 constant #startup

: startup-row ( row -- )
  case
    0 of
      auto-boot? to row-true?
      " Start automatically" row-true? if " On" else " Off" then
      ROW-SWITCH true row!
    endof
    1 of
      " What to start" command-name ROW-CHOICE auto-boot? row!
    endof
    2 of
      " Wait for a key" timeout-name ROW-CHOICE
      auto-boot? boot-command-xt execute " start-os" $= and row!
    endof
    3 of
      " Restore the default settings"
      su-confirm? if " Press again to confirm" else 0 0 then
      ROW-ACTION true row!
    endof
  endcase
;

: startup-help ( row -- str len )
  case
    0 of " Without this, the machine stops at the Open Firmware prompt." exit endof
    1 of " What runs after power on. The variable boot-device can name another device." exit endof
    2 of " The time to press F4 for the boot menu or Esc for the prompt." exit endof
    3 of " All variables of Open Firmware. The password is kept." exit endof
  endcase
  0 0
;

: startup-change ( row -- )
  case
    0 of
      auto-boot? if " false" else " true" then " auto-boot?" set-var
    endof
    1 of next-command " boot-command" set-var endof
    2 of
      probe-reset boot-timeout-xt execute next-timeout probe-cat-num
      probe-buf probe-len " auto-boot-timeout" set-var
    endof
    3 of
      su-confirm? 0= if true to su-confirm? exit then
      set-defaults-xt catch drop
      remember-command
    endof
  endcase
  false to su-confirm?
;

\ --- Security ---

: password-set? ( -- flag ) cur-sec-password nip 0> ;
: sec-mode ( -- n ) sec-mode-xt execute ;

: mode-name ( -- str len )
  sec-mode case
    1 of " To change anything" exit endof
    2 of " To start as well" exit endof
  endcase
  " Never"
;

4 constant #security

: security-row ( row -- )
  case
    0 of
      " Password" password-set? if " Set" else " Not set" then
      ROW-ACTION true row!
    endof
    1 of " Ask for the password" mode-name ROW-CHOICE password-set? row! endof
    2 of
      " Remove the password"
      su-confirm? if " Press again to confirm" else 0 0 then
      ROW-ACTION password-set? row!
    endof
    3 of
      probe-reset bad-logins-xt execute 0 max probe-cat-num
      " Wrong passwords so far" probe-buf probe-len ROW-INFO true row!
    endof
  endcase
;

: security-help ( row -- str len )
  case
    0 of " Choose a new password." exit endof
    1 of " For the prompt, the settings, and to start another system than usual." exit endof
    2 of " The machine does not ask for a password any more." exit endof
  endcase
  0 0
;

defer new-password

: security-change ( row -- )
  case
    0 of
      su-text? if password-xt catch drop else new-password then
    endof
    1 of
      sec-mode case
        0 of " command" endof
        1 of " full" endof
        " none" rot
      endcase
      " security-mode" store-var
    endof
    2 of
      su-confirm? 0= if true to su-confirm? exit then
      " none" " security-mode" store-var
      " " " security-password" store-var
    endof
  endcase
  false to su-confirm?
;

\ --- System information ---

d# 14 constant #SYS-MAX
d# 64 constant /SYS-VALUE
#SYS-MAX 2* cells buffer: sys-labels   \ address and length
#SYS-MAX cells buffer: sys-lens
#SYS-MAX /SYS-VALUE * buffer: sys-values
0 value #system

: add-sys ( label$ value$ -- )
  dup 0<= #system #SYS-MAX >= or if 2drop 2drop exit then
  /SYS-VALUE min
  dup sys-lens #system cells + !
  sys-values #system /SYS-VALUE * + swap move
  sys-labels #system 2* cells +        ( label len addr )
  tuck cell+ ! !
  #system 1+ to #system
;

: node-text ( name$ phandle -- str len )  \ empty if there is none
  get-package-property if 0 0 exit then
  decode-string 2swap 2drop
;

: device-text ( name$ device$ -- str len )
  find-dev-xt execute if node-text else 2drop 0 0 then
;

: add-processor ( -- )
  cpu-info-xt 0= if exit then
  cpu-info-xt execute
  probe-reset
  cpu-count-xt execute 1 > if
    cpu-count-xt execute probe-cat-num "  x " probe-cat
  then
  cpu-name-xt execute cpu-nlen-xt execute 2dup probe-cat
  has-speed-xt execute 0= cpu-mhz-xt execute 0> and if
    bl probe-cat-ch cpu-mhz-xt execute probe-cat-num "  MHz" probe-cat
  then
  " Processor" probe-buf probe-len add-sys
;

: add-memory ( -- )
  memory-mib-xt 0= if exit then
  memory-mib-xt execute ?dup 0= if exit then
  probe-reset
  dup h# 3ff and if
    probe-cat-num "  MB"
  else
    d# 10 rshift probe-cat-num "  GB"
  then probe-cat
  " memory-type" memory-prop-xt execute if
    decode-string 2swap 2drop bl probe-cat-ch probe-cat
  then
  " Memory" probe-buf probe-len add-sys
;

: hex-digit ( n -- ) h# f and dup d# 9 > if d# 39 + then h# 30 + probe-cat-ch ;

: add-network ( phandle -- )
  dup net-address-xt execute 0= if drop exit then  ( phandle addr )
  probe-reset
  6 0 do
    i if h# 3a probe-cat-ch then
    dup i + c@ dup 4 rshift hex-digit hex-digit
  loop
  drop
  wifi-node? if " Wi-Fi address" else " Ethernet address" then
  probe-buf probe-len add-sys
;

: add-networks ( -- )
  net-address-xt 0= if exit then
  " iterate-device-type" find-xt ?dup 0= if exit then
  >r
  0 begin " network" r@ execute ?dup while dup add-network repeat
  r> drop
;

: serial-number ( -- str len )
  " vpd-find" find-xt ?dup if
    " serial_number" rot execute if exit then
  then
  " serial-number" " /" device-text
;

: add-controller ( -- )
  " ro-version" " keyboard-light" device-text dup 0= if 2drop exit then
  " running-image" " keyboard-light" device-text " RW" $= if
    2drop " rw-version" " keyboard-light" device-text
  then
  " Embedded controller" 2swap add-sys
;

: add-battery ( -- )
  batt-charge 0= if exit then
  drop probe-reset probe-cat-num "  %" probe-cat
  " Battery" probe-buf probe-len add-sys
;

: look-at-system ( -- )
  0 to #system
  machine-xt if " Computer" machine-xt execute add-sys then
  " Serial number" serial-number add-sys
  add-processor add-memory
  version-xt if " Firmware" version-xt execute add-sys then
  " coreboot" " version" " /firmware/coreboot" device-text add-sys
  add-controller
  add-networks
  add-battery
  su-text? 0= if
    probe-reset screen-width probe-cat-num "  x " probe-cat
    screen-height probe-cat-num
    " Screen" probe-buf probe-len add-sys
  then
;

: system-row ( row -- )
  >r
  sys-labels r@ 2* cells + dup @ swap cell+ @
  sys-values r@ /SYS-VALUE * + sys-lens r> cells + @
  ROW-INFO true row!
;

fload boot-platform.fs
fload boot-tpm.fs
fload boot-secure.fs

\ ---------------------------------------------------------------------------
\ Pages
\ ---------------------------------------------------------------------------

0 constant PG-STARTUP
1 constant PG-SECURITY
2 constant PG-SYSTEM
3 constant PG-LOG
4 constant PG-PLATFORM
5 constant PG-TPM
6 constant PG-SECURE

0 value su-page

: log-there? ( -- flag )
  " (cbmc-len)" find-xt to log-len-xt
  " (cbmc-read)" find-xt to log-read-xt
  log-len-xt dup if execute 0> then
;

\ The pages that this machine has, in the order of the tabs
7 buffer: su-tabs
0 value #tabs

: add-tab ( page -- ) su-tabs #tabs + c! #tabs 1+ to #tabs ;
: tab-page ( tab -- page ) su-tabs + c@ ;
: page-tab ( page -- tab )
  #tabs 0 ?do i tab-page over = if drop i unloop exit then loop drop 0
;

: find-tabs ( -- )
  0 to #tabs
  PG-SYSTEM add-tab
  PG-STARTUP add-tab
  platform-there? if PG-PLATFORM add-tab then
  PG-SECURITY add-tab
  secure-there? if PG-SECURE add-tab then
  tpm-there? if PG-TPM add-tab then
  log-there? if PG-LOG add-tab then
;

: page-name ( page -- str len )
  case
    PG-STARTUP  of " Startup" exit endof
    PG-SECURITY of " Security" exit endof
    PG-SYSTEM   of " System" exit endof
    PG-PLATFORM of " Platform" exit endof
    PG-TPM      of " TPM" exit endof
    PG-SECURE   of " Secure Boot" exit endof
  endcase
  " Log"
;

: #rows ( -- n )
  su-page case
    PG-STARTUP  of #startup exit endof
    PG-SECURITY of #security exit endof
    PG-SYSTEM   of #system exit endof
    PG-PLATFORM of #platform exit endof
    PG-TPM      of #tpm exit endof
    PG-SECURE   of #secure exit endof
  endcase
  0
;

: get-row ( row -- )
  su-page case
    PG-STARTUP  of startup-row exit endof
    PG-SECURITY of security-row exit endof
    PG-SYSTEM   of system-row exit endof
    PG-PLATFORM of platform-row exit endof
    PG-TPM      of tpm-row exit endof
    PG-SECURE   of secure-row exit endof
  endcase
  drop
;

: row-help ( row -- str len )
  su-page case
    PG-STARTUP  of startup-help exit endof
    PG-SECURITY of security-help exit endof
    PG-PLATFORM of platform-help exit endof
    PG-TPM      of tpm-help exit endof
    PG-SECURE   of secure-help exit endof
  endcase
  drop 0 0
;

: change-row ( row -- )
  dup get-row row-on? 0= row-kind ROW-INFO = or if drop exit then
  su-page case
    PG-STARTUP  of startup-change exit endof
    PG-SECURITY of security-change exit endof
    PG-PLATFORM of platform-change exit endof
    PG-TPM      of tpm-change exit endof
    PG-SECURE   of secure-change exit endof
  endcase
  drop
;

\ ---------------------------------------------------------------------------
\ Layout
\ ---------------------------------------------------------------------------

false value su-asking?                 \ is a password being entered?
0 value su-sel
0 value su-top                         \ first row or line that is visible
0 value su-y                           \ of the tabs
0 value pn-x                           \ panel
0 value pn-y
0 value pn-w
0 value pn-h
0 value pn-rows                        \ visible ones

: TAB-SZ ( -- n ) d# 80 px ;
: TAB-STEP ( -- n ) d# 112 px screen-width #tabs 1 max / min ;
\ Rows that nobody has to hit with a finger can be closer together
: ROW-GAP ( -- n )
  su-page PG-SYSTEM = su-page PG-TPM = or if d# 10 else d# 18 then px
;
: ROW-H ( -- n ) ui-fh ROW-GAP + ;
: tab-x ( page -- x )
  page-tab TAB-STEP * screen-width #tabs TAB-STEP * - 2/ +
  TAB-STEP TAB-SZ - 2/ +
;

\ The log uses the font of the console, which has more characters in a line
: log-fw ( -- n ) con-width-xt execute ;
: log-fh ( -- n ) con-height-xt execute ;

\ The options of coreboot have longer explanations, and digests are long
: HELP-LINES ( -- n )
  su-page PG-PLATFORM = su-page PG-TPM = or su-page PG-SECURE = or
  if 3 else 1 then
;

: su-layout ( -- )
  ui-max-scale ui-set-scale
  \ Eight rows of settings would be in the middle of the screen. The tabs are
  \ at the same place for all pages.
  screen-height TAB-SZ - ui-fh d# 11 * - d# 218 px - 2/ d# 12 px max to su-y
  su-y TAB-SZ + ui-fh + d# 28 px + to pn-y
  screen-height ui-fh HELP-LINES 1+ * - d# 30 px - pn-y - to pn-h
  screen-width d# 32 px -
  su-page PG-LOG <> if d# 640 px min then to pn-w
  su-page PG-LOG = if
    pn-h d# 16 px - log-fh / to pn-rows
  else
    pn-h d# 16 px - ROW-H / #rows min to pn-rows
    pn-rows ROW-H * d# 16 px + to pn-h
  then
  screen-width pn-w - 2/ to pn-x
;

\ Where we are on a page that has more lines than there is room for
0 value bar-lines

: draw-bar ( lines -- )
  to bar-lines
  COL-CARD pn-x pn-w + d# 14 px - pn-y d# 10 px + 6 px pn-h d# 20 px - 3 px
  ui-fill-rrect
  bar-lines pn-rows <= if exit then
  COL-SUBTEXT pn-x pn-w + d# 14 px -
  pn-h d# 20 px -                      ( col x height )
  dup su-top * bar-lines / pn-y + d# 10 px + swap
  pn-rows * bar-lines / d# 12 px max
  6 px swap 3 px ui-fill-rrect
;

\ ---------------------------------------------------------------------------
\ Log
\ ---------------------------------------------------------------------------

0 value log-buf
0 value log-size
0 value log-index                      \ start of each line * 32 + level
0 value log-lines
0 value log-cols
0 value ls-start
0 value ls-level
0 value ls-count
0 value log-right

: log-line-end ( offset -- )           \ the next line starts here
  log-index if
    ls-start d# 32 * ls-level or log-index ls-count cells + !
  then
  ls-count 1+ to ls-count
  to ls-start
;

\ Cut the log into lines that fit on the screen. coreboot has the level of a
\ message in front of it, as a character from hex 10 on.
: log-cut ( -- )
  0 to ls-start 0 to ls-count d# 7 to ls-level
  0                                    ( col )
  log-size 0 ?do
    log-buf i + c@ case
      h# 0a of i 1+ log-line-end drop 0 d# 7 to ls-level endof
      h# 0d of endof
      dup h# 10 h# 18 between if
        dup h# 10 - to ls-level
      else
        over log-cols >= if i log-line-end nip 0 swap then
        swap 1+ swap
      then
    endcase
  loop
  if log-size log-line-end then
;

: log-line ( line -- addr len level )
  cells log-index + @
  dup h# 1f and swap 5 rshift          ( level start )
  log-buf over +                       ( level start addr )
  swap log-size swap - 0 max           ( level addr len )
  rot
;

: log-free ( -- )
  log-index ?dup if log-lines cells free-mem 0 to log-index then
  log-buf ?dup if log-size free-mem 0 to log-buf then
  0 to log-lines
;

\ The part of a line that is shown
: log-draw-line ( slot -- )
  dup log-fh * pn-y + d# 8 px + to tx-y
  pn-x d# 12 px + to tx-x
  COL-PANEL tx-x tx-y pn-w d# 34 px - log-fh ui-rect
  su-top + dup log-lines >= if drop exit then
  log-line                             ( addr len level )
  dup 3 <= if drop COL-LOG-ERR else
    4 = if COL-LOG-WARN else COL-TEXT then
  then to tx-fg
  tx-x log-cols log-fw * + to log-right
  bounds ?do
    i c@
    dup h# 0a = tx-x log-right >= or if drop leave then
    dup bl < if drop else
      dup h# 7e > if drop h# 2e then   ( char )
      tx-y disp-stride * frame-buffer-adr + tx-x disp-dbytes * +
      swap log-fh * log-fw 7 + 8 / * con-font-xt execute +
      log-fw log-fh tx-fg COL-PANEL blitmask-xt execute
      tx-x log-fw + to tx-x
    then
  loop
;

: log-draw ( -- )
  pn-rows 0 ?do i log-draw-line loop
  log-lines draw-bar
;

: log-move ( n -- )
  su-top + log-lines pn-rows - min 0 max
  dup su-top = if drop exit then
  to su-top log-draw
;

\ The log can have several starts of the machine. Begin with the last one.
: log-last-start ( -- line )
  0
  log-lines 0 ?do
    i log-line drop log-cols min       ( line addr len )
    dup d# 9 > if
      over c@ h# 20 < if 1- swap 1+ swap then
      over d# 9 " coreboot-" $= if
        2dup " bootblock starting" $icontains? if rot drop i -rot then
      then
    then
    2drop
  loop
;

: log-load ( -- )
  log-free
  pn-w d# 34 px - log-fw / to log-cols
  log-len-xt execute to log-size
  log-size alloc-mem dup to log-buf 0= if exit then
  log-buf log-size 0 log-read-xt execute drop
  log-cut
  ls-count to log-lines
  log-lines cells alloc-mem to log-index
  log-index if log-cut else 0 to log-lines then
  log-last-start log-lines pn-rows - min 0 max to su-top
;

\ ---------------------------------------------------------------------------
\ Drawing
\ ---------------------------------------------------------------------------

: draw-tab ( page -- )
  >r
  COL-BG r@ tab-x d# 14 px - su-y TAB-STEP TAB-SZ ui-fh + d# 14 px + ui-rect
  r@ su-page = if
    COL-BORDER COL-CARD r@ tab-x su-y TAB-SZ TAB-SZ CARD-R CARD-THICK
    ui-bordered-rrect
    COL-CARD
  else
    COL-BG
  then                                 ( background )
  ICON-STARTUP r@ + swap BADGE-NONE swap
  r@ tab-x 8 px + swap su-y 8 px + swap ui-draw-icon
  r@ page-name r@ tab-x TAB-SZ 2/ + su-y TAB-SZ + 8 px +
  r> su-page = if COL-TEXT else COL-SUBTEXT then COL-BG ui-draw-text-center
;

: draw-panel ( -- )
  COL-PANEL COL-PANEL pn-x pn-y pn-w pn-h CARD-R 1 px ui-bordered-rrect
;

\ A switch, x is its right end
: draw-switch ( x y on? -- )
  >r swap d# 38 px - swap
  r@ if COL-BATT-OK else COL-SHADOW then
  2 pick 2 pick d# 38 px d# 20 px d# 10 px ui-fill-rrect
  COL-BORDER -rot d# 10 px + swap r> if d# 28 px else d# 10 px then + swap
  7 px ui-fill-circle
;

\ Arrows up and down, for a value that can be changed
: draw-updown ( col x y -- )
  5 px 0 do
    3dup i + swap 5 px 1- + i - swap i 2* 1+ ui-hline
    3dup d# 13 px + i - swap 5 px 1- + i - swap i 2* 1+ ui-hline
  loop
  3drop
;

: draw-right ( col x y -- )            \ an arrow for something that happens
  5 px 0 do
    3dup i + swap i + swap 2 px ui-hline
    3dup d# 10 px + i - swap i + swap 2 px ui-hline
  loop
  3drop
;

0 value dr-y
0 value dr-bg
0 value dr-fg

: draw-head ( -- )
  row-label row-label-len pn-x d# 14 px + dr-y COL-HINT COL-PANEL ui-draw-text
;

: row-w ( -- n )                      \ next to the bar, if there is one
  pn-w #rows pn-rows > if d# 26 else d# 16 then px -
;

: row-chosen? ( row -- flag ) su-sel = su-page PG-SYSTEM <> and ;

: draw-row ( row -- )
  dup su-top - dup 0< swap pn-rows >= or if drop exit then
  dup su-top - ROW-H * pn-y + 8 px + to dr-y
  dup get-row
  row-chosen? if
    COL-BORDER COL-ROW-SEL pn-x 8 px + dr-y row-w ROW-H 8 px 2 px
    ui-bordered-rrect
    COL-ROW-SEL
  else
    COL-PANEL pn-x 8 px + dr-y row-w ROW-H ui-rect
    COL-PANEL
  then to dr-bg
  row-on? if COL-TEXT else COL-DIM then to dr-fg
  dr-y ROW-GAP 2/ + to dr-y
  row-kind ROW-HEAD = if draw-head exit then
  row-label row-label-len pn-x d# 22 px + dr-y dr-fg dr-bg ui-draw-text
  pn-x pn-w + d# 22 px -               ( right )
  row-kind case
    ROW-SWITCH of
      dup dr-y ui-fh 2/ + d# 10 px - row-true? draw-switch drop exit
    endof
    ROW-CHOICE of
      d# 10 px - row-on? if COL-HINT else COL-DIM then over dr-y ui-fh 2/ + 6 px -
      draw-updown
      d# 10 px -
    endof
    ROW-ACTION of
      d# 7 px - row-on? if COL-HINT else COL-DIM then over dr-y ui-fh 2/ + 5 px -
      draw-right
      d# 13 px -
    endof
  endcase                              ( right )
  \ Cut what does not fit next to the label
  dup pn-x d# 22 px + row-label-len 2 + ui-fw * + - ui-fw / 0 max
  row-value-len min to row-value-len
  row-value-len ui-fw * -              ( x )
  row-value row-value-len rot dr-y
  row-kind ROW-INFO = if COL-TEXT else COL-SUBTEXT then
  row-on? 0= if drop COL-DIM then
  dr-bg ui-draw-text
;

\ Is a number chosen that can be changed?
: row-number? ( -- flag )
  su-page PG-PLATFORM = su-sel #pf < and 0= if false exit then
  su-sel pf-tag CF-NUMBER = if su-sel pf-on? else false then
;

\ Take the part of a text that fits in a line
0 value hl-adr
0 value hl-len
0 value hl-n

: last-space ( n -- n' )               \ or n, if there is none
  dup 0 ?do
    dup i - hl-adr + c@ bl = if i - unloop exit then
  loop
;

: help-line ( -- str len )
  hl-len screen-width ui-fw / 2- min
  dup hl-len < if last-space then to hl-n
  hl-n 0 ?do hl-adr i + c@ h# 0a = if i to hl-n leave then loop
  hl-adr hl-n
  hl-len hl-n > if hl-n 1+ to hl-n then
  hl-adr hl-n + to hl-adr hl-len hl-n - to hl-len
;

: su-footer ( help$ -- )
  COL-BG 0 screen-height ui-fh HELP-LINES 1+ * - d# 18 px -
  screen-width ui-fh HELP-LINES 1+ * d# 18 px + ui-rect
  to hl-len to hl-adr
  HELP-LINES 0 do
    hl-len if
      help-line
      screen-width 2/ screen-height ui-fh HELP-LINES 1+ i - * - d# 14 px -
      COL-SUBTEXT COL-BG ui-draw-text-center
    then
  loop
  su-page case
    PG-LOG of " Up/Down Line   Space/B Page   <-/-> Pages   Esc Back" endof
    PG-SYSTEM of
      #rows pn-rows > if
        " Up/Down Scroll   <-/-> Pages   Esc Back"
      else
        " <-/-> Pages   Esc Back"
      then
    endof
    PG-PLATFORM of
      row-number? if
        " Enter Next   0-9 Type a number   <-/-> Pages   Esc Back"
      else
        " Up/Down Select   Enter Change   <-/-> Pages   Esc Back"
      then
    endof
    " Up/Down Select   Enter Change   <-/-> Pages   Esc Back" rot
  endcase
  screen-width 2/ screen-height ui-fh - 8 px - COL-HINT COL-BG
  ui-draw-text-center
;

: log-footer ( -- )
  probe-reset " Line " probe-cat su-top 1+ probe-cat-num
  "  of " probe-cat log-lines probe-cat-num
  probe-buf probe-len su-footer
;

: su-rows ( -- )
  su-asking? if exit then
  su-page PG-LOG = if log-draw log-footer exit then
  #rows 0 ?do i draw-row loop
  #rows pn-rows > if #rows draw-bar then
  su-page PG-SYSTEM = if 0 0 else su-sel row-help then su-footer
;

: su-page-draw ( -- )                  \ everything below the tabs
  COL-BG 0 pn-y screen-width screen-height pn-y - ui-rect
  draw-panel su-rows
;

: su-draw ( -- )
  -1 to batt-shown
  su-layout
  COL-BG 0 0 screen-width screen-height ui-rect
  #tabs 0 ?do i tab-page draw-tab loop
  su-page-draw
;

\ A box in the middle of the panel, while something takes time
0 value bx-w

: show-busy ( str len -- )
  su-text? if cr type cr exit then
  dup ui-fw * d# 64 px + to bx-w
  COL-BORDER COL-CARD screen-width bx-w - 2/ pn-y pn-h 2/ + ui-fh 2* -
  bx-w ui-fh 4 * CARD-R CARD-THICK ui-bordered-rrect
  screen-width 2/ pn-y pn-h 2/ + ui-fh 2/ - COL-TEXT COL-CARD
  ui-draw-text-center
;
' show-busy to tpm-busy

: leave-page ( -- )
  store-vars
  su-page PG-PLATFORM = if su-sel pf-typed pf-store then
;

\ Headings cannot be chosen
: head-row? ( row -- flag )
  su-page PG-TPM = over 0 #tpm 1- between and if tpm-head? exit then
  su-page PG-SECURE = if secure-head? exit then
  su-page PG-PLATFORM = over 0 #pf 1- between and if
    pf-kind ROW-HEAD =
  else
    drop false
  then
;

: su-go ( tab -- )
  #tabs + #tabs mod tab-page
  leave-page
  false to su-confirm?
  su-page swap to su-page
  0 to su-sel 0 to su-top
  su-page PG-SYSTEM = if look-at-system then
  su-page PG-SECURE = if secure-look then
  su-page PG-PLATFORM = if
    pf-look 0 begin dup head-row? while 1+ repeat to su-sel
  then
  su-layout
  draw-tab su-page draw-tab
  su-page PG-LOG = if log-load else log-free then
  su-page PG-TPM = if
    false to tp-cleared? 0 to tp-error
    tp-version 0= if
      COL-BG 0 pn-y screen-width screen-height pn-y - ui-rect
      draw-panel tpm-look su-layout
    then
  then
  su-page-draw
;

\ ---------------------------------------------------------------------------
\ Password
\ ---------------------------------------------------------------------------

: ask-text ( str len y col -- )
  COL-PANEL pn-x d# 8 px + 3 pick pn-w d# 16 px - ui-fh ui-rect
  >r >r screen-width 2/ r> r> COL-PANEL ui-draw-text-center
;

: ask-message ( str len col -- ) pill-y PILL-H + d# 10 px + swap ask-text ;

: ask-draw ( prompt$ -- )
  draw-panel
  COL-PANEL to pill-canvas
  screen-width PILL-W - 2/ to pill-x
  pn-y pn-h 2/ + PILL-H 2/ - to pill-y
  pill-y ui-fh - d# 14 px - COL-TEXT ask-text
  0 COL-PILL-RIM draw-pw-pill
  " Enter Done   Esc Cancel"
  COL-BG 0 screen-height ui-fh 2* - d# 18 px - screen-width ui-fh 2* d# 18 px +
  ui-rect
  screen-width 2/ screen-height ui-fh - 8 px - COL-HINT COL-BG
  ui-draw-text-center
;

\ The password is in gui-pw-buf afterwards
: ask-password ( prompt$ -- ok? )
  true to su-asking? 0 to scroll-h
  2dup ask-draw
  begin
    read-ui-event case
      KEY-TURNED of su-draw 2dup ask-draw endof
      KEY-ENTER of 2drop false to su-asking? true exit endof
      KEY-ESC of 2drop wn-forget false to su-asking? false exit endof
      KEY-BS of
        gui-pw-len if
          gui-pw-len 1- to gui-pw-len
          0 gui-pw-buf gui-pw-len + c!
          0 COL-PILL-RIM draw-pw-pill
        then
      endof
      dup bl h# 7e between if
        gui-pw-len PW-MAX < if
          dup gui-pw-buf gui-pw-len + c!
          gui-pw-len 1+ to gui-pw-len
          0 COL-PILL-RIM draw-pw-pill
        then
      then
    endcase
  again
;

PW-MAX buffer: first-pw
0 value first-len

: gui-new-password ( -- )
  wn-forget
  " New password" ask-password 0= if exit then
  gui-pw-len 0= if exit then
  gui-pw-buf first-pw gui-pw-len move gui-pw-len to first-len
  wn-forget
  " The same password again" ask-password if
    gui-pw-buf gui-pw-len first-pw first-len $= if
      first-pw first-len " security-password" store-var
    else
      shake-pw-pill
      " The two passwords are different. Nothing was changed."
      COL-LOG-ERR ask-message
      d# 2000 ms
    then
  then
  wn-forget first-pw PW-MAX 0 fill
  su-page-draw
;
' gui-new-password to new-password

\ Who may change the settings has to know the password
: su-allowed? ( -- flag )
  sec-mode 0= password-set? 0= or if true exit then
  sec-ver-xt if sec-ver-xt execute if true exit then then
  wn-forget
  begin
    " Password" ask-password 0= if false exit then
    gui-pw-buf gui-pw-len cur-sec-password $= 0=
  while
    wn-forget
    inc-bad-xt ?dup if execute then
    shake-pw-pill
  repeat
  wn-forget
  \ The prompt does not have to ask again
  sec-ver-xt if true sec-ver-xt to-xt execute then
  true
;

\ ---------------------------------------------------------------------------
\ Input
\ ---------------------------------------------------------------------------

h# 10d constant KEY-TAB                \ click on a tab

: su-click ( -- kcode | 0 )
  ptr-y screen-height ui-fh - d# 14 px - >= if KEY-ESC exit then
  su-asking? if
    ptr-y pill-y pill-y PILL-H + between
    ptr-x pill-x PILL-W + d# 34 px - pill-x PILL-W + between
    and if KEY-ENTER else 0 then exit
  then
  ptr-y pn-y < if
    #tabs 0 do
      ptr-x i tab-page tab-x - 0 TAB-SZ between if i to click-sel KEY-TAB unloop exit then
    loop
    0 exit
  then
  ptr-x pn-x - 0 pn-w between 0= if 0 exit then
  su-page PG-LOG = if
    ptr-y pn-y pn-h 2/ + < if h# 62 else bl then exit
  then
  su-page PG-SYSTEM = if
    ptr-y pn-y pn-h 2/ + < if KEY-UP else KEY-DOWN then exit
  then
  ptr-y pn-y - 8 px - dup 0< if drop 0 exit then
  ROW-H / dup pn-rows < if su-top + to click-sel KEY-PICK else drop 0 then
;

: su-select ( row -- )
  dup 0< over #rows >= or if drop exit then
  su-page PG-SYSTEM = if drop exit then
  dup head-row? if drop exit then
  dup su-sel = if drop exit then
  su-page PG-PLATFORM = pf-typing? and if su-sel pf-typed then
  su-sel swap to su-sel                ( old )
  false to su-confirm?
  su-sel su-top < if su-sel to su-top drop su-rows exit then
  su-sel su-top pn-rows + >= if
    su-sel pn-rows - 1+ to su-top drop su-rows exit
  then
  draw-row su-sel draw-row
  #rows pn-rows > if #rows draw-bar then
  su-sel row-help su-footer
;

: su-scroll-rows ( n -- )
  su-top + #rows pn-rows - min 0 max
  dup su-top = if drop exit then       \ drawing the same again flickers
  to su-top su-rows
;

: su-move ( n -- )
  su-page case
    PG-LOG of su-top swap log-move su-top <> if log-footer then exit endof
    PG-SYSTEM of su-scroll-rows exit endof
  endcase
  su-sel over +                        ( step row )
  begin dup head-row? while over + repeat
  dup 0< if 2drop su-top negate su-scroll-rows exit then  \ show the heading
  nip su-select
;

\ What the wheel and fingers do. The row that is chosen stays the same.
: su-scroll ( n -- )
  su-page PG-LOG = if su-move else su-scroll-rows then
;

: su-scroll-h ( -- pixels | 0 )
  su-page PG-LOG = if log-fh exit then
  #rows pn-rows > if ROW-H else 0 then
;

: su-change ( -- )
  su-page PG-SYSTEM = su-page PG-LOG = or if exit then
  su-page PG-PLATFORM = if su-sel pf-typed then
  su-sel change-row
  su-rows
;

: su-loop ( -- )
  begin
    su-scroll-h to scroll-h
    read-ui-event
    su-page PG-PLATFORM = if su-sel pf-key? if su-rows 0 then then
    case
      KEY-ESC    of exit endof
      h# 71      of exit endof         \ q
      KEY-TURNED of
        su-layout su-page PG-LOG = if log-load then su-draw
      endof
      KEY-UP     of -1 su-move endof
      KEY-DOWN   of 1 su-move endof
      KEY-LEFT   of su-page page-tab 1- su-go endof
      KEY-RIGHT  of su-page page-tab 1+ su-go endof
      h# 09      of su-page page-tab 1+ su-go endof
      KEY-TAB    of click-sel su-go endof
      KEY-SCROLL of scroll-n su-scroll endof
      KEY-PICK   of click-sel su-select su-change endof
      KEY-ENTER  of su-change endof
      bl of
        su-page PG-LOG = if pn-rows 1- su-move else su-change then
      endof
      h# 62 of                         \ b
        su-page PG-LOG = if pn-rows 1- negate su-move then
      endof
    endcase
  again
;

\ Called with the menu on the screen, which has to be drawn again afterwards
: run-setup-screen ( -- )
  false to su-text?
  ['] su-click to ptr-click-xt
  remember-command find-tabs
  0 tab-page to su-page 0 to su-sel 0 to su-top false to su-confirm?
  look-at-system
  true to su-asking? su-draw false to su-asking?
  su-allowed? if su-page-draw su-loop then
  0 to scroll-h
  leave-page pf-free tpm-free log-free
  COL-LOCK-BG to pill-canvas
  ['] ptr-click to ptr-click-xt
;

\ ---------------------------------------------------------------------------
\ Without a graphical display
\ ---------------------------------------------------------------------------

: .pad ( n -- ) 0 max 0 ?do space loop ;

\ Show the rows, and number those that can be changed. With a number, change
\ that one instead.
: text-rows ( number -- count )
  0
  #tabs 0 do
    i tab-page to su-page
    over 0= su-page PG-LOG <> and if cr su-page page-name type cr then
    #rows 0 ?do                        ( number count )
      i get-row
      row-kind ROW-INFO <> row-on? and if
        1+ 2dup = if i change-row then
        over 0= if dup d# 10 < if space then dup (.) type ." . " then
      else
        over 0= if ."     " then
      then
      over 0= if
        row-label row-label-len type d# 32 row-label-len - .pad
        row-value row-value-len type cr
      then
    loop
  loop
  nip
;

\ One key is enough when no longer number is possible
: text-number ( first-digit count -- n )
  >r h# 30 -
  begin dup d# 10 * r@ <= over and while
    key dup h# 30 h# 39 between if
      dup emit h# 30 - swap d# 10 * +
    else
      drop cr r> drop exit
    then
  repeat
  cr r> drop
;

: text-done ( -- )
  store-vars #pf 0> if
    pf-store
    pf-failed? if ." The options could not be written to the flash." cr then
  then
  pf-free tpm-free
;

: (text-setup) ( -- )
  true to su-text?
  false to su-confirm?
  sec-mode if true ask-password-xt execute 0= if exit then then
  remember-command look-at-system find-tabs
  tpm-there? if tpm-look then
  secure-there? if secure-look then
  cf-root if pf-look then
  begin
    0 text-rows                        ( count )
    cr ." Change [1-" dup (.) type ." ], Q=Quit: "
    key dup emit                       ( count key )
    dup h# 31 h# 39 between if
      swap text-number text-rows drop
    else
      nip dup h# 71 = over h# 51 = or swap h# 1b = or if cr text-done exit then
      cr
    then
  again
;

: run-text-setup ( -- )
  base @ >r decimal (text-setup) r> base !
;
