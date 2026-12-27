# OF Hype on RV64 with the H extension

Use an RV64 toolchain with H-extension assembler support, QEMU's
`virt` board and its default OpenSBI firmware.

```sh
mkdir -p obj-ports
(cd obj-ports && ../config/scripts/switch-arch hype-riscv64 && gmake -j8)
python3 tests/hype/ports.py -i riscv64
```

The launcher selects `-cpu rv64,h=on` and passes
`obj-ports/obj-riscv64/openbios-sbi.elf` to `-kernel`. OpenSBI stays
in machine mode. OpenBIOS receives control in supervisor mode and
uses the H extension to act as the HS-mode monitor.

Check for `riscv-h` and follow the [shared guide](../user-guide.md).
The monitor probes `hgatp` under a temporary trap handler, installs
an Sv39x4 G-stage address space and enters VS mode with `sret`.
An ECALL from VS mode yields to OF Hype. Host SBI calls still go
to OpenSBI. This port targets QEMU virt. It makes no assumption
about H-extension availability on other RISC-V boards.

The host programs the earlier of the guest deadline and a 10 ms
time slice. The [Linux guest](../user-guide.md#boot-native-linux-on-power9-arm64-or-rv64)
uses a local SBI v0.1 console and timer, and a PLIC with one source
for virtio-blk. Guest SBI requests terminate in OF Hype. The MMIO
handler relies on QEMU supplying the transformed instruction in `htinst`.

Omit `-i` for the [automated checks](../development.md). A second run
uses `h=off` and checks for a disabled backend.
