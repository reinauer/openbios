# Device interface

The device interface of Open Firmware, chapter 5.3 of IEEE 1275-1994: device
nodes, properties, instances, and the FCode evaluator with its functions.

| File | Contents | Chapter |
|---|---|---|
| `structures.fs` | Data structures of nodes, instances and properties | |
| `fcode.fs` | FCode functions for the evaluator and for defining words | 5.3.3 |
| `package.fs` | Access to packages, methods and instances | 5.3.4 |
| `device.fs` | Making and deleting nodes | |
| `property.fs` | Properties | 5.3.5 |
| `display.fs` | Displays and frame buffers | 5.3.6 |
| `other.fs` | Access to device registers, time, and other functions | 5.3.7 |
| `mmu.fs` | Methods of `/memory` and the MMU node | 3.6.5 |
| `tree.fs`, `builtin.fs` | The nodes that each machine has | 3.5 |
| `pathres.fs` | Path resolution | |
| `preof.fs` | Words from before the standard | 5.3.1.1.1, H.2.2 |
| `table.fs` | Table of the FCode numbers | |
| `feval.fs` | FCode evaluator, `byte-load` | |
| `terminal.fs` | Terminal emulation | Annex B |
| `font.fs`, `font_*.bin` | Fonts of the console, see `font_OFL.txt` for the license | |
| `logo.fs`, `logo-color.bin` | Logos of the banner | 7.4.10 |
| `extra.fs` | Helper words for properties and to search the tree | |

`tests/forth/ieee1275.fs` and `tests/forth/devices.fs` test these words.
