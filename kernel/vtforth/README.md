# VTForth — Verified & Typed Forth

VTForth is a self-hosting Forth-2012 compiler and runtime with optional static stack-effect & nominal type checking (`(: ... )`), formal Why3/SMT contract verification (`--# pre`, `--# post`, `--# invariant`, `--# variant`), AOT native cross-compilation across 11 architectures and 5 OS targets (13 `(arch, os)` combinations), and a portable C99 backend.

---

## Table of Contents

- [Quick Start](#quick-start)
- [Supported Architectures & OS Targets](#supported-architectures--os-targets)
- [Calling `vtforth` (CLI Reference)](#calling-vtforth-cli-reference)
  - [Execution Modes](#execution-modes)
  - [CLI Options](#cli-options)
  - [Common `vtforth` Examples](#common-vtforth-examples)
- [In-Image Compiler, Type, Verification & Debug Words](#in-image-compiler-type-verification--debug-words)
- [Makefile Targets & Variables](#makefile-targets--variables)
  - [Build & Self-Hosting Targets](#build--self-hosting-targets)
  - [Verification & Demo Targets](#verification--demo-targets)
  - [Test Targets (Native, C99, QEMU, AmigaOS)](#test-targets-native-c99-qemu-amigaos)
  - [Makefile Overridable Variables](#makefile-overridable-variables)

---

## Quick Start

Build the C bootstrap (`build/vtforth_boot`), stage-1 self-hosted compiler (`build/vtforth`), and bit-identical stage-2 compiler (`build/vtforth2`) — pass `OBJ=/path/to/dir` to build completely outside the source tree:

```sh
make
```

Run the interactive REPL, evaluate Forth snippets, or compile standalone binaries:

```sh
# Interactive REPL
./build/vtforth

# Evaluate an expression directly
./build/vtforth -e '6 7 * . CR bye'

# Run a Forth source file and invoke its entry word
./build/vtforth examples.fs -e 'demo-main bye'

# AOT-compile a standalone stripped executable
./build/vtforth --strip --entry demo-main -o build/demo examples.fs
./build/demo
```

---

## Supported Architectures & OS Targets

| Architecture (`--arch`) | Default OS (`--os`) | Cell Width | Endianness | Format / Runtime Notes |
|---|---|---|---|---|
| `amd64` | `linux` | 64-bit | Little | Linux ELF64 (static or `--pie` ASLR), guard pages, `.symtab`, DWARF v4 |
| `i386` | `linux` | 32-bit | Little | Linux ELF32 (static or `--pie` ASLR), guard pages, `.symtab`, DWARF v4 |
| `arm` | `linux` | 32-bit | Little | Linux ELF32 EABI5, ARM state, ARMv7-A with `SDIV`/`UDIV` (static or `--pie` ASLR), guard pages, `.symtab`, DWARF v4 |
| `aarch64` | `linux` | 64-bit | Little | Linux ELF64 (static or `--pie` ASLR), guard pages, Mach-O (`macos`) |
| `aarch64` | `macos` | 64-bit | Little | macOS ARM64 Mach-O (`MH_PIE`, `LC_DYLD_INFO_ONLY`, ad-hoc `LC_CODE_SIGNATURE`, `MAP_JIT`), guard pages |
| `riscv64` | `linux` | 64-bit | Little | Linux ELF64 (static or `--pie` ASLR), guard pages |
| `wasm32` | `wasi` | 64-bit | Little | WebAssembly + WASI Preview 1 (runnable via `node`, `wasmtime`, etc.) |
| `ppc` | `linux` | 32-bit | Big | Linux 32-bit PowerPC ELF32-BE (static or `--pie` ASLR), guard pages |
| `ppc64` | `linux` | 64-bit | Big | Linux 64-bit PowerPC ELFv1 ELF64-BE (OPD function descriptors), guard pages |
| `sparc` | `linux` | 32-bit | Big | Linux 32-bit SPARC V8plus ELF32-BE (static or `--pie` ASLR), guard pages |
| `sparc64` | `linux` | 64-bit | Big | Linux 64-bit SPARC V9 ELF64-BE, guard pages |
| `m68k` | `linux` | 32-bit | Big | Linux Motorola 68000 ELF32-BE, guard pages |
| `m68k` | `amigaos` | 32-bit | Big | AmigaOS Hunk executable (`HUNK_HEADER`/`CODE`/`DATA`/`BSS`/`RELOC32`/`SYMBOL`, `dos.library`, `CacheClearU`) |
| `z80` | `cpm` | 16-bit | Little | CP/M 2.2 `.COM` flat executable loaded at `$0100` (target compiler only; BDOS console I/O) |

**Fault report:** On every Linux target and on macOS, a crash prints the cause (`SIGSEGV`, `SIGFPE`, `SIGBUS`, data/return stack overflow or underflow from the guard pages, or a `--safe-runtime` trap), the program counter, fault address and stack pointers, and a backtrace with word names (`<stripped>` under `--strip`), then exits with 139, 136 or 1. See DESIGN.md, *Fault Report*.

**C99 AOT Backend:** All valid typed/Forth programs can also be compiled to zero-dependency portable C99 via `target-compile-c` / `target-compile-full-c` inside scripts or `-e`.

---

## Calling `vtforth` (CLI Reference)

Syntax:

```sh
vtforth [options] [files...] [-e expr]
```

### Execution Modes

`vtforth` inspects arguments in two passes: first configuring target/compiler flags and output mode, then executing one of:

1. **Interactive REPL** (no `-o`, `--build-self`, `--verify`, files, or `-e`): enters `QUIT`.
2. **AOT Compile Mode** (`-o <file> <source.fs>`): compiles `<source.fs>` starting from `--entry <word>` (default `MAIN`) to a standalone native ELF / Mach-O / WASI / Hunk / firmware binary and exits.
3. **Cross-Target System Build** (`--build-self -o <file>`): compiles the entire VTForth compiler + runtime system (`vtforth.fs`) for the selected `--arch`/`--os`/feature flags to `<file>`.
4. **Script & Immediate Evaluation Mode** (`[files...] [-e expr]` in command-line order): loads each `.fs` file via `INCLUDED` and evaluates each `-e <expr>` string via `EVALUATE` sequentially. Exit explicitly with `bye` when scripting.

### CLI Options

| Option | Description |
|---|---|
| `-o <file>` | Compile the input `.fs` file to a native / WASI / Hunk / firmware output file. |
| `--entry <word>` | Entry word for `-o` AOT output (default: `MAIN`). |
| `--arch <arch>` | Select target architecture (`amd64`, `i386`, `arm`, `aarch64`, `riscv64`, `wasm32`, `ppc`, `ppc64`, `sparc`, `sparc64`, `m68k`, `z80`). Automatically picks the architecture's default OS if `--os` is omitted. |
| `--os <os>` | Select target OS / container format (`linux`, `wasi`, `macos`, `amigaos`, `cpm`). Automatically infers `--arch` if omitted; rejects unsupported `(arch, os)` combinations. |
| `--strict-types` | Require `(: ... )` stack-effect & type signatures on all colon definitions. |
| `--verify` | Generate Why3 verification conditions (`--# pre`/`post`/`invariant`/`variant`) and run `why3 prove -P z3` (when combined with `-o` or files/`-e`). |
| `--no-verify` | Omit the Why3 verifier (`verify.fs`) from `--build-self` or `--full` target images to shrink binary size. |
| `--native-only` | In `--build-self`, compile only the selected `--arch`/`--os` backend(s) and omit foreign architectures and `backend_c.fs`. |
| `--no-posix` | Use the freestanding `os_noposix.fs` OS stub instead of `os_linux.fs` in target builds (for bare-metal / OpenFirmware experiments). |
| `--profile <name>` | Module set for `--build-self` and `--full` images. `full` (default) is the complete system. `firmware` keeps the interactive compiler with one code generator and drops the cross-compiler (`target.fs`), foreign and C backends, the type checker (`types.fs`) and the Why3 verifier, which makes the loaded image about a third smaller (790 KB to 512 KB on `ppc`). A firmware-profile image refuses `-o`. |
| `--firmware` | Emit an experimental coreboot SELF firmware payload (`-o <out>`) plus an external `<out>.debug` ELF with `.symtab`/DWARF symbols. |
| `--strip`, `--release` | Enable tree-shaking and strip unused dictionary words, names, `.symtab`, and DWARF debug sections (`--release` is an alias for `--strip`). |
| `--full` | Include the full compiler, interactive REPL, and dictionary headers inside a `-o` compiled binary (by default `-o` compiles runtime + reachable words only). |
| `--inline <0-3>` | Primitive bodies emitted in place of calls on arm, ppc, ppc64, riscv64, sparc, sparc64 and m68k: `0` none, `1` stack, fetch and arithmetic words, `2` also `SWAP OVER` and the stores, `3` (default) also the comparisons. Applies to `-o`, `--build-self` and the code a compiler compiles at run time. See DESIGN.md, *Primitive Inlining*. |
| `--safe-runtime` | Emit runtime null-pointer (`addr < 4096`) and division-by-zero checks across all native backends, WASI, and C99; automatically omitted on words verified via `--# pre` (`FLG-VERIF`). |
| `--pie` | Emit a position-independent (ASLR/PIE) executable (`ET_DYN` with relative relocations on `amd64`/`aarch64`/`riscv64`/`i386`/`arm`/`ppc`/`sparc`, or `MH_PIE` on `macos`). Refused on `m68k`. |
| `--build-self` | Cross-compile the full VTForth system to `-o <file>` (position-independent with `--pie`). |
| `-e <expr>` | Evaluate `<expr>` in command-line order (repeatable; interleaved with `.fs` file arguments). |
| `-h`, `--help` | Print dynamically registered architectures, OS formats, and CLI options, then exit. |

### Common `vtforth` Examples

```sh
# 1. Cross-compile an AArch64 Linux PIE binary with stripped metadata
./vtforth --arch aarch64 --pie --strip --entry demo-main -o demo_a64 examples.fs

# 2. Cross-compile an AmigaOS m68k Hunk executable
./vtforth --os amigaos --strip --entry demo-main -o demo_amiga examples.fs

# 2b. Cross-compile a 16-bit Z80 CP/M .COM executable (target compiler only)
./vtforth --arch z80 --os cpm --strip --entry demo-main -o demo.com examples.fs

# 3. Cross-compile WebAssembly / WASI and run under Node.js (or wasmtime)
./vtforth --arch wasm32 --os wasi --strip --entry demo-main -o demo.wasm examples.fs
node --input-type=module -e '
  import fs from "fs"; import { WASI } from "node:wasi";
  const wasi = new WASI({ version: "preview1", args: ["demo"], env: {}, preopens: { ".": "." } });
  const mod = await WebAssembly.compile(fs.readFileSync("demo.wasm"));
  process.exit(wasi.start(await WebAssembly.instantiate(mod, wasi.getImportObject())));
'

# 4. Build a minimal self-hosted AmigaOS VTForth without foreign backends or Why3
./vtforth --build-self --no-verify --native-only --arch m68k --os amigaos -o vtforth_amiga

# 4b. Build a small interactive Forth for firmware use (PowerPC, position-independent)
./vtforth --profile firmware --pie --build-self --arch ppc -o vtforth_fw_ppc

# 5. Build a freestanding firmware SELF payload + companion .debug ELF
./vtforth --arch ppc --no-posix --firmware --strip --entry demo-main -o payload.self examples.fs

# 6. Enable runtime traps for unverified code while keeping formally verified words fast
./vtforth --safe-runtime --entry MAIN -o app_safe app.fs

# 7. Type-check and prove formal contracts with Why3 + Z3
./vtforth --strict-types --verify examples.fs -e 'bye'
```

---

## In-Image Compiler, Type, Verification & Debug Words

When running interactively or via `-e`, VTForth exposes direct Forth words for meta-compilation, target switching, C99 emission, formal proofs, and inspection:

| Word | Stack Signature / Usage | Purpose |
|---|---|---|
| `set-target` | `( arch-a arch-u os-a os-u -- )` | Switch target architecture and OS dynamically in memory (e.g. `s" riscv64" s" linux" set-target`). |
| `target-compile` | `( src-a src-u entry-a entry-u out-a out-u -- )` | AOT-compile a `.fs` file's runtime + reachable words to a native binary for the active target. Respects `--strip`, `--safe-runtime`, `--pie`, `--firmware`, etc. |
| `target-compile-full` | `( src-a src-u entry-a entry-u out-a out-u -- )` | Same as `target-compile`, but preserves the full compiler/REPL and all headers (equivalent to `--full`). |
| `target-compile-c` | `( src-a src-u entry-a entry-u out-a out-u -- )` | Emit a standalone portable C99 source file implementing `<entry>` from `<src>` (compile with `cc -std=c99 -O2`). |
| `target-compile-full-c` | `( src-a src-u entry-a entry-u out-a out-u -- )` | Emit a C99 source file containing the full compiler/dictionary. |
| `build-self` | `( out-a out-u -- )` | Compile the full loaded VTForth image (re-running `target.fs` metacompilation) to `<out>` for the current target. |
| `build-self-c` | `( out-a out-u -- )` | Emit C99 source for the full VTForth image. |
| `gen-why3` | `( out-a out-u -- )` | Export Why3 `.mlw` verification conditions (`--# pre`/`post`/`invariant`/`variant`) for all currently defined words, parameterized by the active target's cell width (`BV32`/`cell_min`/`cell_max` on 32-bit targets, `BV64` on 64-bit targets). |
| `prove-why3` | `( -- )` | Export VCs to a temporary `.mlw` file and invoke `why3 prove -P z3`. |
| `>numint` / `numint>` | `(: n:int -- m:numint )` / `(: n:numint -- m:int )` | Zero-cost conversions between wraparound-by-default `int` and non-wrapping `numint` cells (`numint` arithmetic emits `no_add_ovf`/`no_sub_ovf`/`no_mul_ovf`/`no_neg_ovf`/`no_div_ovf` VCs in Why3; multiple `--# pre`/`--# post` lines on a word are conjoined additively). |
| `see` | `see <word>` | Decompile `<word>` from its typed IR / source metadata. |
| `words` | `words` | List defined words in the dictionary. |
| `marker` | `marker <name>` | Create a dictionary checkpoint; executing `<name>` forgets words defined after it. |
| `environment?` | `( a u -- false \| i*x true )` | Forth-2012 environment query (`ADDRESS-UNIT-BITS`, `/COUNTED-STRING`, `FLOORED`, `MAX-INT`, etc.). |

Useful compiler/driver state variables inside Forth scripts: `STRICT-TYPES`, `T-STRIP`, `T-FULL-RT`, `T-SHAKE-VAR`, `SAFE-RUNTIME`, `T-NO-VERIFY`, `T-NATIVE-ONLY`, `T-NO-POSIX`.

---

## Makefile Targets & Variables

Run `make help` at any time for a concise target summary.

### Build & Self-Hosting Targets

| Target | Command / Effect |
|---|---|
| `all` *(default)* | Alias for `selfhost verify-selfhost` — compiles `boot/vtforth_boot.c` (`$(OBJ)/vtforth_boot`), bootstraps `$(OBJ)/vtforth`, builds `$(OBJ)/vtforth2`, and asserts `cmp -s`. *(On macOS `Darwin arm64`, automatically passes `BOOT_TARGET` = `aarch64` / `macos`.)* |
| `selfhost` | Builds `$(STAGE2)` using `$(STAGE1)`. |
| `verify-selfhost` | Verifies that `$(STAGE1)` and `$(STAGE2)` are bit-identical. |
| `clean` | Removes generated binaries and artifacts from `$(OBJ)` (and removes `$(OBJ)` if empty). |
| `help` | Prints available Makefile targets. |

### Verification & Demo Targets

| Target | Command / Effect |
|---|---|
| `why3` | Generates `$(EXAMPLES_MLW)` (`examples.mlw`) and `$(TEST_MLW)` (`tests/test_verify.mlw`). |
| `prove` | Runs `$(WHY3) prove -P $(PROVER)` on `examples.mlw` and `tests/test_verify.mlw`. Requires `why3` + solver (default `z3`). |
| `verify` | Runs `verify-selfhost` followed by `prove`. |
| `demo` | Compiles standalone native binary `$(DEMO_BIN)` from `examples.fs` (`demo-main`). |
| `run-demo` | Builds and executes `$(DEMO_BIN)`. |

### Test Targets (Native, C99, QEMU, AmigaOS)

| Target | Command / Effect |
|---|---|
| `test` | Runs `run-demo` and the full multi-stage test suite `tests/run_tests.sh` (9 stages + PIE/ASLR + cross-target `--build-self` + WASI live execution via `node` + Hunk/Mach-O/ELF structural validation + negative/positive type tests + `--safe-runtime` traps). |
| `test-runtime` | Runs `tests/test_runtime.fs` (`1050+` Forth-2012 core/runtime tests) both JIT-interpreted under `$(STAGE1)` and AOT-compiled natively. |
| `test-types` | Runs positive `STRICT-TYPES` type-checker tests (`tests/test_types_ok.fs`). |
| `test-verify` | Generates `tests/test_verify.mlw` and checks Why3 parameter/sort typing integrity. |
| `test-c` | Compiles `examples.fs` and `tests/test_runtime.fs` to C99 (`target-compile-c`), builds with `$(CC) -std=c99 -O2 -Wall -Wextra -Werror`, and executes both binaries. |
| `test-qemu` | Cross-compiles `examples.fs` (`default`, `strip`) and `tests/test_runtime.fs` (`default`, `strip`, `safe`, plus `pie` on `aarch64`/`riscv64`/`i386`/`ppc`/`sparc`/`arm`) for every architecture in `$(QEMU_ARCHS)` (`aarch64 riscv64 ppc ppc64 sparc sparc64 m68k i386 arm`), running them under `qemu-<arch>` / `qemu-<arch>-static` when present (or failing if `QEMU_REQUIRE=1`), and checks the fault report of each (`tests/fault.sh`). |
| `test-amiga` | Cross-compiles `examples.fs` (`default`, `strip`) and `tests/test_runtime.fs` (`default`, `strip`, `safe`) for `--arch m68k --os amigaos` and executes them under `$(VAMOS)` (skipping cleanly when `vamos` is missing unless `AMIGA_REQUIRE=1`). |
| `test-cpm` | Cross-compiles `examples.fs` (`--arch z80 --os cpm --strip`) to a CP/M `.COM` binary when a CP/M emulator (`$(CPM_EMU)`, `runcpm`, `tnylpo`, `cpm`) is installed (or fails if `CPM_REQUIRE=1`). |

### Makefile Overridable Variables

Any variable can be overridden on the command line (`make VAR=value ...`):

| Variable | Default | Purpose |
|---|---|---|
| `OBJ` | `build` | Output directory for all build, demo, verification, and test artifacts (override e.g. `OBJ=/tmp/vtforth-build` to build outside the repo). |
| `CC` | `cc` | C99 compiler for `boot/vtforth_boot.c` and `test-c` / `tests/run_tests.sh`. |
| `WHY3` | `why3` | Why3 executable used by `prove` and `tests/run_tests.sh`. |
| `PROVER` | `z3` | SMT solver passed to `$(WHY3) prove -P $(PROVER)`. |
| `BOOT_BIN` | `$(OBJ)/vtforth_boot` | Path/name of C bootstrap binary. |
| `STAGE1` | `$(OBJ)/vtforth` | Stage-1 compiler binary. |
| `STAGE2` | `$(OBJ)/vtforth2` | Stage-2 self-hosted compiler binary. |
| `DEMO_BIN` | `$(OBJ)/demo` | Native demo binary name produced by `demo` / `run-demo`. |
| `EXAMPLES_MLW`, `EXAMPLES_C`, `DEMO_C_BIN` | `$(OBJ)/examples.mlw`, `$(OBJ)/examples.c`, `$(OBJ)/demo_c` | Generated verification and C99 demo outputs. |
| `TEST_MLW`, `TEST_BIN`, `TEST_C_SRC`, `TEST_C_BIN` | `$(OBJ)/test_verify.mlw`, `$(OBJ)/test_runtime_bin`, `$(OBJ)/test_runtime.c`, `$(OBJ)/test_runtime_c` | Test artifact paths. |
| `QEMU_ARCHS` | `aarch64 riscv64 ppc ppc64 sparc sparc64 m68k i386 arm` | Space-separated subset or full list of architectures for `test-qemu` (install via `apt-get install qemu-user`). |
| `QEMU_REQUIRE` | `0` | Set `QEMU_REQUIRE=1` to fail `make test-qemu` if any emulator in `QEMU_ARCHS` is missing. |
| `VAMOS` | `vamos` | AmigaOS emulator binary (`pipx install 'amitools[vamos]'`) used by `test-amiga`. |
| `AMIGA_REQUIRE` | `0` | Set `AMIGA_REQUIRE=1` to fail `make test-amiga` if `$(VAMOS)` is missing. |
| `CPM_EMU` | `runcpm` | Preferred CP/M emulator checked by `test-cpm` (`cpmemu` available via `apt-get`). |
| `CPM_REQUIRE` | `0` | Set `CPM_REQUIRE=1` to fail `make test-cpm` if no CP/M emulator is installed. |

Examples:

```sh
# Test a subset of QEMU architectures strictly
make test-qemu QEMU_ARCHS="aarch64 riscv64 m68k" QEMU_REQUIRE=1

# Test AmigaOS Hunk binaries using a custom vamos path and fail if missing
make test-amiga VAMOS=/opt/amitools/bin/vamos AMIGA_REQUIRE=1

# Run full build + local suite + C99 tests + QEMU + Amiga checks
make && make test && make test-runtime && make test-types && make test-verify && make test-c && make test-qemu && make test-amiga
```
