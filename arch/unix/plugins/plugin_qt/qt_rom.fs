\ tag: Property management
\ 
\ this code implements an IEEE 1275-1994 fcode driver
\ for the OpenBIOS qt interface
\ 
\ Copyright (C) 2003 Stefan Reinauer
\ 
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.
\ 

hex

tokenizer[ 1002 4336 0300 23 ]tokenizer ( -- vid did classid revision )

pci-revision

pci-header

fcode-version2
headers

" dev /pci" evaluate
new-device

  " ATY,QTEMU" device-name
  " display"   device-type
  
  " iso8859-1" encode-string
  " character-set" property

  true encode-int
  " iso6429-1983-colors" property

  d# 640 encode-int " width" property
  d# 480 encode-int " height" property
  d# 8   encode-int " depth" property
  d# 640 encode-int " linebytes" property

  : qt-open ( -- )
    10 10 " pci-l@" evaluate
    /n 8 = if
      10 14 " pci-l@" evaluate
      20 << or
    then
    to frame-buffer-adr
    default-font set-font
    d# 640 d# 480 d# 80 d# 30 fb8-install
    ;

  : qt-close
    ." QT Interface closed." cr
    0 to frame-buffer-adr
    ;
   
  : qt-selftest
    ." QT Interface selftest" cr
    0
    ;

  external

  : color! ( r g b index -- )
    " (qt-color!)" $find if execute else 2drop 2drop 2drop then
    ;

  headerless

  ['] qt-open     is-install
  ['] qt-close    is-remove
  ['] qt-selftest is-selftest

\ the following words will be defined by fb8-install
\ 
  
\  : open  ( -- true )
\    ;
  
\  : write ( addr len -- actual )
\    ;
  
\  : draw-logo ( line# addr width height -- )
\    ;
  
\  : restore ( -- )
\    ;
    
finish-device

fcode-end

pci-end
