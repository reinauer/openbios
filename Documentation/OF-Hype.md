# OF Hype — the Open Firmware partitioning hypervisor

OF Hype boots OpenBIOS inside OpenBIOS. From the host Forth prompt you
can create several domains, connect to their serial consoles and switch
between them. Each domain has private RAM, a separate Forth dictionary
and one virtual CPU. The guest firmware can boot a small x86-64 Linux
kernel with an embedded initramfs.

Use this experimental build with trusted input in an emulator.
Guests share the boot processor by default. There is no PCI passthrough.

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
| `1 d# 16 mb attach-ramdisk` | Allocate a private, initially blank 16 MiB virtio disk. |
| `1 use-hvc` | Switch the Linux console to virtio on the next boot. |
| `1 d# 160 mb grant-control` | Allow a fresh domain to manage up to 160 MiB of child RAM. |
| `1 2 serve-disk` | Dedicate domain 1 to serving a 16 MiB RAM disk to domain 2. |
| `1 attach-disk virtio0` | Give a new or reset domain read/write access to a host block device. |
| `1 2 link-network` | Connect two cold domains with a private Ethernet link. |
| `1 unlink-network` | Disconnect both ports. |
| `1 start-domain` | Boot the embedded image on first use or resume a stopped session. |
| `1 console` | Attach to COM1 and display pending output or the current input line. |
| `1 stop-domain` | Suspend the session and retain RAM and CPU state. |
| `1 show-registers` | Show the last exit, registers and preemption count. |
| `1 reset-domain` | Clear guest RAM and CPU state, retaining the ID and allocation in stopped state. |
| `1 destroy-domain` | Clear a stopped or faulted domain and free its slot. |

## Boot Linux from a control guest

Start the interactive Linux launcher with the supplied bzImage. At the
host prompt create a small OpenBIOS domain and give it a memory budget.

```forth
d# 32 mb create-domain
1 d# 160 mb grant-control
1 start-domain
1 console
```

At the **guest 1** prompt, create a disk service and a Linux guest.
`ctl-create` takes a count in MiB. It returns a domain ID. These commands
assume the first two free slots are 2 and 3.

```forth
d# 32 ctl-create .
d# 128 ctl-create .
2 3 ctl-disk .
2 ctl-start .
3 ctl-boot .
```

The last three commands should each print `1`. Detach with **Ctrl-]**
and enter `3 console` on the host. Linux boots automatically. Check
`cat /sys/block/vda/size` for the service disk. To remove both guests,
detach, enter `1 console` and run the following in the control guest.

```forth
3 ctl-stop . 3 ctl-destroy .
2 ctl-stop . 2 ctl-destroy .
```

| Control guest word | Result |
| --- | --- |
| `d# 64 ctl-create` | Allocate a stopped child. Return its ID. |
| `2 ctl-state` | Return 1 for stopped, 2 for running or 3 for faulted. |
| `2 ctl-start` | Enter guest firmware or resume an existing session. |
| `2 ctl-boot` | Start a cold guest and boot the supplied Linux image. |
| `2 ctl-stop` | Suspend a running child. |
| `2 ctl-reset` | Cold reset a child. |
| `2 ctl-destroy` | Release a stopped or faulted child. |
| `2 3 ctl-channel` | Connect two children with a message channel. |
| `2 3 ctl-network` | Connect two children with Ethernet. |
| `2 3 ctl-disk` | Make child 2 serve a disposable disk to child 3. |

Actions return 1 for success. All calls return zero for an invalid or
unauthorized request. These OpenBIOS words use register arguments and
a tagged HLT exit. They do not grant PCI or host disk access. The budget
is a ceiling on child RAM and does not reserve space in the pool. Only
the host can appoint a controller. Resetting, destroying or faulting a
controller returns its surviving children to host management. Reusing
the controller's ID grants no authority over them.

## Inspect domain state from Open Firmware

The host publishes four reusable slots. Use `dev /hypervisor/domains ls
device-end` to list them. Inspect the first domain and its message endpoint
with these commands.

```forth
dev /hypervisor/domains/dom1 .properties device-end
dev /hypervisor/channels/ch1 .properties device-end
```

An unbound slot is free. Peer IDs are zero when disconnected. The
properties mirror the monitor's own records. Editing them cannot grant
memory, a connection or a device.

## Exchange messages between two OpenBIOS guests

Create a channel before starting either endpoint. The host selects
both endpoints. A guest can only address its configured peer.

```forth
d# 64 mb create-domain
d# 64 mb create-domain
1 2 link-domains
1 start-domain
2 start-domain
1 console
```

In domain 1 enter `wait-message send-message .` and press **Ctrl-]**
while it waits. Attach with `2 console` and enter the following line.

```forth
" hello" send-message . wait-message type
```

Expect `-1 hello`. Domain 1 ran in the background and echoed the
message. Detach again and use `show-channels` on the host.

| Guest word | Effect |
| --- | --- |
| `channel-peer` | Return the peer ID or zero when disconnected. |
| `send-message` | Consume an address and length. Return true if the peer accepted the message. |
| `receive-message` | Return an address and length. Zero length means empty. |
| `wait-message` | Wait for a message or return zero length on disconnect. |

Each direction has one slot of 1 to 4096 bytes. The sender owns a
writable page. Its peer can only read that page. The monitor tracks
length, acknowledgement and wakeup through tagged HLT exits. A second
send returns false until the receiver has copied and acknowledged
the first. Received data is valid until the next receive. Treat peer
data as untrusted, including the contents of a page after notification.

Use `1 unlink-domain` to close both ends. Reset, destruction or a fault
also closes the channel and wakes a waiting peer. Stop and resume retain
the link. Reset both guests before connecting them again.

## Boot Linux in a domain

Build the test payload once. The script uses Docker, Debian 13 packages
and a cross compiler to make an x86-64 Linux 6.12 bzImage with a built-in
BusyBox initramfs. It needs network access to the Debian repositories.

```sh
tests/hype/linux.sh obj-hype/linux
python3 tests/hype/linux.py -i obj-hype/linux/bzImage
```

The interactive launcher starts QEMU with 640 MiB. Enter these commands
at the host prompt.

```forth
d# 256 mb create-domain
1 start-domain
1 console
```

At the `[guest 1]` prompt, type `boot`. The guest OpenBIOS loader reads
`/ramdisk` and passes the memory map and serial console settings to
Linux. Use `printenv boot-file` to see the kernel arguments. The shell
runs from RAM without job control. You can attach a persistent data disk. Try `uname -a` and
`cat /proc/interrupts`. Press **Ctrl-]** to return to the host. The
`detach` word works at the guest Forth prompt only.

Use `1 console` to resume the shell. You can also stop domain 1 and
create a second 64 MiB domain to use Forth while Linux is suspended.
Both domains share the same initial boot image but receive private
copies. Detached guests run while the host waits for console input.

For a manual QEMU launch use the first command line above with `-m 640`
and `-initrd obj-hype/obj-amd64/openbios-amd64.dict,obj-hype/linux/bzImage`.
The second Multiboot module is a kernel with its own initramfs. The
launcher accepts up to 8 MiB. The firmware copies it to guest physical
address 8 MiB in domains of at least 64 MiB. The regular guest without
the extra module still boots to Forth.

The Linux test targets a single CPU with the legacy PIC, timer and COM1.
It uses no ACPI, PCI or local APIC. The virtual PIC services the timer,
network, serial port and disk on IRQs 0, 3, 4 and 5. Timer ticks coalesce while a domain is suspended.
The guest passes the measured TSC frequency for early delays and
`tsc=unstable` so Linux uses timer ticks for timekeeping. Clock time
can fall behind when the host is busy or a domain is stopped. The RTC supplies a fixed
date. The monitor emulates a subset of MSRs and
ignores unsupported writes. This is a test platform for the supplied
kernel configuration. It does not implement a full PC.

## Switch Linux to virtio-console

Use `1 use-hvc` before `1 start-domain` with a Linux image built by
the current script. OpenBIOS and early kernel output use the serial
port. The Linux driver then takes over the same host console using two
virtqueues on IRQ 6. At the shell, `cat /sys/class/tty/console/active`
should print `hvc0`. Detach and resume as usual. Cold reset restores
the default serial boot arguments. Leave this option off for older
kernels without built-in virtio-console support.

## Try a disposable disk

For a raw, zero-filled disk, use `1 d# 16 mb attach-ramdisk` between
`create-domain` and `start-domain`. Boot Linux and check the size in
sectors with `cat /sys/block/vda/size`. Expect `32768`. There is no
filesystem until you format it. RAM disks use the same pool as domain
memory and take 1 to 256 whole MiB apiece. Each domain has one disk
slot. Reset preserves the contents. Destroying the domain or quitting
the emulator loses them.

## Run the disk backend in a separate domain

Launch the interactive Linux test as above and enter the following on
the host. Domain 1 is a small flat x86-64 program with its own second-stage
mapping. It has no console. Domain 2 runs OpenBIOS and Linux as usual.

```forth
d# 32 mb create-domain
d# 128 mb create-domain
1 2 serve-disk
1 start-domain
2 start-domain
2 console
```

Boot Linux and check `cat /sys/block/vda/size`. The disk has 32768 sectors
and starts blank. Detach and inspect `1 show-registers` to see how many
requests the service completed. Each request runs the service vCPU until
it reports completion or exhausts its budget. The monitor validates the
request and copies up to 64 KiB through a private staging area. Neither
guest can address its peer's RAM. This path still copies data through
the monitor and uses one physical CPU by default.

Stopping the service produces I/O errors. Resuming preserves the data.
Resetting or destroying the service permanently disconnects the client
and discards the disk. Reusing a server ID leaves old clients offline.
Reset both endpoints before rewiring them. Use disposable data.

### Pin the server to a second CPU in QEMU

Start the Linux launcher with `-i --smp`. Follow the preceding example
and insert `1 pin-service` after `1 2 serve-disk` and before starting
domain 1. After disk I/O, check for a nonzero request count and `cpu=1`
in `1 show-registers`.

This experiment requires QEMU TCG, two xAPIC processors and the SVM
backend. It reserves one startup page at 0x70000 and wakes APIC ID 1
only on request. That CPU runs the flat block service on a private
stack and waits in HLT between requests. The boot CPU sends an IPI and
waits for completion. It still owns the interpreter, all host drivers
and the client VM. VM entries are serialized. The test doesn't run
arbitrary guests concurrently or bring up processors on physical Eve.

## Boot the kernel and root filesystem from virtio-blk

The Linux builder creates `root.ext2` when the file doesn't already
exist. It includes `/boot/vmlinuz` and a minimal BusyBox system. Use a
new output directory to rebuild the image with a different kernel.
Start QEMU without a second Multiboot module.

```sh
python3 tests/hype/linux.py -i --boot-disk obj-hype/linux/root.ext2
```

At the host prompt run

```forth
d# 128 mb create-domain
1 attach-disk virtio0
1 use-hvc
1 start-domain
1 console
```

At the guest prompt run

```forth
dir disk:,\boot
printenv boot-device
boot
```

The guest's FCode driver exposes `/virtio@10000000/disk@0`. The shared
block and filesystem packages read the kernel from ext2. Expect
`OF Hype disk root ready` and check `cat /proc/mounts` for an ext2 root.
The test mounts it read-only and QEMU uses a temporary disk snapshot.
Changes disappear on exit. Use the separate data disk below to keep files.

## Give Linux a persistent disk

The image builder also creates a 16 MiB blank ext2 filesystem. Make a
working copy once. The interactive launcher writes directly to that
copy. Use a dedicated test image and keep it unmounted on the host.

```sh
cp -n obj-hype/linux/blank.ext2 obj-hype/linux/data.ext2
python3 tests/hype/linux.py -i --disk obj-hype/linux/data.ext2 obj-hype/linux/bzImage
```

Run these words on the host. The disk is optional and must be assigned
before the first start or after a cold reset. Only one domain may own
the disk. Reset keeps the assignment and destruction closes the handle.

```forth
d# 256 mb create-domain
1 attach-disk virtio0
1 start-domain
1 console
```

In the guest, inspect the device and boot Linux.

```forth
dev /virtio@10000000 .properties device-end
disk-base rl@ .
boot
```

The register should read `74726976`. Linux uses the stock virtio-mmio
and virtio-blk drivers. The initramfs remains the root filesystem.
Use the disk from the BusyBox shell.

```sh
mount -t ext2 /dev/vda /mnt
echo hello > /mnt/note
sync
umount /mnt
```

Unmount before resetting or destroying the domain or quitting QEMU.
Repeat the same launch and attachment sequence, mount the disk and
read `cat /mnt/note`. The test launcher without `-i` uses a private
copy of the image and checks persistence across two QEMU processes.

The monitor handles [modern virtio-mmio](https://docs.oasis-open.org/virtio/virtio/v1.2/virtio-v1.2.html)
through NPT or EPT faults. It decodes the 32-bit MOV instructions used
by Linux and bounds the queue to 64 direct descriptors. Each request
can carry up to 16 segments of 4 KiB. The guest pauses while the monitor
copies through a bounded buffer and calls host Open Firmware
`read-blocks` or `write-blocks`. The backing device must have 512-byte
sectors and synchronous writes. QEMU is configured for write-through.
This backend runs in the monitor and uses no PCI passthrough or
write-back cache. With a kernel module present, the firmware defaults
to the module and treats this disk as data.

## Connect two Linux guests

Use the interactive Linux launcher with a kernel built with virtio-net.
Create both domains before starting either of them.

```forth
d# 128 mb create-domain
d# 128 mb create-domain
1 2 link-network
1 start-domain
2 start-domain
1 console
```

Type `boot` and configure domain 1 in its Linux shell.

```sh
ip link set eth0 up
ip addr add 192.0.2.1/24 dev eth0
```

Detach with **Ctrl-]**, run `2 console`, then `boot`. In the second shell run

```sh
ip link set eth0 up
ip addr add 192.0.2.2/24 dev eth0
ping -c 3 192.0.2.1
```

The monitor copies each Ethernet frame to a posted receive buffer in
the peer. Each guest picks its own MAC address. There is no bridge to
the host network. A stopped peer or a missing buffer causes a drop.
Use `1 show-registers` to see transmit and drop counts. Reset, fault,
destruction or `1 unlink-network` disconnects both ends. The peer still
sees its device. Reset both domains to reconnect.

## Inspect the host before assigning hardware

Run these words at the host prompt. Save the output together with
`dev /hypervisor .properties device-end` when investigating a new board.

| Word | Report |
| --- | --- |
| `.cpu-topology` | Boot CPU APIC ID, logical processor capacity and CPUID topology levels when available. |
| `.vmx` | Intel feature control, preemption timer and the result of the backend probe. |
| `.ept` | Page walk, memory type, invalidation and other VMX capabilities. |
| `.dmar` | ACPI remapping units, reserved ranges and PCI paths from DRHD and RMRR records. |
| `.vtd` | The same table plus VT-d capability and status registers below 4 GiB. |

These reports do not change VMX policy or enable translation. Use
`.dmar` first and inspect the reported addresses before using `.vtd`,
which trusts firmware-supplied register locations. A topology report
describes the boot processor. It doesn't start other processors.
A remapping unit alone says nothing about whether a device can be
assigned or reset independently.

In QEMU, add `-device intel-iommu,intremap=on -smp 4,cores=2,threads=2`
to exercise the table and register reports. VMX remains unavailable in
the SVM configuration. The Intel CPU checks run in Bochs.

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

On supported hosts, the opt-in build reserves up to 512 MiB from a
contiguous free range above 64 MiB and below 4 GiB. The host memory
map marks the pool as firmware-owned. `/hypervisor` publishes the pool
capacity in `domain-memory-mib` and the slot count in `max-domains`.
Each of the four slots can take 32 to 256 whole MiB, subject to space.
The 256 MiB QEMU configuration retains a 128 MiB pool.

The build links a second AMD64 firmware with its own board description
and dictionary. The monitor places it in the last 2 MiB of guest RAM
and starts it directly in long mode. Guest physical addresses map only
to the assigned allocation through NPT or EPT. The virtual board uses
the existing PC serial driver, an emulated COM1 and a TSC clock calibrated
against the host. Its root node exposes `domain-id`.

The host polls running domains in round-robin order while waiting for
a key and between foreground slices. A guest waiting for a key consumes
no turns. An idle Linux kernel resumes on a pending IRQ. Long-running
host commands and synchronous disk calls can delay guests. Stop a
domain explicitly to suspend it. The detached UART retains recent
output in a 4 KiB buffer. `show-registers` counts background turns
and discarded bytes.
The guest yields with a tagged HLT on a blocking key read. The monitor
saves general registers and x87/SSE state alongside the VMCB or VMCS.
It resumes the guest when the host forwards a key. The console drains
long output in chunks. The Forth-only board faults on unknown ports.
With a boot module or disk, unpopulated byte ports read as 0xff and
writes are ignored. The guest handles its own exceptions, including
page faults in the Linux decompressor. Use trusted guests only. The
monitor lacks an extended AVX context switch and does not provide
isolation guarantees for hostile guests.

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
