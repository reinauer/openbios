# OF Hype on AArch64

Use an AArch64 cross compiler and QEMU's `virt` board with a Cortex-A57
and virtualization enabled.

```sh
mkdir -p obj-ports
(cd obj-ports && ../config/scripts/switch-arch hype-arm64 && gmake -j8)
python3 tests/hype/ports.py -i arm64
```

The launcher passes `obj-ports/obj-arm64/openbios-builtin.elf` to
`-kernel` with `-M virt,virtualization=on`. The host must enter at EL2
with stage 2 available. The probe checks the current exception level
and HCR_EL2 before enabling the backend.

Check for `arm-el2` and follow the [shared guide](../user-guide.md).
The monitor sets up three levels of stage-2 translation tables, installs
an EL2 vector table and enters EL1 with `eret`. Guests yield with
`hvc #0`. The monitor restores the host translation and vector state
on return.

The EL2 physical timer uses PPI 26 to interrupt the running domain.
The [Linux guest](../user-guide.md#boot-native-linux-on-power9-arm64-or-rv64)
has a virtual GICv2 with a virtual timer on PPI 27, a PL011 console
on IRQ 33 and virtio-blk on IRQ 34. The guest platform models the
registers needed by the test kernel.

Omit `-i` for the [automated checks](../development.md). A second run
uses `virtualization=off` and checks for a disabled backend.
