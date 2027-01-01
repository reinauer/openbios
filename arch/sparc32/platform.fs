\ CPUs and machines of the sun4m family
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on the C code in arch/sparc32/openbios.c
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ openbios.c sets these
0 value sparc32-id                      \ the number that QEMU has for the machine
1 value sparc32-#cpus

\ -------------------------------------------------------------------------
\ CPUs, by the implementation and version fields of the PSR
\ -------------------------------------------------------------------------

: cpu-version ( psr-impl psr-vers impl vers -- )
  2swap swap
  " psr-implementation" int-prop
  " psr-version" int-prop
  swap
  " implementation" int-prop
  " version" int-prop
;

: dcache ( line-size lines associativity -- )
  -rot swap
  " dcache-line-size" int-prop
  " dcache-nlines" int-prop
  " dcache-associativity" int-prop
;

: icache ( line-size lines associativity -- )
  -rot swap
  " icache-line-size" int-prop
  " icache-nlines" int-prop
  " icache-associativity" int-prop
;

: ecache ( line-size lines associativity -- )
  -rot swap
  " ecache-line-size" int-prop
  " ecache-nlines" int-prop
  " ecache-associativity" int-prop
;

: cache-lines ( line-size lines -- )
  swap
  " cache-line-size" int-prop
  " cache-nlines" int-prop
;

: microsparc ( -- )
  h# 20 h# 200 1 icache                \ there is no external cache
  h# 100 " mmu-nctx" int-prop
  h# 20 h# 200 cache-lines
  h# 23 " mask_rev" int-prop
;

: int+ ( prop-addr prop-len n -- prop-addr prop-len' )
  encode-int encode+
;

: supersparc ( -- )
  h# 10000 " mmu-nctx" int-prop
  " ecache-parity?" flag-prop
  " bfill?" flag-prop
  " bcopy?" flag-prop
  " cache-physical?" flag-prop
  h# f encode-int h# f8fffffc int+ 4 int+
  h# f int+ h# f8c00000 int+ h# 1000 int+
  h# f int+ h# f8000000 int+ h# 1000 int+
  h# f int+ h# f8800000 int+ h# 1000 int+
  " reg" property
;

: tms390s10 ( version -- )
  4 swap 2dup cpu-version
  h# 10 h# 80 4 dcache
  h# 20 h# 80 5 icache
  supersparc
;

: hypersparc ( psr-version -- )
  1 swap 1 7 cpu-version
  h# 20 h# 80 4 dcache
  h# 40 h# 40 5 icache
  h# 20 h# 8000 1 ecache
  h# 10000 " mmu-nctx" int-prop
  h# 20 h# 200 cache-lines
;

: sparc32-cpu-name ( version -- str len | 0 0 )
  case
    h# 00 of " FMI,MB86900" endof
    h# 04 of " FMI,MB86904" endof
    h# 05 of " FMI,MB86907" endof
    h# 10 of " LSI,L64811" endof
    h# 11 of " CY,CY7C601" endof
    h# 13 of " CY,CY7C611" endof
    h# 1e of " Ross,RT625" endof
    h# 1f of " Ross,RT620" endof
    h# 20 of " BIT,B5010" endof
    h# 40 of " TI,TMS390Z55" endof
    h# 41 of " TI,TMS390S10" endof
    h# 42 of " TI,TMS390S10" endof
    h# 43 of " TI,TMS390S10" endof
    h# 44 of " TI,TMS390S10" endof
    h# 50 of " MC,MN10501" endof
    h# 90 of " Weitek,W8601" endof
    h# f2 of " GR,LEON2" endof
    h# f3 of " GR,LEON3" endof
    0 0 rot
  endcase
;

\ The sun4m machines with MBus modules. Their caches see what a device
\ writes to memory. The microSPARC does not notice that.
: mbus-machine? ( -- flag ) sparc32-id d# 64 d# 96 within ;

\ Kernels only look if this property is there, a value of 0 is a yes, too.
: coherent-prop ( -- ) mbus-machine? if " cache-coherence?" flag-prop then ;

\ Properties of the CPUs we know well enough to run on
: sparc32-cpu-props ( version -- known? )
  true swap
  case
    h# 04 of 0 4 0 4 cpu-version h# 10 h# 200 1 dcache microsparc endof
    h# 05 of 0 5 0 5 cpu-version h# 20 h# 200 1 dcache microsparc endof
    h# 1e of h# e hypersparc endof
    h# 1f of h# f hypersparc endof
    h# 40 of
      4 0 0 4 cpu-version
      h# 20 h# 80 4 dcache
      h# 40 h# 40 5 icache
      h# 20 h# 8000 1 ecache
      supersparc
    endof
    h# 41 of 1 tms390s10 endof
    h# 42 of 2 tms390s10 endof
    h# 43 of 3 tms390s10 endof
    h# 44 of 4 tms390s10 endof
    nip false swap
  endcase
;

: sparc32-cpu-node ( version -- )
  dup sparc32-cpu-name device-name
  " cpu" device-type
  d# 4096 " page-size" int-prop
  2 " ncaches" int-prop
  8 " sparc-version" int-prop
  coherent-prop
  sparc32-cpu-props 0= if
    ." This CPU is not supported yet" .freezing
  then
;

\ The number of the MBus module starts at 8. Machines without MBus do not
\ have it: Solaris would write behind a table of four CPUs.
: mid-prop ( cpu -- )
  mbus-machine? if 8 + " mid" int-prop else drop then
;

: sparc32-make-cpu ( cpu version -- )
  " /" find-device
  new-device
    sparc32-cpu-node
    mid-prop
  finish-device
;

defer make-cpu ' sparc32-make-cpu to make-cpu

: sparc32-make-cpus ( psr -- )
  d# 24 rshift                         ( version )
  sparc32-#cpus                        ( version n )
  ." CPUs: " dup (.) type
  over sparc32-cpu-name                ( version n str len )
  dup 0= if ." , unknown version " 2drop drop .h .freezing then
  ."  x " type cr
  0 ?do
    i over make-cpu
  loop
  drop
  " /iommu" find-package if
    push-package coherent-prop pop-package
  then
  device-end
;

\ -------------------------------------------------------------------------
\ Machines, by the number that QEMU also puts into the IDPROM
\ -------------------------------------------------------------------------

: sparc32-machine ( id -- banner len model len name len true | false )
  true swap
  case
    d# 32 of
      >r " SPARCstation 5" " SUNW,501-3059" " SUNW,SPARCstation-5" r>
    endof
    d# 33 of
      >r " SPARCstation Voyager" " SUNW,501-2581"
      " SUNW,SPARCstation-Voyager" r>
    endof
    d# 34 of
      >r " SPARCstation LX" " SUNW,501-2031" " SUNW,SPARCstation-LX" r>
    endof
    d# 35 of
      >r " SPARCstation 4" " SUNW,501-2572" " SUNW,SPARCstation-4" r>
    endof
    d# 36 of
      >r " SPARCstation Classic" " SUNW,501-2326"
      " SUNW,SPARCstation-Classic" r>
    endof
    d# 37 of
      >r " Tadpole S3 GX" " S3" " Tadpole_S3GX" r>
    endof
    d# 38 of
      >r " JavaStation-1" 0 0 " SUNW,JDM1" r>
    endof
    d# 64 of
      >r " SPARCstation 10 (1 X 390Z55)" " SUNW,S10,501-2365"
      " SUNW,SPARCstation-10" r>
    endof
    d# 65 of
      >r " SPARCstation 20 (1 X 390Z55)" " SUNW,S20,501-2324"
      " SUNW,SPARCstation-20" r>
    endof
    d# 66 of
      >r " SPARCsystem 600(1 X 390Z55)" 0 0 " SUNW,SPARCsystem-600" r>
    endof
    d# 96 of
      >r " SPARCserver 1000" " SUNW,SPARCserver-1000"
      " SUNW,SPARCserver-1000" r>
    endof
    nip false swap
  endcase
;

: sparc32-set-machine ( -- )
  sparc32-id dup sparc32-machine 0= if
    ." Unknown machine " .d .freezing
  then                                 ( id banner len model len name len )
  " /" find-device
  2rot " banner-name" string-prop
  2swap dup if " model" string-prop else 2drop then
  " name" string-prop
  drop
;

\ -------------------------------------------------------------------------
\ Settings for booting
\ -------------------------------------------------------------------------

: sparc32-set-options ( file-str file-len -- )
  " /options" find-device
  h# c cfg-w@
  case
    ascii a of " floppy" endof
    ascii c of " disk:a disk" endof
    ascii n of " net" endof
    " cdrom:d cdrom" rot
  endcase
  " boot-device" string-prop
  \ Without a command line the setting from the NVRAM counts
  dup if " boot-file" string-prop else 2drop then
  device-end
;
