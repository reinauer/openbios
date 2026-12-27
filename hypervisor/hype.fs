include config.fs

" /" find-device
new-device
  " hypervisor" device-name
  " openbios,of-hype" encode-string " compatible" property
  external
  : open true ;
  : close ;
  : selftest ( -- error? )
    " (hype-test)" $find if
      execute type space type space
    else
      2drop true
    then
  ;
finish-device

device-end

: hype-test ( -- ) " /hypervisor" $test ;
: mb ( n -- bytes ) dup d# 256 u> if drop 0 exit then d# 20 lshift ;
: (hype-command) ( ... name len -- )
  $find if execute type else 2drop then
  " (hype-publish)" $find if execute else 2drop then
;
: create-domain ( bytes -- ) " (create-domain)" (hype-command) ;
: link-network ( id1 id2 -- ) " (link-network)" (hype-command) ;
: unlink-network ( id -- ) " (unlink-network)" (hype-command) ;
: link-domains ( id1 id2 -- ) " (link-domains)" (hype-command) ;
: unlink-domain ( id -- ) " (unlink-domain)" (hype-command) ;
: show-channels ( -- ) cr " (show-channels)" (hype-command) ;
: grant-control ( id bytes -- ) " (grant-control)" (hype-command) ;
[IFDEF] CONFIG_AMD64
: use-hvc ( id -- ) " (use-hvc)" (hype-command) ;
: pin-service ( server -- ) " (pin-service)" (hype-command) ;
[ELSE]
[IFDEF] CONFIG_SPARC64
[ELSE]
: linux-domain ( id -- ) " (linux-domain)" (hype-command) ;
[THEN]
[THEN]
: serve-disk ( server client -- ) " (serve-disk)" (hype-command) ;
: attach-ramdisk ( id bytes -- ) " (attach-ramdisk)" (hype-command) ;
: attach-disk ( id "device" -- ) parse-word " (attach-disk)" (hype-command) ;
: show-domains ( -- ) cr " (show-domains)" (hype-command) ;
: start-domain ( id -- ) " (start-domain)" (hype-command) ;
: stop-domain ( id -- ) " (stop-domain)" (hype-command) ;
: reset-domain ( id -- ) " (reset-domain)" (hype-command) ;
: show-registers ( id -- ) cr " (show-registers)" (hype-command) ;
: destroy-domain ( id -- ) " (destroy-domain)" (hype-command) ;
\ Keep a single interpreter. Run one bounded background turn between
\ polls, with host keystrokes taking priority.
0 value (hype-poll)
: (hype-key) ( -- ch )
  begin io-key? 0= while (hype-poll) execute repeat io-key
;
:noname
  " (hype-idle)" $find if
    to (hype-poll) ['] (hype-key) to key
  else 2drop then
; DIAG-initializer
: console ( id -- )
  " (domain-console)" $find 0= if 2drop drop exit then >r
  cr ." Type detach or press Ctrl-] to return to the host" cr
  -1 begin
    over swap r@ execute type dup
  while
    dup 2 = if drop key? if key else -2 then
    else 3 = if h# 1d else key then then
    dup h# 1d = if
      drop cr ." Detached from domain " . r> drop exit
    then
  repeat
  2drop r> drop
;
