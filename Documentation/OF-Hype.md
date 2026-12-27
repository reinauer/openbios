# OF Hype — the Open Firmware partitioning hypervisor

The first milestone runs one fixed 64-bit guest from the OpenBIOS prompt.
It exercises guest entry, a hypercall, guest resume and a second-stage
translation fault on the boot CPU. It leaves OpenBIOS in control.

This is an experiment for a trusted built-in guest. The entry stubs assume
the guest only changes EAX. They do not save a complete vCPU context or
enforce a time limit. The test has no facility for loading external code,
starting an OS, scheduling domains or assigning devices.

## Try it with QEMU

Use the usual AMD64 build prerequisites and GNU make (called `gmake` here).
The special target enables `CONFIG_OF_HYPE` in a separate build directory.
Ordinary AMD64 builds leave the feature out.

```sh
mkdir -p obj-hype
(cd obj-hype && ../config/scripts/switch-arch hype-amd64 && gmake -j8)
qemu-system-x86_64 -machine q35,accel=tcg -cpu max,+svm,+npt,enforce \
    -m 256 -nographic -monitor none -serial stdio -nic none \
    -kernel obj-hype/obj-amd64/openbios.multiboot \
    -initrd obj-hype/obj-amd64/openbios-amd64.dict
```

At the prompt, inspect the probe result and request a guest run.

```forth
dev /hypervisor .properties device-end
hype-test
```

The equivalent standard Open Firmware command is `test /hypervisor`.
A successful run in QEMU prints the following line.

```text
Testing device /hypervisor: amd-svm HYPE hypercall, unmapped read trapped ok.
```

`/hypervisor` reports the selected `backend` and its probe `status`. If
disabled, `reason` explains the missing prerequisite. Probing at boot
does not enter virtualization mode. Each explicit test probes again.

## How it works

Both backends map just five guest physical pages into private firmware
storage. The guest uses three pages for its own page tables. It runs at
0x5000, loads the HYPE signature from 0x6000 and calls the hypervisor.
OpenBIOS checks the exit reason, instruction address and signature before
resuming. The next instruction reads 0x9000. The guest's own page tables
allow this read, but the second-stage mapping deliberately leaves a hole.
The test checks the fault type and address before returning to Forth.

| Backend | Entry and hypercall | Expected final exit |
| --- | --- | --- |
| AMD SVM with nested paging | VMRUN and VMMCALL | Nested page fault |
| Intel VT-x with EPT | VMLAUNCH, VMCALL and VMRESUME | EPT violation |

The Intel path is intended for the Pixelbook Eve. It requires firmware to
have locked IA32_FEATURE_CONTROL with VMX outside SMX enabled. OpenBIOS
leaves that policy unchanged. The VMX backend also checks for true
controls, write-back VMX regions, four-level EPT and INVEPT. VM exit
loads a dedicated task register, so the firmware keeps a valid TSS
descriptor after the test. See the
[Intel VMX reference](https://cdrdv2-public.intel.com/812396/326019-sdm-vol-3c.pdf).

## Regression tests

QEMU TCG exercises SVM with nested paging, SVM without nested paging
and a CPU with SVM disabled. Each case checks two requests and a working
Forth interpreter afterwards.

```sh
tests/run.py -b obj-hype amd64-q35 -k hype --strict
```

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
python3 tests/hype/bochs.py -b obj-hype --locked-off /path/to/Bochs/bochs
```

The test uses Python 3, a POSIX pseudo-terminal and GNU binutils
(`--prefix x86_64-elf-` by default). It builds a temporary disk with a
small Multiboot loader and runs the same firmware and dictionary on
Bochs' Skylake-X model. The harness selects `BIOS-bochs-legacy` so the
test loader can set the simulated platform's VMX policy before starting
OpenBIOS. The second invocation checks that OpenBIOS reports disabled VMX
and returns to the prompt. Physical Eve validation is still pending.
