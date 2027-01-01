# SPARCstations of the sun4c family, and the Sun 4/300

The `sun4c` target makes a boot ROM of 256 KB for the SPARCstation 2, IPC, IPX
and ELC. It starts from power on: it finds the memory, sets up the MMU and
unpacks the firmware. It has only run in MAME, as SPARCstation 2, IPC and IPX.
**It has never been in a real machine.** Before you try that, read the original
ROM and keep it, and use another chip.

The sockets of the SPARCstation 1, 1+ and SLC are for chips of 128 KB, which is
too small. The `sun4` target is for the Sun 4/300 and has [its own part](#sun-4300)
below.

## Build

You need `toke` from the FCode utilities, `xz`, and a cross compiler for SPARC.

```sh
./config/scripts/switch-arch sun4c
make
```

The ROM is `obj-sun4c/openbios-sun4c.rom`.

## What works

| Part | State |
|---|---|
| Memory | Up to 4 banks of 4 or 16 MB, one of them at address 0 |
| Console | Serial port A with 9600 baud, or keyboard and display if both are there |
| Displays | bwtwo and cgsix, also cards without FCode of their own |
| SCSI | Disks and CD drives, to boot from them |
| NVRAM | Settings, clock and IDPROM. A machine with an empty battery says so with an address of FF:FF:FF:FF:FF:FF |
| Ethernet, floppy | Only in the device tree, not to boot from |
| Audio | There is a driver for the chip, but MAME does not have it |

The start takes about half a minute on a SPARCstation 2, because the
firmware compiles its Forth words then.

NetBSD 10.1 starts from its CD:

```
boot cdrom:c
```

Its kernel has to fit in the first bank, so that bank needs 16 MB.

On the SPARCstation IPX in MAME, about one start in ten with the display as
console ended with `panic: crazy interrupts`, from the SCSI controller, while the
kernel reset it. The reason is not known.

The kernel fails with `panic: kernel fault` when there is a bwtwo that is not
the console. An IPC has a bwtwo on its board. If you use the serial port there,
choose the display for the kernel with `" screen" output boot cdrom:c`.

## In MAME

MAME looks for a ROM with the name of the original one. For the SPARCstation 2,
which it calls `sun4_75`, put the image in `roms/sun4_75/ss2-29.rom`:

```sh
mame sun4_75 -rompath roms -rs232a null_modem \
    -bitb socket.localhost:4000 -keyboard ''
```

MAME warns about the wrong checksum and goes on. Start a program that listens on
the port first, such as `nc -l 4000`. Leave out `-keyboard ''` and add
`-slot1 turbogx` for a console with a display.

## Memory of the firmware

When a kernel for sun4c takes over the MMU, it only keeps the mappings from
FFD00000 to FFF00000 for the firmware. The C code, the Forth system, its heap,
and the registers of the console all have to be there. This is why the target
uses `CONFIG_SMALL_FORTH`. If something new does not fit, the start fails with
`out of malloc memory`, or a definition throws -8.

On an IPC or IPX, this much was free at the prompt on 2027-01-01: 68 KB in the
heap, 9 KB for data, 36 KB for names and the text that `see` shows, and 15 KB for
machine code. `kernel/vtf_image.h` has the sizes of the last three, and
`OB-DATA-OFF` and the words behind it in `kernel/vtforth/backend_openbios.fs`
have the same numbers. To save memory, `see` does not show words that come from
FCode. They say `not kept`.

The picture of a cgsix has 1 MB and does not fit. Once a kernel has taken
the picture away, the output of the firmware goes to the serial port.

## Sun 4/300

The `sun4` target is for the VME machines with the 4/300 board, such as the
SPARCserver 330. Its MMU is like that of sun4c, but the pages have 8 KB. The
devices have other addresses, and there is no SBus.

```sh
./config/scripts/switch-arch sun4
make
```

The board has four ROMs of 64 KB, and each has every fourth byte. The files are
`obj-sun4/openbios-sun4.rom.0` to `.3`, where `.0` has the first byte of a word.
`openbios-sun4.rom` is all of it.

**This has never been in a real machine either.** It only ran in a MAME with
changes, because `sun4_300` of MAME 0.276 does not execute any instruction. The
addresses of the ROM, the timer, the clock and the other devices on the board are
those that the original ROM uses.

| Part | State |
|---|---|
| Memory | Like sun4c |
| Console | Serial port A with 9600 baud |
| SCSI | Disks and CD drives, to boot from them |
| NVRAM, IDPROM | Work |
| Displays, Ethernet, VME | There is no driver, and they are not in the device tree |
| 4/100, 4/200, 4/400 | Not supported |

NetBSD 10.1 starts from its CD with `boot cdrom:c`, up to its installer.

Programs for sun4 do not know a device tree. They call the ROM through a table
at the address FFE81000, and read their boot device through it. The table is in
`arch/sparc32/romvec-sun4.c`. The image has to be at FFE80000 for this, and the
heap is on both sides of it.
