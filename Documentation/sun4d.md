# SPARCserver 1000

The `sparc32` target also starts on the SPARCserver 1000, a machine of the
sun4d family, with one or two CPUs on one system board. It has only run in
QEMU with a model of this machine that was written along with it. **It has never
been in a real machine**, and it could not start there: like for the other
`sparc32` machines, it is an image for QEMU, which gets the configuration from
QEMU and does not set up the memory.

## In QEMU

QEMU does not have the machine `SS-1000` itself. With it:

```sh
qemu-system-sparc -M SS-1000 -smp 2 -m 128 -nographic \
    -bios obj-sparc32/openbios-builtin.elf \
    -drive file=disk.img,format=raw,if=scsi,unit=0
```

The tests in `tests/` skip the machine if QEMU does not have it.

## What works

| Part | State |
|---|---|
| CPUs | SuperSPARC with cache controller, the firmware starts the second one for a kernel |
| Console | Serial ports on the boot bus |
| SCSI | Disks and CD drives |
| NVRAM | Settings, clock and IDPROM |
| Ethernet | In the device tree, for the kernel, but not to boot from |
| SBus cards | Slots 1 to 3 are searched for FCode, not tested with a card |
| More boards, SPARCcenter 2000 | Not supported |

Linux 6.12.63 starts its init program with one and with two CPUs, reads a
SCSI disk and gets an address with DHCP. This kernel fails on one CPU when it
is built for several: it sends the interrupts of the SBus to the second CPU
without a check that there is one.

## What a kernel expects

These things are not written down anywhere, they come from the sources of
Linux:

- Levels 13 and 15 are messages between the CPUs. Linux does not turn them on in
  the cache controller, and it turns on the levels of the SBus for the wrong
  CPU. So the firmware leaves all levels on, except 10 and 12, which Linux
  turns on when it needs them.
- Linux stops the timer of the firmware, but not an interrupt that is already
  waiting in the cache controller, and then crashes. With the first call by a
  kernel that has its own page tables, the firmware stops the timer and
  clears the interrupt.

`reset-all` writes to the reset register of the cache controller. The meaning
of its bits is not public, so this is a guess that fits the model in QEMU.
