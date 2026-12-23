\
\ OpenBIOS CHRP bootinfo (<chrp-boot>) loader (IEEE 1275 / CHRP FCode)
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on earlier OpenBIOS C driver:
\   Copyright (C) 2009 Laurent Vivier (Laurent@vivier.eu)
\   Original XML parser by Blue Swirl <blauwirbel@gmail.com>
\
\ This program is free software; you can redistribute it and/or
\ modify it under the terms of the GNU General Public License
\ version 2
\

fcode-version2

headers

" bootinfo-loader" device-name

headerless

\ -------------------------------------------------------------------------
\ Resolve OpenBIOS Forth words at load time
\ -------------------------------------------------------------------------

: find-xt ( str len -- xt )
  $find if else 2drop 0 then
;

" load-size" find-xt value load-size-xt

: get-load-base ( -- addr )
  " load-base" $find if execute else 2drop 0 then
;

: get-load-size ( -- size )
  load-size-xt ?dup if execute else 0 then
;

\ -------------------------------------------------------------------------
\ Case-insensitive ASCII comparison helpers
\ -------------------------------------------------------------------------

: /string ( addr len n -- addr+n len-n )
  tuck - >r + r>
;

: to-lower ( c -- c' )
  dup h# 41 h# 5a between if h# 20 or then
;

0 value cmp-rem

\ Case-insensitive prefix compare: does (s1 len1) start with (s2 len2)?
: prefix-ci=? ( s1 len1 s2 len2 -- flag )
  rot over u< if
    drop 2drop false exit
  then
  \ ( s1 s2 len2 )
  to cmp-rem
  begin cmp-rem 0> while
    over c@ to-lower over c@ to-lower <> if
      2drop false exit
    then
    1+ swap 1+ swap
    cmp-rem 1- to cmp-rem
  repeat
  2drop true
;

\ Case-insensitive exact compare
: str-ci=? ( s1 len1 s2 len2 -- flag )
  rot over <> if
    drop 2drop false exit
  then
  \ ( s1 s2 len2 )
  to cmp-rem
  begin cmp-rem 0> while
    over c@ to-lower over c@ to-lower <> if
      2drop false exit
    then
    1+ swap 1+ swap
    cmp-rem 1- to cmp-rem
  repeat
  2drop true
;

0 value scan-idx
0 value scan-hit

\ Bounded strlen (stops at first NUL or max-len)
: strnlen ( addr max-len -- len )
  0 to scan-idx
  begin dup scan-idx u> while
    over scan-idx + c@ 0= if
      2drop scan-idx exit
    then
    scan-idx 1+ to scan-idx
  repeat
  2drop scan-idx
;

\ -------------------------------------------------------------------------
\ /chosen bootpath decomposition
\
\ Splits bootpath "<device>:[<partition>,][<dir>\]<filename>" into
\ substrings for CHRP SGML entity expansion:
\   &device; &partition; &directory; &filename; &full-path;
\ -------------------------------------------------------------------------

0 value bp-addr
0 value bp-len
0 value dev-addr
0 value dev-len
0 value part-addr
0 value part-len
0 value dir-addr
0 value dir-len
0 value file-addr
0 value file-len

\ Find first occurrence of char c in (addr len); returns offset or -1
: find-char ( addr len c -- offs|-1 )
  0 to scan-idx
  begin over scan-idx u> while
    2 pick scan-idx + c@ over = if
      drop 2drop scan-idx exit
    then
    scan-idx 1+ to scan-idx
  repeat
  drop 2drop -1
;

\ Find last occurrence of char c in (addr len); returns offset or -1
: rfind-char ( addr len c -- offs|-1 )
  -1 to scan-hit
  0 to scan-idx
  begin over scan-idx u> while
    2 pick scan-idx + c@ over = if
      scan-idx to scan-hit
    then
    scan-idx 1+ to scan-idx
  repeat
  drop 2drop scan-hit
;

: parse-bootpath ( addr len -- )
  to bp-len to bp-addr
  bp-addr to dev-addr bp-len to dev-len
  0 to part-addr 0 to part-len
  0 to dir-addr  0 to dir-len
  0 to file-addr 0 to file-len

  \ Find ':' separating device from arguments
  bp-addr bp-len h# 3a find-char
  dup 0< if
    drop exit
  then
  dup to dev-len
  1+                                    \ skip ':'
  bp-addr over + swap bp-len swap -     \ ( arg-addr arg-len )

  \ Partition: if there is a ',' and at least one char before it
  2dup h# 2c find-char                  \ ( arg-addr arg-len comma-offs|-1 )
  dup 0> if
    2 pick to part-addr
    dup to part-len
  then
  drop

  \ Filename/directory: skip leading digits then optional ','
  begin
    dup 0> if
      over c@ h# 30 h# 39 between
    else
      false
    then
  while
    1 /string
  repeat
  dup 0> if
    over c@ h# 2c = if 1 /string then
  then

  \ Split at last '\' into directory and filename
  2dup h# 5c rfind-char                 \ ( path-addr path-len bs-offs|-1 )
  dup 0>= if
    2 pick to dir-addr
    dup to dir-len
    1+ /string
    to file-len to file-addr
  else
    drop
    to file-len to file-addr
  then
;

\ -------------------------------------------------------------------------
\ SGML parser state & output buffer helpers
\ -------------------------------------------------------------------------

0 value out-buf
0 value out-cap
0 value out-len
0 value tag-buf
0 value tag-len

0 value in-chrp
0 value in-tag
0 value in-script
0 value in-ent
0 value script-valid
0 value parse-done

: out-emit ( c -- )
  out-len out-cap u< if
    out-buf out-len + c!
    out-len 1+ to out-len
  else
    drop
  then
;

: out-append ( addr len -- )
  begin dup 0> while
    over c@ out-emit
    1 /string
  repeat
  2drop
;

: tag-emit ( c -- )
  tag-len h# 7f u< if
    tag-buf tag-len + c!
    tag-len 1+ to tag-len
  else
    drop
  then
;

: handle-tag ( -- )
  tag-buf tag-len " chrp-boot" prefix-ci=? if
    1 to in-chrp exit
  then
  in-chrp 1 = if
    tag-buf tag-len " boot-script" prefix-ci=? if
      1 to in-script
      0 to out-len
      exit
    then
    tag-buf tag-len " /boot-script" prefix-ci=? if
      0 to in-script
      true to script-valid
      true to parse-done
      exit
    then
    tag-buf tag-len " /chrp-boot" prefix-ci=? if
      true to parse-done
      exit
    then
  then
;

: handle-entity ( -- )
  tag-buf tag-len " lt" str-ci=? if h# 3c out-emit exit then
  tag-buf tag-len " gt" str-ci=? if h# 3e out-emit exit then
  tag-buf tag-len " device" str-ci=? if dev-addr dev-len out-append exit then
  tag-buf tag-len " partition" str-ci=? if part-addr part-len out-append exit then
  tag-buf tag-len " directory" str-ci=? if dir-addr dir-len out-append exit then
  tag-buf tag-len " filename" str-ci=? if file-addr file-len out-append exit then
  tag-buf tag-len " full-path" str-ci=? if bp-addr bp-len out-append exit then
  \ Unknown entity: preserve verbatim as &name;
  h# 26 out-emit
  tag-buf tag-len out-append
  h# 3b out-emit
;

: parse-char ( c -- )
  dup h# 3c = if                        \ '<'
    drop
    0 to in-script
    0 to in-ent
    1 to in-tag
    0 to tag-len
    exit
  then
  dup h# 3e = if                        \ '>'
    drop
    0 to in-tag
    handle-tag
    exit
  then
  in-tag if
    tag-emit exit
  then
  in-script over h# 26 = and if         \ '&'
    drop
    1 to in-ent
    0 to tag-len
    exit
  then
  in-ent over h# 3b = and if            \ ';'
    drop
    0 to in-ent
    handle-entity
    exit
  then
  in-ent if
    tag-emit exit
  then
  in-script if
    out-emit exit
  then
  drop
;

: eval-script ( buf cap len -- )
  swap >r                               \ ( buf len  R: cap )
  over >r                               \ ( buf len  R: cap buf )
  ['] evaluate catch                    \ ( ior      R: cap buf )
  r> r> free-mem                        \ ( ior )
  throw
;

\ -------------------------------------------------------------------------
\ Public package methods
\ -------------------------------------------------------------------------

external

: open ( -- true )
  true
;

: close ( -- )
;

\ Check if memory at addr starts with "<chrp-boot" (case-insensitive)
: probe-image ( addr -- flag )
  d# 10 " <chrp-boot" prefix-ci=?
;

\ Parse CHRP SGML bootinfo at load-base and execute its <boot-script>
: init-program ( -- )
  get-load-base dup probe-image 0= if
    drop exit
  then
  get-load-size                         \ ( base size )
  \ Some bootinfo scripts (e.g. Mac OS 9) contain a binary payload after
  \ the NUL-terminated Forth section. Restrict parsing to the text section.
  over swap strnlen                     \ ( base text-len )
  dup 0= if 2drop exit then

  \ Fetch /chosen bootpath property for entity expansion
  " /chosen" find-package if
    " bootpath" rot get-package-property 0= if
      decode-string 2swap 2drop
    else
      " "
    then
  else
    " "
  then
  parse-bootpath

  \ Allocate output buffer (extra headroom for expanded device paths)
  dup h# 800 + to out-cap
  out-cap alloc-mem to out-buf
  out-buf 0= if 2drop exit then
  h# 80 alloc-mem to tag-buf
  tag-buf 0= if
    out-buf out-cap free-mem
    2drop exit
  then

  0 to out-len
  0 to tag-len
  0 to in-chrp
  0 to in-tag
  0 to in-script
  0 to in-ent
  false to script-valid
  false to parse-done

  \ Scan text section byte by byte
  begin dup 0> parse-done 0= and while
    over c@ parse-char
    1 /string
  repeat
  2drop

  tag-buf h# 80 free-mem
  0 to tag-buf

  \ Execute bootscript immediately if valid, then free buffer
  script-valid if
    out-buf out-cap out-len
    0 to out-buf 0 to out-cap 0 to out-len
    eval-script
  else
    out-buf out-cap free-mem
    0 to out-buf 0 to out-cap 0 to out-len
  then
;

headerless

" register-loader" $find if
  execute
else
  2drop
then

end0
