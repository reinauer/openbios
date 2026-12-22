\ tag: terminal emulator support package
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

" /packages" find-device

\ 
\ IEEE 1275 terminal-emulator package
\ 

new-device
  " terminal-emulator" device-name
  0 0 " iso6429-1983-colors" property
  external
  : open true ;
  : close ;

finish-device

\ clean up afterwards

device-end
