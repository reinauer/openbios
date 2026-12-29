# Debugging Forth words

There are two ways to look into a running Forth word: the source debugger in
OpenBIOS itself, and gdb with the stub of QEMU.


## The source debugger

It works at the prompt, on real hardware as well. These are the words:

| Word | Purpose |
|---|---|
| `debug <name>` | Stop in this word from now on |
| `debug-off` | Do not stop in any word any more |
| `stepping` | Stop before each step and wait for a key (the default) |
| `tracing` | Show the steps without stopping |
| `resume` | Return from the Forth interpreter that the key `f` has started |

Before each step, the debugger shows the data stack and what comes next. These
are the keys:

| Key | Purpose |
|---|---|
| Space | Do this step |
| `d` | Down: go into the word that is called here, and debug it as well |
| `u` | Up: do not debug this word any more, and run it to its end |
| `c` | Continue without stopping, but show the steps. This is the same as `tracing`, use `stepping` to stop again |
| `f` | Start a Forth interpreter, to look around or to change the stack |
| `q` | Quit, back to the prompt |

Any other key shows this list. An example, with the keys on the right:

```
0 > : square dup * ;  ok
0 > : area square 3 * dup 100 > if ." big" then ;  ok
0 > debug area  ok
0 > 5 area .
( 5 ) square            d
( 5 ) DUP               <space>
( 5 5 ) *               u
( 19 ) 3                <space>
( 19 3 ) *              f
2 > .s <2> 19 3
 ok
2 > resume  ok
                        c
( 4B ) DUP
( 4B 4B ) 100
( 4B 4B 100 ) >
( 4B 0 ) if 4B  ok
0 > debug-off stepping  ok
```

To debug a method, select its device node first:

```
0 > dev /packages/deblocker
0 > debug open
```

Constants, variables and the primitives of the kernel can not be debugged, and
neither can words that are too short.

To debug a program that OpenBIOS has loaded, there are the words of IEEE 1275
section 7.6: `.registers`, `dis`, `+bp`, `-bp`, `.bp`, `bpoff`, `step`, `go` and
others.


## Forth words in gdb

The words are machine code, so gdb can stop in them, but it does not know their
names. `utils/forth-gdb.py` reads them from the dictionary in the memory of the
machine. Start QEMU with the option `-s`, then gdb with the file that still has
the symbols. For PowerPC:

```
$ qemu-system-ppc -bios obj-ppc/openbios-qemu.elf -s ...
$ gdb-multiarch obj-ppc/openbios-qemu.elf.nostrip
(gdb) source utils/forth-gdb.py
(gdb) target remote :1234
```

On the other architectures, the file is `openbios-builtin.elf.nostrip`. For
32-bit x86, use `qemu-system-i386`, as gdb expects the registers of a 64-bit CPU
otherwise.

OpenBIOS moves itself to the end of the memory on x86. The commands of the
script notice that and load the symbols again for the new address. So use one
of them, for example `forth-where`, before you set breakpoints in C code.

The script adds these commands:

| Command | Purpose |
|---|---|
| `forth-break [-a] <name>` | Set a breakpoint at a word |
| `forth-words [<regexp>]` | List words with their address and code size |
| `forth-stack` | Show the data stack and the return stack |
| `forth-bt` | Show which words have called each other |
| `forth-where [<address>]` | Show which word an address belongs to |
| `forth-wait` | Continue until the built-in words are loaded |

`help forth-break` and so on tell more. The path of a node selects one of
several methods with the same name:

```
(gdb) forth-break /packages/cmdline:open
Breakpoint 1 at 0xf784278
(gdb) continue

Breakpoint 1, 0x0f784278 in ?? ()
Forth word /packages/cmdline:open ( )
(gdb) forth-bt
#0  0xf784278 /packages/cmdline:open
#1  0xf72dc00 call-package+56
#2  0xf72dcd8 $call-method+160
#3  0xf71d2fc catch+36
#4  0xf72e30c open-package+188
```

`$forth(0)` is the top of the data stack, `$forth(1)` the cell below it. This can
be the condition of a breakpoint:

```
(gdb) condition 1 $forth(0) == 7
```

A word has to exist before you can set a breakpoint. To stop in a package or a
driver while OpenBIOS starts, set the breakpoint when it is at its prompt, and
restart it:

```
(gdb) monitor system_reset
(gdb) continue
```

The words get the same addresses again, as long as nothing else has changed.
