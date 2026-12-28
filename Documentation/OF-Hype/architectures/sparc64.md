# OF Hype on SPARC64 sun4v

Use the QEMU Niagara T1 model and a SPARC64 toolchain with Niagara
instruction support. The ordinary sun4u board lacks the required
hyperprivileged reset environment.

```sh
mkdir -p obj-ports
(cd obj-ports && ../config/scripts/switch-arch hype-sparc64 && gmake -j8)
python3 tests/hype/ports.py -i sparc64
```

The launcher builds a temporary QEMU firmware directory. It supplies
the project's `reset.bin` and one-byte placeholders for the remaining
required filenames. The QEMU loader places `openbios-hype.bin` in
hypervisor RAM at 0x100000. The reset vector jumps there directly.
No external OpenBoot or Oracle hypervisor image is needed.

Check for `sun4v` and follow the [shared guide](../user-guide.md).
The [persistent disk](../user-guide.md#use-a-persistent-image-in-qemu)
works from both firmware and Linux.

## Choose the emulator

Use [reinauer/qemu on the niagara branch](https://github.com/reinauer/qemu/tree/niagara)
for Linux and independent preemption. The branch starts at QEMU
v11.2.0. Run these commands from the OpenBIOS checkout, skipping
the clone if the sibling checkout already exists.

```sh
git clone -b niagara https://github.com/reinauer/qemu.git ../qemu-of-hype
(cd ../qemu-of-hype && mkdir -p build && cd build && \
    ../configure --target-list=sparc64-softmmu --disable-docs && \
    ninja qemu-system-sparc64)
export PATH="$PWD/../qemu-of-hype/build:$PATH"
```

To check QEMU alone, run the reset ROM test with SPARC64 GNU binutils
on PATH. It needs neither Linux nor OpenBIOS.

```sh
(cd ../qemu-of-hype/build && ./pyvenv/bin/meson test --no-rebuild func-sparc64-niagara)
```

After a guest has run, use `1 show-registers`. Expect
`timer=hstick real-tlb=yes`. The firmware checks HINTP after a
comparator match and reads back a real DTLB tag at startup.

Stock QEMU 11.2.0 routes the match to a guest software interrupt
and bypasses real translations. It supports the firmware tests
with `timer=guest-tick real-tlb=no`. The firmware guest handles
TICK and calls the monitor with `ta 0xfe`. A guest that masks
interrupts can hold the CPU. `linux-domain` rejects this configuration.

HSTICK raises hyperprivileged trap 0x5e independently of the guest's
interrupt mask and PIL. The monitor saves the register windows, global
banks, trap stack and floating point registers without using the guest
stack. It preserves both PCs for delayed branches. Linux retains STICK.

## Linux shell and virtio disk

Build the firmware above first. Use Docker to build a Linux 6.12 kernel
with a static SPARC64 BusyBox initramfs. The launcher uses
`sparc64-elf-gcc` and `sparc64-elf-objcopy` to build the PROM shim.
The following commands create a new 16 MiB test disk and start QEMU.

```sh
tests/hype/native-linux.sh sparc64 obj-ports/linux
python3 -c 'open("obj-ports/sun4v.raw", "xb").truncate(16 << 20)'
python3 tests/hype/ports.py -i sparc64 --kernel obj-ports/linux/sparc64.Image --disk obj-ports/sun4v.raw
```

At the host prompt, enter each command separately.

```forth
d# 64 mb create-domain
1 attach-disk /hostdisk
1 linux-domain
1 console
```

Wait for `OF Hype Linux ready` and the `~ #` prompt. Try `uname -m`,
`cat /sys/block/vda/size` and `cat /proc/partitions`. The example
disk has 32768 sectors. Writes to `/dev/vda` change the host file.
The root filesystem is in RAM. Omit both `--disk` and `attach-disk`
to run without a disk.

Press **Ctrl-]** to detach. Use `1 stop-domain`, `1 start-domain` and
`1 console` to resume. Press Enter to redraw the prompt. Run
`tty` to check the controlling terminal and `date -u` to check the RTC.

### Run two Linux guests

Start a fresh session with two different host images. Reuse the first
disk and kernel from the previous example. Create the second disk once.

```sh
python3 -c 'open("obj-ports/sun4v-2.raw", "xb").truncate(16 << 20)'
python3 tests/hype/ports.py -i sparc64 --kernel obj-ports/linux/sparc64.Image \
    --disk obj-ports/sun4v.raw --disk2 obj-ports/sun4v-2.raw
```

Create and start domain 1 as above. Detach with **Ctrl-]** and leave
it running. At the host prompt, give the second domain its own disk.

```forth
d# 64 mb create-domain
2 attach-disk /hostdisk2
2 linux-domain
2 console
```

Each domain gets its own copy of the kernel and initramfs. The monitor
time-slices both on one strand. Detach to inspect `show-domains`,
`1 show-registers` and `2 show-registers`. The preemption counters
should advance while the guests are busy.

## Native Linux test

Run the shell and disk test with a disposable image. The second
command uses `cpio` to supply a small replacement PID 1 for the
separate firmware boot and reboot test.

```sh
python3 tests/hype/native_linux.py sparc64 obj-ports/linux/sparc64.Image
python3 tests/hype/sun4v.py obj-ports/linux/sparc64.Image
```

On patched Niagara, exercise the masked spin loop, real memory access
and the first out-of-range page. Then boot two shells and check the
clock, private files, disks and timer exits.

```sh
python3 tests/hype/sun4v_preempt.py
python3 tests/hype/native_linux.py --dual sparc64 obj-ports/linux/sparc64.Image
```

For a different firmware build directory, pass `-b DIRECTORY` to
`sun4v.py`. The test creates a temporary disk with a small Open Firmware
client interface, the raw kernel and an initramfs. A 64 MiB OpenBIOS
guest reads the disk over virtio-blk. The loader checks the hypercalls,
passes the client interface in `%o4` and enters the kernel at 0x404000.

Linux installs its own trap table, reads the machine description and
uses the STICK timer. The static SPARC64 `/init` checks that its PID is
1, sleeps for 20 ms and passes `sun4v-pid1-awake` to the Linux reboot
system call. The PROM catches the boot request and detaches. Look for
these lines in the buffered output.

```text
Run /init as init process
reboot: Restarting system with command 'sun4v-pid1-awake'
 boot sun4v-pid1-awake
```

The test then stops and destroys the domain, runs `hype-test` again
and prints `PASS sun4v Linux PID 1, timer and PROM reboot`.

### Scope and limitations

* The supplied single-strand kernel uses a [test transport](../../../tests/hype/sun4v-io.c)
  for `hvc0` and the Linux virtio-blk driver. The console uses sun4v
  character calls. Disk registers use the OF Hype mailbox. The guest
  schedules completions locally. There are no external device interrupts.
  A distribution kernel would need additional device support.
* The monitor handles two context-zero translation storage buffers
  for 8 KiB and 4 MiB pages. It forwards cold misses and protection
  faults to the guest. The guest walks its own tables and requests
  temporary mappings with `mmu_map_addr` (`ta 0x83`).
* Patched Niagara separates guest real addresses from host physical
  addresses. The monitor refills real mappings in 4 MiB units inside
  domain RAM and invalidates them on exit. Linux uses its original real-address loads.
  Use trusted guests. Hostile guest isolation is unverified.
* The QEMU loader, UART and read-only RTC addresses belong to this
  board model. The tests exercise one strand and 64 MiB per Linux
  domain. Booting a physical T1 would require platform bring-up.
* For the hardware rules, see the [T1 processor supplement, chapter 13](https://0x04.net/~mwk/doc/sparc/UST1-UASuppl-current-draft-HP-EXT.pdf#page=228)
  and the [UltraSPARC architecture trap table](https://0x04.net/~mwk/doc/sparc/UA2005-current-draft-HP-EXT.pdf#page=517).
* In Debian Linux 6.12.122, SPARC `__O_TMPFILE` collides with
  `FMODE_NONOTIFY`. The build moves the internal flag in the
  disposable source tree.
