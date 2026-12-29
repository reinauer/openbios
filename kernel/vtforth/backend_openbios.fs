\ backend_openbios.fs - OpenBIOS embedded .vtf image OS backend for VTForth
\
\ Copyright (C) 2026 Stefan Reinauer
\
\ Emits a compact, position-independent VTF1 image containing native code,
\ data, meta, and a flat uint32 relocation table, plus per-architecture
\ C <-> VTForth trampoline (OB-TRAMPOLINE) and CALL-C / OB-HOST-OPS /
\ OB-JIT-INFO primitives.

80 CONSTANT OB-HDR-SZ

\ Data has 1 MiB, or 2 MiB with 64-bit cells (see kernel/vtf_image.h).
\ With --small, all of it is 1.5 MiB.
$00000000 CONSTANT OB-CODE-OFF
: OB-DATA-OFF  (: -- n:int ) SMALL-MODE @ IF $000B8000 ELSE $00200000 THEN ;
: OB-DATA-MAX  (: -- n:int )
  SMALL-MODE @ IF $00054000 EXIT THEN
  1 CELLS FE-TFLD 8 = IF $00200000 ELSE $00100000 THEN ;
: OB-META-MAX  (: -- n:int ) SMALL-MODE @ IF $0005A000 ELSE $00100000 THEN ;
: OB-META-OFF  (: -- n:int ) OB-DATA-OFF OB-DATA-MAX + ;
: OB-STACK-OFF (: -- n:int ) OB-META-OFF OB-META-MAX + ;

VARIABLE OB-CTX-SLOT
VARIABLE OB-TRAMP-VA
VARIABLE OB-BUF-START
VARIABLE OB-CODE-SZ
VARIABLE OB-DATA-OFF-F
VARIABLE OB-DATA-SZ-F
VARIABLE OB-META-OFF-F
VARIABLE OB-META-SZ-F
VARIABLE OB-SYM-ROOT
VARIABLE OB-REL-OFF-F
VARIABLE OB-REL-CNT

: OB-NAME-STR (: -- a:addr u:int ) S" openbios" ;

: OB-WIRE-TARGET-IMPL (: -- )
  S" OB-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK ;

: OB-SET-OUTBUF-IMPL (: buf:addr -- ) OB-BUF-START ! ;

: OB-SET-LAYOUT-IMPL (: doff:int dsz:int moff:int msz:int symroot:any -- )
  OB-SYM-ROOT ! OB-META-SZ-F ! OB-META-OFF-F ! OB-DATA-SZ-F ! OB-DATA-OFF-F ! ;

: OB-EMIT-HEADER-IMPL (: buf:addr -- )
  DUP OB-HDR-SZ ERASE DROP
  1 PIE-MODE !
  OB-CODE-OFF OB-DATA-OFF OB-META-OFF OB-STACK-OFF B-SET-PIE-LAYOUT ;

\ Helper to write a 32-bit word in target endianness
: OB-W32! (: val:int addr:addr -- )
  ARCH-BIG-ENDIAN IF B-BE-D! ELSE B-D! THEN ;

: OB-W32, (: val:int -- )
  ARCH-BIG-ENDIAN IF B-BE-D, ELSE B-D, THEN ;

\ ================================================================
\ AArch64 OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================
\ struct vtf_ctx (8-byte cells):
\   +0  tos       +8  dsp       +16 rsp       +24 pie_base
\   +32 sp0       +40 rp0       +48 host_call_c
\   +56 host_ops  +64 jit_start +72 jit_size

[DEFINED] A64M-EMIT-PRIMS-IMPL [IF]
: OB-A64-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(X0 = ctx, X1 = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  A64-STP-LR
  19 20 31 -2 A64-STP-PRE
  21 22 31 -2 A64-STP-PRE
  22 0 A64-MOV-RR                         \ X22 = ctx
  9 OB-CTX-SLOT @ A64-ADDR-RI64
  22 9 0 A64-STR-I                        \ *OB-CTX-SLOT = ctx
  \ Initialize A64M-RSP0-SLOT = ctx->rp0
  9 A64M-RSP0-SLOT @ A64-ADDR-RI64
  10 22 40 A64-LDR-I
  10 9 0 A64-STR-I
  \ Load VM registers from ctx
  A64-TOS 22 0 A64-LDR-I
  A64-DSP 22 8 A64-LDR-I
  A64-RSP 22 16 A64-LDR-I
  \ Call xt (X1)
  1 A64-BLR
  \ Save VM registers back to ctx
  A64-TOS 22 0 A64-STR-I
  A64-DSP 22 8 A64-STR-I
  A64-RSP 22 16 A64-STR-I
  21 22 31 2 A64-LDP-POST
  19 20 31 2 A64-LDP-POST
  A64-LDP-LR
  A64-RET

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  A64-STP-LR
  0 A64-TOS A64-MOV-RR                    \ X0 = cfn
  A64-POP-TOS
  9 OB-CTX-SLOT @ A64-ADDR-RI64
  9 9 0 A64-LDR-I                         \ X9 = ctx
  A64-TOS 9 0 A64-STR-I
  A64-DSP 9 8 A64-STR-I
  A64-RSP 9 16 A64-STR-I
  10 9 48 A64-LDR-I                       \ X10 = ctx->host_call_c
  10 A64-BLR
  9 OB-CTX-SLOT @ A64-ADDR-RI64
  9 9 0 A64-LDR-I                         \ X9 = ctx
  A64-TOS 9 0 A64-LDR-I
  A64-DSP 9 8 A64-LDR-I
  A64-RSP 9 16 A64-LDR-I
  A64-LDP-LR
  A64-RET

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  A64-PUSH-TOS
  9 OB-CTX-SLOT @ A64-ADDR-RI64
  9 9 0 A64-LDR-I
  A64-TOS 9 56 A64-LDR-I                  \ ctx->host_ops
  A64-RET

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  A64-PUSH-TOS
  9 OB-CTX-SLOT @ A64-ADDR-RI64
  9 9 0 A64-LDR-I
  A64-TOS 9 64 A64-LDR-I                  \ ctx->jit_start
  A64-PUSH-TOS
  A64-RET ;
[THEN]

\ ================================================================
\ RISC-V 64 OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================

[DEFINED] RV64-EMIT-PRIMS-IMPL [IF]
: OB-RV64-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(a0=10 = ctx, a1=11 = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  RV-SP RV-SP -48 RV-ADDI
  RV-RA  RV-SP 40 RV-SD
  RV-TOS RV-SP 32 RV-SD
  RV-DSP RV-SP 24 RV-SD
  RV-RSP RV-SP 16 RV-SD
  21     RV-SP 8  RV-SD                   \ save s5 (21)
  21 10 RV-MV                             \ s5 = ctx
  5 OB-CTX-SLOT @ RV-ADDR-RI64
  21 5 0 RV-SD                            \ *OB-CTX-SLOT = ctx
  5 RV64-RSP0-SLOT @ RV-ADDR-RI64
  6 21 40 RV-LD
  6 5 0 RV-SD                             \ *RV64-RSP0-SLOT = ctx->rp0
  RV-TOS 21 0  RV-LD
  RV-DSP 21 8  RV-LD
  RV-RSP 21 16 RV-LD
  RV-RA 11 0 RV-JALR                      \ call xt (a1)
  RV-TOS 21 0  RV-SD
  RV-DSP 21 8  RV-SD
  RV-RSP 21 16 RV-SD
  21     RV-SP 8  RV-LD
  RV-RSP RV-SP 16 RV-LD
  RV-DSP RV-SP 24 RV-LD
  RV-TOS RV-SP 32 RV-LD
  RV-RA  RV-SP 40 RV-LD
  RV-SP RV-SP 48 RV-ADDI
  RV-RET

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  RV-PROLOGUE
  10 RV-TOS RV-MV                         \ a0 = cfn
  RV-POP-TOS
  5 OB-CTX-SLOT @ RV-ADDR-RI64
  5 5 0 RV-LD                             \ t0 = ctx
  RV-TOS 5 0  RV-SD
  RV-DSP 5 8  RV-SD
  RV-RSP 5 16 RV-SD
  6 5 48 RV-LD                            \ t1 = ctx->host_call_c
  RV-RA 6 0 RV-JALR
  5 OB-CTX-SLOT @ RV-ADDR-RI64
  5 5 0 RV-LD
  RV-TOS 5 0  RV-LD
  RV-DSP 5 8  RV-LD
  RV-RSP 5 16 RV-LD
  RV-EPILOGUE
  RV-RET

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  RV-PUSH-TOS
  5 OB-CTX-SLOT @ RV-ADDR-RI64
  5 5 0 RV-LD
  RV-TOS 5 56 RV-LD
  RV-RET

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  RV-PUSH-TOS
  5 OB-CTX-SLOT @ RV-ADDR-RI64
  5 5 0 RV-LD
  RV-TOS 5 64 RV-LD
  RV-PUSH-TOS
  RV-RET ;
[THEN]

\ ================================================================
\ AMD64 OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================

[DEFINED] AMD64-EMIT-PRIMS-IMPL [IF]
: OB-AMD64-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(rdi = ctx, rsi = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  $53 B-C,                                \ push rbx
  $55 B-C,                                \ push rbp
  $41 B-C, $55 B-C,                       \ push r13
  $41 B-C, $56 B-C,                       \ push r14
  $41 B-C, $57 B-C,                       \ push r15
  $48 B-C, $83 B-C, $EC B-C, $10 B-C,     \ sub rsp, 16 (16B align + ctx slot)
  $48 B-C, $89 B-C, $3C B-C, $24 B-C,     \ mov [rsp], rdi (save ctx on stack)
  $49 B-C, $89 B-C, $FF B-C,              \ mov r15, rdi (ctx)
  R-RAX OB-CTX-SLOT @ X-ADDR-RI64
  $4C B-C, $89 B-C, $38 B-C,              \ mov [rax], r15
  R-RAX A64-RSP0-SLOT @ X-ADDR-RI64
  $49 B-C, $8B B-C, $4F B-C, $28 B-C,     \ mov rcx, [r15+40] (rp0)
  $48 B-C, $89 B-C, $08 B-C,              \ mov [rax], rcx
  $49 B-C, $8B B-C, $1F B-C,              \ mov rbx, [r15+0]
  $49 B-C, $8B B-C, $6F B-C, $08 B-C,     \ mov rbp, [r15+8]
  $4D B-C, $8B B-C, $6F B-C, $10 B-C,     \ mov r13, [r15+16]
  $FF B-C, $D6 B-C,                       \ call rsi
  $4C B-C, $8B B-C, $3C B-C, $24 B-C,     \ mov r15, [rsp] (reload ctx!)
  $49 B-C, $89 B-C, $1F B-C,              \ mov [r15+0], rbx
  $49 B-C, $89 B-C, $6F B-C, $08 B-C,     \ mov [r15+8], rbp
  $4D B-C, $89 B-C, $6F B-C, $10 B-C,     \ mov [r15+16], r13
  $48 B-C, $83 B-C, $C4 B-C, $10 B-C,     \ add rsp, 16
  $41 B-C, $5F B-C,                       \ pop r15
  $41 B-C, $5E B-C,                       \ pop r14
  $41 B-C, $5D B-C,                       \ pop r13
  $5D B-C,                                \ pop rbp
  $5B B-C,                                \ pop rbx
  X-RET

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  $41 B-C, $56 B-C,                       \ push r14
  $49 B-C, $89 B-C, $E6 B-C,              \ mov r14, rsp
  $48 B-C, $83 B-C, $E4 B-C, $F0 B-C,     \ and rsp, -16
  $48 B-C, $89 B-C, $DF B-C,              \ mov rdi, rbx (cfn)
  X-POP-TOS
  R-R8 OB-CTX-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $00 B-C,              \ mov r8, [r8]
  $49 B-C, $89 B-C, $18 B-C,              \ mov [r8+0], rbx
  $49 B-C, $89 B-C, $68 B-C, $08 B-C,     \ mov [r8+8], rbp
  $4D B-C, $89 B-C, $68 B-C, $10 B-C,     \ mov [r8+16], r13
  $49 B-C, $8B B-C, $40 B-C, $30 B-C,     \ mov rax, [r8+48]
  $FF B-C, $D0 B-C,                       \ call rax
  R-R8 OB-CTX-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $00 B-C,              \ mov r8, [r8]
  $49 B-C, $8B B-C, $18 B-C,              \ mov rbx, [r8+0]
  $49 B-C, $8B B-C, $68 B-C, $08 B-C,     \ mov rbp, [r8+8]
  $4D B-C, $8B B-C, $68 B-C, $10 B-C,     \ mov r13, [r8+16]
  $4C B-C, $89 B-C, $F4 B-C,              \ mov rsp, r14
  $41 B-C, $5E B-C,                       \ pop r14
  X-RET

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  X-PUSH-TOS
  R-R8 OB-CTX-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $00 B-C,              \ mov r8, [r8]
  $49 B-C, $8B B-C, $58 B-C, $38 B-C,     \ mov rbx, [r8+56]
  X-RET

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  X-PUSH-TOS
  R-R8 OB-CTX-SLOT @ X-ADDR-RI64
  $4D B-C, $8B B-C, $00 B-C,              \ mov r8, [r8]
  $49 B-C, $8B B-C, $58 B-C, $40 B-C,     \ mov rbx, [r8+64]
  X-PUSH-TOS
  X-RET ;
[THEN]

\ ================================================================
\ i386 (x86 32-bit) OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================
\ 32-bit struct vtf_ctx: +0 tos, +4 dsp, +8 rsp, +12 pie_base,
\ +16 sp0, +20 rp0, +24 host_call_c, +28 host_ops, +32 jit_start

[DEFINED] I386-EMIT-PRIMS-IMPL [IF]
: OB-I386-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm([esp+4] = ctx, [esp+8] = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  $53 B-C, $55 B-C, $56 B-C, $57 B-C,     \ push ebx, ebp, esi, edi
  $8B B-C, $7C B-C, $24 B-C, 20 B-C,      \ mov edi, [esp+20] (ctx)
  $8B B-C, $44 B-C, $24 B-C, 24 B-C,      \ mov eax, [esp+24] (xt)
  I3-ECX OB-CTX-SLOT @ X3-ADDR
  I3-EDI I3-ECX 0 X3-STORE                \ *OB-CTX-SLOT = ctx
  I3-ECX I3-RSP0-SLOT @ X3-ADDR
  I3-EDX I3-EDI 20 X3-LOAD                \ edx = ctx->rp0
  I3-EDX I3-ECX 0 X3-STORE
  I3-EBX I3-EDI 0 X3-LOAD
  I3-EBP I3-EDI 4 X3-LOAD
  I3-ESI I3-EDI 8 X3-LOAD
  $FF B-C, $D0 B-C,                       \ call eax
  $8B B-C, $7C B-C, $24 B-C, 20 B-C,      \ mov edi, [esp+20] (reload ctx!)
  I3-EBX I3-EDI 0 X3-STORE
  I3-EBP I3-EDI 4 X3-STORE
  I3-ESI I3-EDI 8 X3-STORE
  $5F B-C, $5E B-C, $5D B-C, $5B B-C,     \ pop edi, esi, ebp, ebx
  X3-RET

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  I3-EAX I3-EBX X3-MOV-RR                 \ eax = cfn
  X3-POP-TOS
  I3-ECX OB-CTX-SLOT @ X3-ADDR
  I3-ECX I3-ECX 0 X3-LOAD                 \ ecx = ctx
  I3-EBX I3-ECX 0 X3-STORE
  I3-EBP I3-ECX 4 X3-STORE
  I3-ESI I3-ECX 8 X3-STORE
  $57 B-C,                                \ push edi
  I3-EDI I3-ESP X3-MOV-RR                 \ edi = saved esp
  $83 B-C, $E4 B-C, $F0 B-C,              \ and esp, -16
  $83 B-C, $EC B-C, $0C B-C,              \ sub esp, 12
  $50 B-C,                                \ push eax (arg0 = cfn)
  I3-EDX I3-ECX 24 X3-LOAD                \ edx = ctx->host_call_c
  $FF B-C, $D2 B-C,                       \ call edx
  I3-ESP I3-EDI X3-MOV-RR                 \ restore esp
  $5F B-C,                                \ pop edi
  I3-ECX OB-CTX-SLOT @ X3-ADDR
  I3-ECX I3-ECX 0 X3-LOAD
  I3-EBX I3-ECX 0 X3-LOAD
  I3-EBP I3-ECX 4 X3-LOAD
  I3-ESI I3-ECX 8 X3-LOAD
  X3-RET

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  X3-PUSH-TOS
  I3-ECX OB-CTX-SLOT @ X3-ADDR
  I3-ECX I3-ECX 0 X3-LOAD
  I3-EBX I3-ECX 28 X3-LOAD
  X3-RET

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  X3-PUSH-TOS
  I3-ECX OB-CTX-SLOT @ X3-ADDR
  I3-ECX I3-ECX 0 X3-LOAD
  I3-EBX I3-ECX 32 X3-LOAD
  X3-PUSH-TOS
  X3-RET ;
[THEN]

\ ================================================================
\ PPC32 OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================

[DEFINED] P32-EMIT-PRIMS-IMPL [IF]
: OB-PPC32-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(r3 = ctx, r4 = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  P-R0 PPC-MFLR
  P-SP P-SP -48 PPC-STWU
  P-R0 P-SP 44 PPC-STW
  P32-DSP  P-SP 16 PPC-STW
  P32-RSP  P-SP 20 PPC-STW
  29       P-SP 24 PPC-STW                \ save r29 (ctx)
  P32-TOS  P-SP 28 PPC-STW
  P32-BASE P-SP 32 PPC-STW
  29 P-R3 PPC-MR                          \ r29 = ctx
  P32-BASE 29 12 PPC-LWZ                  \ r31 = ctx->pie_base
  P-R5 OB-CTX-SLOT @ P32-ADDR
  29 P-R5 0 PPC-STW
  P-R5 P32-RSP0-SLOT @ P32-ADDR
  P-R6 29 20 PPC-LWZ
  P-R6 P-R5 0 PPC-STW
  P32-TOS 29 0 PPC-LWZ
  P32-DSP 29 4 PPC-LWZ
  P32-RSP 29 8 PPC-LWZ
  P-R4 PPC-MTCTR PPC-BCTRL
  P32-TOS 29 0 PPC-STW
  P32-DSP 29 4 PPC-STW
  P32-RSP 29 8 PPC-STW
  P32-BASE P-SP 32 PPC-LWZ
  P32-TOS  P-SP 28 PPC-LWZ
  29       P-SP 24 PPC-LWZ
  P32-RSP  P-SP 20 PPC-LWZ
  P32-DSP  P-SP 16 PPC-LWZ
  P-R0     P-SP 44 PPC-LWZ
  P-R0 PPC-MTLR
  P-SP P-SP 48 PPC-ADDI
  PPC-BLR

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  P-R0 PPC-MFLR
  P-SP P-SP -32 PPC-STWU
  P-R0 P-SP 24 PPC-STW
  P-R3 P32-TOS PPC-MR                     \ r3 = cfn
  P32-POP-TOS
  P-R5 OB-CTX-SLOT @ P32-ADDR
  P-R5 P-R5 0 PPC-LWZ
  P32-TOS P-R5 0 PPC-STW
  P32-DSP P-R5 4 PPC-STW
  P32-RSP P-R5 8 PPC-STW
  P-R6 P-R5 24 PPC-LWZ
  P-R6 PPC-MTCTR PPC-BCTRL
  P-R5 OB-CTX-SLOT @ P32-ADDR
  P-R5 P-R5 0 PPC-LWZ
  P32-TOS P-R5 0 PPC-LWZ
  P32-DSP P-R5 4 PPC-LWZ
  P32-RSP P-R5 8 PPC-LWZ
  P-R0 P-SP 24 PPC-LWZ
  P-R0 PPC-MTLR
  P-SP P-SP 32 PPC-ADDI
  PPC-BLR

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  P32-PUSH-TOS
  P-R5 OB-CTX-SLOT @ P32-ADDR
  P-R5 P-R5 0 PPC-LWZ
  P32-TOS P-R5 28 PPC-LWZ
  PPC-BLR

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  P32-PUSH-TOS
  P-R5 OB-CTX-SLOT @ P32-ADDR
  P-R5 P-R5 0 PPC-LWZ
  P32-TOS P-R5 32 PPC-LWZ
  P32-PUSH-TOS
  PPC-BLR ;
[THEN]

\ ================================================================
\ PPC64 OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================

[DEFINED] P64-EMIT-PRIMS-IMPL [IF]
: OB-PPC64-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(r3 = ctx, r4 = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  P-R0 PPC-MFLR
  P-SP P-SP -96 PPC-STDU
  P-R0     P-SP 88 PPC-STD
  P-TOS    P-SP 48 PPC-STD
  P-DSP    P-SP 56 PPC-STD
  P-RSP    P-SP 64 PPC-STD
  P64-BASE P-SP 72 PPC-STD
  18       P-SP 80 PPC-STD                \ save r18 (ctx)
  18 P-R3 PPC-MR                          \ r18 = ctx
  P64-BASE 18 24 PPC-LD                   \ r17 = ctx->pie_base
  P-R5 OB-CTX-SLOT @ P64-ADDR
  18 P-R5 0 PPC-STD
  P-R5 P64-RSP0-SLOT @ P64-ADDR
  P-R6 18 40 PPC-LD
  P-R6 P-R5 0 PPC-STD
  P-TOS 18 0  PPC-LD
  P-DSP 18 8  PPC-LD
  P-RSP 18 16 PPC-LD
  P-R4 PPC-MTCTR PPC-BCTRL
  P-TOS 18 0  PPC-STD
  P-DSP 18 8  PPC-STD
  P-RSP 18 16 PPC-STD
  18       P-SP 80 PPC-LD
  P64-BASE P-SP 72 PPC-LD
  P-RSP    P-SP 64 PPC-LD
  P-DSP    P-SP 56 PPC-LD
  P-TOS    P-SP 48 PPC-LD
  P-R0     P-SP 88 PPC-LD
  P-R0 PPC-MTLR
  P-SP P-SP 96 PPC-ADDI
  PPC-BLR

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  P-R0 PPC-MFLR
  P-SP P-SP -128 PPC-STDU
  P-R0 P-SP 120 PPC-STD
  P-R3 P-TOS PPC-MR                       \ r3 = cfn
  P64-POP-TOS
  P-R5 OB-CTX-SLOT @ P64-ADDR
  P-R5 P-R5 0 PPC-LD
  P-TOS P-R5 0  PPC-STD
  P-DSP P-R5 8  PPC-STD
  P-RSP P-R5 16 PPC-STD
  P-R6 P-R5 48 PPC-LD
  \ Set r12 = target entry for ELFv2 global entry points; r2 (TOC) is
  \ preserved from vtf_enter_asm.
  12 P-R6 PPC-MR
  P-R6 PPC-MTCTR PPC-BCTRL
  P-R5 OB-CTX-SLOT @ P64-ADDR
  P-R5 P-R5 0 PPC-LD
  P-TOS P-R5 0  PPC-LD
  P-DSP P-R5 8  PPC-LD
  P-RSP P-R5 16 PPC-LD
  P-R0 P-SP 120 PPC-LD
  P-R0 PPC-MTLR
  P-SP P-SP 128 PPC-ADDI
  PPC-BLR

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  P64-PUSH-TOS
  P-R5 OB-CTX-SLOT @ P64-ADDR
  P-R5 P-R5 0 PPC-LD
  P-TOS P-R5 56 PPC-LD
  PPC-BLR

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  P64-PUSH-TOS
  P-R5 OB-CTX-SLOT @ P64-ADDR
  P-R5 P-R5 0 PPC-LD
  P-TOS P-R5 64 PPC-LD
  P64-PUSH-TOS
  PPC-BLR ;
[THEN]

\ ================================================================
\ SPARC32 (V8) OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================

[DEFINED] S32-EMIT-PRIMS-IMPL [IF]
: OB-SPARC32-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(o0->i0 = ctx, o1->i1 = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  $9DE3BFA0 SP-D,                         \ save %sp, -96, %sp
  S32-BASE 24 12 SP-LD                    \ %l7 = ctx->pie_base
  S-G2 OB-CTX-SLOT @ S32-ADDR
  24 S-G2 0 SP-ST                         \ *OB-CTX-SLOT = %i0
  S-G2 S32-RSP0-SLOT @ S32-ADDR
  S-G3 24 20 SP-LD
  S-G3 S-G2 0 SP-ST
  S-TOS 24 0 SP-LD
  S-DSP 24 4 SP-LD
  S-RSP 24 8 SP-LD
  25 S-O7 SP-JMPL SP-NOP                  \ call %i1 (xt)
  S-TOS 24 0 SP-ST
  S-DSP 24 4 SP-ST
  S-RSP 24 8 SP-ST
  $81C7E008 SP-D,                         \ ret
  $81E80000 SP-D,                         \ restore

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  S-SP S-SP -104 SP-ADDI
  S-O7 S-SP 96 SP-ST
  S-O0 S-TOS SP-MV                        \ %o0 = cfn
  S32-POP-TOS
  S-G2 OB-CTX-SLOT @ S32-ADDR
  S-G2 S-G2 0 SP-LD
  S-TOS S-G2 0 SP-ST
  S-DSP S-G2 4 SP-ST
  S-RSP S-G2 8 SP-ST
  S-G3 S-G2 24 SP-LD
  S-G3 S-O7 SP-JMPL SP-NOP
  S-G2 OB-CTX-SLOT @ S32-ADDR
  S-G2 S-G2 0 SP-LD
  S-TOS S-G2 0 SP-LD
  S-DSP S-G2 4 SP-LD
  S-RSP S-G2 8 SP-LD
  S-O7 S-SP 96 SP-LD
  S-SP S-SP 104 SP-ADDI
  SP-RETL

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  S32-PUSH-TOS
  S-G2 OB-CTX-SLOT @ S32-ADDR
  S-G2 S-G2 0 SP-LD
  S-TOS S-G2 28 SP-LD
  SP-RETL

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  S32-PUSH-TOS
  S-G2 OB-CTX-SLOT @ S32-ADDR
  S-G2 S-G2 0 SP-LD
  S-TOS S-G2 32 SP-LD
  S32-PUSH-TOS
  SP-RETL ;
[THEN]

\ ================================================================
\ SPARC64 (V9) OpenBIOS C-ABI Trampoline & Host Primitives
\ ================================================================

[DEFINED] S64-EMIT-PRIMS-IMPL [IF]
: OB-SPARC64-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(o0->i0 = ctx, o1->i1 = xt)
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  $9DE3BF50 SP-D,                         \ save %sp, -176, %sp
  S64-BASE 24 24 SP-LDX                   \ %l3 = ctx->pie_base
  S-G2 OB-CTX-SLOT @ S64-ADDR
  24 S-G2 0 SP-STX
  S-G2 S64-RSP0-SLOT @ S64-ADDR
  S-G3 24 40 SP-LDX
  S-G3 S-G2 0 SP-STX
  S-TOS 24 0  SP-LDX
  S-DSP 24 8  SP-LDX
  S-RSP 24 16 SP-LDX
  25 S-O7 SP-JMPL SP-NOP                  \ call %i1 (xt)
  S-TOS 24 0  SP-STX
  S-DSP 24 8  SP-STX
  S-RSP 24 16 SP-STX
  $81C7E008 SP-D,                         \ ret
  $81E80000 SP-D,                         \ restore

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  S-SP S-SP -192 SP-ADDI
  S-O7 S-SP S64-BIAS 184 + SP-STX
  S-O0 S-TOS SP-MV
  S64-POP-TOS
  S-G2 OB-CTX-SLOT @ S64-ADDR
  S-G2 S-G2 0 SP-LDX
  S-TOS S-G2 0  SP-STX
  S-DSP S-G2 8  SP-STX
  S-RSP S-G2 16 SP-STX
  S-G3 S-G2 48 SP-LDX
  S-G3 S-O7 SP-JMPL SP-NOP
  S-G2 OB-CTX-SLOT @ S64-ADDR
  S-G2 S-G2 0 SP-LDX
  S-TOS S-G2 0  SP-LDX
  S-DSP S-G2 8  SP-LDX
  S-RSP S-G2 16 SP-LDX
  S-O7 S-SP S64-BIAS 184 + SP-LDX
  S-SP S-SP 192 SP-ADDI
  SP-RETL

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  S64-PUSH-TOS
  S-G2 OB-CTX-SLOT @ S64-ADDR
  S-G2 S-G2 0 SP-LDX
  S-TOS S-G2 56 SP-LDX
  SP-RETL

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  S64-PUSH-TOS
  S-G2 OB-CTX-SLOT @ S64-ADDR
  S-G2 S-G2 0 SP-LDX
  S-TOS S-G2 64 SP-LDX
  S64-PUSH-TOS
  SP-RETL ;
[THEN]

\ ================================================================
\ ARM 32-bit (A32, ARMv7-A) OpenBIOS C-ABI Trampoline & Primitives
\ ================================================================
\ 32-bit struct vtf_ctx: +0 tos, +4 dsp, +8 rsp, +12 pie_base,
\ +16 sp0, +20 rp0, +24 host_call_c, +28 host_ops, +32 jit_start

[DEFINED] A32-EMIT-PRIMS-IMPL [IF]
: OB-ARM-EMIT-SYSCALLS (: -- )
  D-ALIGN
  D-HERE D-VADDR OB-CTX-SLOT !  0 D-,

  \ vtf_enter_asm(r0 = ctx, r1 = xt)
  \ Note: backend_arm.fs uses r0..r7 as scratch, so keep ctx on [sp, #0]
  \ across the call to xt and reload it afterwards!
  B-ALIGN
  B-HERE B-VADDR OB-TRAMP-VA !
  A32-SP $4FF1 A32-STMDB!                 \ push {r0, r4-r11, lr} (40B, 8B-aligned)
  A32-BASE 0 12 A32-LDR                   \ r11 = ctx->pie_base
  2 OB-CTX-SLOT @ A32-ADDR
  0 2 0 A32-STR                           \ *OB-CTX-SLOT = ctx
  2 A32-RSP0-SLOT @ A32-ADDR
  3 0 20 A32-LDR                          \ r3 = ctx->rp0
  3 2 0 A32-STR                           \ *A32-RSP0-SLOT = ctx->rp0
  A32-TOS 0 0 A32-LDR
  A32-DSP 0 4 A32-LDR
  A32-RSP 0 8 A32-LDR
  1 A32-BLX                               \ call xt (r1)
  4 A32-SP 0 A32-LDR                      \ reload ctx from [sp, #0]
  A32-TOS 4 0 A32-STR
  A32-DSP 4 4 A32-STR
  A32-RSP 4 8 A32-STR
  A32-SP $4FF1 A32-LDMIA!                 \ pop {r0, r4-r11, lr}
  A32-RET

  \ CALL-C ( cfn -- )
  S" CALL-C" TGT-MK-PRIM
  A32-SP $4010 A32-STMDB!                 \ push {r4, lr}
  4 A32-SP A32-MOV                        \ r4 = saved sp
  A32-SP A32-SP 7 $01C00000 A32-RRI       \ bic sp, sp, #7 (8B AAPCS align)
  0 A32-TOS A32-MOV                       \ r0 = cfn
  A32-POP-TOS
  2 OB-CTX-SLOT @ A32-ADDR
  2 2 0 A32-LDR                           \ r2 = ctx
  A32-TOS 2 0 A32-STR
  A32-DSP 2 4 A32-STR
  A32-RSP 2 8 A32-STR
  3 2 24 A32-LDR                          \ r3 = ctx->host_call_c
  3 A32-BLX
  2 OB-CTX-SLOT @ A32-ADDR
  2 2 0 A32-LDR                           \ r2 = ctx
  A32-TOS 2 0 A32-LDR
  A32-DSP 2 4 A32-LDR
  A32-RSP 2 8 A32-LDR
  A32-SP 4 A32-MOV                        \ restore sp
  A32-SP $4010 A32-LDMIA!                 \ pop {r4, lr}
  A32-RET

  \ OB-HOST-OPS ( -- ops )
  S" OB-HOST-OPS" TGT-MK-PRIM
  A32-PUSH-TOS
  2 OB-CTX-SLOT @ A32-ADDR
  2 2 0 A32-LDR
  A32-TOS 2 28 A32-LDR                    \ ctx->host_ops
  A32-RET

  \ OB-JIT-INFO ( -- rw rx )
  S" OB-JIT-INFO" TGT-MK-PRIM
  A32-PUSH-TOS
  2 OB-CTX-SLOT @ A32-ADDR
  2 2 0 A32-LDR
  A32-TOS 2 32 A32-LDR                    \ ctx->jit_start
  A32-PUSH-TOS
  A32-RET ;
[THEN]

\ ================================================================
\ Relocator & VTF1 Image Finalizer
\ ================================================================

VARIABLE OBR-SEG-OFF
VARIABLE OBR-SEG-SZ
VARIABLE OBR-PIE-OFF
VARIABLE OBR-CSHIFT

: OB-REL-SCAN (: bmap:addr bits:int seg-off:int seg-sz:int pie-off:int -- )
  OBR-PIE-OFF ! OBR-SEG-SZ ! OBR-SEG-OFF !
  ARCH-CELL-SIZE 4 = IF 2 ELSE 3 THEN OBR-CSHIFT !
  0 ?DO
    I OBR-CSHIFT @ LSHIFT OBR-SEG-SZ @ < IF
      DUP I B-BMAP-SET? IF
        OB-BUF-START @ OBR-SEG-OFF @ + I OBR-CSHIFT @ LSHIFT +
        DUP B-TU@
        DUP 0<> OVER B-IS-TGT-VA? AND IF
          PIE-VA
          SWAP B-T!
          OBR-PIE-OFF @ I OBR-CSHIFT @ LSHIFT + OB-W32,
          1 OB-REL-CNT +!
        ELSE 2DROP THEN
      THEN
    THEN
  LOOP DROP ;

\ Look up a target word's header in the staged data/meta buffers (before BE swap)
VARIABLE OBF-A
VARIABLE OBF-U
: OB-STAGE-V>H (: va:any -- ha:addr )
  DUP OS-META-BASE >= OVER OS-META-BASE $1000000 + < AND IF
    OS-META-BASE - OB-BUF-START @ OB-META-OFF-F @ + + EXIT
  THEN
  DUP OS-DATA-BASE >= OVER OS-DATA-BASE $1000000 + < AND IF
    OS-DATA-BASE - OB-BUF-START @ OB-DATA-OFF-F @ + + EXIT
  THEN
  OS-IMAGE-BASE - OB-BUF-START @ + ;

: OB-FIND-STAGED-HDR (: na:addr nu:int -- hdr-va:any | 0 )
  OBF-U ! OBF-A !
  OB-SYM-ROOT @
  BEGIN ?DUP WHILE
    DUP OB-STAGE-V>H >R
    R@ HDR-NAMEPTR B-TFLD + B-TU@
    DUP 0<> IF
      OB-STAGE-V>H R@ HDR-NLEN B-TFLD + B-TU@
      OBF-A @ OBF-U @ ISTR= IF R> DROP EXIT THEN
    ELSE DROP THEN
    DROP R> HDR-LINK B-TFLD + B-TU@
  REPEAT 0 ;

: OB-HDR-BODY-OFF (: na:addr nu:int -- off:int )
  OB-FIND-STAGED-HDR ?DUP 0= IF 0 EXIT THEN
  OB-STAGE-V>H HDR-BODY B-TFLD + B-TU@ PIE-VA ;

: OB-HDR-XT-OFF (: na:addr nu:int -- off:int )
  OB-FIND-STAGED-HDR ?DUP 0= IF 0 EXIT THEN
  OB-STAGE-V>H HDR-XT B-TFLD + B-TU@ PIE-VA ;

VARIABLE OB-INIT-OFF
VARIABLE OB-LATEST-OFF
VARIABLE OB-DP-OFF
VARIABLE OB-METADP-OFF

: OB-WRITE-FILE-IMPL (: buf:addr len:int na:addr nu:int -- ior:int )
  W/O CREATE-FILE ?DUP IF >R DROP 2DROP R> EXIT THEN
  >R R@ WRITE-FILE ?DUP IF R> CLOSE-FILE DROP EXIT THEN
  R> CLOSE-FILE ;

: OB-FINALIZE-IMPL (: buf:addr entry:any csz:int msz:int -- filesz:int )
  DROP OB-CODE-SZ ! DROP OB-BUF-START !

  \ Look up key entry points & variable offsets BEFORE converting pointers
  S" OB-BOOT-INIT" OB-HDR-XT-OFF   OB-INIT-OFF !
  S" LATEST-VAR"   OB-HDR-BODY-OFF OB-LATEST-OFF !
  S" DP"           OB-HDR-BODY-OFF OB-DP-OFF !
  S" META-DP"      OB-HDR-BODY-OFF OB-METADP-OFF !

  \ Align relocation table to 4 bytes after Meta
  BEGIN B-HERE OB-BUF-START @ - 3 AND 0<> WHILE 0 B-C, REPEAT
  B-HERE OB-BUF-START @ - OB-REL-OFF-F !
  0 OB-REL-CNT !

  REL-D-BMAP @ ?DUP IF
    REL-D-BITS @ OB-DATA-OFF-F @ OB-DATA-SZ-F @ OB-DATA-OFF OB-REL-SCAN
  THEN
  REL-M-BMAP @ ?DUP IF
    REL-M-BITS @ OB-META-OFF-F @ OB-META-SZ-F @ OB-META-OFF OB-REL-SCAN
  THEN

  \ Convert staged data/meta to big-endian if target is big-endian
  ARCH-BIG-ENDIAN IF
    OB-BUF-START @  B-STG-BUF !
    OB-CODE-SZ @    B-STG-CSZ !
    OB-DATA-OFF-F @ B-STG-DOFF !
    OB-DATA-SZ-F @  B-STG-DSZ !
    OB-META-OFF-F @ B-STG-MOFF !
    OB-META-SZ-F @  B-STG-MSZ !
    OB-SYM-ROOT @   SYM-ROOT-HDR !
    BE-SWAP-SEGS
    0 SYM-ROOT-HDR !
  THEN

  \ Populate 80-byte VTF1 header at buf+0 in target endianness
  \ (on disk the magic bytes are 'VTF1' on big-endian, '1FTV' on little-endian).
  OB-BUF-START @ >R
  $56544631                                 R@ 0  + OB-W32!  \ magic 'VTF1'
  4 ARCH-CELL-SIZE 8 = IF 2 OR THEN
    ARCH-BIG-ENDIAN IF 1 OR THEN            R@ 4  + OB-W32!  \ flags
  0                                         R@ 8  + OB-W32!  \ code_off
  OB-CODE-SZ @                              R@ 12 + OB-W32!  \ code_size
  OB-DATA-OFF-F @                           R@ 16 + OB-W32!  \ data_off
  OB-DATA-SZ-F @                            R@ 20 + OB-W32!  \ data_size
  OB-META-OFF-F @                           R@ 24 + OB-W32!  \ meta_off
  OB-META-SZ-F @                            R@ 28 + OB-W32!  \ meta_size
  OB-REL-OFF-F @                            R@ 32 + OB-W32!  \ reloc_off
  OB-REL-CNT @                              R@ 36 + OB-W32!  \ reloc_count
  OB-TRAMP-VA @ PIE-VA                      R@ 40 + OB-W32!  \ trampoline_off
  OB-INIT-OFF @                             R@ 44 + OB-W32!  \ init_off
  OB-CTX-SLOT @ PIE-VA                      R@ 48 + OB-W32!  \ ctx_slot_off
  OB-LATEST-OFF @                           R@ 52 + OB-W32!  \ latest_off
  OB-DP-OFF @                               R@ 56 + OB-W32!  \ dp_off
  OB-METADP-OFF @                           R@ 60 + OB-W32!  \ meta_dp_off
  0                                         R@ 64 + OB-W32!  \ forth_off
  0                                         R@ 68 + OB-W32!  \ forth_size
  0                                         R@ 72 + OB-W32!  \ reserved0
  0                                         R> 76 + OB-W32!  \ reserved1

  B-RESET-PIE-LAYOUT
  B-HERE OB-BUF-START @ - ;

: REG-OPENBIOS (: -- )
[DEFINED] A64M-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-A64-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" aarch64" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] RV64-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-RV64-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" riscv64" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] AMD64-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-AMD64-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" amd64" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] I386-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-I386-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" i386" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] P32-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-PPC32-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" ppc" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] P64-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-PPC64-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" ppc64" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] S32-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-SPARC32-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" sparc" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] S64-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-SPARC64-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" sparc64" S" openbios" REGISTER-OS DROP
[THEN]
[DEFINED] A32-EMIT-PRIMS-IMPL [IF]
  ['] OB-WIRE-TARGET-IMPL
  ['] OB-SET-OUTBUF-IMPL
  ['] OB-SET-LAYOUT-IMPL
  ['] OB-ARM-EMIT-SYSCALLS
  ['] OB-WRITE-FILE-IMPL
  ['] OB-FINALIZE-IMPL
  ['] OB-EMIT-HEADER-IMPL
  OB-HDR-SZ $40000000 $30000000 $20000000 $10000000
  S" arm" S" openbios" REGISTER-OS DROP
[THEN] ;
