# StarFive VisionFive 2

OpenBIOS runs in supervisor mode on one of the four U74 application
harts of the JH7110. OpenSBI selects the boot hart and keeps the others
available for the operating system. The S7 monitor cannot run supervisor code.

## Build and run

Use GNU make, toke from fcode-utils and a RISC-V 64-bit cross compiler.
Set CROSS_COMPILE if the compiler prefix is not detected. Run these
commands at the top of the OpenBIOS source tree.

```sh
./config/scripts/switch-arch visionfive2
make -j8
```

Use qemu-system-riscv64 from the visionfive2 branch of
https://github.com/reinauer/qemu. For a checkout built in qemu/build:

```sh
export QEMU_RISCV64="$PWD/qemu/build/qemu-system-riscv64"
"$QEMU_RISCV64" -M visionfive2 -nographic \
    -kernel obj-visionfive2/openbios-sbi.elf
```

QEMU starts with initialized DRAM and supplies OpenSBI and the device
tree. The default memory size is 8 GiB. Use -m 2G or -m 4G for a smaller
board. OpenBIOS excludes the 2 MiB OpenSBI reservation and 16 MiB for
the picture from the banner.
The serial console uses UART0 at 115200 8N1. Try show-devs, .memmap,
lspci and lsusb at the prompt. Use reset-all to restart or power-off
to exit.

OpenBIOS uses a monitor at the HDMI connector if it finds one at startup.
The display and the serial port are then both consoles, and the boot
menu appears on the display. The size comes from the EDID, up to
1920x1080. In QEMU, start without -nographic, and set the size with
-global jh7110-display.xres=1280 and the same for yres. To unplug the
monitor, use -global jh7110-display.connected=off. The driver was only
tested in QEMU so far.

To attach two existing raw disks, add these arguments. Writes go into
temporary snapshots.

```sh
-drive if=none,id=n,file=nvme.raw,format=raw,snapshot=on \
-device nvme,drive=n,serial=VF2 \
-device qemu-xhci,id=x \
-drive if=none,id=u,file=usb.raw,format=raw,snapshot=on \
-device usb-storage,bus=x.0,drive=u
```

The ECAM host in the emulator already has its memory windows enabled.
Its 64-bit configuration address is 0x940000000. There is no PCI port
I/O window. The firmware leaves native StarFive PCIe nodes alone until
there is a driver for the PLDA controller, resets, clocks and PHY.
Real PCIe, DMA cache management, onboard USB, GMAC, SD/eMMC and flash
access are outside this port. Use the serial console for board bring-up.

## OpenSBI and U-Boot SPL

The intended hardware path is Boot ROM -> U-Boot SPL -> OpenSBI ->
OpenBIOS. SPL handles DRAM, clocks, pin setup, boot media and loading
the FIT. OpenBIOS replaces U-Boot proper. It takes the boot hart ID in
a0 and a pointer to the board DTB in a1, uses rdtime at 4 MHz and asks
OpenSBI for reset and shutdown. Platform reset support depends on the
OpenSBI build and board DTB.

| Address | Use |
|---|---|
| `0x40000000` | OpenSBI, start of DRAM |
| `0x40200000` | OpenBIOS entry, S-mode |
| `0x48000000` | Device tree for the images below |

The raw binary omits BSS. Placing the DTB immediately after that binary
can put it in the area cleared at startup or in the 12 MiB firmware heap.
Use the explicit DTB placement below. The incoming tree must describe
the actual installed memory and reservations. SPL normally updates the
memory node from the EEPROM.

For a combined image, build generic OpenSBI in a separate output
directory. Use the OpenSBI v1.8.1 tag, the same version as the QEMU
fork's bundled firmware. The 1.9 development snapshot a5b651f stalled
at sched_clock on this machine even with Linux loaded directly. It
programmed the hart 0 timer slot while running on hart 1.

Use a linker with RISC-V PIE support. Pass LLVM=1 for Clang and LLD
or replace it with CROSS_COMPILE for a suitable GNU toolchain. Clang
23 also needs platform-cflags-y=-Wno-error=unused-but-set-global for
the Cadence UART in OpenSBI v1.8.1. Start in the OpenBIOS source tree.

```sh
out="$PWD/obj-visionfive2"
make -C /path/to/opensbi O="$out/opensbi" PLATFORM=generic LLVM=1 \
    FW_TEXT_START=0x40000000 FW_PAYLOAD_OFFSET=0x200000 \
    FW_PAYLOAD_FDT_ADDR=0x48000000 \
    FW_PAYLOAD_PATH="$out/openbios-sbi.bin"
fw="$out/opensbi/platform/generic/firmware"
"$QEMU_RISCV64" -M visionfive2 -nographic -bios "$fw/fw_payload.bin"
```

After changing the payload, rebuild OpenSBI's fw_payload.o as well.
With GNU make, add -W /path/to/opensbi/firmware/fw_payload.S to the
OpenSBI command using the absolute source path.

For standard VisionFive 2 SPL, use the separate fw_dynamic.bin from
the same build, mkimage, dtc and the DTBs from the matching U-Boot
board build. DTB_DIR must contain both of these files.

```
jh7110-starfive-visionfive-2-v1.2a.dtb
jh7110-starfive-visionfive-2-v1.3b.dtb

make -C obj-visionfive2 visionfive2.itb OPENSBI_DIR="$fw" \
    DTB_DIR=/path/to/board/dtbs
mkimage -l obj-visionfive2/visionfive2.itb
```

The FIT configuration descriptions match the SPL board names. The
OpenBIOS loadable uses the U-Boot OS identifier because the normal
spl_invoke_opensbi() path searches for it to select the next address.
Use the standard SPL configuration with direct Linux boot disabled.

The FIT is an experimental second stage. It contains neither the ROM
header nor SPL. QEMU can exercise the individual images and the OpenSBI
handoff, but cannot verify the SPL loader, board selection or DDR setup.
Keep a known working boot path for the first hardware test.

## Tests

```sh
python3 tests/run.py visionfive2 --strict
```

The handoff tests cover 2, 4 and 8 GiB, UART layout, PCIe, reboot and
shutdown. The hdmi tests need a QEMU with the display. All others run
without a monitor, because they use the prompt on the serial port. The
alternate boot hart test needs fdtput.

To boot Linux through OpenBIOS, set VF2_KERNEL to a RISC-V EFI stub
Image and VF2_ROOTFS to a raw filesystem with /bin/sh and poweroff.
The test uses mcopy and fdtput. The Image and rootfs.ext2 used by the
QEMU fork's tests/functional/riscv64/test_visionfive2.py work here.

```sh
VF2_KERNEL=/path/to/Image VF2_ROOTFS=/path/to/rootfs.ext2 \
    python3 tests/run.py visionfive2 --strict -k linux
```

The test creates a temporary GPT NVMe disk with an EFI system partition
and installs the kernel as EFI/BOOT/BOOTRISCV64.EFI. OpenBIOS starts
it automatically. Linux gets its command line from the DTB, mounts the
USB root read-only and starts a shell. The test checks EFI runtime
registration, all four CPUs, storage discovery and shutdown. Set
VF2_PAYLOAD to the path of fw_payload.bin to run the same test with
the combined image instead of QEMU's bundled OpenSBI and the ELF.
