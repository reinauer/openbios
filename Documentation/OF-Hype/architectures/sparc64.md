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
windows before yielding with `ta 0x80`. This is a QEMU-specific
cooperative interface. It does not implement the Solaris LDOM ABI.

Omit `-i` for the [automated checks](../development.md).
