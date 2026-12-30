\ Commands of the FCode from before IEEE 1275 (annex H.2.1), used as in the
\ firmware of old cards

fcode-version2

my-params nip encode-int " t-no-params" property
" TEST,old-card" driver
" mode" encode-string " params" property
my-params " t-params" property
h# 1230 group-code !
group-code @ encode-int " t-group" property
my-args encode-string " t-args" property

end0
