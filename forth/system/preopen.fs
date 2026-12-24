\ tag: open device nodes at startup and record them in /chosen
\
\ Copyright (C) 2003-2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ Install trivial open and close methods in a node and all its parents
: make-openable ( path-str path-len -- )
  find-dev if
    begin ?dup while
      dup active-package! is-open
      parent
    repeat
  then
;

\ Open a node and store its ihandle as a /chosen property
: preopen ( chosen-str chosen-len path-str path-len -- )
  2dup make-openable

  " /chosen" find-device
  open-dev ?dup if
    encode-int 2swap property
  else
    2drop
  then
  device-end
;
