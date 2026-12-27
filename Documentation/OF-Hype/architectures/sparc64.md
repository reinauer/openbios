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
windows before yielding with `ta 0x80`. The tick handler also saves
interrupted state and uses `ta 0x81` to return control to the host.
The guest must keep interrupts enabled and the firmware trap table
intact. This mechanism cannot preempt an arbitrary kernel. The
[persistent disk](../user-guide.md#use-a-persistent-image-in-qemu)
works from the firmware guest.

## Native Linux entry probe

To exercise the Linux boot protocol, build the raw SPARC64 kernel
with Docker and run the entry test with the same SPARC64 toolchain
as the host firmware.

```sh
tests/hype/native-linux.sh sparc64 obj-ports/linux
python3 tests/hype/sun4v.py obj-ports/linux/sparc64.Image
```

The test places a small Open Firmware client interface and the
kernel on a temporary disk. The guest reads both through virtio-blk.
The loader passes the client interface in `%o4` and enters Linux at
0x404000. The test checks the kernel's requests for the initial MMU
mapping, CPU identity and PROM properties. It stops at the first
`prom_init` write to stdout and checks the host after teardown.

The test kernel has no user space. In Debian Linux 6.12.122, SPARC
`__O_TMPFILE` collides with `FMODE_NONOTIFY`. The build moves the
internal flag in the disposable source tree for this entry test.

A full Linux guest still needs sun4v hypercalls, a machine description,
trap-table handoff, TSB and MMU fault handling, a kernel console and
interrupt delivery. The firmware currently uses the same trap number
as the sun4v fast calls for its own mailbox. The Linux entry test
stops before taking over that interface. Use the firmware session
above for interactive work.
