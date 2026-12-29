# Tests

These tests boot OpenBIOS in QEMU and talk to its prompt on the serial
console. They need Python 3, the `qemu-system-*` programs and, for the FCode
tests, `toke` of the
[FCode utilities](https://github.com/openbios/fcode-utils). A few build a
helper with the C compiler of the host, or make keys with OpenSSL. Build the
targets to test first:

```sh
./config/scripts/switch-arch ppc sparc64 amd64
make
make check
```

`make check` runs all tests for everything that has been built and has a QEMU.
For more control start the runner directly:

```sh
tests/run.py ppc                  # one target, on all of its machines
tests/run.py ppc-mac99 -k disk    # one machine, tests with "disk" in their name
tests/run.py -l logs              # keep the console output of failures
tests/run.py --list               # show the tests
tests/run.py --help               # everything else
```

A target or QEMU that is missing is skipped, or an error with `--strict`. Some
machines, such as `sparc32-ss1000`, are not in any release of QEMU. With
`--strict`, these are an error only if you name them. To use another QEMU, set
`QEMU_PPC`, `QEMU_X86_64` and so on to its path.

## Files

| File | Contents |
|---|---|
| `run.py` | The runner |
| `machines.py` | The QEMU machines, and how to attach a disk or a network card to them |
| `cases.py` | The tests |
| `console.py` | A console in a QEMU process |
| `image.py` | Makes the disk images: FAT, MBR, GPT, Sun label, Android boot images, and small UEFI programs |
| `kernel.c` | One of them, it stands in for a Linux kernel |
| `multicast.c` | Another one, it receives multicasts |
| `client-sparc32.c` | Calls the sparc32 firmware like a kernel, with page tables of its own |
| `forth/ieee1275.fs` | Forth tests for words the Hayes suite in `forth/bootstrap/hayes.fs` does not know |
| `forth/devices.fs` | Forth tests for the device interface and the user interface |
| `fcode/control.fth` | An FCode program |
| `fcode/loader.fth` | A boot block in FCode |
| `fcode/wifi-radio.fth` | A wireless card, for the driver code in `drivers/net/wifi.fs` |
| `wifiap.py` | The access point for it |
| `webserver.py` | A web server on a network that loses packets |
| `signing.py` | Certificates and signatures for Secure Boot, made with OpenSSL |
| `signature.c` | Runs the code that checks signatures on the host |
| `varlog.c` | Runs the code for UEFI variables in flash on the host, and switches the power off after each flash operation |
| `hype/` | Tests of OF Hype, see its [development guide](../Documentation/OF-Hype/development.md) |

## Writing a test

A test is a function in `cases.py`. It starts the machine with `t.boot()` and
types Forth with `c.command()`, which returns what was printed:

```python
@case('base', 'pci')
def test_base(t):
    with t.boot() as c:
        equal(number(c, 'ff 1+'), 0x100, 'sum')
```

The words after the name are traits a machine must have (see `machines.py`).
With `params=` a test runs several times, for example once per kind of disk.
