# Support packages in the core

These files make the nodes below `/packages` that belong to the core.

| File | Node | Contents |
|---|---|---|
| `packages.fs` | `/packages` | The parent node |
| `terminal-emulator.fs` | `terminal-emulator` | Text and control sequences on a display |
| `obp-tftp.fs` | `obp-tftp` | Network boot: DHCP, BOOTP, DNS, TFTP, `ping` |
| `http.fs`, `ipv6.fs` | | Parts of `obp-tftp`: downloads from web servers, and IPv6 |
| `init.fs` | | Starts the packages that the build has as FCode |

All other packages, for example the deblocker, partitions, file systems and
loaders, are FCode programs in the directory [`packages`](../../packages).
