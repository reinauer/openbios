# OF Hype — the Open Firmware partitioning hypervisor

OF Hype boots OpenBIOS inside OpenBIOS. From the host Forth prompt you
can create several domains, connect to their serial consoles and switch
between them. Each domain has private RAM, a separate Forth dictionary
and one virtual CPU.

Use this experimental build with trusted input in an emulator.
There is no background scheduler or device assignment.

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

## Boot a guest

At the OpenBIOS prompt, run these commands one line at a time. The
default number base is hexadecimal. Use `d#` to specify decimal MiB.

```forth
d# 64 mb create-domain
show-domains
1 start-domain
1 console
```

The second banner should say `OF Hype guest` and report 64 MB. The
guest prompt includes the domain ID, for example `[guest 1] 0 >`.
Define a word in the guest.

```forth
: twice dup + ;
3 twice .
```

Type `detach` and press Enter, or hold **Control** and press **]**
(the closing square bracket). **Ctrl-J** submits a line like Enter.
Detaching leaves the domain running. Wait for `Detached from domain 1`
and the host prompt `0 >` before using domain management commands.

At the host prompt, stop and resume the domain, then reconnect.

```forth
1 stop-domain
show-domains
1 start-domain
1 console
4 twice .
```

The guest prints `8`. Its definition survived the switch. Detach again,
then release its RAM with `1 stop-domain` and `1 destroy-domain`.
Destroying a faulted domain requires no stop. IDs are reused after
destruction.

| Host word | Effect |
| --- | --- |
| `d# 64 mb create-domain` | Allocate a stopped domain and print its ID. |
| `show-domains` | List IDs, states, memory sizes and vCPU counts. |
| `1 start-domain` | Boot the embedded image on first use or resume a stopped session. |
| `1 console` | Attach to COM1 and display pending output or the current input line. |
| `1 stop-domain` | Suspend the session and retain RAM and CPU state. |
| `1 show-registers` | Show the last exit, registers and preemption count. |
| `1 reset-domain` | Clear guest RAM and CPU state, retaining the ID and allocation in stopped state. |
| `1 destroy-domain` | Clear a stopped or faulted domain and free its slot. |

## Inspect the backend

The original mapping self-test can run while guest sessions are detached.
It uses its own memory and CPU state.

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

On supported hosts, the opt-in build reserves up to 128 MiB from a
contiguous free range above 64 MiB and below 4 GiB. The host memory
map marks the pool as firmware-owned. `/hypervisor` publishes the pool
capacity in `domain-memory-mib` and the slot count in `max-domains`.
Each of the four slots can take 32 to 128 whole MiB, subject to space.

The build links a second AMD64 firmware with its own board description
and dictionary. The monitor places it in the last 2 MiB of guest RAM
and starts it directly in long mode. Guest physical addresses map only
to the assigned allocation through NPT or EPT. The virtual board uses
the existing PC serial driver, an emulated COM1 and a TSC clock calibrated
against the host. Its root node exposes `domain-id`.

Execution is driven by the attached console. A running domain can be waiting for input.
The guest yields with a tagged HLT on a blocking key read. The monitor
saves general registers and x87/SSE state alongside the VMCB or VMCS.
It resumes the guest when the host forwards a key. The console drains
long output in chunks. Unsupported port operations fault the requesting
domain. There is no isolation guarantee for hostile guests, no extended
AVX context switch and no concurrent execution of detached domains.

To exercise preemption, define `: spin begin again ;` in a guest and
run `spin`. Press **Ctrl-]** and use `1 show-registers` on the host.
SVM borrows the idle xAPIC timer and intercepts physical interrupts
(exit 0x60). Intel requires the VMX preemption timer (exit 0x34).
Both return to the console polling loop even with guest interrupts
disabled. Reattaching resumes the loop. Use `1 reset-domain` and
`1 start-domain` for a cold boot instead.

### Mapping self-test

The separate test maps five private pages. Three hold guest page tables.
The test code runs at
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
Forth interpreter afterwards. The domain test switches between two
64 MiB guests, checks their independent definitions, faults one on an
unsupported port and reclaims both allocations.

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
OpenBIOS. The first invocation boots the embedded guest, stops and resumes
it and checks that a guest word survives. The second invocation checks that OpenBIOS reports disabled VMX
and returns to the prompt. Physical Eve validation is still pending.
