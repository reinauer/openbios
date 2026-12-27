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
The monitor installs guest virtual translations in both TLBs at
entry and clears them on return. It uses 4 MiB entries for domains
and 8 KiB entries for the mapping test. The guest flushes register
windows before yielding with `ta 0xfd`. The tick handler also saves
interrupted state and uses `ta 0xfe` to return control to the host.
The guest must keep interrupts enabled and the firmware trap table
intact. This mechanism cannot preempt an arbitrary kernel. The
[persistent disk](../user-guide.md#use-a-persistent-image-in-qemu)
works from both firmware and Linux.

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
`1 console` to resume. Press Enter to redraw the prompt. Linux yields
on console polling and disk operations. A stalled kernel can still
hold the CPU. Shell job control is unavailable.

## Native Linux test

Run the shell and disk test with a disposable image. The second
command uses `cpio` to supply a small replacement PID 1 for the
separate firmware boot and reboot test.

```sh
python3 tests/hype/native_linux.py sparc64 obj-ports/linux/sparc64.Image
python3 tests/hype/sun4v.py obj-ports/linux/sparc64.Image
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
  for `hvc0` and the Linux virtio-blk driver. The host handles a
  notification before resuming the guest. The guest schedules
  completions locally. There are no external device interrupts.
  A kernel without this transport lacks these devices. The RTC can
  report an unsupported `tod_get` call.
* The monitor implements a subset of sun4v fast and core calls using
  `ta 0x80` and `ta 0xff`. The kernel registers two context-zero
  translation storage buffers for 8 KiB and 4 MiB pages. The monitor
  checks the guest addresses and uses one transient slot in each TLB.
* QEMU Niagara lacks real-address TTE translation. The monitor relies
  on the Linux 6.12 page table and per-CPU layouts to walk cold
  mappings. It returns missing-page and write-protection faults to
  the kernel, including faults during register window handling.
  The build redirects Linux page table and TSB accesses through
  the pinned context-zero identity mappings. Use only trusted test
  images. Physical accesses in this emulator do not provide isolation
  between untrusted guests.
* In Debian Linux 6.12.122, SPARC `__O_TMPFILE` collides with
  `FMODE_NONOTIFY`. The build moves the internal flag in the
  disposable source tree.
