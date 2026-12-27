# How OF Hype works

A host OpenBIOS instance owns the physical memory map, the console
and the domain registry. A second firmware image has its own startup
code and dictionary. Every general-purpose domain gets a private copy.
The host switches into guest execution using the selected CPU backend.
QEMU or Bochs emulates that CPU underneath the entire system.

## Host interface

The common [hypervisor directory](../../hypervisor/) contains the
lifecycle, memory allocator, scheduler, channels, control operations,
device tree and virtio devices. The host Forth words live in
`hype.fs`. Guest channel and control words live in `client.c`.
CPU entry, register state and translations live under
`arch/<architecture>/hype/`.

The probe publishes the backend and its status in `/hypervisor`.
The subtrees `domains` and `channels` show snapshots of four reusable
slots. The monitor looks up ownership and peer relationships in its
internal records. Editing a property cannot change those records.

## Memory and lifecycle

The monitor reserves a contiguous pool below 4 GiB and marks it as
firmware memory. Read `domain-memory-mib` for the available pool size
and `max-domains` for the slot count. Each allocation holds 32 to 256
MiB. The cooperative ports use multiples of 4 MiB. RAM disks also
consume pool space. Allocation can fail when free space is fragmented.

Creation reserves memory in a stopped slot. First start initializes
the guest image and registers. Stop preserves the execution context
and memory. A later start resumes it. Reset clears the session and
disconnects peers. Destroy releases the slot. Controller grants apply
only to children created under that grant. Revocation returns those
children to host management.

## CPU transitions

| Port | Guest call | Translation mechanism | Expected fault in `hype-test` |
| --- | --- | --- | --- |
| AMD SVM | VMMCALL | NPT | Nested page fault |
| Intel VT-x | VMCALL | EPT | EPT violation |
| POWER9 HV | sc 1 | Partition radix tree | Hypervisor data storage interrupt |
| sun4v | ta 0x80 | Explicit instruction and data TLB entries | Data TLB miss |
| Arm EL2 | HVC | Stage 2 | Data abort from EL1 |
| RISC-V H | ECALL | Sv39x4 G-stage | Load guest-page fault |

The mapping test enters a separate small guest. It reads a signature,
calls the host, resumes and reads a deliberately missing address.
The host checks the call, signature, saved PC and fault address.
A successful test exercises these transitions only.

The x86 backends support timer exits and a small virtual PC. The other
ports share `native.c`. Their assembly saves the integer calling
convention at a deliberate yield. It does not save the full state
needed to interrupt arbitrary code. The host runs one vCPU at a time,
polling runnable domains while waiting for input. The disk service
runs on demand. A blocked console reader consumes no guest turns.

## Guest interfaces

On the cooperative ports the guest image starts at 0x10000. A mailbox
at 0x8000 carries native-endian call arguments, return values and
buffered console output. The guest yields for input, output, a control
request or device register access. Its receive and transmit buffers
are at 0xa000 and 0xb000. The monitor copies accepted messages and
tracks one pending message per direction. On x86 the corresponding
channel uses a read-only peer mapping and tagged HLT exits.

The [virtio code](../../hypervisor/virtio/) handles modern register
state and little-endian split queues. It bounds-checks descriptors
against the submitting domain's RAM. The x86 guest uses trapped MMIO.
Cooperative guests access the same register implementation through
hypercalls and poll completions. They have no virtual interrupt
controller or general-purpose OS boot interface.

A private network connects exactly two domains. A disk can use an
in-memory image or a dedicated guest with a 16 MiB store. The monitor
copies data through a staging buffer and runs the service to completion.
Stopping the service leaves the client connected but returns I/O errors.
Destroying the server prevents the client from reaching a replacement
that reuses its slot. These devices provide no external DMA path.
