\
\ A part of a disk, as seen by the UEFI file system (IEEE 1275-1994 FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\
\ The instance argument is the position on the parent device in bytes, as a
\ hexadecimal number.
\

fcode-version2

headers

" efi-volume" device-name

headerless

0 instance value vol-offs
0 instance value seek-xt
0 instance value read-xt

: parent-method ( str len -- xt | 0 )
  my-parent ihandle>phandle find-method 0= if 0 then
;

external

: open ( -- flag )
  my-parent 0= if false exit then
  " seek" parent-method to seek-xt
  " read" parent-method to read-xt
  seek-xt 0= read-xt 0= or if false exit then
  my-args base @ >r d# 16 base ! $number r> base !
  if false exit then
  to vol-offs
  true
;

: close ( -- )
;

: seek ( pos.lo pos.hi -- status )
  vol-offs 0 d+ seek-xt my-parent call-package
;

: read ( addr len -- actual )
  read-xt my-parent call-package
;

: write ( addr len -- actual )
  " write" parent-method ?dup if
    my-parent call-package
  else
    2drop -1
  then
;

end0
