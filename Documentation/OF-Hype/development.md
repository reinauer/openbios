# Building and testing OF Hype

Run commands from the OpenBIOS checkout. Use GNU make, Python 3, the
usual OpenBIOS build tools and a cross toolchain for each target.
The [architecture pages](README.md) list the individual configurations.
Use separate output directories for ordinary and OF Hype builds of the
same architecture. Reconfiguring a target recreates its output directory.

## Non-PC QEMU targets

```sh
mkdir -p obj-ports
(cd obj-ports && ../config/scripts/switch-arch hype-ppc64 hype-sparc64 hype-arm64 hype-riscv64 && gmake -j8)
for arch in ppc64 sparc64 arm64 riscv64; do
    python3 tests/hype/ports.py "$arch" || exit 1
    python3 tests/hype/persistence.py "$arch" || exit 1
done
```

For the LLVM POWER9 toolchain, set `PPC64_CLANG` as described in the
[POWER9 guide](architectures/ppc64.md) before configuring. Use `-b DIR`
to select a different build root or `-i` to run an interactive session.
The harness invokes the corresponding QEMU system emulator with TCG and
a single CPU. Its `machine()` function contains the exact command lines.

Each run checks a hypercall and an intentional translation fault, two
independent dictionaries, control budgets, mailboxes, Ethernet delivery
and disconnect, stop and resume, both detach mechanisms and a cold reset.
The tests also exercise an echo from a detached guest and block I/O
before and after a service outage. Reusing the server's ID must leave
the old client disconnected. Arm and RISC-V also run with
virtualization disabled and check that the host remains interactive.

The preemption test detaches from a guest spinning in Forth, runs a
second guest and checks for a nonzero timer count. The disk test checks
the exact contents of a temporary image after a sector write, restarts
QEMU and reads it back in a new domain.

For Linux, install Docker and `dtc`. For SPARC64 put the
[Niagara build](architectures/sparc64.md#choose-the-emulator) and
SPARC64 cross toolchain on PATH first.

```sh
for arch in ppc64 arm64 riscv64 sparc64; do
    tests/hype/native-linux.sh "$arch" obj-ports/linux || exit 1
    python3 tests/hype/native_linux.py "$arch" "obj-ports/linux/$arch.Image" || exit 1
done
```

The test checks the architecture, a timed sleep, the virtio disk size,
a write to a temporary backing image and resuming the shell after
switching to another firmware domain. It checks timer exits on all four
architectures. Follow the
[patched Niagara tests](architectures/sparc64.md#native-linux-test)
for masked preemption, real-address translations and two Linux domains.

The separate [sun4v test](architectures/sparc64.md#native-linux-test)
checks hypercall argument validation, both translation buffer sizes,
Linux boot, a timed sleep in PID 1 and a reboot through the PROM.
It then destroys the domain and reruns the host mapping test.

## Adding a backend

Read [the architecture overview](architecture.md) first. For native
entry, implement the probe and transition interface in
`hypervisor/native.h`. Supply a guest reset stub and a yield function
under `arch/<arch>/hype/`. Preserve the compiler ABI on both sides.
Check the saved PC convention against `native_call` before resuming.
Implement the two-page fault test independently of full domain mappings.
Use an opt-in build target and add the launcher to `tests/hype/ports.py`.

## x86 regression tests

Build [hype-amd64](architectures/x86.md) first.

QEMU TCG exercises SVM with nested paging, SVM without nested paging
and a CPU with SVM disabled. Each case checks two requests and a working
Forth interpreter afterwards. The domain test switches between two
64 MiB guests, checks their independent definitions, faults one on an
unsupported port and reclaims both allocations.

```sh
tests/run.py -b obj-hype amd64-q35 -k hype --strict
```

The `hype-dma` test creates a disposable Q35 machine with QEMU's EDU
PCI endpoint. It installs four-level VT-d tables in that machine, checks
a round trip and an attempted write to a read-only page, then changes a
mapping and checks IOTLB invalidation. Only the test harness enables
translation. This exercises QEMU's remapper from the host. It doesn't
assign an endpoint to a guest or test interrupt remapping.

For Intel, use a VMX-enabled [Bochs](https://github.com/bochs-emu/Bochs)
build. The commands below use its in-tree binary and BIOS images
(tested at revision `3ca212d`).
Run the build commands from the `bochs` subdirectory of the Bochs checkout.

```sh
./configure --enable-x86-64 --enable-vmx=2 --enable-avx --enable-evex \
    --with-nogui --without-x11 --disable-docbook --disable-debugger --disable-plugins
gmake -j8 bochs
```

From the OpenBIOS checkout, supply the path to that subdirectory.

```sh
python3 tests/hype/bochs.py -b obj-hype /path/to/Bochs/bochs
python3 tests/hype/bochs.py -b obj-hype --service /path/to/Bochs/bochs
python3 tests/hype/bochs.py -b obj-hype --channels /path/to/Bochs/bochs
python3 tests/hype/bochs.py -b obj-hype --locked-off /path/to/Bochs/bochs
```

The test uses Python 3, a POSIX pseudo-terminal and GNU binutils
(`--prefix x86_64-elf-` by default). It builds a temporary disk with a
small Multiboot loader and runs the same firmware and dictionary on
Bochs' Skylake-X model. The harness selects `BIOS-bochs-legacy` so the
test loader can set the simulated platform's VMX policy before starting
OpenBIOS. The first invocation boots the embedded guest, stops and resumes
it and checks that a guest word survives. It also interrupts a spinning
guest and checks a cold restart. The channel test checks message delivery and revocation. The last invocation checks that
OpenBIOS reports disabled VMX and returns to the prompt. Physical Eve validation is still pending.

After building the test payload, run the Linux tests from the checkout.

```sh
python3 tests/hype/linux.py obj-hype/linux/bzImage
python3 tests/hype/linux.py --hvc --boot-disk obj-hype/linux/root.ext2
python3 tests/hype/linux.py --control obj-hype/linux/bzImage
python3 tests/hype/linux.py --hvc --smp --disk obj-hype/linux/blank.ext2 obj-hype/linux/bzImage
python3 tests/hype/bochs.py -b obj-hype --hvc --linux obj-hype/linux/bzImage /path/to/Bochs/bochs
```

The QEMU test checks shell input, a timed sleep, switching to a second
OpenBIOS domain, resuming the shell and reclaiming both allocations.
With a disk, the test also rejects invalid rings, resets the device
and checks an ext2 file across two separate boots. With `--network` it
also checks bidirectional ping and disconnection between two Linux guests.
Use `--service` to include networking and serve the second guest's disk
from a third domain. Add `--smp` to run that service on CPU 1.
The `--hvc` option checks the active console and a 500-line transfer in
QEMU. The Bochs test
exports its temporary IDE boot disk to a 128 MiB guest, checks the
sector count and runs `uname -a` before returning to the host.
