# OF Hype on POWER9

Use QEMU's `powernv9` machine and a big-endian POWER9 ELFv2 toolchain.
The following build uses LLVM Clang with GNU `powerpc-elf-` binutils
that support 64-bit ELF. Set `PPC64_CLANG` to the local Clang path.
Omit the variable to select the PowerPC64 GCC cross toolchain instead.

```sh
mkdir -p obj-ports
export PPC64_CLANG=/opt/homebrew/opt/llvm/bin/clang
(cd obj-ports && ../config/scripts/switch-arch hype-ppc64 && gmake -j8)
python3 tests/hype/ports.py -i ppc64
```

The launcher installs `obj-ports/obj-ppc64/openbios-hype.bin` as
`-bios`. The reset stub owns the exception vectors and enters the
monitor in HV state. A pSeries guest already runs under a hypervisor
and cannot provide this reset environment. The minimal PowerNV board
uses one CPU and the LPC UART. It describes the first 512 MiB of the
1 GiB QEMU machine to OpenBIOS.

Check for `power9-hv` and follow the [shared guide](../user-guide.md).
The monitor switches to LPID 1, installs a partition radix tree and
enters a real-mode guest with `hrfid`. The guest uses `sc 1` to yield.
The mappings are rebuilt on each switch. This path relies on QEMU's
translation behavior during LPID changes. Real hardware would need
validation of cache maintenance, translation invalidation and platform
initialization before use.

HDEC interrupts the running domain after about 10 ms. The
[Linux example](../user-guide.md#boot-native-linux-on-power9-arm64-or-rv64)
runs a little-endian pSeries radix kernel in the big-endian PowerNV
monitor. It uses terminal hypercalls, a guest decrementer and a
minimal XICS and RTAS interface for the block interrupt. The test
kernel includes [an initcall](../../../tests/hype/ppc64-virtio.c)
to register the virtio-mmio device from the tree. The pSeries guest
can report unavailable VPA registration, wall clock and NVRAM services
during boot. This implementation relies on QEMU TCG for translation
invalidation and only supports the tested single-CPU configuration.

Omit `-i` for the [automated checks](../development.md).
