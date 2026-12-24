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
