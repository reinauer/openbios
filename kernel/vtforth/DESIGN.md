# VTForth System Design

VTForth (**Verified & Typed Forth**) is a self-hosting 64-bit native Forth system targeting Linux (x86-64, i386, AArch64, 32-bit ARM, RISC-V 64, PowerPC, PowerPC64 ELFv1, SPARC V8, SPARC V9 64, Motorola 68000), macOS AArch64 (Mach-O), WebAssembly/WASI (`wasm32`), and portable C99 ahead-of-time compilation. Its central architectural idea is combining **static stack-effect type checking** and **SMT-backed formal verification (Why3)** directly inside the interactive Forth compilation model, without sacrificing REPL immediacy, `DOES>`/`DEFER`/`CATCH` dynamism, or clean native code generation.

This document assumes familiarity with Forth-2012 semantics and focuses on VTForth's internal design and how its subsystems fit together.

---

## 1. Core Architectural Idea: Typed IR + Dual Metadata

Conventional Forth systems compile straight from source tokens to threaded code or machine bytes, discarding structural boundaries and operand intent as soon as `;` finishes. VTForth keeps the traditional single-pass compiler ergonomics of `:` ... `;`, but emits into a structured 32-byte-per-op **Intermediate Representation (`CUR-IR`)** alongside two optional metadata records attached to the word's dictionary header:

```
  Source (.fs / REPL)
        │
        ├── (: ... )          ──▶ TSIG struct (HDR-TYPE)
        ├── --# pre / post    ──▶ SPEC struct (HDR-SPEC)
        └── word body         ──▶ CUR-IR[] (OP-*, arg1, arg2, loc)
                                        │
                    at ';' / T-FINISH-COLON
          ┌─────────────────────────────┼─────────────────────────────┐
          ▼                             ▼                             ▼
   HOOK-TYPE-CHECK               M-ALLOT Copy                 HOOK-COMPILE-IR
    (TYPE-CHECK-IR)              (HDR-IR, IRLEN)         (<ARCH>-COMPILE-IR-IMPL)
          │                             │                             │
  Abstract stack +              Retained in Meta              Peephole optimize
  unification + sum             region for:                   & lower to native
  type narrowing                - SEE decompilation           machine code / Wasm
  (aborts on mismatch)          - GEN-WHY3-DICT (Why3ML)      (or C99 via backend_c.fs)
                                - backend_c.fs C emission
```

### How Type Checking and Formal Verification Cooperate

Combining a static type checker (`types.fs`) and a deductive verifier (`verify.fs`) solves each subsystem's hardest problem in Forth:

1. **The type checker makes verification tractable and well-defined.**
   - `TYPE-CHECK-IR` guarantees stack-depth balance at every `IF..ELSE..THEN` join, loop-stack invariance across `BEGIN` and `DO`, return-stack hygiene (`R:`), and dead-path safety (`EXIT`/`ABORT`/`AGAIN`) *before* verification runs.
   - `(: ... )` supplies arities, scalar/pointer/bool/user kinds (`int`, `char`, `bool`, `addr`/`ptr[T]`, `TYPE:` opaque types, `MULTI-TYPE:` nominal multi-cell fields), and parameter names (`x:int`) directly in `HDR-TYPE`. `verify.fs` does not need to guess arities or recover from stack underflows; it reads parameter names straight out of `TSIG` to emit `forall` quantifiers and modular callee bindings.
2. **The verifier proves functional properties types cannot express.**
   - Integer range preconditions (`x > i64_min`, `lo <= hi`), division-by-zero safety (`div_nonzero`), 64-bit wraparound vs mathematical equality, bitwise invariants (`bv_and`, `bv_shl`), and heap/byte framing (`mem[p] = old(mem[p]) + 1`).
3. **Clear boundary between the two.**
   - `SYM-RUN-WORD` in `verify.fs` checks `HDR-SPEC`, `HDR-TYPE`, `TSIG-NARMS = 1`, and empty `R:` effects. Words using multi-arm sum types (`-- a true | false`) or explicit return-stack passing (`R:`) are strictly verified by `types.fs` without confusing the straight-line/branching Why3 VC emitter.
   - `verify.fs` sanitizes parameter and output names for Why3ML (lowercasing, rewriting `-` and symbols to safe characters, and escaping reserved keywords such as `end`/`val`/`type` with `_v` via `W3-SANITIZE-ID` and `SUB-MATCH-HYPHEN`, while keeping subtraction expressions like `a-b` intact). Pure compiler helpers across `compat.fs`, `kernel_rt.fs`, and `target.fs` (`CH-UPPER`, `CELL-ALIGN`, `ALIGNED`, `MIN`, `MAX`, `ABS`, `T-GROW-CAP`) carry `--#` contracts alongside user code.

---

## 2. Module Map & Compilation Modes

| File | Role | Key Words / Entry Points |
| :--- | :--- | :--- |
| `vtforth.fs` | Top-level bootstrap loader; wires host `B-*`/`D-*`/`M-*` and `FE-*` hooks depending on `gforth` vs VTForth | `G-RESTORE-B`, `RESTORE-HOST-B` |
| `compat.fs` | Host portability layer isolating `gforth` vs native `vtforth` / `vtforth_boot` differences | `GFORTH?`, `VT-ALLOCATE`, `VT-RESIZE`, `ISTR=`, `STR-PREFIX?`, `CREATE-EXEC-FILE` |
| `frontend.fs` | Shared parameterized frontend (number parsing, `[IF]`/`[ELSE]`/`[THEN]`, `CASE`, shared compile-time IR/spec helpers) | `FE-PARSE-NUM`, `FE-COND-SKIP`, `FE-COMPILE-TOK?`, `FE-DO-TYPE-SIG`, `FE-DO-SPARK` |
| `fault_rt.fs` | Shared fault report for the targets without a native one (arm, aarch64, riscv64, ppc, ppc64, sparc, sparc64, m68k on Linux; aarch64 on macOS): classification, registers and backtrace from the backend's fault record | `FAULT-REPORT`, `FLT-FIND`, `FLT-CLASSIFY` |
| `kernel_rt.fs` | Minimal standalone runtime module (dictionary/IR constants, syscalls, I/O, slab allocator, `CATCH`/`THROW`, `COMPARE`, `XT>HDR`, `>BODY`) | `HDR-*`, `OP-*`, `ALLOCATE`, `FREE`, `RESIZE`, `CATCH`, `THROW` |
| `kernel_core.fs` | Live interpreter/compiler, 3-region `DEFER` emitters, word lists and search order (`CURRENT`, `CONTEXT`, `#ORDER`, `FIND-WORDLIST`, `WORDLIST`), `MARKER`, `ENVIRONMENT?`, `SEE`, `WORDS`, `TYPE:`, `MULTI-TYPE:`, W^X JIT flush/protect, two-pass CLI driver (`-o`, `--entry`, `--arch`, `--os`, `--strict-types`, `--verify`, `--strip`/`--release`, `--full`, `--safe-runtime`, `--pie`, `--build-self`, `--profile`, `--help`), `KC-RUN-PIPE` | `MK-HDR`, `MARKER`, `ENVIRONMENT?`, `INTERPRET`, `REFILL`, `WIRE-SYSTEM-HOOKS`, `MAIN` |
| `backend.fs` | Pluggable `ARCH`/`OS` registries (16-slot tables), `SET-TARGET`, optimizer, x86-64 startup/fault/prim stubs & compiler, 4-segment ELF64 + static-PIE `ET_DYN`/`.rela.dyn` + `.symtab`/DWARF v4 writer | `SET-TARGET`, `OPT-SIMPLIFY`, `AMD64-EMIT-PRIMS-IMPL`, `AMD64-COMPILE-IR-IMPL`, `ELF64-EMIT-SYMTAB`, `ELF64-FINALIZE-IMPL` |
| `backend_aarch64.fs` | Linux/AArch64 backend (`aarch64` / `linux`): A64 encoders, `ADRP`+`ADD` PIE support, 128-bit div/rem, 66 primitives, `ARCH-JIT-FLUSH`, IR/CF/`DOES>` compiler, ELF64 (`e_machine = 183`) | `REG-AARCH64`, `A64-COMPILE-IR-IMPL`, `A64-EMIT-PRIMS-IMPL`, `A64L-SET-LAYOUT` |
| `backend_riscv64.fs` | Linux/RISC-V 64 backend (`riscv64` / `linux`): RV64IM encoders, `RV-LI`/`AUIPC`+`ADDI` PIE support, 128-bit div/rem, 66 primitives, `FENCE.I`, IR compiler, ELF64 (`e_machine = 243`) | `REG-RISCV64`, `RV-COMPILE-IR-IMPL`, `RV-EMIT-PRIMS-IMPL`, `RVL-SET-LAYOUT` |
| `backend_wasm.fs` | WebAssembly/WASI backend (`wasm32` / `wasi`): `.wasm` module emitter, WASI preview1 imports, 64-bit cells in linear memory, `CATCH`/`THROW` | `REG-WASM`, `WASM-COMPILE-IR-IMPL`, `WASM-EMIT-PRIMS-IMPL`, `WASM-FINALIZE-IMPL` |
| `backend_macho.fs` | macOS/AArch64 Mach-O backend (`aarch64` / `macos`): 16 KB aligned segments, `MAP_JIT` (`_pthread_jit_write_protect_np`), `LC_DYLD_INFO_ONLY` `libSystem` binds + `MH_PIE` rebases, SHA-256 `LC_CODE_SIGNATURE` | `REG-MACHO`, `MACHO-EMIT-SYSCALLS-IMPL`, `MACHO-FINALIZE-IMPL`, `MACHO-WRITE-EXEC-IMPL` |
| `backend_be_elf.fs` | Shared big-endian byte-order (`B-BE-*`), in-place `.data`/`.meta` byte-swapper (`BE-SWAP-SEGS`), parameterized BE DWARF v4, `ELF64-BE` & `ELF32-BE` builders (`ELF32-BE` also static-PIE `ET_DYN` with `.rela.dyn`/`.dynamic`), PPC/SPARC/m68k syscall tables | `BE-SWAP-SEGS`, `BE-EMIT-DWARF-LINE`, `ELF64-BE-FINALIZE-IMPL`, `ELF32-BE-FINALIZE-IMPL`, `M68K-EMIT-SYSCALLS-IMPL` |
| `backend_ppc64.fs` | Linux/PPC64 BE backend (`ppc64` / `linux`): ELFv1 OPDs (entry `$20000000`), Power ISA encoders, 128-bit `UDIV128`, 66 primitives, `ARCH-JIT-FLUSH`, ELF64-BE (`e_machine = 21`) | `REG-PPC64`, `P64-COMPILE-IR-IMPL`, `P64-EMIT-PRIMS-IMPL` |
| `backend_ppc.fs` | Linux/PPC32 BE backend (`ppc` / `linux`): native 32-bit cells (`r30=TOS`, `r27=DSP`, `r28=RSP`), `mulhwu` for `UM*`, software 64÷32 `UDIV64` for `UM/MOD`, `--pie` via `r31` load base, ELF32-BE (`e_machine = 20`) | `REG-PPC`, `P32-COMPILE-IR-IMPL`, `P32-EMIT-PRIMS-IMPL` |
| `backend_sparc64.fs` | Linux/SPARC64 BE backend (`sparc64` / `linux`): SPARC V9 encoders, flat `%o7` calls, `%sp` 2047 bias, 128-bit `UDIV128`, delay-slot IR compiler, ELF64-BE (`e_machine = 43`) | `REG-SPARC64`, `S64-COMPILE-IR-IMPL`, `S64-EMIT-PRIMS-IMPL` |
| `backend_sparc.fs` | Linux/SPARC32 BE backend (`sparc` / `linux`): SPARC V8 subset, native 32-bit cells (`%l2=TOS`, `%l0=DSP`, `%l1=RSP`), software 64÷32 `UDIV64`, unbiased `%sp`, `--pie` via `%l7` load base, ELF32-BE (`e_machine = 2`) | `REG-SPARC`, `S32-COMPILE-IR-IMPL`, `S32-EMIT-PRIMS-IMPL` |
| `backend_elf32.fs` | Little-endian ELF32 writer: `ET_EXEC`/`ET_DYN` header, 4 `PT_LOAD` segments, `.symtab`, `.rel.dyn`/`.dynamic` for `--pie`; `.strtab` and DWARF v4 come from the shared `backend_elf.fs` writer with 4-byte addresses | `ELF32-LE-EMIT-HEADER-IMPL`, `ELF32-LE-FINALIZE-IMPL` |
| `backend_i386.fs` | Linux/i386 LE backend (`i386` / `linux`): native 32-bit cells, register stack cache (`EBX`/`EDI`/`EDX`, `EBP=DSP`, `ESI=RSP`), literal folding, `int $80` syscalls, ELF32-LE (`e_machine = 3`) | `REG-I386`, `I386-COMPILE-IR-IMPL`, `I386-EMIT-PRIMS-IMPL` |
| `backend_arm.fs` | Linux/ARM LE backend (`arm` / `linux`): A32 encoders for ARMv7-A with `SDIV`/`UDIV`, native 32-bit cells (`r10=TOS`, `r8=DSP`, `r9=RSP`), software 64÷32 `UDIV64`, `--pie` via `r11` load base, EABI `svc #0` syscalls and `cacheflush`, ELF32-LE (`e_machine = 40`) | `REG-ARM`, `A32-COMPILE-IR-IMPL`, `A32-EMIT-PRIMS-IMPL` |
| `backend_m68k.fs` | Linux/m68k BE backend (`m68k` / `linux`): pure M68000 user-mode encoders, native 32-bit cells (`D7=TOS`, `A6=DSP`, `A5=RSP`), `TRAP #0` (`mmap2`/`cacheflush`), ELF32-BE (`e_machine = 4`) | `REG-M68K`, `M68K-COMPILE-IR-IMPL`, `M68K-EMIT-PRIMS-IMPL` |
| `types.fs` | `(: ... )` signature parser, type unification/subtyping, sum-type branch narrowing, IR abstract interpreter | `PARSE-TYPE-SIG`, `TY-UNIFY`, `APPLY-SIG`, `APPLY-PRIM-SIG?`, `TYPE-CHECK-IR`, `STRICT-TYPES` |
| `verify.fs` | `--#` annotation parser, memory read/write pre-analysis, SPARK-to-Why3ML translator, modular symbolic executor | `PARSE-SPARK-ANN`, `CALLEE-USES-MEM`, `SPARK-TO-WHY3`, `SYM-CALL-COLON`, `SYM-JOIN-BRANCHES`, `GEN-WHY3-DICT` |
| `target.fs` | Arch/OS-agnostic dual-address metacompiler (`T-V>H`), tree shaker/stripper, self-hosting driver | `META-INTERPRET`, `T-FINISH-COLON`, `PREPARE-TARGET-IMAGE`, `BUILD-SELF`, `TARGET-COMPILE` |
| `backend_c.fs` | Portable C99 AOT backend; turns target images + `HDR-IR` into standalone C99 programs | `C-EMIT-INIT-IMAGE`, `C-EMIT-COLON-IR`, `TARGET-COMPILE-C`, `BUILD-SELF-C` |
| `boot/vtforth_boot.c` | Zero-dependency C99 Forth interpreter implementing the subset needed to run `vtforth.fs` and `build-self` | `init_prims`, `interpret_loop`, `run_colon` |

---

## 3. Memory Architecture, Dictionary & Deferred Allocation

### Three-Region 64-Bit Split

Rather than mixing executable machine code, mutable variables, headers, and compiler metadata in one `RWE` dictionary, VTForth separates every compiled binary into four virtual address regions:

```
  Virtual Address     ELF PT_LOAD / Runtime      Contents
  ─────────────────────────────────────────────────────────────────────────────
  $10000000           Code   (PF_R | PF_X)       512B ELF header + EMIT-KERNEL-PRIMS
                                                 + compiled native colon bodies (.text)
  ($14000000)         JIT RX (memfd mirror)      Runtime REPL ':' compilation (W^X safe;
                      JIT RW mapped separately   falls back to anonymous RWE / MAP_JIT)
  $20000000           Data   (PF_R | PF_W)       8 MB mapping: 88B word headers,
                                                 VARIABLE/CREATE/VALUE/DEFER slots, literals
                                                 (plus ELFv1 OPD at +0 on PPC64, .data)
  $30000000           Meta   (PF_R | PF_W)       16 MB mapping ($1000000): word names,
                                                 packed IR streams, variable-length TSIGs, SPEC structs
  $40000000           Stack  (PF_R | PF_W, BSS)  1 MB stack region with 4 KB guard pages
                                                 at $40000000, $40080000, $400FF000:
                                                   T-SP0 = $40080000 (Data stack)
                                                   T-RP0 = $400FF000 (Return stack)
```

Notice three architectural consequences of this split:
- **W^X clean separation**: Static binaries never map code as writable (`ELF` and `ELF32-BE` emit strictly separated `R E` and `RW` `PT_LOAD` segments). At runtime, `INIT-JIT-MEM` creates an anonymous `memfd_create` file on Linux (or `MAP_JIT` with `_pthread_jit_write_protect_np` on macOS) and wraps emission with `HOOK-JIT-PROTECT` / `KC-JIT-FLUSH-FROM` (`IC IVAU`/`DC CVAU`, `FENCE.I`, `dcbst`/`icbi`, `flush`, or `sys_cacheflush` #123 on `m68k`).
- **Decoupled `TO` / `IS` / `>BODY` and PIE relocation (`--pie`)**: `VALUE`, `DEFER`, `VARIABLE`, and `CREATE` store their mutable Data-region vaddr in `HDR-BODY` (`+80`). During metacompilation (`target.fs`), dynamic per-qword bitmaps (`REL-D-BMAP`, `REL-M-BMAP`) track relocatable pointers in `.data`/`.meta`, while `DCELL-D-BMAP` (`B-DCELL-MARK`) tracks every host-endian 64-bit `.data` cell—allowing both static-PIE `ET_DYN` relocation (compact offsets `$0`/`$01000000`/`$02000000`/`$03000000` + `$03800000` `.rela.dyn`/`PT_DYNAMIC`, or Mach-O `MH_PIE` rebase opcodes) and clean host→target endianness conversion (`BE-SWAP-SEGS`).
- **16 MB `.meta` headroom**: With 11 architectures and 5 OS targets (13 `(arch, os)` pairs) linked into the self-hosted compiler, `vtforth` itself holds ~5.86 MB of `.meta` (`0x595ff0` bytes out of `$1000000` `p_memsz`), while `--strip`/`--release` tree shaking omits unused headers and metadata completely for standalone runtime binaries (shrinking `examples.fs` from 280,784 B to 36,864 B on amd64).

### Header and IR Layouts

Every word header in Data space is `HDR-SIZE` (88 bytes), with metadata pointers into Meta space:

| Offset | Field | Meaning |
| :--- | :--- | :--- |
| `0` | `HDR-LINK` | Link vaddr to the previous header in the same word list |
| `8` | `HDR-FLAGS` | Bitmask: `FLG-IMMED` (1), `FLG-PRIM` (2), `FLG-SMUDGE` (4), `FLG-TYPED` (8), `FLG-VERIF` (16), `FLG-DEFER` (32), `FLG-CONST` (64), `FLG-CREATE` (128), `FLG-DOES` (256) |
| `16` | `HDR-XT` | Executable address in Code space (or stub/trampoline) |
| `24` | `HDR-CLEN` | Machine code byte length (used for ELF `.symtab` & `.debug_frame` FDE sizes) |
| `32` | `HDR-IR` | Meta vaddr of packed IR (or constant literal value when `FLG-CONST` is set) |
| `40` | `HDR-IRLEN` | Number of logical IR instructions |
| `48` | `HDR-TYPE` | Meta vaddr of 2024-byte `TSIG` struct |
| `56` | `HDR-SPEC` | Meta vaddr of 32-byte `SPEC` struct (`--# pre`/`post` slices) |
| `64` | `HDR-NLEN` | Word name length |
| `72` | `HDR-NAMEPTR` | Meta vaddr of ASCII word name |
| `80` | `HDR-BODY` | Data vaddr for `CREATE`/`VARIABLE`/`VALUE`/`DEFER` |

Each `CUR-IR` / `T-IR` entry is `IR-SIZE` (32 bytes): `[ op, arg1, arg2, loc ]` (`IR-OP=0`, `IR-ARG1=8`, `IR-ARG2=16`, `IR-LOC=24`), covering `OP-NOP` (0) through `OP-DOES` (23). `IR-LOC` packs `(file_id << 32) | line` for DWARF `.debug_line`, and `IR-ARG2` carries non-zero pointer provenance on relocatable target-address `OP-LIT`s (`[']`, `S"`, `POSTPONE`, `TO`/`IS`, inlined `CREATE`) so `--pie` rebases them and `OPT-SIMPLIFY` skips folding them.

### Word Lists and Search Order

The live dictionary supports Forth-94 word lists with the layout OpenBIOS uses, so `forth/lib/vocabulary.fs` (`vocabulary`, `also`, `only`, `previous`, `definitions`, `get-order`, `set-order`, `search-wordlist`, `order`) runs on top of it:

- A word-list id (`wid`) is the address of a cell holding the list's newest header. `FORTH-WORDLIST` is `LATEST-VAR`, which keeps the `NAME-INDEX` hash index. Other word lists are searched linearly through `HDR-LINK`.
- `WORDLIST` allots `( head next-wid )` and chains the list on `VOC-LINK`, so `XT>HDR` and `>BODY` (`kernel_rt.fs`) find words in every list. A single-cell list made with OpenBIOS's `here 0 ,` is searched and defined into, but `XT>HDR` cannot see its words.
- `CURRENT` holds the wid that receives new definitions (`MK-HDR`), `CONTEXT` holds up to 16 wids (`CONTEXT @` searched first), `#ORDER` how many are in use. `LAST-HDR` is the newest header in any list, for `IMMEDIATE`, `DOES>` and type signatures.
- `FIND-HDR` (the interpreter, `'`, `[']`, `POSTPONE`, `FIND`, `SEE`) follows the search order. `FIND-WORDLIST ( a u wid -- xt true | a u false )` searches one list. Lookups of the kernel's own words (`EXECUTE`, `DROP`, `(DOES>)` and others, used while compiling `CASE`, `ABORT"` or `COMPILE,`) go through `SYS-FIND-HDR` / `FE-FIND-SYS` and search FORTH only, so a word list with its own `DROP` cannot change what the compiler emits.
- `MARKER` restores `HERE`, `CURRENT` and the search order, drops word lists made since, and prunes every remaining list back to the marker. Images start with FORTH alone in the search order and in `CURRENT`, preset by the image builder.
- Not yet covered: the amd64 and i386 fault backtraces only name words in FORTH (the shared report in `fault_rt.fs` searches every list on `VOC-LINK`).

The dictionary saves IR in a target-independent byte stream (`ir.fs`). A tag holds the opcode in bits 0–4. Bits 5–7 indicate the presence of argument one, argument two and a source location delta. Missing values decode to zero. Integers use unsigned LEB128 with ZigZag encoding for argument one and location deltas. Address operands store offsets from the stream base, so moving an image preserves internal references without per-instruction relocations.

`IR-READ` restores the expanded format into reusable scratch buffers. Slot 0 belongs to the inliner, slot 1 to the current consumer and slots 2–13 to recursive verifier calls. A slot remains valid until the next decode into that slot.

### Unified Emission via `DEFER` Space Hooks

All emitters (`backend.fs`, `types.fs`, `verify.fs`) write exclusively through deferred region cursors:
- `B-HERE`, `B-ALLOT`, `B-C,`, `B-VADDR`, `B-V>H` (Code / current output buffer)
- `D-HERE`, `D-ALLOT`, `D-C,`, `D-VADDR` (Data)
- `M-HERE`, `M-ALLOT`, `M-C,`, `M-VADDR` (Meta)

At normal runtime, `WIRE-SYSTEM-HOOKS` points these to `LIVE-C-*` / `LIVE-D-*` / `LIVE-M-*`. During metacompilation (`PREPARE-TARGET-IMAGE`), `T-SET-B-HOOKS` repoints the exact same words at the target allocation buffers (`T-C-*`, `T-D-*`, `T-M-*`, `T-ANY-V>H`). Thus, compiling `(: ... )` or `--# ...` runs identical parser and serializer code whether executing live in the REPL or cross-building an image on disk.

---

## 4. The Static Type System (`types.fs`)

### Signature Syntax & `TSIG` Layout

Type annotations replace or follow standard `(` comments inside `:` definitions—or immediately follow `VARIABLE`, `CREATE`, `VALUE`, `CONSTANT`, or `DEFER` in metacompilation (`META-INTERPRET`):

```forth
: FIND-HDR   (: a:addr u:int -- hdr:addr | 0 ) ... ;
: TY-READ    (: p:ptr['a] -- v:'a ) @ ;
: 2>R        (: 'a 'b -- R: -- 'a 'b ) SWAP >R >R ;
```

Notice `ptr[T]` uses square brackets rather than parentheses so `boot/vtforth_boot.c`'s simple `)`-scanning `p_paren` can ignore `(: ... )` cleanly during bootstrap.

Every signature compiles into a 2024-byte `TSIG` struct containing:
- Input slots (`TSIG-MAX-IN = 24`), up to `TSIG-MAX-ARMS = 4` return arms (`TSIG-MAX-OUT = 12` each), per-arm discriminator tags (`TAG-NONE`, `TAG-TRUE`, `TAG-FALSE`), and return-stack slots (`R: rin -- rout`, up to `TSIG-MAX-ROUT = 4` each).
- Each slot is 24 bytes: `[ tid, name_meta_vaddr, name_len ]`.
- Partitioned type ID space: primitive scalars (`int`, `u64`/`uint`, `bool`, `addr`/`ptr`, `char`, `xt`, `any` = `1..7`), polymorphic variables `'a`..`'z` (`TY-VAR-BASE = 100`), fresh unification variables `[200..500)`, opaque user types `TYPE:` (`TY-USER-BASE = 500..699`), whole multi-cell nominal types `MULTI-TYPE:` (`TY-MULTI-BASE = 700..763`), per-field nominal tags (`TY-FIELD-BASE = 1000 + mid*16 + fidx`), invariant pointers `ptr[T]` (`TY-PTR-BASE = 4096 + tid`), and branch-tag aliases `true`/`false`/`0`.

### Unification, Subtyping, Nominal User Types, and Polymorphism

`APPLY-SIG` calls `INST-TYPE` to instantiate polymorphic `'a`..`'z` variables in the callee's `TSIG` into fresh unification indices (`NEXT-TY-VAR` backed by `TY-SUBST`, bounded strictly below `TY-USER-BASE` so user type IDs never unify as type variables).
- `TY-UNIFY` unifies identical types, binds fresh type variables (`TY-IS-FRESH?`), treats `TY-ANY` as top/gradual wildcard (including relocatable `OP-LIT`s), allows `addr` <-> `ptr[T]` interoperability for generic allocators/memory words (while keeping `ptr[node]`, `ptr[int]`, and `ptr[char]` mutually incompatible), and recurses inside `ptr[T]`.
- `TY-ACCEPT?` checks call inputs and final outputs asymmetrically so scalar `char` widens automatically to `int` (`char <: int`), and `TY-INTCHAR-PAIR?` promotes `(int, char)` branch joins to `int`.
- Typed pointers carry pointee types through memory and bitwise masking ops in `APPLY-PRIM-SIG?`: `@` on `ptr[T]` yields `T`, `!` checks `T` against `ptr[T]`, `+`/`-`/`1+`/`1-`/`CELL+`/`CHAR+` and `ptr int AND` preserve `ptr[T]` (essential for pointer alignment masks), while `TY-IS-USER-PTR?` blocks direct `@`/`!`/`C@`/`C!` on opaque `ptr[TYPE:]` and multi-cell `ptr[MULTI-TYPE:]` pointers.
- `MULTI-TYPE: complex ( re:int im:int )` expands whole-type signature tokens in `(: ... )` into nominal per-field tags (`complex.re`, `complex.im`) compatible with `verify.fs` Why3 scalar modeling, and generates zero-cost (0-IR) `>complex` / `complex>` constructor/destructor words that prevent accidental confusion between `complex`, `dcell`, and raw `int int` while preserving polymorphism across `2DUP`/`2SWAP`/`2OVER`/`>R`/`R>`.

### Sum-Type Narrowing & Control-Flow Snapshots

Multi-arm signatures (e.g., `-- q:int true | false` or `?DUP`'s `-- 'a 'a | 0`) return **both** possible stack layouts without prematurely forcing a single type:

1. When `APPLY-SIG` sees `TSIG-NARMS > 1`, it pushes Arm 0 onto `T-STK`, saves Arm 1 in `SPEND-A1`, records `SPEND-BASE` and `SPEND-TAG` (the stack index of the discriminator flag/0), sets `SPEND-INV` if Arm 0 is tagged `false`/`0` and Arm 1 is tagged `true`, and enables `SPEND-ACT`.
2. Calling `0=` on `SPEND-TAG` flips `SPEND-INV` (`1 SPEND-INV @ -`); calling `0<>` preserves it; any instruction popping `SPEND-TAG` clears `SPEND-ACT`.
3. At `OP-IF` (`TC-DO-IF`), `OP-WHILE` (`TC-DO-WHILE`), or `OP-UNTIL` (`TC-DO-UNTIL`), if `SPEND-ACT` is active and TOS is `SPEND-TAG`, `NARROW-SUM-TO-BRANCHES` strips the tag and assigns the true arm to the fallthrough path and the false arm to the alternate branch snapshot.

Control-flow snapshots live on `TCF-MEM` (104-cell frames capturing data stack, return stack, exit flags, and frame kind: `0=IF`, `1=BEGIN`, `2=WHILE-exit`, `3=DO`). Three non-obvious Forth cases are handled explicitly:
- **`BEGIN .. WHILE .. REPEAT` with multiple or sum-typed `WHILE`s**: `TCF-SET-WHILE-EXIT` searches backward for the enclosing `BEGIN` (`kind=1`) and inserts `WHILE`-exit frames (`kind=2`) underneath active `IF`/`BEGIN` frames so `REPEAT` restores the false-exit stack after the loop even when nested.
- **Unbalanced early-exit paths (`IF ... EXIT THEN`)**: `OP-EXIT` checks `CHECK-FINAL-SIG` immediately and sets `TC-EXITED = -1`; `OP-CALL` to `ABORT`/`BYE` and `OP-AGAIN` set `TC-EXITED = -2`. In `TC-DO-THEN`, if one arm terminated, the join restores only the surviving arm instead of rejecting an apparent stack-depth mismatch.
- **`STRICT-TYPES`**: When `0` (default for interactive compatibility), words without `(: ... )` bypass checking, while *every* typed word—including the entire VTForth compiler itself during `build-self`—is strictly verified at `;` / `T-FINISH-COLON`. When `1` (as in `tests/test_types_ok.fs`), untyped definitions and calls to untyped callees abort compilation. Inherently dynamic/interpret-stack/`IS`-table words (`INTERPRET`, `META-INTERPRET`, `USE-ARCH`, `USE-OS`, `WIRE-SYSTEM-HOOKS`, `S"`, `TO`, `IS`) remain intentionally untyped `( ... )`.

---

## 5. Formal Verification Engine (`verify.fs`)

### `--#` Specifications & Why3ML Semantics

Annotations inside `:` definitions record:
- `--# pre <expr>` / `--# post <expr>`: stored in `HDR-SPEC` and wired into modular caller/callee checks.
- `--# assert <expr>`: emitted inline as `OP-ASSERT`, proving the obligation at that program point and conjoining it into the subsequent path condition.
- `--# invariant` / `--# variant`: parsed into `OP-INV` / `OP-VAR` (preserved in `HDR-IR` for `SEE`, reserved for future loop VC generation).

`GEN-WHY3-DICT` walks the dictionary (`LATEST-VAR` / `SYM-ROOT-HDR`), emits a single `module ForthVCs` prelude, and runs `SYM-RUN-WORD` on each verified word. The prelude models **exact 64-bit machine execution**, not unbounded mathematical integers:
- `int.Int`, `int.ComputerDivision`, `bv.BV64`, and `map.Map`.
- Signed bounds & wraparound predicates: `i64_min`, `i64_max`, `in_i64`, `wrap_u64`, `wrap_i64`, `wrap_u8`.
- Wrapping 64-bit arithmetic (`i64_add`, `i64_sub`, `i64_mul`, `i64_neg`, `i64_div`, `i64_mod`, `u64_div`, `u64_mod_op`) and `BV64` bitwise/shift helpers (`bv_and`, `bv_or`, `bv_xor`, `bv_not`, `bv_shl`, `bv_shr`, `bv_asr1`).
- Division primitives (`/`, `MOD`, `/MOD`, `U/MOD`) automatically emit a `VC_<word>_div_nonzero_<n>` goal whenever the divisor is not statically known to be a non-zero integer constant.

### Two-Map Memory Model & SPARK Translator

Memory is modeled as two functional `map int int` arrays (`mem0` for 64-bit cell accesses `@`/`!`/`+!`/`2@`/`2!`, `cmem0` for 8-bit byte accesses `C@`/`C!`).
- Before symbolic execution, `CALLEE-USES-MEM` / `CALLEE-WRITES-MEM` recursively inspects the word's `HDR-IR` and `HDR-SPEC` (plus transitive callees) to decide `WORD-MEM-MASK`, avoiding unused `forall mem0`/`cmem0` quantifiers on pure words.
- Writes advance SSA map versions via `SYM-UPDATE-MEM` / `SYM-UPDATE-CMEM` (`mem_1`, `cmem_1`, ...) appended to `SYM-LETBUF`.
- `SPARK-TO-WHY3` translates infix SPARK specs (`and` -> `/\`, `or` -> `\/`, `implies` -> `->`, `/=` -> `<>`, `$hex` -> `0xhex`, `mem[expr]` -> `(Map.get mem_k (expr))`, `old(mem[expr])` -> `(Map.get mem0 (expr))`) while substituting formal parameter and output names via `SUB-LOOKUP`.

### Modular Callee Contracts (`SYM-CALL-COLON`)

Rather than inlining callees during symbolic execution, `SYM-CALL-COLON` treats every verified colon call modularly:
1. `FLG-CONST` and `FLG-CREATE` callees push their literal value or `HDR-BODY` vaddr directly.
2. Otherwise `SYM-CALL-COLON` pops `TSIG-NIN` expressions from `CUR-SYM`, maps the callee's parameter names to the caller's argument expressions, and emits a `VC_<caller>_call_pre_<n>` goal proving the callee's `--# pre` under the caller's current path condition (`SYM-PCBUF`).
3. If `CALLEE-WRITES-MEM` indicates cell or byte writes, `SYM-CALL-COLON` havocs `SYM-MEM-ID` / `SYM-CMEM-ID` by introducing a fresh quantified `map int int` (`EXTK-MEM` / `EXTK-CMEM` in `EXT-VARS`).
4. For each `TSIG-NOUT` return value, it allocates a universally quantified `c_<cid>_<i>` (constrained in the VC header to `in_i64`, `0..255` for `TY-CHAR`, or `0/-1` for `TY-BOOL`) and conjoins the callee's translated `--# post` (with `old(...)` bound to pre-call map versions and post-state bound to post-havoc versions) into `SYM-PCBUF`.

### Linear SSA Join-Point Merging (`SYM-JOIN-BRANCHES`)

Naively forking Why3 paths at every `IF` creates $2^k$ VCs across $k$ sequential branches. Instead, `RUN-IF-BRANCHES` merges paths linearly at `OP-THEN`:
- The True and False branches execute against cloned `CUR-SYM` buffers (`VFY-IF-TOP +24` and `+32`).
- If an arm executes `OP-EXIT` (`SYM-EXITED = -1`), its `post` VC is emitted immediately under that branch's path condition, and only the non-exiting arm continues (mirroring `types.fs`).
- When neither arm exits, `SYM-JOIN-BRANCHES` introduces one SSA `let` per differing stack slot or memory map (`let j_k = (if cond then t_expr else f_expr) in`) and updates `SYM-PCBUF` with guarded implications for branch-local assumptions (`((cond) -> (delta_T)) /\ ((not cond) -> (delta_F))`). VC count stays $O(1)$ per assertion/postcondition regardless of branch depth.

---

## 6. Native & C99 Backends and Self-Hosting

### Register Allocation & Native Lowering (`backend.fs`)

On Linux x86-64, VTForth uses a dedicated register convention:
- `RBX`: Cached Top-of-Stack (TOS)
- `RBP`: Forth Data Stack Pointer (grows downward from `T-SP0`; NOS is `[RBP]`)
- `R13`: Forth Return Stack Pointer (grows downward from `T-RP0`; loop `I` is `[R13]`, limit `[R13+8]`)
- `RSP`: Hardware call/return stack exclusively (`CALL`/`RET` and `CATCH`/`THROW` snapshots)

Before code emission, `OPT-SIMPLIFY` runs a fixpoint peephole pass over `OPT-BUF` (constant-folding `+`/`-`/`*`/`AND`/`OR`/`XOR` and unary `1+`/`1-`/`2*`/`NEGATE`, and removing `LIT DROP`, `DUP DROP`, `SWAP SWAP`). `AMD64-COMPILE-IR-IMPL` then lowers IR to machine code using:
- **Literal & stack-op fusion**: `FIND-LIT-FUSE?` merges signed 32-bit `OP-LIT` followed by `+`/`-`/`*`/`AND`/`OR`/`XOR`/`=`/`<`/`>` (emitting shifts for `* 2/4/8`); adjacent `DUP +` and `OVER +` fuse directly.
- **Inline primitives**: `AMD64-EMIT-INLINE?` inlines ~35 core primitives directly into colon bodies, avoiding call overhead.
- **Tail-call optimization**: Non-inlined calls immediately preceding `OP-EXIT` or the end of a definition emit `X-JMP-VADDR` (`E9 rel32`) instead of `CALL` + `RET`.
- **`DOES>` trampolines**: `OP-DOES` pushes the body vaddr, invokes `(DOES>)`, and returns; `(DOES>)` synthesizes a small per-word stub via `HOOK-EMIT-DOES` that pushes `body` and tail-jumps to the defining word's post-`DOES>` target.
- **Debuggability & PIE**: `ELF64-EMIT-SYMTAB` appends `.shstrtab`, `.strtab`, `.symtab`, `.debug_line`, `.debug_abbrev`, `.debug_info`, `.debug_frame`, and 11 ELF section headers after the loadable segments (omitted under `--strip`/`--release`). Passing `--pie` switches x86-64, AArch64, and RISC-V 64 to PC-relative addressing (`RIP`-relative `LEA`, `ADRP`+`ADD`, `AUIPC`+`ADDI`), emits `ET_DYN` static-PIE ELF64 headers with a compact `.rela.dyn`/`PT_DYNAMIC` table + inline `_start` self-relocator, and generates Mach-O `MH_PIE` dyld rebase opcodes on macOS.

### Multi-Target Native & WASI Backends (`SET-TARGET`)

Calling `SET-TARGET ( aa au oa ou -- )` (or `--arch`/`--os` on the CLI, which also supports `--build-self -o <out>`) switches the active compiler hooks between 9 pluggable architectures and 10 OS backends built over `target.fs`'s common 3-region metacompiler (`backend.fs` reserves 16 slots each in `ARCH-REG` and `OS-REG`) and generic `SYS-OPENAT` portability (`kernel_rt.fs`):

- **AArch64 code generation** on macOS and Linux keeps the top cell in X19. Straight-line code can cache the next cell in X9. Before a call or control-flow boundary, the emitter replaces an unconsumed cache move with a stack store. Primitive calls can use direct instructions, and literal arithmetic uses immediate forms or shifts when possible. Signed division by a positive power of two adds a bias to negative dividends so the result rounds toward zero.
- **Linux/AArch64 (`backend_aarch64.fs`, `aarch64` / `linux`)**: Callee-saved stack registers (`X19` = TOS, `X20` = Data SP, `X21` = Return SP, `X22..X25` = syscall dispatch), 128-bit `UM/MOD`/`SM/REM`, range-safe branches (`±128 MB` `X16` fallback), `DC CVAU`/`IC IVAU` JIT flush, `--pie` (`R_AARCH64_RELATIVE`), and 4-segment ELF64 (`e_machine = 183`) with `.symtab`/DWARF.
- **Linux/RISC-V 64 (`backend_riscv64.fs`, `riscv64` / `linux`)**: RV64IM fixed register convention (`S0`/`S1`/`S2` for DSP/RSP/TOS, `S3..S6` for syscall dispatch), 64-bit constant synthesis (`RV64-L0/L1/L2/LIR`), 128-bit division/remainder, `FENCE.I` JIT flush, `--pie` (`R_RISCV_RELATIVE`), and 4-segment ELF64 (`e_machine = 243`) with `.symtab`/DWARF.
- **WebAssembly/WASI (`backend_wasm.fs`, `wasm32` / `wasi`)**: Emits standard `.wasm` binaries running 64-bit Forth cells inside 32-bit WASI linear memory (`$0` stack-pointer global for data/return stacks, `$XT_TO_TBL` binary search for `EXECUTE`/`DEFER`, WASI preview1 imports for `fd_read`/`fd_write`/`fd_close`/`path_open`/`proc_exit`/`args_*`, and runtime heap via `memory.grow`). Structured Wasm `block`/`loop`/`br`/`br_if` control flow handles `IF`, `BEGIN`, `DO`/`+LOOP`/`LEAVE`, and recursive `CATCH`/`THROW`.
- **macOS/AArch64 Mach-O (`backend_macho.fs`, `aarch64` / `macos`)**: Combines `backend_aarch64.fs`'s ARM64 codegen with a Mach-O 64 (`MH_MAGIC_64`, 16 KB aligned `__TEXT`/`__DATA`/`__META`/`__STACK`/`__LINKEDIT`) emitter containing `LC_DYLD_INFO_ONLY` bind opcodes (18 symbols including `_pthread_jit_write_protect_np` for `MAP_JIT` and `_sigaction` for the fault report, plus `MH_PIE` rebases under `--pie`), `LC_SYMTAB`, ARM64 syscall adapters, and an embedded FIPS 180-4 SHA-256 `LC_CODE_SIGNATURE` covering every 4 KB page.

### Big-Endian Backends & 32-Bit Targets (`backend_be_elf.fs`)

Rather than duplicating `HDR` (88B), `IR` (32B), `TSIG` (2024B), `ALLOCATE` (16B slab headers), `types.fs`, and `verify.fs` for big-endian or 32-bit targets, all five big-endian backends compile into the host's normal buffers and convert to big-endian at ELF finalization via `backend_be_elf.fs`:

- **Shared BE Infrastructure (`backend_be_elf.fs`)**: Provides `B-BE-W,`/`B-BE-D,`/`B-BE-,`, width-parameterized BE DWARF v4 emitters (`BE-DF-ADDRSZ` = 4 or 8), `ELF64-BE` and `ELF32-BE` builders (preserving `16 MB` `.meta` `p_memsz`), and in-place `.data`/`.meta` host-endian→big-endian byte-swapping (`BE-SWAP-DATA` over `DCELL-D-BMAP`, plus `BE-SWAP-META` over live `HDR-TYPE`/`HDR-SPEC` ranges so byte strings stay untouched).
- **Native 32-bit Cells on 32-bit Targets**: `ppc`, `sparc` and `m68k` (like `i386` and `arm`) use 4-byte cells and stack slots (`ARCH-CELL-SIZE = 4`). Target headers and data are laid out with target-width cells through the `B-TFLD`/`B-TH@`/`B-T!` accessors, so the same sources, VTForth itself included (`--build-self`), produce 32-bit `ELF32-BE` binaries.
- **Firmware profile (`--profile firmware`)**: `--build-self` and `--full` images normally carry the whole system. The firmware profile implies `--native-only` and `--no-verify`, and also leaves out `target.fs` (cross-compilation and image writing), `backend_c.fs` and `types.fs`. What remains is the interactive compiler: kernel, frontend, IR, optimizer, one code generator and its OS layer. The image's build hooks fall back to `KC-NO-*` stubs, so `-o` and `--build-self` report that no cross-compiler is present, and `KC-NO-TYPE` skips `(: ... )` signatures the way `PARSE-TYPE-SIG` reads them. The ELF writer stays because the OS registration of each Linux target refers to it; on macOS the Mach-O layer also carries the `libSystem` call shims. Loaded size on `ppc` drops from 790 KB (`--native-only --no-verify`) to 512 KB: 273 KB code, 78 KB data, 160 KB meta.
- **Linux/PPC64 (`backend_ppc64.fs`, `ppc64` / `linux`, `e_machine = 21`)**: ELF64-BE ELFv1 ABI with `P64-TOS`/`DSP`/`RSP` in `r14..r16`, 128-bit `P64-EMIT-UDIV128`, `dcbst; sync; icbi; isync` JIT flush, and `e_entry = $20000000` pointing to an ELFv1 Official Procedure Descriptor (OPD) at `.data+0`.
- **Linux/PPC32 (`backend_ppc.fs`, `ppc` / `linux`, `e_machine = 20`)**: ELF32-BE re-using `backend_ppc64.fs` encoders with native 32-bit cells: `r30=TOS`, `r27=DSP`, `r28=RSP`, `mulhwu` for double products and a software 64÷32 `UDIV64` routine. Under `--pie`, `_start` finds its load address with `bcl 20,31,$+4; mflr`, keeps it in `r31`, and applies the image's `R_PPC_RELATIVE` entries itself; `P32-ADDR` then forms every image address as its link-time offset plus `r31`.
- **Linux/SPARC64 (`backend_sparc64.fs`, `sparc64` / `linux`, `e_machine = 43`)**: ELF64-BE SPARC V9 using flat non-windowed `%o7`/`RETL` calls (bypassing register-window spill traps on Forth stacks), `2047`-biased `%sp`, `%l0=DSP`, `%l1=RSP`, `%l2=TOS`, explicit delay-slot filling/NOPs, and `flush` JIT sync.
- **Linux/SPARC32 (`backend_sparc.fs`, `sparc` / `linux`, `e_machine = 2`)**: ELF32-BE SPARC V8 subset re-using `SP-*` encoders with native 32-bit cells (`%l2=TOS`), unbiased `%sp`, `%l0=DSP`, `%l1=RSP`, and V8 `Bicc` branches. Under `--pie`, `_start` finds its load address with `call .+8` (which leaves it in `%o7`), keeps it in `%l7`, and applies the `R_SPARC_RELATIVE` entries itself; `S32-ADDR` forms image addresses as offset plus `%l7`.
- **Linux/i386 (`backend_i386.fs` + `backend_elf32.fs`, `i386` / `linux`, `e_machine = 3`)**: ELF32 little-endian with native 32-bit cells (`1 CELLS` = 4; arithmetic wraps at 32 bits). It ports the AMD64 optimizing code generator: register stack cache over `EBX`/`EDI`/`EDX` with `EAX`/`ECX` as scratch, `EBP=DSP`, `ESI=RSP` (`I`=`[ESI]`, limit=`[ESI+4]`), `ESP` only for `CALL`/`RET`, absolute addressing for slots and literal-address `@`/`!`, and `int $80` syscalls (`SYSCALL6` saves `ESI`/`EBP`). `LSHIFT`/`RSHIFT` by 32 or more yield 0 (x86 masks the count to 5 bits, so it is clamped explicitly). Every immediate is wrapped to 32 bits before an encoding choice, so the i386 build of the compiler and a 64-bit host emit byte-identical images.
  - **`--pie`:** i386 has no PC-relative data addressing, so `X3-ADDR` forms each address with `call $+5; pop r; add r, target-pc`. That covers slots, `DEFER`/`VALUE`/`CREATE`/`DOES>` stubs, string literals and `OP-LIT` address literals (`arg2`<>0). The image therefore has no text relocations. `backend_elf32.fs` emits `ET_DYN`, a read-only `PT_LOAD` holding `.rel.dyn` (`R_386_RELATIVE`, implicit addend) plus `.dynamic` (`DT_REL`/`DT_RELSZ`/`DT_RELENT`), and `PT_DYNAMIC`. `_start` applies the relocations itself, with the count patched in through `B-REL-PATCH-CNT`. Absolute builds are unchanged.
  - **Fault runtime:** the same as AMD64's. `rt_sigaction` installs a cdecl `SIGSEGV`/`SIGFPE` handler with an `rt_sigreturn` restorer. The handler reads `EIP`/`ESP`/`EBP`/`ESI` from the `ucontext` and classifies the fault address against the guard pages: data stack overflow, data stack underflow, return stack overflow or underflow, otherwise `SIGSEGV`. It prints the registers and a backtrace from the hardware stack, resolved through the dictionary (JIT words included, `<stripped>` without names), then exits with 139 or 136. `--safe-runtime` traps use the same report and exit 1. The overflow window also covers the page below the stack base, for hosts such as `qemu-i386` on 16K-page systems that cannot enforce a 4K guard.
  - **Self-hosting:** the cross-built compiler (`--build-self --arch i386`, also with `--pie`) rebuilds itself bit-identically under `qemu-i386`, and its 32-bit cross builds match stage1's. A 32-bit compiler refuses 64-bit targets (`T-CHECK-CELL-WIDTH`). Compile-time constants, folding and image bases such as Mach-O's `$100000000` are host-cell computations, so a narrower host would silently produce wrong 64-bit code.
- **Linux/ARM (`backend_arm.fs` + `backend_elf32.fs`, `arm` / `linux`, `e_machine = 40`)**: ELF32 little-endian, EABI version 5 with the soft-float flag, in ARM (A32) state with native 32-bit cells: `r10=TOS`, `r8=DSP`, `r9=RSP` (`I`=`[r9]`, limit=`[r9+4]`), `LR` saved on the CPU stack by each colon word, and `r12` for calls and jumps beyond the ±32 MB of `BL`/`B`. The code generator has the same shape as ppc's. Constants use `mov`/`mvn` with a rotated immediate where one exists and `movw`/`movt` otherwise, after wrapping to 32 bits, so 32- and 64-bit hosts emit identical images. Comparisons are a `cmp` and two conditional moves; `LSHIFT`/`RSHIFT` clamp counts of 32 or more to 0. `UM*`/`M*` are `UMULL`/`SMULL`, `/`, `MOD`, `/MOD` and `U/MOD` are `SDIV`/`UDIV` with `MLS`, and `UM/MOD`/`SM/REM` use a 64÷32 `UDIV64` routine (`UDIV` when the high word is 0, otherwise 32 shift-and-subtract steps). So the target needs ARMv7-A with the integer divide extension: Cortex-A7/A12/A15/A17, or an ARMv8 core in AArch32 state. Linux EABI syscalls take the number in `r7` and arguments in `r0`-`r5`; `ARCH-JIT-FLUSH` is the `cacheflush` syscall (`$F0002`).
  - **`--pie`:** `_start` reads its own address with `mov r11, pc`, subtracts the link-time value to get the load base in `r11`, and applies the `.rel.dyn` `R_ARM_RELATIVE` entries itself (implicit addend, as on i386, with the count patched into a `movw`/`movt` pair through `B-REL-PATCH-CNT`). `A32-ADDR` forms every image address as its offset plus `r11`, so there are no text relocations.
  - **Self-hosting:** the cross-built compiler (`--build-self --arch arm`, also the firmware profile with `--pie`) passes the Hayes suite under `qemu-arm`, rebuilds itself bit-identically, matches stage1's 32-bit cross builds and refuses 64-bit targets. Faults are reported by the shared fault report (see below).
- **Linux/m68k (`backend_m68k.fs`, `m68k` / `linux`, `e_machine = 4`)**: ELF32-BE using pure M68000 user-mode instruction encoders (no 68020+ extensions), native 32-bit cells (`D7=TOS`), `A6=DSP`, `A5=RSP`, `A7=SP`, software 32×32→64 `UM*`/`M*` and 64÷32 `UM/MOD`/`SM/REM` helpers (the 68000 has no 32-bit `MULU`/`DIVU`), `TRAP #0` Linux syscalls (`mmap2=192`, `cacheflush=123`) with unsigned `>= $FFFFF001` error detection (so high virtual addresses `>= 2 GB` are never misread as negative errnos).
- **AmigaOS (`backend_amiga.fs` + `backend_m68k.fs`, `m68k` / `amigaos`)**: Hunk executables on the no-POSIX OS layer, with `EMIT`, `TYPE` and `KEY` going through dos.library. `OS-MMAP`/`OS-MUNMAP` (and so `ALLOCATE`'s chunks and large blocks) use exec `AllocMem`/`FreeMem` instead of `os_noposix.fs`'s fixed 64 KiB heap. AmigaOS does not reclaim a program's memory, so each block carries a 16-byte header on a list that the exit stub frees.

### Primitive Inlining on the Call-Only Backends (`--inline`)

amd64, i386 and aarch64 inline primitives through their register stack caches. arm, ppc, ppc64, riscv64, sparc, sparc64 and m68k keep TOS in a register but used to call every primitive. Each now emits the bodies of its simple primitives in place of the call, in tiers chosen with `--inline <0-3>` (`INLINE-TIERS`, default 3). The tiers are the same names on every backend, chosen by their length on arm:

| Tier | Primitives | arm body |
|---|---|---|
| 1 | `DUP DROP NIP 2DROP >R R> R@ I J UNLOOP @ C@ W@ L@ + - * 1+ 1- 2* 2/ NEGATE INVERT AND OR XOR 0< CELLS CELL+ CHAR+ CHARS PICK` | 1–2 instructions |
| 2 | `SWAP OVER ! C! W! L! 0= 0<> 0>` | 3 |
| 3 | `= <> < > <= >= U< U>` | 4 |

- **One definition per body:** a backend's `<P>-BODY? ( a u max-tier -- found )` emits the body of a named primitive. The primitive itself is that body and a return (`<P>-INLINE-PRIM`), and `<P>-CALL` uses it for calls from colon words when the header is `FLG-PRIM` (so a redefined `DUP` is called) and the tier is enabled. The `--safe-runtime` checks are emitted first, as before. The table is one word so the optimizer's inlining of the emitter helpers into it (capped at 64 per word) costs about as much as in the old primitive emitter.
- **Literal folding:** `B-FOLD-CAND` (backend.fs) finds a literal without relocation followed by the primitive `+`, `-` or `*`, and the backend emits one instruction for `n +`, `n -` (an add-immediate where `n` fits) and `2^k *` (a shift). This is independent of the tier.
- **Unchanged:** primitives still exist for `'` and `EXECUTE`; wasm32 relies on the engine and z80 on space, and both still call every primitive.

Code size of the firmware-profile compiler (`--build-self --profile firmware`, code segment), relative to the compiler before this change (ppc and sparc carry the tables of their 64-bit backends too):

| Target | `--inline 0` | 1 | 2 | 3 |
|---|---|---|---|---|
| arm | +0.3% | +7.2% | +17.1% | +19.5% |
| ppc | +2.4% | +21.9% | +31.7% | +34.8% |
| ppc64 | +0.2% | +17.9% | +28.3% | +31.6% |
| riscv64 | +0.3% | +14.2% | +24.7% | +27.2% |
| sparc | +2.9% | +8.4% | +13.9% | +16.2% |
| sparc64 | +0.4% | +4.7% | +10.7% | +13.2% |
| m68k | +0.3% | −9.4% | −7.9% | −7.1% |

ppc and riscv64 grow most because a pop is two instructions there (no post-increment load); m68k shrinks because its `jsr` to an absolute address is 6 bytes. Under qemu-user a sieve and a bubble sort run 1.6–2.6× faster at tier 1 and 3.1–13× at tier 3 on these targets, but qemu exaggerates call cost: on hardware with a return-address predictor expect closer to aarch64's 1.3× (its sieve takes 0.32 s with inlining disabled and 0.24 s with it).

### Memory Primitives (`CMOVE`, `CMOVE>`, `FILL`)

Each backend implements the three as primitives; `MOVE`, `ERASE` and `BLANK` are Forth on top of them. The results always match the byte-by-byte ANS definitions, including the pattern a forward `CMOVE` leaves when the destination starts inside the source (`S 1+ S n CMOVE`).

| Target | Copies and fills |
|---|---|
| aarch64 | 32 bytes per iteration (`LDP`/`STP`) once source and destination are equally aligned modulo 8, after a byte loop up to the boundary; bytes otherwise |
| ppc, ppc64, sparc, sparc64, riscv64, arm | four words per iteration once source and destination are equally aligned, after a byte loop up to the word boundary; bytes otherwise (`PPC-M-COPY`, `SP-M-COPY`, `RV-M-COPY`, `A32-M-COPY`, whose blocks are `LDM`/`STM` of four registers) |
| m68k | four `MOVE.L` per iteration when both addresses are even or both odd, after at most one byte; long accesses are only at even addresses, so a plain 68000 is fine |
| amd64, i386 | `rep movsb` / `rep stosb`; `CMOVE>` copies disjoint regions forwards and otherwise goes backwards a cell at a time |
| wasm32 | `memory.copy` / `memory.fill` |
| C99 | `memmove` / `memset` |
| z80 | `LDIR` / `LDDR` |

A block or cell step only runs when the regions are at least that far apart in the copy direction, so every byte it reads is already final; closer overlaps take the byte loop, and `memory.copy`/`memmove` are only used where they agree with the byte loop. Words are only accessed aligned on aarch64, arm and the RISC targets, which keeps the copies safe on cache-inhibited and device memory such as framebuffers, and on aarch64 with the MMU off, where every access is Device memory and a misaligned one faults. `tests/test_runtime.fs` (`RUN-MOVE-TESTS`) checks every source alignment, overlap distances up to 36 bytes in both directions and lengths around the block sizes against byte-by-byte reference definitions, on every target.

### Sized Memory Access (`W@`, `W!`, `L@`, `L!`)

IEEE 1275 code reads and writes 16- and 32-bit quantities, for device registers among others, so each must be a single access of that width. `W@` `W!` `L@` `L!` are primitives on every target: one native-order load or store of 2 or 4 bytes, zero-extended on fetch (`LDRH`/`LDR Wt`, `LDRH`/`LDR` on arm, `LHU`/`LWU`, `LHZ`/`LWZ`, `LDUH`/`LDUW`, `MOVE.W`/`MOVE.L`, `movzx`/32-bit `mov`, `i64.load16_u`/`i64.load32_u`; `memcpy` of 2 or 4 bytes in C). On 32-bit targets `L@` and `L!` are `@` and `!`; z80 has `W@`/`W!` as `@`/`!` and no `L@`/`L!`. They are inlined wherever `C@` is (aarch64 fetches; amd64 and i386 stack-cache code through `SC-FETCH`/`SC-STORE` and `S3-FETCH`/`S3-STORE`, which take an access size), count as dereferences for `--safe` null checks, and type as `( a:addr -- u:int )` and `( u:int a:addr -- )`. The verifier does not model them through its cell and byte memories: a fetch yields an unconstrained value and a store starts fresh versions of both memories, as a call to a word that writes memory does.

`kernel_rt.fs` adds `<W@` (sign-extending) and `UNALIGNED-W@` `UNALIGNED-W!` `UNALIGNED-L@` `UNALIGNED-L!`, native-order access at any address through an aligned cell (`UA-TMP`) and `CMOVE`, so no target issues a misaligned load or store. The rest of OpenBIOS's memory words (`rb@` … `rl!`, `wbflips`, `lbsplit`, `bljoin` and friends) are Forth in its own `bootstrap.fs` and `other.fs` on top of these. `RUN-ACCESS-TESTS` in `tests/test_runtime.fs` checks byte order against `C@`, zero and sign extension, that stores touch only their own bytes, and the unaligned words at offsets 1 to 3.

### Fault Report (`fault_rt.fs`)

Every native Linux target and macOS reports a fault the same way: the fault, the registers, and a backtrace whose frames are resolved through the dictionary, then an exit status of 139 (`SIGSEGV` and stack faults), 136 (`SIGFPE`), 128 + the signal (`SIGBUS`) or 1 (`--safe-runtime` trap):

```
VTForth fault: SIGSEGV (invalid memory access)
  PC=$10000528 Addr=$00000000 SP=$4007FFFC RP=$400FF000
Backtrace:
  #0 @ ($10000528)
  #1 main-segv ($1000253F)
```

The headline is `VTForth fault:` with `data stack overflow`, `data stack underflow`, `return stack overflow`, `return stack underflow`, `SIGFPE (division by zero / arithmetic fault)`, `SIGSEGV (invalid memory access)` or `SIGBUS (misaligned access / bus error)`, or `VTForth trap:` with `division by zero` or `null pointer dereference`. Names print as `<stripped>` in `--strip` images and `<unknown>` outside any word; JIT words of a running compiler are found too. `SP` and `RP` are the data and return stack pointers; the program counter is `RIP`/`EIP` on amd64/i386 and `PC` elsewhere.

amd64 and i386 emit the whole report as native code in their prelude. The other backends emit only the machine-specific parts and share the rest, written in Forth:

- **Fault record:** a 10-cell `FAULT-REC` in the data area (signal or trap code, pc, fault address, data and return stack pointers, CPU stack pointer, link register, the CPU stack pointer at `_start`, the stack region's base, and `FAULT-REPORT`'s xt). The `FAULT-REC` primitive returns its address and `B-FAULT-REC` holds it while the image is built.
- **Startup:** `_start` stores the scan limit and stack base, `mprotect`s the three 4K guard pages (below the data stack, above `SP0`, above `RP0`) and installs one `SA_SIGINFO | SA_RESETHAND` handler for `SIGSEGV`, `SIGBUS` and `SIGFPE` (`_sigaction` through the libSystem adapter on macOS, an ELFv1 function descriptor on ppc64, `rt_sigaction` with a separate restorer argument on sparc).
- **Handler:** copies pc, fault address, the stack registers, the CPU stack pointer and the link register out of the signal frame (`uc_mcontext` on arm, aarch64, riscv64, ppc, ppc64 and m68k, the `pt_regs` after the siginfo on sparc, and `__ss` on macOS), then runs `FAULT-REPORT` with the data and return stacks reset to `SP0` and `RP0`. `--pie` builds reload their base register first where it is not live (arm recomputes `r11`, ppc reloads `r31`).
- **`--safe-runtime` traps:** native entry points that record the call site as the pc, 0 as the address and the caller's stack pointers, and jump to the same code. They are wired as `B-TRAP-DIV0`/`B-TRAP-NULL` (and `INIT-TRAP-*` in a compiler image), so compat.fs's `RT-TRAP-DIV0`/`RT-TRAP-NULL` are only used where no backend entry exists (AmigaOS).
- **Report:** `fault_rt.fs` is loaded after `compat.fs` when the backend has a fault record (not with `--no-posix`). The tree shaker keeps `FAULT-REPORT` as a root, and `FINISH-TARGET-IMAGE` stores its xt into the record through `B-FAULT-XT` before `ARCH-PATCH-TARGET` (relocated under `--pie`); an image without the report exits with 128 + the signal. The report classifies the fault address by its offset into the stack region, with 16K windows so that hosts whose pages are larger than the 4K guards still name the class. The backtrace starts at the pc, adds the link register when it names a different word (a fault in a primitive that called nothing), then scans at most 128 cells of the CPU stack up to the `_start` value for at most 16 return addresses that point into a word, skipping the stack's copy of a link register already shown.

Limits: the return-stack underflow guard at `RP0` is not 16K-aligned, so it is not set on macOS, on sparc64 (8K pages) or under qemu-user on 16K-page hosts; such an underflow reads stack memory instead of faulting. Recursion that exhausts the CPU stack itself cannot be reported (no alternate signal stack), and kills the process with a plain `SIGSEGV`. Only x86 traps an integer division by zero; elsewhere `--safe-runtime` is what catches it. The report costs about 5 KB of code in a stripped arm image (amd64 and i386 about 1 KB).

`tests/fault.sh` builds the faults (`SIGSEGV`, `--strip`, both traps, `--pie`, `SIGFPE` on i386, and the four stack classes) for one target and checks the reports. `make test-qemu` runs it for every architecture, and `run_tests.sh` for the host on AArch64 (macOS or Linux), together with a fault in a JIT word.

### OpenBIOS Embedded Image Backend (`--os openbios`)

`backend_openbios.fs`, `os_openbios.fs`, and `openbios_boot.fs` emit a self-contained, position-independent `VTF1` firmware image for embedding VTForth inside a C host (OpenBIOS) on all nine supported architectures (`aarch64`, `arm`, `riscv64`, `amd64`, `i386`, `ppc`, `ppc64`, `sparc`, `sparc64`).

**Compact PIE Arena Layout (5 MiB, or 6 MiB with 64-bit cells):** `OB-EMIT-HEADER-IMPL` enables `PIE-MODE` and calls `B-SET-PIE-LAYOUT` with compact segment offsets relative to `pie_base`:

| Offset | Size | Segment |
| :--- | :--- | :--- |
| `$000000` | 2 MiB | Code (AOT words, trampolines, and runtime JIT buffer) |
| `$200000` | 1 MiB, or 2 MiB with 64-bit cells | Data (variables, headers, Forth dictionary) |
| `$300000` or `$400000` | 1 MiB | Meta (packed IR and word names) |
| `$400000` or `$500000` | 1 MiB | Stack (`sp0` at `+$080000`, `rp0` at `+$0FF000`) |

The host stores the ends of the regions in `D-END`, `M-END` and `C-END`. `MK-HDR` then throws -8 when a region is full; a value of 0 turns the check off.

**80-Byte `VTF1` Image Header (`OB-HDR-SZ = 80`):** All fields are 32-bit unsigned integers in target byte order (so the magic word `0x56544631` appears on disk as `VTF1` on big-endian targets and `1FTV` on little-endian targets):

| Offset | Field | Meaning |
| :--- | :--- | :--- |
| `+0` | `magic` | `0x56544631` (`'VTF1'` in native target `u32` order) |
| `+4` | `flags` | Bit 0: big-endian, Bit 1: 64-bit cells, Bit 2: PIE (always 1) |
| `+8..+28` | `code_off/size`, `data_off/size`, `meta_off/size` | File offsets and byte sizes of the three image segments (`code_off = 0`, header overlaps the start of the code image) |
| `+32..+36` | `reloc_off`, `reloc_count` | File offset and count of flat `uint32` arena offsets in Data/Meta whose target-cell slots need `+= pie_base` at load time |
| `+40` | `trampoline_off` | Code offset of `vtf_enter_asm(ctx, xt)` |
| `+44` | `init_off` | Code offset of `OB-BOOT-INIT` |
| `+48` | `ctx_slot_off` | Arena offset of `OB-CTX-SLOT` |
| `+52..+60` | `latest_off`, `dp_off`, `meta_dp_off` | Arena offsets of `LATEST-VAR`, `DP`, and `META-DP` |
| `+64..+68` | `forth_off`, `forth_size` | Optional appended Forth source bundle (zeroed by VTForth, filled by pack tools) |
| `+72..+76` | `reserved0`, `reserved1` | Reserved (zero) |

**C-ABI Context Struct (`vtf_ctx`) and Host Callbacks:** The host loader allocates the arena at `pie_base`, copies Code/Data/Meta, applies the `reloc_count` cell relocations (`*(uintptr_t *)(pie_base + off) += pie_base`), populates `vtf_ctx`, and invokes `vtf_enter_asm(ctx, pie_base + init_off)`. Every field in `vtf_ctx` is one target cell (`4` or `8` bytes):

| Cell | Field | Purpose |
| :--- | :--- | :--- |
| `+0` | `tos` | Top-of-stack register cache |
| `+1` | `dsp` | Forth data stack pointer |
| `+2` | `rsp` | Forth return stack pointer |
| `+3` | `pie_base` | Arena load base (loaded into the target's PIE base register by `vtf_enter_asm` on architectures that use one) |
| `+4` | `sp0` | Initial data stack pointer |
| `+5` | `rp0` | Initial return stack pointer (stored into the backend's `RSP0` slot) |
| `+6` | `host_call_c` | C dispatcher `void (*)(uintptr_t cfn)` called by `CALL-C` |
| `+7` | `host_ops` | Pointer to 9-cell callback table (`ob_emit`, `ob_type`, `ob_key`, `ob_keyq`, `ob_alloc`, `ob_free`, `ob_jit_protect`, `ob_jit_flush`, `ob_bye`) returned by `OB-HOST-OPS` |
| `+8` | `jit_start` | Start of writable/executable JIT space after AOT code (returned as `rw rx` by `OB-JIT-INFO`) |
| `+9` | `jit_size` | Byte length of JIT region |

`vtf_enter_asm(ctx, xt)` saves callee-saved registers, records `ctx` in `OB-CTX-SLOT`, loads `pie_base`/`tos`/`dsp`/`rsp`, calls `xt`, and writes `tos`/`dsp`/`rsp` back to `ctx` on return. `CALL-C ( cfn -- )` flushes `tos`/`dsp`/`rsp` to `ctx`, invokes `ctx->host_call_c(cfn)` (preserving C stack alignment, PPC/PPC64 frame back-chains, and PPC64 ELFv2 `r12`), and reloads `tos`/`dsp`/`rsp` so C words can freely `PUSH`/`POP` the shared Forth stack.

### Portable C99 AOT Backend (`backend_c.fs`)

`TARGET-COMPILE-C` and `BUILD-SELF-C` share the exact same front-end metacompiler pass (`PREPARE-TARGET-IMAGE`, `META-RUN-SYSTEM-MODULES`, `T-WIRE-STD-HOOKS`) as native ELF64 builds, then hand the target buffers to `C-EMIT-FILE`:
- Emits `vt_data[]` and `vt_meta[]` initialized by run-length-skipped non-zero segments (`vt_d_segs`, `vt_m_segs`) plus pointer relocation tables (`vt_relocs` for Data/Meta pointers and `vt_xrelocs` for XT function pointers).
- Maps every header in `T-LATEST` to a static C function `w_<id>(void)` compiled directly from `HDR-IR` (`C-EMIT-COLON-IR`), with primitive bodies inlined via `C-EMIT-PRIM-BODY`, software 128-bit `vt_umul64`/`vt_udiv128`/`vt_sdiv128` arithmetic, and `setjmp`/`longjmp` for `CATCH`/`THROW`.
- Produces zero-warning `-std=c99 -O2 -Wall -Wextra -Werror` C99 source.

### Bootstrapping & Dual-Address Metacompilation (`target.fs`)

`target.fs` implements a Tom Zimmer F-PC-style target compiler inside dynamically resized host buffers (`T-CODE-BUF`, `T-DATA-BUF`, `T-META-BUF`) mapped to `OS-IMAGE-BASE` / `OS-DATA-BASE` / `OS-META-BASE` via `T-ANY-V>H`:

```
  boot/vtforth_boot.c (or gforth)
        │  loads vtforth.fs, runs BUILD-SELF
        ▼
    ./vtforth  (stage 1 ELF64)
        │  loads vtforth.fs, runs BUILD-SELF
        ▼
    ./vtforth2 (stage 2 ELF64, bit-identical to stage 1)
```

- `ARCH-EMIT-PRIMS` (`AMD64-EMIT-PRIMS-IMPL`) and `OS-EMIT-SYSCALLS` (`ELF64-EMIT-SYSCALLS-IMPL`) populate target startup stubs, fault runtime, machine primitives, and syscall constants through `TGT-*` builder callbacks (`TGT-MK-PRIM`, `TGT-END-PRIM`, `TGT-MK-CONST`, `TGT-WIRE-HOOK`, `TGT-SET-SLOT`), keeping `target.fs` and `backend_c.fs` free of target ISA/OS constants.
- `META-INTERPRET` shares `frontend.fs` (`FE-*`) with `kernel_core.fs` to compile `kernel_rt.fs`, `compat.fs`, `frontend.fs`, `kernel_core.fs`, `backend.fs`, `types.fs`, `verify.fs` (plus `target.fs` and `backend_c.fs` for `BUILD-SELF`, or a user program for `TARGET-COMPILE`). Each colon word runs through `T-FINISH-COLON`, so **the entire system base and compiler are type-checked on every self-host build**.
- `T-WIRE-STD-HOOKS` invokes `ARCH-WIRE-TARGET` and `OS-WIRE-TARGET` alongside standard `HOOK-*` bindings and patches `INIT-HERE-VAR`, `INIT-META-HERE-VAR`, and `INIT-LATEST-VAR` so the compiled binary wakes up with a live dictionary and JIT ready.

---

## 7. End-to-End Trace: One Word Across All Subsystems

Consider `checked-div` from `tests/test_verify.fs`:

```forth
: checked-div (: a:int b:int -- q:int )
  --# pre  b > 0 and a >= 0
  --# post q = i64_div a b
  / ;
```

1. **Parsing**: `:` creates header `checked-div` in Data space with `FLG-SMUDGE`. `(:` parses `TSIG` (`a:int`, `b:int` -> `q:int`) into Meta space (`HDR-TYPE`). `--#` stores `"b > 0 and a >= 0"` and `"q = i64_div a b"` into `SPEC` (`HDR-SPEC`). `/` appends `OP-CALL` pointing to primitive header `/`.
2. **Type Check (`;`)**: `TYPE-CHECK-IR` seeds `T-STK = [int, int]`, matches primitive `/` (`int int -- int`), and confirms `CHECK-FINAL-SIG` against `[int]`.
3. **Codegen (`;`)**: `CUR-IR` is packed into Meta (`HDR-IR`). `AMD64-COMPILE-IR-IMPL` runs `OPT-SIMPLIFY`, sees `OP-CALL /` at end-of-word, emits tail-call `JMP` (`E9 rel32`) into Code space, sets `HDR-XT`/`HDR-CLEN`, and clears `FLG-SMUDGE`.
4. **Why3 Export (`gen-why3`)**: `SYM-RUN-WORD` reads `TSIG` (`a`, `b`, `q`) and `SPEC`, seeds `CUR-SYM = ["a", "b"]`, records `((b > 0) /\ (a >= 0))` in `SYM-PCBUF`, runs `SYM-CALL-PRIM?` on `/`—emitting `VC_checked_div_div_nonzero_1` (`b <> 0`) and pushing `(i64_div a b)`—and finally emits `VC_checked_div_post_2` checking `let q = (i64_div a b) in (q = i64_div a b)`.

---

## 8. Developer Quick Reference (`Makefile`)

| Command | Action |
| :--- | :--- |
| `make` | Bootstrap stage1 (via `gforth` or `boot/vtforth_boot.c`), compile stage2 (`./vtforth2`), and verify bit-identity (`cmp -s`). |
| `make bootstrap-c` | Force zero-`gforth` bootstrap using `cc -std=c99` on `boot/vtforth_boot.c`. |
| `make why3` | Generate `examples.mlw` and `tests/test_verify.mlw` via `./vtforth ... gen-why3`. |
| `make prove` | Run `why3 prove -P z3` on generated `.mlw` files. |
| `make test` | Run the full automated suite (`tests/run_tests.sh`): bit-identical self-host, `readelf`/`nm`/DWARF `.symtab` & unwind checks, runtime & `--strip` tree-shaking checks, cross-target compilation (`aarch64`, `riscv64`, `i386` and `arm` (run under `qemu-i386`/`qemu-arm` when available), `ppc`, `ppc64`, `sparc`, `sparc64`, `m68k`, `wasm32`/`wasi` executed via `node:wasi`, `macos` Mach-O & SHA-256), C99 AOT runtime tests, guard pages & `--safe-runtime`, `STRICT-TYPES` positive/negative suites (including `TYPE:` and `MULTI-TYPE:`), Why3 VC generation, `MARKER`/`ENVIRONMENT?`, `--pie` ASLR tests, `[XT-SELF]` cross-target `--build-self` across 11 archs/5 OSes, `--verify` source-line reporting, and John Hayes' ANS core suite (`tests/hayes.sh`, all 637 tests must pass; uses OpenBIOS's `../forth/bootstrap/hayes.fs` or `HAYES_FS`, skipped when absent). |
| `make test-c` | Compile `examples.fs` and `tests/test_runtime.fs` via `target-compile-c`, build with `cc -Wall -Wextra -Werror`, and execute. |
| `make test-qemu` | For each target in `QEMU_ARCHS`: cross-compile `examples.fs` and `tests/test_runtime.fs` (`default`, `--strip`, plus `--pie` on `aarch64`/`riscv64`/`i386`/`ppc`/`sparc`/`arm`) and run them under `qemu-*`/`qemu-*-static`, then check each target's fault report (`tests/fault.sh`). With `QEMU_SELFHOST=1` (the default) it also cross-builds the full compiler and a firmware-profile compiler (with `--pie` where supported), smoke-tests both, and runs the Hayes suite on both when `HAYES_FS` exists. Emulators that are not installed are skipped; set `QEMU_REQUIRE=1` to fail instead. `QEMU_DOCKER=<image>` runs missing emulators in a container: on macOS, Homebrew's qemu has no user-mode emulators. |
| `make qemu-docker-image` | Build `vtforth-qemu-user` (Debian plus `qemu-user`) for `QEMU_DOCKER`. |
