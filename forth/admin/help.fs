\ tag: firmware help
\ 
\ this code implements IEEE 1275-1994 ch. 7.4.1
\ 
\ Copyright (C) 2003-2026 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

hex

: (help-trim) ( str len -- str' len' )
  begin dup 0> if over c@ bl <= else false then while
    1 /string
  repeat
  begin dup 0> if 2dup + 1- c@ bl <= else false then while
    1-
  repeat
;

: (help-eq?) ( str1 len1 str2 len2 -- flag )
  rot over <> if 3drop false exit then
  dup 0= if 3drop true exit then
  comp-nocase
;

: (help-prefix?) ( query-str query-len cat-str cat-len -- flag )
  2 pick 0<= if 2drop 2drop false exit then
  2 pick > if 3drop false exit then
  ( qstr qlen cstr )
  swap comp-nocase
;

: (help-generic)
  ." Enter 'help command-name' or 'help category-name' for more help" cr
  ." (Use ONLY the first word of a category description)" cr
  ." Examples: help select -or- help line" cr cr
  ." Categories:" cr
  ."   boot    (Load and execute a client program)" cr
  ."   diag    (Diagnostic routines)" cr
  ."   nvram   (Nonvolatile memory and script editor)" cr
  ."   select  (Device tree navigation and aliases)" cr
  ."   line    (Command line editing)" cr
  ."   debug   (Debugging and disassembly)" cr
  ."   forth   (Forth stack, dictionary, and system control)" cr
;

: (help-boot)
  ." boot [<device-specifier>:<device-arguments>] [boot-arguments]" cr
  ."                 Load and execute a client program" cr
  ." load <device-specifier>  Load client program without starting it" cr
  ." go              Start or resume a previously loaded client program" cr
  ." dir <device-specifier>   List files on a filesystem device" cr
  ." Examples:" cr
  ."   boot             Default boot (values specified in nvram variables)" cr
  ."   boot disk1:a     Boot from disk1 partition a" cr
  ."   boot hd:1,\boot\vmlinuz root=/dev/hda1" cr
;

: (help-diag)
  ." test <device>   Run the selftest method for specified device" cr
  ." test-all        Execute test for all devices using selftest method" cr
  ." probe-all       Probe all system buses and build device nodes" cr
  ." banner          Display the system power-on banner" cr
;

: (help-nvram)
  ." printenv [param]         Display all or one configuration variable" cr
  ." setenv param value       Set configuration variable" cr
  ." set-default param        Reset configuration variable to default" cr
  ." set-defaults             Reset all configuration variables to defaults" cr
  ." password                 Set firmware security password" cr
  ." nvedit                   Edit temporary NVRAMRC script buffer" cr
  ." nvstore                  Save NVRAMRC script buffer to nvramrc" cr
  ." nvrun                    Execute temporary NVRAMRC script buffer" cr
  ." nvrecover                Recover nvramrc into temporary buffer" cr
  ." nvquit                   Discard temporary NVRAMRC script buffer" cr
;

: (help-select)
  ." dev <device-specifier>   Select device node as active package" cr
  ." cd <device-specifier>    Alias for dev" cr
  ." device-end               Deselect active device node" cr
  ." ls                       List child nodes of active device" cr
  ." pwd                      Display path of active device" cr
  ." .properties              Display properties of active device" cr
  ." show-devs [<specifier>]  Display device tree hierarchy" cr
  ." lspci                    List PCI devices" cr
  ." vpd                      Show the vital product data of a Chromebook" cr
  ." lsusb                    List USB devices" cr
  ." devalias [name [path]]   Display or define device aliases" cr
  ." nvalias name path        Define persistent device alias" cr
  ." nvunalias name           Remove device alias" cr
;

: (help-line)
  ." Line editor keys:" cr
  ."   ^A / ^E        Move cursor to beginning / end of line" cr
  ."   ^B / ^F        Move cursor backward / forward one character" cr
  ."   ^D / ^H (DEL)  Delete character at / before cursor" cr
  ."   ^K / ^U        Kill to end of line / erase entire line" cr
  ."   ^P / ^N        Recall previous / next command from history" cr
  ."   ^Y / ^L        Yank killed text / redraw line" cr
;

: (help-debug)
  ." see <word>               Decompile a Forth definition" cr
  ." dis <addr> / +dis        Disassemble instructions at address" cr
  ." .registers               Display saved client CPU registers" cr
  ." ctrace                   Display client call stack backtrace" cr
  ." +bp / -bp / --bp / .bp / bpoff  Manage execution breakpoints" cr
  ." step / steps / hop / go  Single-step or resume client execution" cr
  ." patch new old target     Replace word reference in Forth word" cr
  ." .calls <xt>              Show Forth words calling target xt" cr
  ." sym / sym>value / value>sym  Symbol lookup helpers" cr
;

: (help-forth)
  ." words                    List words in the Forth dictionary" cr
  ." .s                       Display data stack contents" cr
  ." dump ( addr len -- )     Display memory in hex and ASCII" cr
  ." hex / decimal            Set numeric base to 16 or 10" cr
  ." reset-all                Reset the system" cr
  ." power-off                Power off the system" cr
  ." callback / sync          Invoke client program callback service" cr
;

: (help-cmd?) ( str len -- handled? )
  \ Boot commands
  2dup s" load" (help-eq?) if 2drop ." load <device-specifier>  Load client program at load-base" cr true exit then
  2dup s" go" (help-eq?) if 2drop ." go  Start or resume a previously loaded client program" cr true exit then
  2dup s" dir" (help-eq?) if 2drop ." dir <device-specifier>   List files on a filesystem device" cr true exit then
  \ Diag commands
  2dup s" test" (help-eq?) if 2drop ." test <device>  Run the selftest method for specified device" cr true exit then
  2dup s" test-all" (help-eq?) if 2drop ." test-all [<device>]  Run selftest on all child devices" cr true exit then
  2dup s" probe-all" (help-eq?) if 2drop ." probe-all  Probe system buses and construct device tree" cr true exit then
  2dup s" banner" (help-eq?) if 2drop ." banner  Display system power-on banner and logo" cr true exit then
  \ NVRAM & security commands
  2dup s" printenv" (help-eq?) if 2drop ." printenv [param]  Display configuration variables" cr true exit then
  2dup s" setenv" (help-eq?) if 2drop ." setenv param value  Set configuration variable in /options" cr true exit then
  2dup s" set-default" (help-eq?) if 2drop ." set-default param  Reset configuration variable to default" cr true exit then
  2dup s" set-defaults" (help-eq?) if 2drop ." set-defaults  Reset all configuration variables to defaults" cr true exit then
  2dup s" password" (help-eq?) if 2drop ." password  Set firmware security password" cr true exit then
  2dup s" nvedit" (help-eq?) if 2drop ." nvedit  Edit temporary 2 KiB NVRAMRC script buffer (^C exits)" cr true exit then
  2dup s" nvstore" (help-eq?) if 2drop ." nvstore  Store NVRAMRC buffer into nvramrc and flush NVRAM" cr true exit then
  2dup s" nvrun" (help-eq?) if 2drop ." nvrun  Evaluate temporary NVRAMRC script buffer" cr true exit then
  2dup s" nvrecover" (help-eq?) if 2drop ." nvrecover  Load nvramrc into temporary NVRAMRC buffer" cr true exit then
  2dup s" nvquit" (help-eq?) if 2drop ." nvquit  Discard temporary NVRAMRC script buffer" cr true exit then
  \ Select commands
  2dup s" dev" (help-eq?) if 2drop ." dev <device-specifier>  Select device node as active package" cr true exit then
  2dup s" cd" (help-eq?) if 2drop ." cd <device-specifier>   Select device node (alias for dev)" cr true exit then
  2dup s" device-end" (help-eq?) if 2drop ." device-end  Deselect active device node" cr true exit then
  2dup s" ls" (help-eq?) if 2drop ." ls  List child nodes of active device" cr true exit then
  2dup s" pwd" (help-eq?) if 2drop ." pwd  Display device tree path of active device" cr true exit then
  2dup s" .properties" (help-eq?) if 2drop ." .properties  Display properties of active device" cr true exit then
  2dup s" show-devs" (help-eq?) if 2drop ." show-devs [<specifier>]  Display device tree" cr true exit then
  2dup s" vpd" (help-eq?) if 2drop ." vpd  Show serial number, region and calibration of a Chromebook" cr true exit then
  2dup s" lspci" (help-eq?) if 2drop ." lspci  List PCI devices: address, vendor:device, revision, class, path" cr true exit then
  2dup s" lsusb" (help-eq?) if 2drop ." lsusb  List USB devices: port, speed, vendor:device, node, name" cr true exit then
  2dup s" devalias" (help-eq?) if 2drop ." devalias [name [path]]  Display or define device aliases" cr true exit then
  2dup s" nvalias" (help-eq?) if 2drop ." nvalias name path  Define device alias" cr true exit then
  2dup s" nvunalias" (help-eq?) if 2drop ." nvunalias name  Remove device alias" cr true exit then
  \ Debug & Forth commands
  2dup s" see" (help-eq?) if 2drop ." see <word>  Decompile a Forth word definition" cr true exit then
  2dup s" dis" (help-eq?) if 2drop ." dis <addr>  Disassemble machine instruction at addr" cr true exit then
  2dup s" .registers" (help-eq?) if 2drop ." .registers  Display saved client CPU registers" cr true exit then
  2dup s" ctrace" (help-eq?) if 2drop ." ctrace  Display client stack backtrace" cr true exit then
  2dup s" +bp" (help-eq?) if 2drop ." +bp <addr>  Add execution breakpoint at addr" cr true exit then
  2dup s" words" (help-eq?) if 2drop ." words  List all visible words in dictionary" cr true exit then
  2dup s" reset-all" (help-eq?) if 2drop ." reset-all  Reset the system" cr true exit then
  2dup s" power-off" (help-eq?) if 2drop ." power-off  Power off the system" cr true exit then
  2dup s" callback" (help-eq?) if 2drop ." callback <service> [args]  Invoke client callback" cr true exit then
  2dup s" sync" (help-eq?) if 2drop ." sync  Invoke client 'sync' callback" cr true exit then
  2drop false
;

: help ( "{name}<cr>" -- )
  \ Provide information for category or specific command.
  linefeed parse (help-trim) cr
  dup 0= if
    2drop (help-generic) exit
  then
  2dup s" boot"   (help-prefix?) if 2drop (help-boot)   exit then
  2dup s" diag"   (help-prefix?) if 2drop (help-diag)   exit then
  2dup s" nvram"  (help-prefix?) if 2drop (help-nvram)  exit then
  2dup s" select" (help-prefix?) if 2drop (help-select) exit then
  2dup s" line"   (help-prefix?) if 2drop (help-line)   exit then
  2dup s" debug"  (help-prefix?) if 2drop (help-debug)  exit then
  2dup s" forth"  (help-prefix?) if 2drop (help-forth)  exit then
  2dup (help-cmd?) if 2drop exit then
  ." No help available for " type cr
;
