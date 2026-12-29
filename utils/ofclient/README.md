# Sample client program

A small program that uses the client interface of Open Firmware. It prints
"Hello world!" and returns to the prompt. `of1275.c` has functions for the
services of the client interface, and `of1275_io.c` has `read` and `write` for
the console.

Build it with a compiler for 32-bit PowerPC, and add the prefix of its name if
it is not the compiler of your system:

    make CROSS_COMPILE=powerpc-linux-gnu-

Copy `ofclient` to a disk that OpenBIOS can read, for example with FAT, and
start it:

    0 > boot disk:1,\ofclient

On x86, OpenBIOS does not give the client interface to programs, so the
sample only runs on PowerPC there. For other firmware on x86 that does,
`make ARCH=x86` still builds it.
