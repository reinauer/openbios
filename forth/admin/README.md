# User interface

The commands at the prompt that chapter 7.4 of IEEE 1275-1994 describes, and
some that it does not know.

| File | Contents | Chapter |
|---|---|---|
| `help.fs` | `help` | 7.4.1 |
| `iocontrol.fs` | Console selection: `input`, `output`, `io` | 7.4.5 |
| `userboot.fs` | `boot` and `load` for the user | 7.4.3.5 |
| `nvram.fs` | Settings: `printenv`, `setenv`, `set-default` | 7.4.4 |
| `script.fs` | Editor for the script in NVRAM: `nvedit` | 7.4.4.2 |
| `security.fs` | Password | 7.4.6 |
| `reset.fs`, `power.fs` | `reset-all`, `power-off` | 7.4.7 |
| `selftest.fs` | `test`, `test-all` | 7.4.8 |
| `callback.fs` | Calls to the operating system: `sync`, `callback` | 7.4.9 |
| `banner.fs` | `banner` | 7.4.10 |
| `devices.fs` | Device tree: `dev`, `ls`, `.properties`, `show-devs`, `devalias` | 7.4.11 |
| `listdevs.fs` | `lspci`, `lsusb` | |
| `hotplug.fs` | Devices that come and go | |
| `wifi.fs` | Wireless networks | |
| `audio.fs` | Sound files | |
| `brightness.fs` | Screen, keyboard light and special keys of laptops | |

The tools to debug and disassemble are in `forth/debugging`, and the boot menu
is in `packages/boot-menu.fs`.
