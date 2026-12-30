\ Tests of the IEEE 1275 words, run after forth/bootstrap/hayes.fs, which
\ defines { -> } and leaves the base hexadecimal.
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

testing bytes, words and quads
{ 11 22 33 44 bljoin -> 44332211 }
{ 44332211 lbsplit -> 11 22 33 44 }
{ 2211 4433 wljoin -> 44332211 }
{ 44332211 lwsplit -> 2211 4433 }
{ 11 22 bwjoin -> 2211 }
{ 2211 wbsplit -> 11 22 }
{ 1122 wbflip -> 2211 }
{ 11223344 lbflip -> 44332211 }
{ 11223344 lwflip -> 33441122 }
create tbuf 40 allot
{ tbuf 40 erase tbuf 3f + c@ -> 0 }
{ 11223344 tbuf l! tbuf l@ -> 11223344 }
{ 1122 tbuf w! tbuf w@ -> 1122 }
{ 8001 tbuf w! tbuf <w@ -> -7fff }
{ 55667788 tbuf 1+ unaligned-l! tbuf 1+ unaligned-l@ -> 55667788 }
{ 99aa tbuf 1+ unaligned-w! tbuf 1+ unaligned-w@ -> 99aa }
{ 1122 tbuf w! tbuf 2 wbflips tbuf w@ -> 2211 }
{ 11223344 tbuf l! tbuf 4 lbflips tbuf l@ -> 44332211 }
{ /c /w /l -> 1 2 4 }
{ /n -> 1 cells }
{ 10 ca1+ 10 wa1+ 10 la1+ 10 na1+ -> 11 12 14 1 cells 10 + }
{ 10 2 ca+ 10 2 wa+ 10 2 la+ -> 12 14 18 }

testing comparison and arithmetic
{ 5 1 5 between 5 1 5 within -> true false }
{ 6 1 5 between 0 1 5 between -> false false }
{ 7 8 bounds -> f 7 }
{ 1 2 3 -rot -> 3 1 2 }
{ 1 2 nip 1 2 tuck -> 2 2 1 2 }
{ 1 2 3 3dup 3drop 3drop -> }
{ 10 u2/ -> 8 }
{ -1 1 >>a -1 1 >> 1+ 0= -> -1 false }
{ 41 lcc 61 upc -> 61 41 }

testing strings and numbers
{ " 1f" $number -> 1f false }
{ " zz" $number -> true }
{ " abc,def" 2c left-parse-string 2swap nip -rot nip -> 3 3 }
{ " a,b" 2c left-parse-string drop c@ -rot drop c@ -> 61 62 }
{ " abc" 2c left-parse-string nip -rot nip -> 3 0 }
{ " x"(00 41 42)y" nip -> 5 }
{ " x"(00 41 42)y" drop 2+ c@ -> 41 }
{ 1234 (u.) nip -> 4 }
{ base @ decimal 100 swap base ! -> 64 }
{ d# 100 h# 100 o# 100 -> 64 100 40 }
{ " abcd" drop " abce" drop 3 comp -> 0 }
{ " abcd" drop " abce" drop 4 comp 0= -> false }

testing splitting of paths
\ The right part comes first
{ " var/log/messages" 2f split-before nip -rot nip swap -> d 3 }
{ " var/log/messages" 2f split-after nip -rot nip swap -> 8 8 }
{ " foobar" 2f split-before nip -rot nip swap -> 0 6 }
{ " foobar" 2f split-after nip -rot nip swap -> 0 6 }

testing control flow
: t-case case 1 of 11 endof 2 of 22 endof 33 swap endcase ;
{ 1 t-case 2 t-case 3 t-case -> 11 22 33 }
: t-throw 1 2 3 99 throw ;
{ ' t-throw catch -> 99 }
{ : t-ok 5 ; ' t-ok catch -> 5 0 }
5 value t-val
{ 6 to t-val t-val -> 6 }
defer t-defer
{ ' t-ok to t-defer t-defer -> 5 }
{ : t-?do 0 0 ?do 1 loop ; t-?do -> }
{ struct 4 field >a 2 field >b constant /ab 10 >a 10 >b /ab -> 10 14 6 }

testing the memory allocator
{ 100 alloc-mem dup 0<> swap 100 free-mem -> true }
0 value m1 0 value m2 0 value m3
{ 1000 alloc-mem to m1 2000 alloc-mem to m2 1000 alloc-mem to m3 -> }
m1 1000 11 fill m2 2000 22 fill m3 1000 33 fill
{ m1 fff + c@ m2 c@ m2 1fff + c@ m3 c@ -> 11 22 22 33 }
{ m2 2000 free-mem m1 1000 free-mem m3 1000 free-mem -> }
{ 4000 alloc-mem dup 0<> swap 4000 free-mem -> true }

testing properties and packages
{ 12345678 encode-int nip -> 4 }
{ 12345678 encode-int decode-int nip nip -> 12345678 }
{ 12345678 encode-int drop dup c@ swap 3 + c@ -> 12 78 }
{ " abc" encode-string nip -> 4 }
{ " abc" encode-string decode-string nip nip nip -> 3 }
{ 1 encode-int 2 encode-int encode+ decode-int -rot decode-int nip nip -> 1 2 }
" /" find-device
new-device " test-node" device-name
77 encode-int " test-prop" property
0 instance value ti
external
: open my-args nip to ti true ;
: close ;
: args-len ti ;
: twice 2* ;
finish-device
device-end
{ " /test-node" find-package nip -> true }
{ " /no-such-node" find-package -> false }
0 value tp
" /test-node" find-package drop to tp
{ " test-prop" tp get-package-property 0= -rot decode-int nip nip -> true 77 }
{ " nothing" tp get-package-property -> true }
{ " twice" tp find-method nip " thrice" tp find-method -> true false }
0 value i1 0 value i2
{ " /test-node:abc" open-dev to i1 " /test-node:hello" open-dev to i2 -> }
{ i1 0<> i2 0<> i1 i2 = -> true true false }
{ " args-len" i1 $call-method " args-len" i2 $call-method -> 3 5 }
{ 21 " twice" i1 $call-method -> 42 }
{ i1 ihandle>phandle tp = -> true }
{ i1 close-dev i2 close-dev -> }

testing comparison with zero and unsigned comparison
{ -1 0<= 0 0<= 1 0<= -> true true false }
{ -1 0>= 0 0>= 1 0>= -> false true true }
{ -1 0> 0 0> 1 0> -> false false true }
{ 1 2 u<= 2 2 u<= -1 2 u<= -> true true false }
{ 1 2 u>= 2 2 u>= -1 2 u>= -> false true true }
{ 1 2 u> -1 2 u> -> false true }

testing more arithmetic and stack words
{ 1 2 3 4 5 6 2rot -> 3 4 5 6 1 2 }
{ 11 22 33 2 pick 11 22 33 2 roll -> 11 22 33 11 22 33 11 }
{ 5 2- -> 3 }
{ 1 4 << -> 10 }
{ -1 10 u/mod nip 1+ 10 * -> 0 }
{ 17 5 u/mod -> 3 4 }

\ A double number has its more significant half on top (7.3.2.3)
{ -1 -1 um* -> 1 -2 }
{ -1 -1 m* -> 1 0 }
{ -1 7 um* -> -7 6 }
{ 7 -1 um* -> -7 6 }
{ -1 7 m* -> -7 -1 }
{ 7 -1 m* -> -7 -1 }
{ -7 -5 m* -> 23 0 }
{ -7 -5 * -> 23 }
{ 0 invert 1 rshift invert dup m* -> 0 0 invert 1 rshift 1+ 1 rshift }
: mul-ok? ( u1 u2 -- flag ) 2dup um* 2 pick um/mod 3 pick = swap 0= and nip nip ;
{ -2 -1 mul-ok? -> true }
{ 1234567 -3 mul-ok? -> true }
{ -1234567 89abcdef mul-ok? -> true }
{ 3 4 u* -> c }
{ 7 even 8 even -> 8 8 }
{ 1 0 2 0 d+ 5 0 3 0 d- -> 3 0 2 0 }
{ -1 0 1 0 d+ -> 0 1 }
{ 0 1 1 0 d- -> -1 0 }
{ 3 /c* 3 /w* 3 /l* 3 /n* -> 3 6 c 3 cells }
{ 10 2 na+ -> 10 2 cells + }

testing numbers and characters
{ char 7 a digit char f a digit char f 10 digit -> 7 true char f false f true }
{ octal 17 hex -> f }
{ ascii A control G carret linefeed bell bl bs -> 41 7 d a 7 20 8 }
{ " 12,34" parse-2int " 12" parse-2int -> 34 12 0 12 }
{ -5 (.) nip 5 (.) nip -> 2 1 }
{ 0 (u.) nip -> 1 }
{ 123 <# u# u#s u#> nip -> 3 }
{ 12 <# u# char x hold u# u#> drop dup c@ over 1+ c@ rot 2+ c@ -> 31 78 32 }
{ " abc  " -trailing nip "   " -trailing nip -> 3 0 }
{ " abc" tbuf pack tbuf = tbuf count nip tbuf 1+ c@ -> true 3 61 }
{ : t-pw parse-word nip ; t-pw   four -> 4 }
{ " 1 2 +" eval -> 3 }
{ 120.0000 1,2 -> 1200000 12 }

testing reversal of bytes in memory
{ 11223344 tbuf l! tbuf 4 lwflips tbuf l@ -> 33441122 }

testing defining words
{ 11 22 2constant t-2c t-2c -> 11 22 }
{ 8 buffer: t-buf 5 t-buf ! t-buf @ -> 5 }
{ alias t-dup dup 9 t-dup -> 9 9 }
{ ' t-dup ' dup = -> true }
{ " t-made" $create 7 , t-made @ -> 7 }
{ ' t-val >body body> ' t-val = -> true }
{ ' t-defer behavior ' t-ok = -> true }
{ variable t-v t-v on t-v @ t-v off t-v @ -> true false }
: t-leave 0 10 0 do i 3 = ?leave 1+ loop ;
{ t-leave -> 3 }
: t-rec dup if dup 1- recurse + then ;
{ 4 t-rec -> a }
: t-recursive recursive dup if dup 1- t-recursive + then ;
{ 4 t-recursive -> a }
{ : t-[compile] [compile] ['] ; immediate : t-tick t-[compile] dup ; -> }
{ t-tick ' dup = -> true }
{ : t-old 1 ; : t-fence 2 ; forget t-fence " t-fence" $find nip nip -> false }
{ " t-old" $find nip -> true }

testing access to memory that may fail
{ 12 tbuf cpoke tbuf cpeek -> true 12 true }
{ 1234 tbuf wpoke tbuf wpeek -> true 1234 true }
{ 12345678 tbuf lpoke tbuf lpeek -> true 12345678 true }
{ 12 tbuf rb! tbuf rb@ 1234 tbuf rw! tbuf rw@ -> 12 1234 }
{ 12345678 tbuf rl! tbuf rl@ -> 12345678 }
{ -1 mask ! tbuf 40 memory-test-suite -> false }

testing FCode numbers
{ fcode-revision -> 30000 }
{ 47 get-token swap ' dup = -> false true }
{ 10 get-token nip 0<> -> true }
{ ' dup false 8f0 set-token 8f0 get-token swap ' dup = -> false true }

testing patching
: t-patch 5 dup + ;
{ ' * false ' + false ' t-patch (patch) t-patch -> 19 }
{ 3 true 5 true ' t-patch (patch) t-patch -> 9 }
{ patch + * t-patch t-patch -> 6 }
{ patch 7 3 t-patch t-patch -> e }

testing more about properties
{ " abcdef" encode-bytes 2 decode-bytes nip -rot nip -> 2 4 }
{ " abcdef" encode-bytes 2 decode-bytes drop c@ -rot drop c@ -> 61 63 }
{ 0 0 encode-bytes nip -> 0 }
" /test-node" find-device
{ 1 encode-int " gone" property " gone" delete-property -> }
{ " gone" delete-property -> }
{ " gone" tp get-package-property -> true }
{ " XYZCO,1416-02" model " model" tp get-package-property -rot nip -> false e }
{ " serial" device-type " device_type" tp get-package-property -rot nip -> false 7 }
device-end
\ Every property once, and the last one has none after it
: t-props ( phandle -- n )
  >r 0 0 0 begin r@ next-property while rot 1+ -rot repeat r> drop
;
{ tp t-props 2 > -> true }
{ 0 0 tp next-property -rot 2drop -> true }
{ " no-such-property" tp next-property -> false }

testing instances
" /test-node" find-device
new-device " child" device-name
  external
  : open true ;
  : close ;
  : parent-twice " twice" $call-parent ;
  : inherited " test-prop" get-inherited-property ;
  : own " test-prop" get-my-property ;
  : nothing " nothing" get-inherited-property ;
finish-device
device-end
0 value i3
{ " /test-node/child" open-dev to i3 i3 0<> -> true }
{ 21 " parent-twice" i3 $call-method -> 42 }
{ " inherited" i3 $call-method -rot decode-int nip nip -> false 77 }
{ " own" i3 $call-method " nothing" i3 $call-method -> true true }
\ Outside of a package there is no instance data
i3 to my-self  5 instance value i4  6 to i4  0 to my-self
{ i4 -> 6 }
{ i3 close-dev -> }
{ " /test-node/child" find-package nip -> true }
{ " /test-node/child" find-package drop parent tp = -> true }
{ tp child 0<> -> true }
{ 7 " /test-node" " twice" execute-device-method -> e true }
{ " /test-node" " thrice" execute-device-method -> false }
{ 0 0 " no-such-package" $open-package -> 0 }
{ " no-such-package" find-package -> false }
{ " deblocker" find-package nip -> true }
: t-self my-self ;
{ t-self -> 0 }

testing words in machine code
{ code t-code c; 5 t-code -> 5 }
{ label t-label 12 c, 34 c, end-code t-label c@ t-label 1+ c@ -> 12 34 }

testing compile time and other small words
{ variable t-q 5 t-q ! t-q ? -> }
{ alias t-if if : t-alias-if t-if 1 else 2 then ; 0 t-alias-if 1 t-alias-if -> 2 1 }
{ 7 value t-old-value alias t-new-value t-old-value 8 to t-new-value t-old-value -> 8 }
{ ' sym>value behavior ' value>sym behavior = -> true }
: t-sym 2dup " t-symbol" $= if 2drop 1234 true else false then ;
{ ' t-sym to sym>value t-symbol sym t-symbol ' false to sym>value -> 1234 1234 }

testing aliases of devices
{ " t-alias" " /test-node" $devalias -> }
{ " t-alias" find-device active-package tp = device-end -> true }
{ " t-alias/child" find-device active-package parent tp = device-end -> true }
\ Arguments of the alias are replaced by those that follow it
{ " t-args" " /test-node:old" $devalias " t-args:hello" open-dev to i1 -> }
{ " args-len" i1 $call-method i1 close-dev -> 5 }
{ " t-args" open-dev to i1 " args-len" i1 $call-method i1 close-dev -> 3 }

testing configuration variables
{ 8 nodefault-bytes t-nv " abc" " t-nv" $setenv t-nv nip -> 3 }
{ " true" " auto-boot?" $setenv auto-boot? -> true }
{ " false" " auto-boot?" $setenv auto-boot? -> false }
{ setenv boot-file  some text  
  boot-file nip -> 9 }
{ set-default boot-file
  boot-file nip -> 0 }

testing symbols and strings of commands
{ 12345 value>sym -> 12345 false }
{ " nosuchsymbol" sym>value nip nip -> false }

testing control flow outside of definitions
{ here 1 if 5 else 6 then here rot - -> 5 0 }
create t-data 1 if 11 c, then 0 if 22 else 33 then c, 3 0 do i c, loop
{ t-data c@ t-data 1+ c@ t-data 4 + c@ -> 11 33 2 }
\ The boot script of Mac OS 9 gives the memory back that it has used
here 1 if " some text" 2drop then 55 c, here - allot
{ 1 if 2 then begin 3 1 until -> 2 3 }
{ 2 0 do i if " abc" nip else 7 then loop -> 7 3 }
{ 1 if 0 >r 2 begin dup while r> over + >r 1- repeat drop r> then -> 3 }
{ " 1234 >r"(0d) 5 r>" evaluate -> 5 1234 }
: t-throw 1234 throw ;
{ " 1 if t-throw then" ' evaluate catch nip nip -> 1234 }
{ " 1 if 2 0 do 1 if i then loop then" evaluate -> 0 1 }
\ The string is still there when the memory is used for something else
1 if " left behind" then 2000 alloc-mem dup 2000 58 fill 2000 free-mem
{ " left behind" $= -> true }

testing the distance between the bytes of an FCode program
create sp-prog 0 c, 8 c, 0 c, 0 c, 0 c, 0 c, 0 c, 9 c, 0 c,
0 value sp-start
0 value sp-count
0 value sp-last
: sp-read ( addr -- byte )
  to sp-last
  sp-count if sp-prog sp-count + c@ else sp-start then
  sp-count 1+ to sp-count ;
: sp-load ( start-code -- distance count )
  to sp-start 0 to sp-count
  100 ['] sp-read byte-load
  sp-last 100 - sp-count ;
{ f0 sp-load -> 0 9 }
{ f1 sp-load -> 8 9 }
{ f2 sp-load -> 10 9 }
{ f3 sp-load -> 20 9 }
{ fd sp-load -> 8 9 }
