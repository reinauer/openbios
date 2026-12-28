# Using OF Hype

Start the host using the [instructions for your CPU](README.md).
Run each example with fresh domain slots unless it continues an earlier
example. The host and the guests have separate Forth prompts.

## Check the backend

```forth
dev /hypervisor .properties device-end
hype-test
```

Look for `status` set to `okay` and `unmapped read trapped ok.` in the
test output. If the probe reports `disabled`, read the `reason` property.
The firmware prompt remains usable.

Timer exits let you detach even from a busy Forth loop. On stock Niagara
this requires the supplied guest interrupt handler and enabled interrupts.
Check `1 show-registers` for the number of preemptions.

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
| `1 use-hvc` (x86 only) | Switch the Linux console to virtio on the next boot. |
| `1 d# 32 mb grant-control` | Allow a fresh domain to manage up to 32 MiB of child RAM. |
| `1 2 serve-disk` | Dedicate domain 1 to serving a 16 MiB RAM disk to domain 2. |
| `1 attach-disk virtio0` (x86 only) | Give a new or reset domain read/write access to a host block device. |
| `1 attach-disk /hostdisk` | Attach the writable image supplied to the non-PC QEMU launcher. |
| `1 linux-domain` | Start a fresh Linux domain with 64 MiB on Niagara or 128 MiB on POWER9, Arm64 or RV64. |
| `1 2 link-network` | Connect two cold domains with a private Ethernet link. |
| `1 unlink-network` | Disconnect both ports. |
| `1 start-domain` | Boot the embedded image on first use or resume a stopped session. |
| `1 console` | Attach to the guest console and display pending output or the current input line. |
| `1 stop-domain` | Suspend the session and retain RAM and CPU state. |
| `1 show-registers` | Show the last exit, registers and preemption count. |
| `1 reset-domain` | Clear guest RAM and CPU state, retaining the ID and allocation in stopped state. |
| `1 destroy-domain` | Clear a stopped or faulted domain and free its slot. |

## Inspect domain state from Open Firmware

The host publishes four reusable slots. Use `dev /hypervisor/domains ls device-end` to list them. Inspect the first domain and its message endpoint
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
d# 32 mb create-domain
d# 32 mb create-domain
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

Each direction has one slot of 1 to 4096 bytes. On x86, the
peer sees a read-only mapping of the sender's page. The other ports
copy each message into the receiver's private RAM. A second
send returns false until the receiver has copied and acknowledged
the first. Received data is valid until the next receive. Treat peer
data as untrusted, including the contents of a page after notification.

Use `1 unlink-domain` to close both ends. Reset, destruction or a fault
also closes the channel and wakes a waiting peer. Stop and resume retain
the link. Reset both guests before connecting them again.

## Delegate a memory budget

At the host prompt, grant a fresh domain permission to create children.

```forth
d# 32 mb create-domain
1 d# 32 mb grant-control
1 start-domain
1 console
```

In guest 1, create a child, check its state and release it. Here
`ctl-create` takes a count in MiB. Expect `2`, `1`, then `1`.

```forth
d# 32 ctl-create .
2 ctl-state .
2 ctl-destroy .
```

| Control guest word | Result |
| --- | --- |
| `d# 64 ctl-create` | Allocate a stopped child. Return its ID. |
| `2 ctl-state` | Return 1 for stopped, 2 for running or 3 for faulted. |
| `2 ctl-start` | Enter guest firmware or resume an existing session. |
| `2 ctl-boot` | On x86, start a cold guest and boot the supplied Linux image. |
| `2 ctl-stop` | Suspend a running child. |
| `2 ctl-reset` | Cold reset a child. |
| `2 ctl-destroy` | Release a stopped or faulted child. |
| `2 3 ctl-channel` | Connect two children with a message channel. |
| `2 3 ctl-network` | Connect two children with Ethernet. |
| `2 3 ctl-disk` | Make child 2 serve a disposable disk to child 3. |

Actions return 1 for success. All calls return zero for an invalid or
unauthorized request. These calls grant no PCI or host disk access.
The budget
is a ceiling on child RAM and does not reserve space in the pool. Only
the host can appoint a controller. Resetting, destroying or faulting a
controller returns its surviving children to host management. Reusing
the controller's ID grants no authority over them.

## Read and write a disposable disk

For a private disk, run `1 d# 8 mb attach-ramdisk` between creation
and first start. For a disk served by another domain, start with two
fresh slots and use the following commands instead.

```forth
d# 32 mb create-domain
d# 32 mb create-domain
1 2 serve-disk
1 start-domain
2 start-domain
2 console
```

The server has no interactive console. Inside guest 2, write one sector
of the disposable 16 MiB disk, clear the buffer and read the sector back.
**This overwrites sector 1. Use only the disposable disk from this example.**

```forth
" disk" open-dev constant disk-ih
h# 200 alloc-mem constant buf
buf h# 200 h# 55 fill
buf 1 1 " write-blocks" disk-ih $call-method .
buf h# 200 erase
buf 1 1 " read-blocks" disk-ih $call-method .
buf c@ .
detach
```

Each transfer returns one block. The last value should be `55`. At the
host prompt, inspect `1 show-registers`. If you stop domain 1, reads
return zero blocks until you start it again. Resetting or destroying
the server disconnects the client and discards the disk.

## Use a persistent image in QEMU

On POWER9, Niagara, Arm64 and RV64, supply a raw image with `--disk`.
The launcher takes an exclusive advisory lock. **Guest writes change
the file immediately.** Use a dedicated test image. Keep the Python
launcher running for the whole session. Create a new file once, then
reuse the same path across launches.

```sh
python3 -c 'open("obj-ports/test.raw", "xb").truncate(16 << 20)'
python3 tests/hype/ports.py -i sparc64 --disk obj-ports/test.raw
```

```forth
d# 64 mb create-domain
1 attach-disk /hostdisk
1 start-domain
1 console
```

In the guest, open `" disk" open-dev` as in the disposable disk example.
Use a nonempty regular file smaller than 2 TiB with a whole number of
512-byte sectors. Each image has one owner. Stop and destroy that
domain before reassigning its disk. For a second guest, add
`--disk2 other.raw` alongside `--disk` and use `2 attach-disk /hostdisk2`.
The files must be distinct. These options belong to the non-PC launcher.

For SPARC64 Linux, follow the [Niagara shell guide](architectures/sparc64.md#linux-shell-and-virtio-disk).
Its 64 MiB domain uses a different loader.

## Boot native Linux on POWER9, Arm64 or RV64

Build the [host firmware](README.md) for the same CPU first. Install
`dtc` on the host. Use Docker to build the matching Linux 6.12 test
kernel once. Choose `ppc64`, `arm64` or `riscv64` for `arch`.

```sh
arch=riscv64
tests/hype/native-linux.sh "$arch" obj-ports/linux
python3 tests/hype/ports.py -i "$arch" --kernel "obj-ports/linux/$arch.Image" --disk obj-ports/test.raw
```

Use the test image created above or omit both `--disk` and the
`attach-disk` command. The launcher accepts an uncompressed kernel up to
16 MiB. The supplied kernel includes BusyBox, the console driver and
virtio-blk. The disk appears as data storage at `/dev/vda`. The root
filesystem lives in RAM.

```forth
d# 128 mb create-domain
1 attach-disk /hostdisk
1 linux-domain
1 console
```

Wait for `OF Hype Linux ready` and the shell prompt. Try `uname -m`,
`sleep 1` and, with a disk attached, `cat /sys/block/vda/size`.
Press **Ctrl-]** to detach. Use `1 stop-domain`, `1 start-domain` and
`1 console` to resume the same shell. Press Enter to redraw the prompt.

Use a fresh host-owned slot with no control budget, channels or network
link. One Linux domain can coexist with firmware domains. Reset or
destroy it before starting another. After reset use `1 linux-domain`
again for Linux or `1 start-domain` for OpenBIOS. These are minimal
single-CPU test platforms. Distribution kernels and device passthrough
are outside the tested configuration.

## Send a frame on a private Ethernet link

On the four non-PC ports, the guest firmware provides `/network`.
The [x86 guide](architectures/x86.md#connect-two-linux-guests) uses
the Linux virtio-net driver. Create a link at the host prompt.

```forth
d# 32 mb create-domain
d# 32 mb create-domain
1 2 link-network
1 start-domain
2 start-domain
1 console
```

Open the receive queue in guest 1 first.

```forth
" /network" open-dev constant nic
h# 600 alloc-mem constant packet
detach
```

Type `2 console` on the host. In guest 2 send a 14-byte test frame.

```forth
" /network" open-dev constant nic
" 123456789abcde" " write" nic $call-method .
detach
```

Return with `1 console` and read the frame.

```forth
packet h# 600 " read" nic $call-method .
packet h# e type
```

Expect `E` and `123456789abcde`. An empty queue returns `-2`.
There is one receive buffer. Frames sent while it is full or the peer
is offline are dropped. The write result counts bytes submitted.
Detach and use `1 unlink-network` to disconnect the cable.

See the [x86 guide](architectures/x86.md) for booting Linux, using a
persistent disk, switching to virtio-console and running a disk service
on a second emulated processor.
