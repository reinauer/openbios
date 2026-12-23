\ os_macos.fs - macOS/AArch64 OS extensions (MAP_JIT & JIT write-protect/flush hooks)

: MACHO-JIT-FLUSH (: rx:addr len:int -- ) 0 0 0 0 1000 SYSCALL6 DROP ;
: MACHO-JIT-PROT  (: exec?:int -- )       0 0 0 0 0 999 SYSCALL6 DROP ;

: OS-INIT-JIT (: size:int rx-fixed:addr -- rw:any rx:any )
  DROP >R
  0 R> 7 $1802 -1 0 SYS-MMAP SYSCALL6
  DUP 0< OVER -4096 >= AND IF DROP ." JIT mmap failed" CR ABORT THEN
  DUP ;
