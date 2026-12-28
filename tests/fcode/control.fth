\ FCode control flow and data in and outside of definitions. The result is in
\ the properties of the node it is evaluated in.

fcode-version2

headers

create table  h# 11 c, h# 2233 w, h# 44 c, h# 55667788 l, h# 99 c,
here table - constant /table
/table encode-int " t-length" property
table /table encode-bytes " t-table" property

\ An if that defines a word and uses it. toke does not accept this, so write
\ the branches as bytes. tests/cases.py fills in the offsets.
[macro] raw-if   tokenizer[ h# 14 emit-byte h# ff emit-byte h# ff emit-byte ]tokenizer
[macro] raw-else noop noop tokenizer[ h# 13 emit-byte h# ff emit-byte h# ff emit-byte h# b2 emit-byte ]tokenizer
[macro] raw-then noop noop tokenizer[ h# b2 emit-byte ]tokenizer

1 raw-if
  : in-taken ( -- n ) h# 1234 ;
  in-taken encode-int " t-taken" property
raw-then

0 raw-if
  : not-taken ( -- n ) h# bad ;
  not-taken encode-int " t-untaken" property
raw-else
  : in-else ( -- n ) h# 5678 ;
  in-else encode-int " t-else" property
raw-then

1 if
  0 if h# bad else
    1 if h# 9abc then
  then
else
  h# bad
then
encode-int " t-nested" property

\ Loops outside of a definition
0 5 0 do i + loop encode-int " t-do" property
0 begin 1+ dup 7 = until encode-int " t-until" property
0 begin dup 9 < while 1+ repeat encode-int " t-while" property
3 case 1 of h# 11 endof 3 of h# 33 endof dup endcase
encode-int " t-case" property

: nested ( n -- m )
  0 swap 0 ?do
    i 1 and if i + else i 4 = if 100 + then then
  loop
;
8 nested encode-int " t-nest" property

: until-test ( -- n ) 0 begin 1+ dup 3 = if 10 + then dup 10 > until ;
until-test encode-int " t-inner" property

: while-if ( -- n ) 0 0 begin dup 6 < while dup 1 and if swap 1+ swap then 1+ repeat drop ;
while-if encode-int " t-while-if" property

\ Leave a loop at one of several places
: whiles ( n -- m )
  0 begin
    1+ over 9 < while
    2dup > while
    over 5 <> while
    dup 40 <
  while repeat then then then
  8 lshift or
;
3 whiles encode-int " t-whiles-1" property
5 whiles encode-int " t-whiles-2" property
9 whiles encode-int " t-whiles-3" property
: if-while ( n -- m ) dup if begin dup 3 > while 1- repeat then ;
9 if-while encode-int " t-if-while" property
0 begin dup 9 < while 1+ dup 6 <> while repeat then
encode-int " t-whiles-now" property

\ The boot blocks of Solaris change a constant. toke does not allow that, so
\ the test makes this value a constant
5 value changed
: change ( -- n ) changed 8 lshift 7 to changed changed or ;
change encode-int " t-constant" property

end0
