# Utilities

Tools for the development of OpenBIOS, and the programs that made some of
the binary files in this repository.

| Tool | Purpose |
|---|---|
| [`copy-vpd.py`](copy-vpd.py) | Copies the serial number, the limits for the Wi-Fi card and the other vital product data from a copy of the flash of a Chromebook into a coreboot image with OpenBIOS |
| [`forth-gdb.py`](forth-gdb.py) | Commands for gdb to set breakpoints at Forth words and to look at the Forth stacks, see [Debugging Forth words](../Documentation/debugger.md) |
| [`gen-boot-icons.py`](gen-boot-icons.py) | Makes the icons of the boot menu, `packages/boot-icons.bin` |
| [`gen-fonts.py`](gen-fonts.py) | Makes the fonts of the console, `forth/device/font_*.bin` except for 8x8, from the BDF files of the Terminus Font |
| [`gen-secureboot-keys.py`](gen-secureboot-keys.py) | Makes the files with the keys for UEFI Secure Boot, which go into the CBFS of coreboot |

| Directory | Contents |
|---|---|
| [`dist`](dist) | Files to package OpenBIOS as rpm and for Debian |
| [`iso`](iso/README.md) | Files for the bootable CD with GRUB that `make runiso` makes for x86 and amd64 |
| [`ofclient`](ofclient/README.md) | Sample program that uses the client interface of Open Firmware |

## FCode tools

The FCode tokenizer `toke`, the detokenizer `detok` and `romheaders`, which
shows the headers of PCI expansion ROMs, are in a repository of their own:
[fcode-utils](https://github.com/openbios/fcode-utils). `toke` is needed to
build OpenBIOS.
