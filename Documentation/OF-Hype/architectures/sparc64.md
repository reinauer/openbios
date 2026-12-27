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
works from the firmware guest.

## Native Linux test

Build the test kernel with Docker. The launcher also needs `cpio` and
the same SPARC64 cross toolchain used for the firmware.

```sh
tests/hype/native-linux.sh sparc64 obj-ports/linux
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

* This exercises one strand and one userspace process. There is no
  interactive Linux shell, Linux virtio disk driver setup or host
  preemption once Linux takes over the trap table. The early PROM
  console buffers up to 4 KiB. The RTC can report an unsupported
  `tod_get` call. The monitor records interrupt queue configuration
  but supplies no external device interrupts.
* The monitor implements a subset of sun4v fast and core calls using
  `ta 0x80` and `ta 0xff`. The kernel registers two context-zero
  translation storage buffers for 8 KiB and 4 MiB pages. The monitor
  checks the guest addresses and uses one transient slot in each TLB.
* QEMU Niagara lacks real-address TTE translation. The monitor relies
  on the Linux 6.12 page table and per-CPU layouts to walk cold
  mappings. It reflects user demand faults to the kernel's TSB miss
  vectors. Use only trusted test images. Physical accesses in this
  emulator do not provide isolation between untrusted guests.
* In Debian Linux 6.12.122, SPARC `__O_TMPFILE` collides with
  `FMODE_NONOTIFY`. The build moves the internal flag in the
  disposable source tree.
