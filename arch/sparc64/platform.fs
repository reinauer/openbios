\ CPUs and settings of the sun4u machine
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Based on the C code in arch/sparc64/openbios.c
\
\ See the file "COPYING" for further information about
\ the copyright and warranty status of this work.

\ -------------------------------------------------------------------------
\ CPUs, by the manufacturer and implementation fields of the version register
\ -------------------------------------------------------------------------

: sparc64-cpu-name ( id -- str len | 0 0 )
  case
    h# 040002 of " FJSV,GP" endof
    h# 040003 of " FJSV,GPUSK" endof
    h# 040004 of " FJSV,GPUSC" endof
    h# 040005 of " FJSV,GPUZC" endof
    h# 170010 of " SUNW,UltraSPARC" endof
    h# 170011 of " SUNW,UltraSPARC-II" endof
    h# 170012 of " SUNW,UltraSPARC-IIi" endof
    h# 170013 of " SUNW,UltraSPARC-IIe" endof
    h# 220010 of " SUNW,UltraSPARC" endof
    h# 3e0014 of " SUNW,UltraSPARC-III" endof
    h# 3e0015 of " SUNW,UltraSPARC-III+" endof
    h# 3e0016 of " SUNW,UltraSPARC-IIIi" endof
    h# 3e0018 of " SUNW,UltraSPARC-IV" endof
    h# 3e0019 of " SUNW,UltraSPARC-IV+" endof
    h# 3e0022 of " SUNW,UltraSPARC-IIIi+" endof
    h# 3e0023 of " SUNW,UltraSPARC-T1" endof
    h# 3e0024 of " SUNW,UltraSPARC-T2" endof
    0 0 rot
  endcase
;

: ecache ( associativity line-size size -- )
  rot " ecache-associativity" int-prop
  swap " ecache-line-size" int-prop
  " ecache-size" int-prop
;

: dcache ( associativity line-size size -- )
  rot " dcache-associativity" int-prop
  swap " dcache-line-size" int-prop
  " dcache-size" int-prop
;

: icache ( associativity line-size size -- )
  rot " icache-associativity" int-prop
  swap " icache-line-size" int-prop
  " icache-size" int-prop
;

: tlb ( entries -- )
  dup " #itlb-entries" int-prop
  " #dtlb-entries" int-prop
;

0 value cpu#
1 value #cpus

: ultrasparc ( ecache-size -- )
  >r 1 h# 40 r> ecache
  1 h# 20 h# 4000 dcache
  2 h# 20 h# 4000 icache
  h# 40 tlb
;

: ultrasparc-iii ( associativity ecache-size -- )
  cpu# " portid" int-prop
  h# 40 swap ecache
  4 h# 20 h# 10000 dcache
  4 h# 20 h# 8000 icache
  h# 10 tlb                            \ those that take any page size
;

: sparc64-cpu-props ( id -- )
  case
    h# 170010 of h# 100000 ultrasparc endof
    h# 170011 of h# 100000 ultrasparc endof
    h# 170012 of h# 40000 ultrasparc endof
    h# 170013 of
      h# 40000 ultrasparc
      4 " ecache-associativity" int-prop
    endof
    h# 3e0014 of 1 h# 800000 ultrasparc-iii endof
    h# 3e0015 of 2 h# 800000 ultrasparc-iii endof
    h# 3e0016 of 4 h# 100000 ultrasparc-iii endof
    \ The caches of the others are not known here
    0 0 0 ecache
    0 0 0 dcache
    0 0 0 icache
    0 tlb
  endcase
;

: sparc64-make-cpu ( ver id name-str name-len -- )
  " /" find-device
  new-device
    device-name                        ( ver id )
    " cpu" device-type
    over d# 48 rshift h# ff and " manufacturer#" int-prop
    dup h# ff and " implementation#" int-prop
    swap d# 24 rshift h# ff and " mask#" int-prop
    9 " sparc-version" int-prop
    cpu# " cpuid" int-prop
    cpu# " upa-portid" int-prop
    #cpus 1 > if
      safari? if
        h# 400 encode-int cpu# d# 23 lshift encode-int encode+
        0 encode-int encode+ h# 10000 encode-int encode+
      else
        h# 1c0 cpu# 2* + encode-int 0 encode-int encode+
        0 encode-int encode+ 8 encode-int encode+
      then
      " reg" property
    then
    d# 100000000 " clock-frequency" int-prop
    sparc64-cpu-props
  finish-device
  device-end
;

\ The other processors wait until a system starts them
defer (cpu-go)                         ( cpu# entry arg -- started? )

: sparc64-start-cpu ( phandle entry arg -- started? )
  rot " upa-portid" rot get-package-property if 2drop false exit then
  decode-int nip nip                   ( entry arg cpu# )
  -rot (cpu-go)
;

: sparc64-make-cpus ( ver -- )
  h# 5 cfg-w@ 1 max to #cpus
  dup d# 32 rshift h# ffffff and       ( ver id )
  ." CPUs: " #cpus (.) type
  dup sparc64-cpu-name                 ( ver id str len )
  dup 0= if ." , unknown version " 2drop .h drop .freezing then
  ."  x " 2dup type cr
  #cpus 0 do i to cpu# 2over 2over sparc64-make-cpu loop
  2drop 2drop
;

\ -------------------------------------------------------------------------
\ Root node
\ -------------------------------------------------------------------------

h# 3fd8 constant idprom-port           \ in the NVRAM on the EBus

: sparc64-set-root ( -- )
  sparc-set-uuid
  " /" find-device
  d# 32 alloc-mem
  d# 32 0 do idprom-port i + ioc@ over i + c! loop
  dup d# 32 encode-bytes " idprom" property
  d# 32 free-mem
  d# 500000000 " clock-frequency" int-prop
  \ The system tick, which Linux uses on UltraSPARC III
  d# 100000000 " stick-frequency" int-prop
  device-end
;

\ -------------------------------------------------------------------------
\ Settings for booting
\ -------------------------------------------------------------------------

0 value bl-buf
0 value bl-len

: bl-cat ( str len -- )
  tuck bl-buf bl-len + swap move
  bl-len + to bl-len
;

\ Try partitions f and a of each device, and then all of it
: boot-list ( str len -- )             \ one device per line
  dup 1+ 6 * dup alloc-mem to bl-buf 0 to bl-len
  -rot
  begin dup while
    linefeed left-parse-string         ( size rest rest-len dev dev-len )
    dup if
      2dup bl-cat " :f " bl-cat
      2dup bl-cat " :a " bl-cat
      2dup bl-cat "  " bl-cat
    then
    2drop
  repeat
  2drop
  bl-buf bl-len " boot-device" string-prop
  bl-buf swap free-mem
;

: sparc64-boot-device ( -- str len )
  h# c cfg-w@
  case
    ascii a of " floppy" endof
    ascii c of " disk:a" endof
    ascii n of " net" endof
    " cdrom:f cdrom:" rot
  endcase
;

: sparc64-set-options ( file-str file-len -- )
  " /options" find-device
  " bootorder" " fw-cfg-read-file" $find 0= abort" no fw_cfg" execute
  0= if 0 0 then                       ( buf size )
  2dup 0 left-parse-string 2swap 2drop ( buf size str len )
  dup if
    boot-list
  else                                 \ the file can be empty
    2drop sparc64-boot-device " boot-device" string-prop
  then
  dup if free-mem else 2drop then
  \ Without a command line the setting from the NVRAM counts
  dup if " boot-file" string-prop else 2drop then
  device-end
;

\ -------------------------------------------------------------------------
\ Memory
\ -------------------------------------------------------------------------

: sparc64-init-memory-reg ( -- )
  " /chosen" find-device
  " /virtual-memory" open-dev encode-int " mmu" property
  " /memory" find-device
  0 encode-int
  0 encode-int encode+
  h# 3 " fw-cfg-read-i64" $find 0= abort" no fw_cfg" execute  ( lo hi )
  2swap rot encode-int encode+ rot encode-int encode+
  " reg" property
  device-end
;
