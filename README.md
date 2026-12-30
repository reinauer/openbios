# OpenBIOS

OpenBIOS is a free implementation of Open Firmware (IEEE 1275-1994), the
firmware standard known from Power Macintosh, Sun and IBM machines. It finds
the devices, describes them in a device tree, and starts an operating system
from disk, CD, USB or the network. At its prompt you can look at the machine,
try out hardware and write programs in Forth.

Besides Open Firmware clients, it starts UEFI programs on amd64, arm64 and
riscv64. So it can boot today's Linux distributions and Windows as well as
Mac OS 9 or Solaris.

You may be using it already: OpenBIOS is the firmware that QEMU comes with for
its PowerPC and SPARC machines.

```
0 > dev /cpus  ok
0 > .properties
name                      "cpus"
#address-cells            1
#size-cells               0
 ok
0 > : square dup * ;  ok
0 > 5 square .  19  ok
```

(Numbers are hexadecimal, 19 is 25.)

**Contents:** [Platforms](#platforms) · [Features](#features) ·
[Building](#building) · [Running](#running) · [The prompt](#the-prompt) ·
[Development](#development) · [Documentation](#documentation) ·
[Help and contributions](#help-and-contributions)

## Platforms

| Target | Machines |
|---|---|
| `x86`, `amd64` | PCs, as a [coreboot](https://www.coreboot.org) payload or from any Multiboot loader; QEMU `pc` and `q35` |
| `arm`, `arm64` | QEMU `virt` |
| `riscv64` | QEMU `virt`, without other firmware or on top of OpenSBI |
| `riscv-server-ref` | QEMU `riscv-server-ref` |
| `visionfive2` | StarFive VisionFive 2, so far only in an emulator, see [its page](Documentation/visionfive2.md) |
| `ppc` | QEMU `mac99`, `g3beige` and `40p` (PReP) |
| `ppc64` | QEMU `mac99` with a G5 |
| `sparc32` | QEMU SPARCstation (sun4m), and SPARCserver 1000 (sun4d) in a changed QEMU, see [its page](Documentation/sun4d.md) |
| `sun4` | Sun 4/300, so far only in a changed emulator, see [its page](Documentation/sun4c.md#sun-4300) |
| `sun4c` | Sun SPARCstation 2, IPC, IPX and ELC, so far only in an emulator, see [its page](Documentation/sun4c.md) |
| `ss5`, `mrcoffee` | ROMs for the Sun SPARCstation 5 and JavaStation-1, so far only in an emulator, see [their page](Documentation/sun4m-rom.md) |
| `sparc64` | QEMU sun4u |
| `unix-amd64`, `unix-arm64` | A program for Linux or macOS, to try and develop Forth code |

There are also variants of these: `eve-amd64` is for the Google Pixelbook, and
the `hype-*` targets contain [OF Hype](Documentation/OF-Hype/README.md), a
small hypervisor that runs OpenBIOS and Linux in several domains.

Most of the work is tested in QEMU only. On real hardware, OpenBIOS runs as a
coreboot payload on the Google Pixelbook. Do not write it to the flash of a
machine unless you have a backup and a way to restore it from outside.

These systems have been started with it, all but the last one in an emulator:

| System | Target | How far |
|---|---|---|
| Windows 10 and 11 | `amd64` | Installed, desktop |
| Windows 11 | `arm64` | Installed, desktop |
| Ubuntu | `amd64`, `riscv64` | Desktop of the live CD; installer |
| Alpine Linux | `arm64` | Login, network |
| Debian 13 | `sparc64` | Installer |
| NetBSD 10.1 | `sparc32`, `ss5`, `sun4`, `sun4c` | Installer |
| NetBSD 10.1 | `mrcoffee` | Kernel starts from the network |
| OpenBSD | `sparc64` | Kernel starts from SCSI |
| Solaris 10 | `sparc64` | Installed, login |
| Mac OS 9.2.1 | `ppc` | Finder from the CD |
| Mac OS X 10.5, MorphOS 3.15 | `ppc` | Installer |
| Ubuntu, Android 17 | `eve-amd64` | Desktop on the Pixelbook |

Some of them need a patched QEMU: Windows 11, and Solaris when it uses an IDE
disk.

## Features

What a target contains is set in its file in [`configs/`](configs).

- **Open Firmware:** device tree, client interface for operating systems,
  FCode drivers from expansion cards, NVRAM settings and scripts, the user
  interface with editor, debugger and disassembler.
- **UEFI:** boot and runtime services, Secure Boot, TPM 2.0 measurements,
  variables in flash.
- **Boot menu** with keyboard, mouse and touch pad, and a setup screen.
- **Disks:** IDE, AHCI, NVMe, SCSI, SD and eMMC, USB, virtio, floppy;
  GPT, MBR, Apple and Sun partitions.
- **File systems:** FAT, exFAT, ext2/3/4, NTFS, ISO 9660, HFS, HFS+, UFS and
  Amiga FFS. Only FAT can be written.
- **Programs:** ELF, XCOFF, a.out, Linux bzImage, UEFI, CHRP and PReP boot
  files, Android boot images, FCode and Forth source.
- **Network:** DHCP, TFTP and HTTP with IPv4, HTTP with IPv6; Intel and
  Realtek Ethernet, virtio, USB; Wi-Fi with WPA2 and WPA3 on Intel 7265 cards.

## Building

### With a container

This builds on any system with Docker and leaves the results in the source
tree:

```sh
git clone https://github.com/openbios/openbios.git
cd openbios
docker build --platform linux/amd64 -t openbios-builder \
    -f docker/Dockerfile.builder docker
docker run --rm --platform linux/amd64 -v "$PWD:/openbios" -w /openbios \
    openbios-builder sh -c './config/scripts/switch-arch amd64 ppc && make -j4'
```

### Without a container

You need

- GNU make and GCC for your own machine,
- GCC and binutils for the target. Names like `powerpc-linux-gnu-gcc` and
  `powerpc-elf-gcc` are found automatically, for others set `CROSS_COMPILE`,
- `toke` from the
  [FCode utilities](https://github.com/openbios/fcode-utils).

[`docker/Dockerfile.builder`](docker/Dockerfile.builder) lists the packages
for Debian. On macOS, use the `*-elf-gcc` packages of Homebrew.

```sh
./config/scripts/switch-arch amd64 ppc    # select one or more targets
make -j4                                  # build all of them
```

`switch-arch` without arguments lists the targets. It makes a directory for
each one, `obj-amd64` for example, and deletes what was in there. To build
somewhere else, call it from another directory and run `make` there.

`amd64` and `arm64` select the firmware, `unix-amd64` and `unix-arm64` the
program for Linux or macOS. The program needs a build directory of its own.

If something fails, the messages are in `obj-<target>/build.log`. `make
build-verbose` shows them directly, and `V=1` the commands, too.

### What you get

| File in `obj-<target>/` | Purpose |
|---|---|
| `openbios-builtin.elf` | The firmware |
| `openbios-qemu.elf` | The firmware on PowerPC |
| `openbios-sbi.elf`, `.bin` | The firmware to start from OpenSBI, on RISC-V |
| `*.nostrip` | The same with symbols, for gdb |
| `openbios-unix` | The program for Linux or macOS |

## Running

### In QEMU

These commands use the terminal as the console. Type `power-off` or press
Ctrl-A and then X to leave.

```sh
# amd64; for x86 change the directory
qemu-system-x86_64 -M q35 -m 512 -nographic \
    -kernel obj-amd64/openbios-builtin.elf

qemu-system-aarch64 -M virt -cpu cortex-a72 -m 512 -nographic \
    -kernel obj-arm64/openbios-builtin.elf

# With the OpenSBI that is part of QEMU, as operating systems expect it
qemu-system-riscv64 -M virt -m 512 -nographic \
    -kernel obj-riscv64/openbios-sbi.elf

qemu-system-ppc -M mac99,via=pmu -m 512 -nographic \
    -bios obj-ppc/openbios-qemu.elf

qemu-system-sparc64 -M sun4u -m 512 -nographic \
    -bios obj-sparc64/openbios-builtin.elf
```

Without `-nographic`, the console is in the window. To start a system from a
CD image, add `-cdrom image.iso` on a PC, Mac or Sun, and `-boot d` on the
latter two.
The machines for the other targets are in
[`tests/machines.py`](tests/machines.py).

### As a Unix program

```sh
./config/scripts/switch-arch unix-amd64     # or unix-arm64
make
obj-amd64/openbios-unix
```

Type `bye` to leave.

### On a PC

- **coreboot:** choose "An ELF executable payload" in its configuration, with
  the path of `openbios-builtin.elf`. coreboot must provide the console, and
  the settings need the areas `OPENBIOS_NVRAM` and `OPENBIOS_EFIVARS` in the
  flash map to survive a restart. For a Chromebook, copy the data of the
  machine into the image with [`utils/copy-vpd.py`](utils/README.md).
- **GRUB:** `multiboot /boot/openbios-builtin.elf`, then `boot`.
- **CD:** `make runiso` makes a CD image for `x86` or `amd64` and starts it
  in QEMU. It needs `mkisofs`.

## The prompt

OpenBIOS starts the operating system by itself. Press a key in time, or choose
the prompt in the boot menu, to get here.

| Command | Purpose |
|---|---|
| `help` | Commands by topic, `help boot` and so on tell more |
| `show-devs` | The device tree |
| `dev <path>`, `ls`, `.properties` | Go to a node, show its children and properties |
| `devalias` | Short names for devices, such as `disk` and `cdrom` |
| `lspci`, `lsusb` | Lists of the devices |
| `dir disk:1,\` | Files on the first partition |
| `boot`, `boot cdrom` | Start a system |
| `boot disk:1,\hello.fs` | Run a file with Forth source |
| `printenv`, `setenv <name> <value>` | Settings, such as `auto-boot?` and `boot-device` |
| `see <word>`, `words` | Show the source of a word, list all words |
| `reset-all`, `power-off` | Restart or switch off |

## Development

A Forth system is compiled into the firmware: [`kernel/`](kernel) contains
VTForth, a compiler that makes machine code for the CPU it runs on. C is used
to set up the machine, for what operating systems call directly, and for
cryptography. Devices, file systems and everything the user sees are written
in Forth.

The Forth sources in [`forth/`](forth) are part of the image as text, and
OpenBIOS compiles them each time it starts. The build loads them once as well,
to find unknown words. Drivers and packages are translated to FCode by `toke`.

| Directory | Contents |
|---|---|
| [`arch/`](arch) | Start-up code and board setup for each CPU |
| [`config/`](config), [`configs/`](configs) | Build scripts, default settings of the targets |
| [`drivers/`](drivers) | Device drivers, in FCode |
| [`forth/`](forth) | The Open Firmware core: [device interface](forth/device/README.md), [user interface](forth/admin/README.md), [network](forth/packages/README.md), client interface |
| [`hypervisor/`](hypervisor) | OF Hype |
| [`kernel/`](kernel) | The Forth compiler [VTForth](kernel/vtforth/README.md) and its connection to C |
| [`lib/`](lib) | C code for all platforms, UEFI in `lib/efi` |
| [`packages/`](packages) | File systems, partitions, program loaders, boot menu |
| [`tests/`](tests/README.md) | Tests in QEMU |
| [`utils/`](utils/README.md) | Tools |

Test a change with

```sh
make check
```

This starts what you have built in QEMU and talks to its prompt.
[`tests/README.md`](tests/README.md) explains how to run single tests and to
write new ones. [`Documentation/debugger.md`](Documentation/debugger.md)
shows how to step through Forth words, at the prompt and with gdb.

## Documentation

- [Debugging Forth words](Documentation/debugger.md)
- [VisionFive 2](Documentation/visionfive2.md)
- [SPARCstations of the sun4c family, and the Sun 4/300](Documentation/sun4c.md)
- [ROMs for SPARCstation 5 and JavaStation-1](Documentation/sun4m-rom.md)
- [SPARCserver 1000](Documentation/sun4d.md)
- [OF Hype](Documentation/OF-Hype/README.md), the hypervisor
- [Files of the web site](Documentation/website/index.md), with links to the
  IEEE 1275 standard and its bindings. Parts of them are old.

## Help and contributions

Report problems in the
[issue tracker](https://github.com/openbios/openbios/issues). Please name the
target, the version from the banner, and for QEMU the full command line.

Questions and patches are welcome on the mailing list,
`openbios@openbios.org`
([archive](https://mail.coreboot.org/archives/list/openbios@openbios.org/)),
and as pull requests on GitHub. Run `make check` for the targets that a change
affects, and add a test if you can.

## Credits and license

OpenBIOS was developed by Stefan Reinauer, Samuel Rydh and Patrick Mauritz,
and [many others](https://github.com/openbios/openbios/graphs/contributors)
since. The original IDE driver was written by Jens Axboe.

OpenBIOS is free software under the GNU General Public License, version 2. See
[COPYING](COPYING), and the header of each file for exceptions.
