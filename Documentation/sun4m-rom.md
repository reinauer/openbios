# ROMs for sun4m: SPARCstation 5 and JavaStation-1

These targets make a boot ROM that starts from power on. The `sparc32` target
is different: QEMU loads it, and tells it what is in the machine.

| Target | Machine |
|---|---|
| `ss5` | SPARCstation 5, and probably the SPARCstation 4 |
| `mrcoffee` | JavaStation-1, with the code name Mr. Coffee |

Both machines have a microSPARC-II, with the memory controller in the CPU. The
ROM finds the memory, sets the refresh rate from the clock, unpacks the firmware
at the end of the memory and starts it.

**These ROMs have only run in QEMU, never in a real machine.** QEMU does not
model the refresh, the caches, and the time that a display needs. Before you try
a real machine, read the original ROM and keep it, and use another chip.

## Build

You need `toke` from the FCode utilities, `xz`, and a cross compiler for SPARC.

```sh
./config/scripts/switch-arch ss5
make
```

The ROM is `obj-ss5/openbios-ss5.rom` with 256 KB, or
`obj-mrcoffee/openbios-mrcoffee.rom` with 512 KB. `obj-ss5/openbios-ss5-512k.rom`
is the same image twice. It is for a chip with 512 KB, such as the SST39SF040, in
place of one with 256 KB: both halves are the same, so it does not matter what
the board does with the additional address line.

To make `ss5` fit, it has no boot menu, and of the file systems only ISO 9660,
UFS and ext2.

## What works in QEMU

| Part | State |
|---|---|
| Memory | Up to 8 banks of 32 MB. `ss5` needs 16 MB, `mrcoffee` 8 MB |
| Console | Keyboard and display if a keyboard answers, or the serial port with 9600 baud. The settings `input-device` and `output-device` come first |
| Display | TCX, in the mode that is already set |
| Ethernet | To boot with DHCP and TFTP, or HTTP |
| SCSI, floppy | `ss5` only |
| Audio | Only in the device tree |

NetBSD 10.1 starts on `ss5` from its CD, up to the installer:

```
boot cdrom:d
```

It also starts from the network. The server needs `boot.net` for TFTP and the
kernel for NFS. For the JavaStation, take `bootjs.net` and the kernel
`netbsd-MRCOFFEE`, not the one with OFW in its name. The kernel finds all devices,
and was not tested further than its search for a root file system.

`mrcoffee` calls the machine `SUNW,JDM1`, as the Open Firmware of Sun did. With
the older name `SUNW,JavaStation-1`, NetBSD changes the device tree to get around
mistakes in the ROM of Sun, which are not in this one.

## In QEMU

```sh
qemu-system-sparc -M SS-5 -m 64 -bios obj-ss5/openbios-ss5.rom
```

QEMU itself has no JavaStation-1. We used a changed version with a machine
`JavaStation-1`, which is an SS-4 without SCSI, floppy and the Zilog chips, but
with a 16550 and a PC keyboard controller.
