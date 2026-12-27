# OF Hype — the Open Firmware partitioning hypervisor

OF Hype boots OpenBIOS inside OpenBIOS. From the host Forth prompt
you can partition memory, start domains, attach to a guest console,
connect peers and delegate control over a limited set of children.

Select a target below for build and launch commands. Each host runs
guests of its own architecture. All five builds are opt-in.

| Architecture | Build target | Emulator and backend | Guest execution |
| --- | --- | --- | --- |
| [x86-64](architectures/x86.md) | `hype-amd64` | QEMU Q35 with AMD SVM or Bochs with Intel VMX | Preemptible firmware and test Linux |
| [POWER9](architectures/ppc64.md) | `hype-ppc64` | QEMU PowerNV, `power9-hv` | Cooperative firmware |
| [SPARC64 sun4v](architectures/sparc64.md) | `hype-sparc64` | QEMU Niagara, `sun4v` | Cooperative firmware |
| [AArch64](architectures/arm64.md) | `hype-arm64` | QEMU virt, `arm-el2` | Cooperative firmware |
| [RISC-V 64](architectures/riscv64.md) | `hype-riscv64` | QEMU virt with OpenSBI, `riscv-h` | Cooperative firmware |

## First session

At the host prompt run one command per line.

```forth
dev /hypervisor .properties device-end
hype-test
d# 32 mb create-domain
1 start-domain
1 console
```

Look for `[guest 1]`. Try `1 2 + .` and type `detach` or press **Ctrl-]**
to return to the host. Use `show-domains` to check that the guest is
still running.

* The [user guide](user-guide.md) covers domain management, control
  budgets, message channels, disks and private Ethernet links.
* The [architecture overview](architecture.md) explains how a guest
  enters the CPU, how memory is assigned and where the ports differ.
* The [development guide](development.md) covers regression tests
  and adding a backend.

## Scope

Use trusted test inputs in an emulator. Physical machines and hostile
guest isolation remain unverified. There is no PCI passthrough. The
four cooperative ports run the supplied firmware and disk service on
one emulated CPU. A guest that never yields can block the whole host.
Linux boot, timer preemption, persistent host disks and virtio-console
are currently x86 features.
