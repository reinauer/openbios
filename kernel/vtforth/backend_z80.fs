\ backend_z80.fs - Zilog Z80 16-bit Backend & CP/M .COM Executable Writer
\ Target-compiler only (ARCH-CELL-SIZE = 2, little-endian).
\
\ Register map (Z80 + Forth VM):
\   HL     : TOS (16-bit Top-of-Stack)
\   SP     : Hardware stack = Forth Return Stack (RS), initialized from ($0006)
\   IX     : Data Stack Pointer (DSP), grows downward below 1024-byte RS region
\   DE, BC : scratch registers
\   AF     : scratch / condition flags

$0100 CONSTANT Z80-CODE-BASE
$5000 CONSTANT Z80-DATA-BASE
$9000 CONSTANT Z80-META-BASE
$F000 CONSTANT Z80-STACK-BASE
0     CONSTANT Z80-HDR-SZ
$FE00 CONSTANT Z80-TPA-MAX

\ ================================================================
\ Dynamic code-relocation tracker (16-bit data/meta address slots in code)
\ ================================================================

VARIABLE Z80-CREL-PTR
VARIABLE Z80-CREL-CAP
VARIABLE Z80-CREL-CNT

: Z80-CREL-INIT (: -- )
  Z80-CREL-PTR @ 0= IF
    512 Z80-CREL-CAP !
    512 CELLS VT-ALLOCATE DROP Z80-CREL-PTR !
  THEN ;

: Z80-CREL-TRIM (: limit:any -- )
  Z80-CREL-PTR @ 0= IF DROP EXIT THEN
  BEGIN Z80-CREL-CNT @ 0> WHILE
    Z80-CREL-PTR @ Z80-CREL-CNT @ 1- CELLS + @ OVER >= WHILE
    -1 Z80-CREL-CNT +!
  REPEAT THEN DROP ;

: Z80-CREL-ADD (: code-off:any -- )
  ARCH-NAME S" z80" ISTR= 0= IF DROP EXIT THEN
  Z80-CREL-INIT
  DUP Z80-CREL-TRIM
  Z80-CREL-CNT @ Z80-CREL-CAP @ >= IF
    Z80-CREL-CAP @ 2* DUP Z80-CREL-CAP !
    CELLS Z80-CREL-PTR @ SWAP VT-RESIZE DROP Z80-CREL-PTR !
  THEN
  Z80-CREL-PTR @ Z80-CREL-CNT @ CELLS + !
  1 Z80-CREL-CNT +! ;

: Z80-CREL-RESET (: -- ) 0 Z80-CREL-CNT ! ;

: Z80-REL-HERE (: -- ) B-HERE B-VADDR Z80-CODE-BASE - Z80-CREL-ADD ;

\ ================================================================
\ Z80 Instruction Emission Helpers
\ ================================================================

: Z80-B, (: b:int -- ) 255 AND B-C, ;
: Z80-W, (: w:int -- ) $FFFF AND B-W, ;
: Z80-W-REL, (: va:any -- ) Z80-REL-HERE Z80-W, ;

: Z80-RET     (: -- ) $C9 Z80-B, ;
: Z80-RET-Z   (: -- ) $C8 Z80-B, ;
: Z80-CALL    (: va:any -- ) $CD Z80-B, Z80-W, ;
: Z80-JP      (: va:any -- ) $C3 Z80-B, Z80-W, ;
: Z80-JP-Z    (: va:any -- ) $CA Z80-B, Z80-W, ;
: Z80-JP-NZ   (: va:any -- ) $C2 Z80-B, Z80-W, ;
: Z80-JP-M    (: va:any -- ) $FA Z80-B, Z80-W, ;
: Z80-JP-C    (: va:any -- ) $DA Z80-B, Z80-W, ;
: Z80-JP-PE   (: va:any -- ) $EA Z80-B, Z80-W, ;
: Z80-JR      (: disp:int -- ) $18 Z80-B, Z80-B, ;
: Z80-JR-Z    (: disp:int -- ) $28 Z80-B, Z80-B, ;
: Z80-JR-NZ   (: disp:int -- ) $20 Z80-B, Z80-B, ;
: Z80-JR-C    (: disp:int -- ) $38 Z80-B, Z80-B, ;
: Z80-JR-NC   (: disp:int -- ) $30 Z80-B, Z80-B, ;

: Z80-PUSH-HL (: -- ) $E5 Z80-B, ;
: Z80-POP-HL  (: -- ) $E1 Z80-B, ;
: Z80-PUSH-DE (: -- ) $D5 Z80-B, ;
: Z80-POP-DE  (: -- ) $D1 Z80-B, ;
: Z80-PUSH-BC (: -- ) $C5 Z80-B, ;
: Z80-POP-BC  (: -- ) $C1 Z80-B, ;
: Z80-PUSH-AF (: -- ) $F5 Z80-B, ;
: Z80-POP-AF  (: -- ) $F1 Z80-B, ;
: Z80-PUSH-IX (: -- ) $DD Z80-B, $E5 Z80-B, ;
: Z80-POP-IX  (: -- ) $DD Z80-B, $E1 Z80-B, ;
: Z80-EX-DEHL (: -- ) $EB Z80-B, ;
: Z80-EX-SPHL (: -- ) $E3 Z80-B, ;
: Z80-LD-SPHL (: -- ) $F9 Z80-B, ;

: Z80-LD-HL-I     (: n:int -- ) $21 Z80-B, Z80-W, ;
: Z80-LD-HL-REL   (: va:any -- ) $21 Z80-B, Z80-W-REL, ;
: Z80-LD-DE-I     (: n:int -- ) $11 Z80-B, Z80-W, ;
: Z80-LD-BC-I     (: n:int -- ) $01 Z80-B, Z80-W, ;
: Z80-LD-HL-IND   (: va:any -- ) $2A Z80-B, Z80-W, ;
: Z80-LD-HL-IND-R (: va:any -- ) $2A Z80-B, Z80-W-REL, ;
: Z80-LD-IND-HL-R (: va:any -- ) $22 Z80-B, Z80-W-REL, ;

: Z80-ADD-HL-HL (: -- ) $29 Z80-B, ;
: Z80-ADD-HL-DE (: -- ) $19 Z80-B, ;
: Z80-ADD-HL-BC (: -- ) $09 Z80-B, ;
: Z80-ADD-HL-SP (: -- ) $39 Z80-B, ;
: Z80-ADC-HL-HL (: -- ) $ED Z80-B, $6A Z80-B, ;
: Z80-ADC-HL-BC (: -- ) $ED Z80-B, $4A Z80-B, ;
: Z80-SBC-HL-DE (: -- ) $ED Z80-B, $52 Z80-B, ;
: Z80-SBC-HL-BC (: -- ) $ED Z80-B, $42 Z80-B, ;
: Z80-SBC-HL-HL (: -- ) $ED Z80-B, $62 Z80-B, ;

: Z80-INC-HL (: -- ) $23 Z80-B, ;
: Z80-DEC-HL (: -- ) $2B Z80-B, ;
: Z80-INC-DE (: -- ) $13 Z80-B, ;
: Z80-DEC-BC (: -- ) $0B Z80-B, ;
: Z80-INC-BC (: -- ) $03 Z80-B, ;
: Z80-INC-IX (: -- ) $DD Z80-B, $23 Z80-B, ;
: Z80-DEC-IX (: -- ) $DD Z80-B, $2B Z80-B, ;
: Z80-LDIR   (: -- ) $ED Z80-B, $B0 Z80-B, ;
: Z80-LDDR   (: -- ) $ED Z80-B, $B8 Z80-B, ;

\ Forward branch helpers (absolute 16-bit JP target patching)
: Z80-JP-FWD    (: -- patch-va:any ) B-HERE B-VADDR $0000 Z80-JP ;
: Z80-JP-Z-FWD  (: -- patch-va:any ) B-HERE B-VADDR $0000 Z80-JP-Z ;
: Z80-JP-PE-FWD (: -- patch-va:any ) B-HERE B-VADDR $0000 Z80-JP-PE ;
: Z80-W! (: w:any a:addr -- )
  OVER 255 AND OVER C!
  SWAP 8 RSHIFT 255 AND SWAP 1+ C! ;

: Z80-PATCH-JP  (: patch-va:any -- )
  B-HERE B-VADDR SWAP 1+ B-V>H Z80-W! ;

\ Short forward JR helpers
: Z80-JR-FWD    (: -- patch-va:any ) B-HERE B-VADDR 0 Z80-JR ;
: Z80-JR-Z-FWD  (: -- patch-va:any ) B-HERE B-VADDR 0 Z80-JR-Z ;
: Z80-JR-NZ-FWD (: -- patch-va:any ) B-HERE B-VADDR 0 Z80-JR-NZ ;
: Z80-JR-C-FWD  (: -- patch-va:any ) B-HERE B-VADDR 0 Z80-JR-C ;
: Z80-JR-NC-FWD (: -- patch-va:any ) B-HERE B-VADDR 0 Z80-JR-NC ;
: Z80-PATCH-JR  (: patch-va:any -- )
  DUP 2 + B-HERE B-VADDR SWAP - SWAP 1+ B-V>H C! ;

\ ================================================================
\ Internal Helper Routine Addresses & Emission
\ ================================================================

VARIABLE Z80-ENTRY-PATCH
VARIABLE Z80-H-PUSH
VARIABLE Z80-H-POP
VARIABLE Z80-H-POPDE
VARIABLE Z80-H-UMMUL
VARIABLE Z80-H-UMDIV
VARIABLE Z80-H-SDIV
VARIABLE Z80-H-LT
VARIABLE Z80-H-TRUE
VARIABLE Z80-H-FALSE
VARIABLE Z80-CATCH-SP-VA
VARIABLE Z80-L1
VARIABLE Z80-L2
VARIABLE Z80-L3
VARIABLE Z80-L4

: Z80-PUSH-TOS (: -- ) Z80-H-PUSH @ Z80-CALL ;
: Z80-POP-TOS  (: -- ) Z80-H-POP @ Z80-CALL ;
: Z80-POP-NOS  (: -- ) Z80-H-POPDE @ Z80-CALL ;

: Z80-EMIT-ALL-HELPERS (: -- )
  \ h_push
  B-HERE B-VADDR Z80-H-PUSH !
  Z80-DEC-IX Z80-DEC-IX
  $DD Z80-B, $75 Z80-B, $00 Z80-B,
  $DD Z80-B, $74 Z80-B, $01 Z80-B,
  Z80-RET

  \ h_pop
  B-HERE B-VADDR Z80-H-POP !
  $DD Z80-B, $6E Z80-B, $00 Z80-B,
  $DD Z80-B, $66 Z80-B, $01 Z80-B,
  Z80-INC-IX Z80-INC-IX
  Z80-RET

  \ h_popde
  B-HERE B-VADDR Z80-H-POPDE !
  $DD Z80-B, $5E Z80-B, $00 Z80-B,
  $DD Z80-B, $56 Z80-B, $01 Z80-B,
  Z80-INC-IX Z80-INC-IX
  Z80-RET

  \ h_true
  B-HERE B-VADDR Z80-H-TRUE !
  $FFFF Z80-LD-HL-I Z80-RET

  \ h_false
  B-HERE B-VADDR Z80-H-FALSE !
  0 Z80-LD-HL-I Z80-RET

  \ h_lt: signed DE < HL -> HL ($FFFF or 0)
  B-HERE B-VADDR Z80-H-LT !
  $7A Z80-B,                    \ LD A, D
  $AC Z80-B,                    \ XOR H
  B-HERE B-VADDR Z80-L1 !
  0 Z80-JP-M                    \ if signs differ, go to .diff
  Z80-EX-DEHL                   \ HL = DE, DE = HL
  $B7 Z80-B,                    \ OR A
  Z80-SBC-HL-DE                 \ DE - HL, CF=1 if DE < HL
  Z80-H-TRUE @ Z80-JP-C
  Z80-H-FALSE @ Z80-JP
  \ .diff:
  Z80-L1 @ Z80-PATCH-JP
  $7A Z80-B,                    \ LD A, D
  $B7 Z80-B,                    \ OR A (S=1 iff DE < 0)
  Z80-H-TRUE @ Z80-JP-M
  Z80-H-FALSE @ Z80-JP

  \ h_ummul: unsigned 16x16->32 multiply
  \   input: DE = u1, HL = u2
  \   output: DE = lo16, HL = hi16
  B-HERE B-VADDR Z80-H-UMMUL !
  $44 Z80-B, $4D Z80-B,         \ LD B,H; LD C,L
  0 Z80-LD-HL-I                 \ HL = 0
  $3E Z80-B, 16 Z80-B,          \ LD A, 16
  B-HERE B-VADDR Z80-L1 !       \ .loop:
  Z80-PUSH-AF
  $7B Z80-B,                    \ LD A, E
  $E6 Z80-B, $01 Z80-B,         \ AND 1 (clears CF)
  Z80-JR-Z-FWD Z80-L2 !
  Z80-ADD-HL-BC                 \ HL += BC, CF = bit 16
  Z80-L2 @ Z80-PATCH-JR
  $CB Z80-B, $1C Z80-B,         \ RR H
  $CB Z80-B, $1D Z80-B,         \ RR L
  $CB Z80-B, $1A Z80-B,         \ RR D
  $CB Z80-B, $1B Z80-B,         \ RR E
  Z80-POP-AF
  $3D Z80-B,                    \ DEC A
  Z80-L1 @ B-HERE B-VADDR 2 + - Z80-JR-NZ
  Z80-RET

  \ h_umdiv: unsigned 32/16->16 rem, 16 quot
  \   input: HL = ud-hi, DE = ud-lo, BC = divisor
  \   output: HL = rem, DE = quot
  B-HERE B-VADDR Z80-H-UMDIV !
  $78 Z80-B, $B1 Z80-B,         \ LD A,B; OR C
  Z80-JR-NZ-FWD Z80-L1 !
  0 Z80-LD-HL-I
  $FFFF Z80-LD-DE-I
  Z80-RET
  Z80-L1 @ Z80-PATCH-JR
  $3E Z80-B, 16 Z80-B,          \ LD A, 16
  B-HERE B-VADDR Z80-L1 !       \ .loop:
  Z80-PUSH-AF
  $CB Z80-B, $23 Z80-B,         \ SLA E (bit 0 becomes 0)
  $CB Z80-B, $12 Z80-B,         \ RL D
  Z80-ADC-HL-HL                 \ HL = (HL<<1)|c, CF = old HL.15
  Z80-JR-C-FWD Z80-L2 !         \ .sub_forced
  $B7 Z80-B,                    \ OR A
  Z80-SBC-HL-BC
  Z80-JR-NC-FWD Z80-L3 !        \ .set_bit
  Z80-ADD-HL-BC                 \ restore HL
  Z80-JR-FWD Z80-L4 !           \ .next
  \ .sub_forced:
  Z80-L2 @ Z80-PATCH-JR
  $B7 Z80-B,                    \ OR A
  Z80-SBC-HL-BC
  \ .set_bit:
  Z80-L3 @ Z80-PATCH-JR
  $1C Z80-B,                    \ INC E
  \ .next:
  Z80-L4 @ Z80-PATCH-JR
  Z80-POP-AF
  $3D Z80-B,                    \ DEC A
  Z80-L1 @ B-HERE B-VADDR 2 + - Z80-JR-NZ
  Z80-RET

  \ h_sdiv: symmetric signed 32/16->16 rem, 16 quot
  \   input: DE = d-lo, HL = d-hi, BC = n
  \   output: HL = rem, DE = quot
  B-HERE B-VADDR Z80-H-SDIV !
  $7C Z80-B,                    \ LD A, H
  $F5 Z80-B,                    \ PUSH AF (bit 7 = sign_rem)
  $A8 Z80-B,                    \ XOR B
  $F5 Z80-B,                    \ PUSH AF (bit 7 = sign_quot)
  \ if d-hi < 0: negate (HL:DE)
  $CB Z80-B, $7C Z80-B,         \ BIT 7, H
  Z80-JR-Z-FWD Z80-L1 !
  Z80-PUSH-BC
  $42 Z80-B, $4B Z80-B,         \ LD B,D; LD C,E
  Z80-EX-DEHL                   \ DE = d-hi
  0 Z80-LD-HL-I
  $B7 Z80-B,
  Z80-SBC-HL-BC                 \ HL = -d-lo, CF = borrow
  Z80-PUSH-HL
  0 Z80-LD-HL-I
  Z80-SBC-HL-DE                 \ HL = -d-hi - borrow
  Z80-POP-DE                    \ DE = -d-lo
  Z80-POP-BC
  Z80-L1 @ Z80-PATCH-JR
  \ if BC < 0: negate BC
  $CB Z80-B, $78 Z80-B,         \ BIT 7, B
  Z80-JR-Z-FWD Z80-L1 !
  Z80-PUSH-HL
  0 Z80-LD-HL-I
  $B7 Z80-B,
  Z80-SBC-HL-BC
  $44 Z80-B, $4D Z80-B,         \ LD B,H; LD C,L
  Z80-POP-HL
  Z80-L1 @ Z80-PATCH-JR
  Z80-H-UMDIV @ Z80-CALL        \ HL = abs_rem, DE = abs_quot
  \ negate quot if sign_quot < 0
  Z80-POP-AF
  $E6 Z80-B, $80 Z80-B,         \ AND $80
  Z80-JR-Z-FWD Z80-L1 !
  Z80-PUSH-HL
  0 Z80-LD-HL-I
  $B7 Z80-B,
  Z80-SBC-HL-DE
  Z80-EX-DEHL
  Z80-POP-HL
  Z80-L1 @ Z80-PATCH-JR
  \ negate rem if sign_rem < 0
  Z80-POP-AF
  $E6 Z80-B, $80 Z80-B,         \ AND $80
  Z80-JR-Z-FWD Z80-L1 !
  Z80-EX-DEHL
  Z80-PUSH-HL                   \ save quot
  0 Z80-LD-HL-I
  $B7 Z80-B,
  Z80-SBC-HL-DE                 \ HL = -rem
  Z80-POP-DE                    \ DE = quot
  Z80-L1 @ Z80-PATCH-JR
  Z80-RET ;

\ ================================================================
\ Primitive Definitions
\ ================================================================

: Z80-EMIT-PRIMS-IMPL (: -- )
  Z80-CREL-RESET
  \ Entry point at $0100 (CP/M .COM load address)
  $0006 Z80-LD-HL-IND           \ LD HL, ($0006)  (BDOS entry = top of TPA)
  Z80-LD-SPHL                   \ LD SP, HL       (SP = Return Stack)
  -1024 Z80-LD-DE-I             \ reserve 1024 bytes for RS
  Z80-ADD-HL-DE
  Z80-PUSH-HL
  Z80-POP-IX                    \ IX = Data Stack Pointer
  0 Z80-LD-HL-I                 \ TOS = 0
  B-HERE B-VADDR Z80-ENTRY-PATCH !
  $0000 Z80-CALL                \ patched to entry-xt
  $0E Z80-B, $00 Z80-B,         \ LD C, 0 (BDOS system reset / warm boot)
  $0005 Z80-CALL                \ CALL $0005

  Z80-EMIT-ALL-HELPERS

  \ Reserve 2-byte CATCH frame slot in data segment
  D-ALIGN D-HERE D-VADDR Z80-CATCH-SP-VA !
  0 D-W,

  \ --- Stack Primitives ---
  S" DUP" TGT-MK-PRIM
  Z80-PUSH-TOS Z80-RET

  S" DROP" TGT-MK-PRIM
  Z80-POP-TOS Z80-RET

  S" SWAP" TGT-MK-PRIM
  Z80-POP-NOS
  Z80-PUSH-TOS
  Z80-EX-DEHL
  Z80-RET

  S" OVER" TGT-MK-PRIM
  $DD Z80-B, $5E Z80-B, $00 Z80-B, \ LD E, (IX+0)
  $DD Z80-B, $56 Z80-B, $01 Z80-B, \ LD D, (IX+1)
  Z80-PUSH-TOS
  Z80-EX-DEHL
  Z80-RET

  S" NIP" TGT-MK-PRIM
  Z80-INC-IX Z80-INC-IX Z80-RET

  S" ROT" TGT-MK-PRIM
  Z80-POP-NOS                      \ DE = b
  $DD Z80-B, $4E Z80-B, $00 Z80-B, \ LD C, (IX+0)
  $DD Z80-B, $46 Z80-B, $01 Z80-B, \ LD B, (IX+1)  (BC = a)
  $DD Z80-B, $73 Z80-B, $00 Z80-B, \ LD (IX+0), E  (store b)
  $DD Z80-B, $72 Z80-B, $01 Z80-B, \ LD (IX+1), D
  Z80-PUSH-TOS                     \ store c
  $60 Z80-B, $69 Z80-B,            \ LD H, B; LD L, C (TOS = a)
  Z80-RET

  S" 2DUP" TGT-MK-PRIM
  $DD Z80-B, $5E Z80-B, $00 Z80-B,
  $DD Z80-B, $56 Z80-B, $01 Z80-B,
  Z80-PUSH-TOS
  Z80-EX-DEHL
  Z80-PUSH-TOS
  Z80-EX-DEHL
  Z80-RET

  S" 2DROP" TGT-MK-PRIM
  Z80-INC-IX Z80-INC-IX
  Z80-POP-TOS
  Z80-RET

  S" >R" TGT-MK-PRIM
  Z80-POP-DE
  Z80-PUSH-HL
  Z80-PUSH-DE
  Z80-POP-TOS
  Z80-RET

  S" R>" TGT-MK-PRIM
  Z80-PUSH-TOS
  Z80-POP-DE
  Z80-POP-HL
  Z80-PUSH-DE
  Z80-RET

  S" R@" TGT-MK-PRIM
  Z80-PUSH-TOS
  2 Z80-LD-HL-I
  Z80-ADD-HL-SP
  $5E Z80-B, Z80-INC-HL $56 Z80-B,
  Z80-EX-DEHL
  Z80-RET

  S" I" TGT-MK-PRIM
  Z80-PUSH-TOS
  2 Z80-LD-HL-I
  Z80-ADD-HL-SP
  $5E Z80-B, Z80-INC-HL $56 Z80-B,
  Z80-EX-DEHL
  Z80-RET

  S" J" TGT-MK-PRIM
  Z80-PUSH-TOS
  6 Z80-LD-HL-I
  Z80-ADD-HL-SP
  $5E Z80-B, Z80-INC-HL $56 Z80-B,
  Z80-EX-DEHL
  Z80-RET

  S" UNLOOP" TGT-MK-PRIM
  Z80-POP-DE
  Z80-POP-BC
  Z80-POP-BC
  Z80-PUSH-DE
  Z80-RET

  S" DEPTH" TGT-MK-PRIM
  Z80-PUSH-TOS
  $0006 Z80-LD-HL-IND
  -1024 Z80-LD-DE-I
  Z80-ADD-HL-DE
  Z80-PUSH-IX
  Z80-POP-DE
  $B7 Z80-B,
  Z80-SBC-HL-DE
  $CB Z80-B, $3C Z80-B,
  $CB Z80-B, $1D Z80-B,
  Z80-DEC-HL
  Z80-RET

  S" PICK" TGT-MK-PRIM
  Z80-ADD-HL-HL
  Z80-EX-DEHL
  Z80-PUSH-IX
  Z80-POP-HL
  Z80-ADD-HL-DE
  $5E Z80-B, Z80-INC-HL $56 Z80-B,
  Z80-EX-DEHL
  Z80-RET

  \ --- Arithmetic & Bitwise ---
  S" +" TGT-MK-PRIM
  Z80-POP-NOS Z80-ADD-HL-DE Z80-RET

  S" -" TGT-MK-PRIM
  Z80-POP-NOS Z80-EX-DEHL $B7 Z80-B, Z80-SBC-HL-DE Z80-RET

  S" 1+" TGT-MK-PRIM
  Z80-INC-HL Z80-RET

  S" 1-" TGT-MK-PRIM
  Z80-DEC-HL Z80-RET

  S" 2*" TGT-MK-PRIM
  Z80-ADD-HL-HL Z80-RET

  S" 2/" TGT-MK-PRIM
  $CB Z80-B, $2C Z80-B, $CB Z80-B, $1D Z80-B, Z80-RET

  S" CELLS" TGT-MK-PRIM
  Z80-ADD-HL-HL Z80-RET

  S" CELL+" TGT-MK-PRIM
  Z80-INC-HL Z80-INC-HL Z80-RET

  S" CHAR+" TGT-MK-PRIM
  Z80-INC-HL Z80-RET

  S" CHARS" TGT-MK-PRIM
  Z80-RET

  S" NEGATE" TGT-MK-PRIM
  Z80-EX-DEHL 0 Z80-LD-HL-I $B7 Z80-B, Z80-SBC-HL-DE Z80-RET

  S" INVERT" TGT-MK-PRIM
  $7C Z80-B, $2F Z80-B, $67 Z80-B,
  $7D Z80-B, $2F Z80-B, $6F Z80-B,
  Z80-RET

  S" AND" TGT-MK-PRIM
  Z80-POP-NOS
  $7C Z80-B, $A2 Z80-B, $67 Z80-B,
  $7D Z80-B, $A3 Z80-B, $6F Z80-B,
  Z80-RET

  S" OR" TGT-MK-PRIM
  Z80-POP-NOS
  $7C Z80-B, $B2 Z80-B, $67 Z80-B,
  $7D Z80-B, $B3 Z80-B, $6F Z80-B,
  Z80-RET

  S" XOR" TGT-MK-PRIM
  Z80-POP-NOS
  $7C Z80-B, $AA Z80-B, $67 Z80-B,
  $7D Z80-B, $AB Z80-B, $6F Z80-B,
  Z80-RET

  S" LSHIFT" TGT-MK-PRIM
  Z80-POP-NOS
  $7C Z80-B, $B7 Z80-B,
  Z80-JR-NZ-FWD Z80-L1 !
  $7D Z80-B,
  $FE Z80-B, 16 Z80-B,
  Z80-JR-NC-FWD Z80-L2 !
  Z80-EX-DEHL
  $47 Z80-B,
  $B7 Z80-B,
  Z80-RET-Z
  B-HERE B-VADDR Z80-L3 !
  Z80-ADD-HL-HL
  $10 Z80-B, Z80-L3 @ B-HERE B-VADDR 1+ - Z80-B,
  Z80-RET
  Z80-L1 @ Z80-PATCH-JR
  Z80-L2 @ Z80-PATCH-JR
  0 Z80-LD-HL-I
  Z80-RET

  S" RSHIFT" TGT-MK-PRIM
  Z80-POP-NOS
  $7C Z80-B, $B7 Z80-B,
  Z80-JR-NZ-FWD Z80-L1 !
  $7D Z80-B,
  $FE Z80-B, 16 Z80-B,
  Z80-JR-NC-FWD Z80-L2 !
  Z80-EX-DEHL
  $47 Z80-B,
  $B7 Z80-B,
  Z80-RET-Z
  B-HERE B-VADDR Z80-L3 !
  $CB Z80-B, $3C Z80-B,
  $CB Z80-B, $1D Z80-B,
  $10 Z80-B, Z80-L3 @ B-HERE B-VADDR 1+ - Z80-B,
  Z80-RET
  Z80-L1 @ Z80-PATCH-JR
  Z80-L2 @ Z80-PATCH-JR
  0 Z80-LD-HL-I
  Z80-RET

  S" UM*" TGT-MK-PRIM
  Z80-POP-NOS
  Z80-H-UMMUL @ Z80-CALL
  Z80-PUSH-HL
  Z80-EX-DEHL Z80-PUSH-TOS
  Z80-POP-HL
  Z80-RET

  S" *" TGT-MK-PRIM
  Z80-POP-NOS
  Z80-H-UMMUL @ Z80-CALL
  Z80-EX-DEHL
  Z80-RET

  S" M*" TGT-MK-PRIM
  Z80-POP-NOS                   \ DE = a, HL = b
  $7A Z80-B, $AC Z80-B,         \ LD A, D; XOR H
  Z80-PUSH-AF                   \ bit 7 = result sign
  $CB Z80-B, $7A Z80-B,         \ BIT 7, D
  Z80-JR-Z-FWD Z80-L1 !
  $44 Z80-B, $4D Z80-B,         \ LD B,H; LD C,L
  0 Z80-LD-HL-I $B7 Z80-B, Z80-SBC-HL-DE
  Z80-EX-DEHL
  $60 Z80-B, $69 Z80-B,         \ LD H,B; LD L,C
  Z80-L1 @ Z80-PATCH-JR
  $CB Z80-B, $7C Z80-B,         \ BIT 7, H
  Z80-JR-Z-FWD Z80-L1 !
  Z80-PUSH-DE
  Z80-EX-DEHL
  0 Z80-LD-HL-I $B7 Z80-B, Z80-SBC-HL-DE
  Z80-POP-DE
  Z80-L1 @ Z80-PATCH-JR
  Z80-H-UMMUL @ Z80-CALL        \ DE = abs_lo, HL = abs_hi
  Z80-POP-AF
  $E6 Z80-B, $80 Z80-B,         \ AND $80
  Z80-JR-Z-FWD Z80-L1 !
  $44 Z80-B, $4D Z80-B,         \ BC = hi
  0 Z80-LD-HL-I $B7 Z80-B, Z80-SBC-HL-DE \ HL = -lo, CF = borrow
  Z80-PUSH-HL
  0 Z80-LD-HL-I Z80-SBC-HL-BC   \ HL = -hi - borrow
  Z80-POP-DE                    \ DE = -lo
  Z80-L1 @ Z80-PATCH-JR
  Z80-PUSH-HL
  Z80-EX-DEHL Z80-PUSH-TOS
  Z80-POP-HL
  Z80-RET

  S" UM/MOD" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,         \ BC = u-div
  Z80-POP-TOS                   \ HL = ud-hi
  Z80-POP-NOS                   \ DE = ud-lo
  Z80-H-UMDIV @ Z80-CALL        \ HL = rem, DE = quot
  Z80-PUSH-TOS                  \ push rem
  Z80-EX-DEHL                   \ HL = quot
  Z80-RET

  S" U/MOD" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,         \ BC = u2
  Z80-POP-NOS                   \ DE = u1
  0 Z80-LD-HL-I                 \ HL = 0
  Z80-H-UMDIV @ Z80-CALL
  Z80-PUSH-TOS                  \ push rem
  Z80-EX-DEHL                   \ HL = quot
  Z80-RET

  S" SM/REM" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,         \ BC = n
  Z80-POP-TOS                   \ HL = d-hi
  Z80-POP-NOS                   \ DE = d-lo
  Z80-H-SDIV @ Z80-CALL         \ HL = rem, DE = quot
  Z80-PUSH-TOS                  \ push rem
  Z80-EX-DEHL                   \ HL = quot
  Z80-RET

  S" /MOD" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,         \ BC = n2
  Z80-POP-NOS                   \ DE = n1
  $7A Z80-B, $67 Z80-B,         \ LD A,D; LD H,A (sign extend DE -> HL:DE)
  Z80-ADD-HL-HL Z80-SBC-HL-HL   \ HL = (n1 < 0 ? -1 : 0)
  Z80-H-SDIV @ Z80-CALL
  Z80-PUSH-TOS                  \ push rem
  Z80-EX-DEHL                   \ HL = quot
  Z80-RET

  S" /" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,
  Z80-POP-NOS
  $7A Z80-B, $67 Z80-B,
  Z80-ADD-HL-HL Z80-SBC-HL-HL
  Z80-H-SDIV @ Z80-CALL
  Z80-EX-DEHL
  Z80-RET

  S" MOD" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,
  Z80-POP-NOS
  $7A Z80-B, $67 Z80-B,
  Z80-ADD-HL-HL Z80-SBC-HL-HL
  Z80-H-SDIV @ Z80-CALL
  Z80-RET

  \ --- Memory ---
  S" @" TGT-MK-PRIM
  $5E Z80-B, Z80-INC-HL $56 Z80-B, Z80-EX-DEHL Z80-RET

  S" !" TGT-MK-PRIM
  Z80-POP-NOS
  $73 Z80-B, Z80-INC-HL $72 Z80-B,
  Z80-POP-TOS
  Z80-RET

  \ Cells are 16 bits: W@ and W! are @ and !. L@ and L! do not exist here.
  S" W@" TGT-MK-PRIM
  $5E Z80-B, Z80-INC-HL $56 Z80-B, Z80-EX-DEHL Z80-RET

  S" W!" TGT-MK-PRIM
  Z80-POP-NOS
  $73 Z80-B, Z80-INC-HL $72 Z80-B,
  Z80-POP-TOS
  Z80-RET

  S" C@" TGT-MK-PRIM
  $6E Z80-B, $26 Z80-B, $00 Z80-B, Z80-RET

  S" C!" TGT-MK-PRIM
  Z80-POP-NOS
  $73 Z80-B,
  Z80-POP-TOS
  Z80-RET

  S" CMOVE" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,         \ BC = u
  Z80-POP-NOS                   \ DE = dst
  Z80-POP-TOS                   \ HL = src
  $78 Z80-B, $B1 Z80-B,         \ LD A,B; OR C
  Z80-JR-Z-FWD Z80-L1 !
  Z80-LDIR
  Z80-L1 @ Z80-PATCH-JR
  Z80-POP-TOS
  Z80-RET

  S" CMOVE>" TGT-MK-PRIM
  $44 Z80-B, $4D Z80-B,         \ BC = u
  Z80-POP-NOS                   \ DE = dst
  Z80-POP-TOS                   \ HL = src
  $78 Z80-B, $B1 Z80-B,
  Z80-JR-Z-FWD Z80-L1 !
  Z80-DEC-BC
  Z80-ADD-HL-BC
  Z80-EX-DEHL Z80-ADD-HL-BC Z80-EX-DEHL
  Z80-INC-BC
  Z80-LDDR
  Z80-L1 @ Z80-PATCH-JR
  Z80-POP-TOS
  Z80-RET

  S" FILL" TGT-MK-PRIM
  $7D Z80-B, Z80-PUSH-AF        \ save c
  Z80-POP-NOS                   \ DE = u
  $42 Z80-B, $4B Z80-B,         \ BC = u
  Z80-POP-TOS                   \ HL = addr
  Z80-POP-AF
  $F5 Z80-B,                    \ keep A
  $78 Z80-B, $B1 Z80-B,         \ LD A,B; OR C
  Z80-JR-Z-FWD Z80-L1 !
  Z80-POP-AF
  $77 Z80-B,                    \ LD (HL), A
  Z80-DEC-BC
  $78 Z80-B, $B1 Z80-B,
  Z80-JR-Z-FWD Z80-L2 !
  $54 Z80-B, $5D Z80-B,         \ LD D,H; LD E,L
  Z80-INC-DE
  Z80-LDIR
  Z80-JR-FWD Z80-L3 !
  Z80-L1 @ Z80-PATCH-JR
  Z80-POP-AF
  Z80-L2 @ Z80-PATCH-JR
  Z80-L3 @ Z80-PATCH-JR
  Z80-POP-TOS
  Z80-RET

  \ --- Comparisons ---
  S" =" TGT-MK-PRIM
  Z80-POP-NOS $B7 Z80-B, Z80-SBC-HL-DE
  Z80-H-TRUE @ Z80-JP-Z Z80-H-FALSE @ Z80-JP

  S" <>" TGT-MK-PRIM
  Z80-POP-NOS $B7 Z80-B, Z80-SBC-HL-DE
  Z80-H-TRUE @ Z80-JP-NZ Z80-H-FALSE @ Z80-JP

  S" U<" TGT-MK-PRIM
  Z80-POP-NOS Z80-EX-DEHL $B7 Z80-B, Z80-SBC-HL-DE Z80-SBC-HL-HL Z80-RET

  S" U>" TGT-MK-PRIM
  Z80-POP-NOS $B7 Z80-B, Z80-SBC-HL-DE Z80-SBC-HL-HL Z80-RET

  S" <" TGT-MK-PRIM
  Z80-POP-NOS Z80-H-LT @ Z80-JP

  S" >" TGT-MK-PRIM
  Z80-POP-NOS Z80-EX-DEHL Z80-H-LT @ Z80-JP

  S" <=" TGT-MK-PRIM
  Z80-POP-NOS Z80-EX-DEHL Z80-H-LT @ Z80-CALL
  $7C Z80-B, $2F Z80-B, $67 Z80-B,
  $7D Z80-B, $2F Z80-B, $6F Z80-B,
  Z80-RET

  S" >=" TGT-MK-PRIM
  Z80-POP-NOS Z80-H-LT @ Z80-CALL
  $7C Z80-B, $2F Z80-B, $67 Z80-B,
  $7D Z80-B, $2F Z80-B, $6F Z80-B,
  Z80-RET

  S" 0=" TGT-MK-PRIM
  $7C Z80-B, $B5 Z80-B,
  Z80-H-TRUE @ Z80-JP-Z Z80-H-FALSE @ Z80-JP

  S" 0<>" TGT-MK-PRIM
  $7C Z80-B, $B5 Z80-B,
  Z80-H-TRUE @ Z80-JP-NZ Z80-H-FALSE @ Z80-JP

  S" 0<" TGT-MK-PRIM
  Z80-ADD-HL-HL Z80-SBC-HL-HL Z80-RET

  S" 0>" TGT-MK-PRIM
  $7C Z80-B, $B5 Z80-B,
  Z80-H-FALSE @ Z80-JP-Z
  Z80-ADD-HL-HL
  Z80-H-FALSE @ Z80-JP-C
  Z80-H-TRUE @ Z80-JP

  \ --- Control / Exception / CP/M ---
  S" EXECUTE" TGT-MK-PRIM
  $7C Z80-B, $B5 Z80-B,         \ LD A,H; OR L
  Z80-POP-NOS                   \ DE = new TOS (doesn't touch ZF)
  Z80-EX-DEHL                   \ HL = new TOS, DE = xt
  Z80-RET-Z                     \ if xt == 0, return
  Z80-PUSH-DE
  Z80-RET

  S" CATCH" TGT-MK-PRIM
  Z80-EX-DEHL                   \ DE = xt
  Z80-CATCH-SP-VA @ Z80-LD-HL-IND-R
  Z80-PUSH-HL                   \ save old CATCH-SP
  Z80-PUSH-IX                   \ save IX
  0 Z80-LD-HL-I Z80-ADD-HL-SP
  Z80-CATCH-SP-VA @ Z80-LD-IND-HL-R
  Z80-POP-TOS                   \ HL = new TOS for xt
  \ push normal-return address .after
  B-HERE B-VADDR Z80-L1 !
  0 Z80-LD-BC-I
  Z80-PUSH-BC
  Z80-PUSH-DE                   \ push xt
  Z80-RET                       \ jump to xt
  \ .after: patch LD BC, .after
  B-HERE B-VADDR Z80-L1 @ 1+ B-V>H Z80-W!
  Z80-POP-IX                    \ discard saved IX (keep current)
  Z80-POP-DE                    \ DE = old CATCH-SP
  Z80-PUSH-HL                   \ save xt's TOS
  Z80-EX-DEHL
  Z80-CATCH-SP-VA @ Z80-LD-IND-HL-R
  Z80-POP-HL                    \ restore xt's TOS
  Z80-PUSH-TOS                  \ push 0 on top
  0 Z80-LD-HL-I
  Z80-RET

  S" THROW" TGT-MK-PRIM
  $7C Z80-B, $B5 Z80-B,
  Z80-JR-NZ-FWD Z80-L1 !
  Z80-POP-TOS
  Z80-RET
  Z80-L1 @ Z80-PATCH-JR
  Z80-EX-DEHL                   \ DE = code
  Z80-CATCH-SP-VA @ Z80-LD-HL-IND-R
  $7C Z80-B, $B5 Z80-B,
  Z80-JR-NZ-FWD Z80-L1 !
  $0E Z80-B, $00 Z80-B,         \ BDOS warm boot on uncaught THROW
  $0005 Z80-CALL
  Z80-L1 @ Z80-PATCH-JR
  Z80-LD-SPHL
  Z80-POP-IX
  Z80-POP-HL
  Z80-CATCH-SP-VA @ Z80-LD-IND-HL-R
  Z80-EX-DEHL                   \ HL = code
  Z80-RET

  S" BDOS" TGT-MK-PRIM
  \ ( de bc -- a )
  $44 Z80-B, $4D Z80-B,         \ BC = function code
  Z80-POP-NOS                   \ DE = parameter
  Z80-PUSH-IX
  $0005 Z80-CALL
  Z80-POP-IX
  $6F Z80-B, $26 Z80-B, $00 Z80-B, \ LD L, A; LD H, 0
  Z80-RET

  S" ARGC@" TGT-MK-PRIM
  Z80-PUSH-TOS 0 Z80-LD-HL-I Z80-RET

  S" ARGV@" TGT-MK-PRIM
  Z80-PUSH-TOS 0 Z80-LD-HL-I Z80-RET

  S" SYSCALL6" TGT-MK-PRIM
  Z80-INC-IX Z80-INC-IX Z80-INC-IX Z80-INC-IX
  Z80-INC-IX Z80-INC-IX Z80-INC-IX Z80-INC-IX
  Z80-INC-IX Z80-INC-IX Z80-INC-IX Z80-INC-IX
  0 Z80-LD-HL-I Z80-RET

  TGT-END-PRIM ;

\ ================================================================
\ Word Stub Emitters
\ ================================================================

: Z80-EMIT-CONST-IMPL (: val:any -- xt:addr )
  B-HERE B-VADDR >R
  Z80-PUSH-TOS
  Z80-LD-HL-I
  Z80-RET
  R> ;

: Z80-EMIT-CREATE-IMPL (: body:addr -- xt:addr )
  B-HERE B-VADDR >R
  Z80-PUSH-TOS
  Z80-LD-HL-REL
  Z80-RET
  R> ;

: Z80-EMIT-VALUE-IMPL (: slot:addr -- xt:addr )
  B-HERE B-VADDR >R
  Z80-PUSH-TOS
  Z80-LD-HL-IND-R
  Z80-RET
  R> ;

: Z80-EMIT-DEFER-IMPL (: slot:addr -- xt:addr )
  B-HERE B-VADDR >R
  Z80-PUSH-HL                   \ save TOS on RS
  Z80-LD-HL-IND-R               \ HL = target xt
  $7C Z80-B, $B5 Z80-B,         \ LD A,H; OR L
  Z80-JR-Z-FWD Z80-L1 !
  Z80-EX-SPHL                   \ HL = TOS, (SP) = target xt
  Z80-RET                       \ tail-call target xt
  Z80-L1 @ Z80-PATCH-JR
  Z80-POP-HL                    \ restore TOS if slot is 0
  Z80-RET
  R> ;

: Z80-EMIT-DOES-IMPL (: body:addr dxt:addr -- xt:addr )
  B-HERE B-VADDR >R
  >R
  Z80-PUSH-TOS
  Z80-LD-HL-REL
  R> Z80-JP
  R> ;

\ ================================================================
\ Safe Runtime Check Emitters
\ ================================================================

: Z80-EMIT-DIV0-CHK (: -- )
  B-TRAP-DIV0 @ 0= IF EXIT THEN
  $7C Z80-B, $B5 Z80-B,
  Z80-JR-NZ-FWD Z80-L1 !
  B-TRAP-DIV0 @ Z80-CALL
  Z80-L1 @ Z80-PATCH-JR ;

: Z80-EMIT-NULL-CHK (: -- )
  B-TRAP-NULL @ 0= IF EXIT THEN
  $7C Z80-B, $B5 Z80-B,         \ trap if HL == 0
  Z80-JR-NZ-FWD Z80-L1 !
  B-TRAP-NULL @ Z80-CALL
  Z80-L1 @ Z80-PATCH-JR ;

\ ================================================================
\ IR Lowering
\ ================================================================

CREATE Z80-CF 128 CELLS ALLOT
VARIABLE Z80-CFSP
CREATE Z80-LV 128 CELLS ALLOT
VARIABLE Z80-LVSP
VARIABLE Z80-CUR-XT

: Z80-CF-PUSH (: x:any -- ) Z80-CF Z80-CFSP @ CELLS + ! 1 Z80-CFSP +! ;
: Z80-CF-POP  (: -- x:any ) -1 Z80-CFSP +! Z80-CF Z80-CFSP @ CELLS + @ ;

: Z80-PATCH-LEAVES (: base:int -- )
  BEGIN Z80-LVSP @ OVER > WHILE
    -1 Z80-LVSP +!
    Z80-LV Z80-LVSP @ CELLS + @ Z80-PATCH-JP
  REPEAT DROP ;

: Z80-COMPILE-IR-IMPL (: ir:addr len:int hdr:addr -- xt:addr clen:int )
  B-PREP-SAFE-CHK
  OPT-COPY OPT-SIMPLIFY
  0 Z80-CFSP ! 0 Z80-LVSP !
  B-HERE B-VADDR DUP Z80-CUR-XT !
  DUP Z80-CODE-BASE - Z80-CREL-TRIM >R
  OPT-LEN @ 0 ?DO
    I OPT-IR@ >R
    R@ IR-OP + @
    CASE
      OP-LIT OF
        Z80-PUSH-TOS
        R@ IR-ARG2 + @ 0<> IF
          R> IR-ARG1 + @ Z80-LD-HL-REL
        ELSE
          R> IR-ARG1 + @ Z80-LD-HL-I
        THEN
      ENDOF
      OP-CALL OF
        R> IR-ARG1 + @
        CUR-WORD-SAFE-CHK @ 0<> IF
          DUP B-HDR-NAME
          2DUP B-DIV-NAME? IF 2DROP Z80-EMIT-DIV0-CHK ELSE
          B-DEREF-NAME? IF Z80-EMIT-NULL-CHK THEN THEN
        THEN
        B-V>H HDR-XT B-TH@ Z80-CALL
      ENDOF
      OP-SLIT OF
        Z80-PUSH-TOS R@ IR-ARG1 + @ Z80-LD-HL-REL
        Z80-PUSH-TOS R> IR-ARG2 + @ Z80-LD-HL-I
      ENDOF
      OP-DOTS OF
        Z80-PUSH-TOS R@ IR-ARG1 + @ Z80-LD-HL-REL
        Z80-PUSH-TOS R> IR-ARG2 + @ Z80-LD-HL-I
        CUR-DOTS-HDR @ ?DUP IF B-V>H HDR-XT B-TH@ Z80-CALL THEN
      ENDOF
      OP-IF OF
        R> DROP
        $7C Z80-B, $B5 Z80-B,
        Z80-POP-TOS
        Z80-JP-Z-FWD Z80-CF-PUSH
        1 Z80-CF-PUSH
      ENDOF
      OP-ELSE OF
        R> DROP
        Z80-JP-FWD
        Z80-CF-POP DROP
        Z80-CF-POP Z80-PATCH-JP
        Z80-CF-PUSH
        0 Z80-CF-PUSH
      ENDOF
      OP-THEN OF
        R> DROP
        Z80-CF-POP DROP
        Z80-CF-POP Z80-PATCH-JP
      ENDOF
      OP-BEGIN OF
        R> DROP
        B-HERE B-VADDR Z80-CF-PUSH
        2 Z80-CF-PUSH
      ENDOF
      OP-WHILE OF
        R> DROP
        $7C Z80-B, $B5 Z80-B,
        Z80-POP-TOS
        Z80-JP-Z-FWD
        Z80-CF-POP Z80-CF-POP 2>R
        Z80-CF-PUSH 1 Z80-CF-PUSH
        2R> Z80-CF-PUSH Z80-CF-PUSH
      ENDOF
      OP-REPEAT OF
        R> DROP
        Z80-CF-POP DROP Z80-CF-POP Z80-JP
        Z80-CF-POP DROP Z80-CF-POP Z80-PATCH-JP
      ENDOF
      OP-UNTIL OF
        R> DROP
        $7C Z80-B, $B5 Z80-B,
        Z80-POP-TOS
        Z80-CF-POP DROP
        Z80-CF-POP Z80-JP-Z
      ENDOF
      OP-AGAIN OF
        R> DROP
        Z80-CF-POP DROP
        Z80-CF-POP Z80-JP
      ENDOF
      OP-DO OF
        R> DROP
        Z80-POP-NOS
        Z80-PUSH-DE
        Z80-PUSH-HL
        Z80-POP-TOS
        B-HERE B-VADDR Z80-CF-PUSH
        Z80-LVSP @ Z80-CF-PUSH
      ENDOF
      OP-QDO OF
        R> DROP
        Z80-LVSP @ Z80-CF-PUSH
        Z80-POP-NOS                   \ DE = lim
        $44 Z80-B, $4D Z80-B,         \ BC = start
        Z80-POP-TOS                   \ HL = new TOS
        Z80-PUSH-HL
        $60 Z80-B, $69 Z80-B,         \ HL = start
        $B7 Z80-B, Z80-SBC-HL-DE      \ start == lim?
        Z80-POP-HL
        Z80-JP-Z-FWD Z80-LV Z80-LVSP @ CELLS + ! 1 Z80-LVSP +!
        Z80-PUSH-DE
        Z80-PUSH-BC
        B-HERE B-VADDR Z80-CF-PUSH
        Z80-CF-POP Z80-CF-POP SWAP Z80-CF-PUSH Z80-CF-PUSH
      ENDOF
      OP-LEAVE OF
        R> DROP
        Z80-POP-DE Z80-POP-DE
        Z80-JP-FWD Z80-LV Z80-LVSP @ CELLS + ! 1 Z80-LVSP +!
      ENDOF
      OP-LOOP OF
        R> DROP
        Z80-CF-POP >R                 \ leave base
        Z80-CF-POP                    \ loop start
        $44 Z80-B, $4D Z80-B,         \ BC = TOS
        Z80-POP-HL Z80-INC-HL
        Z80-POP-DE
        Z80-PUSH-DE Z80-PUSH-HL
        $B7 Z80-B, Z80-SBC-HL-DE
        $60 Z80-B, $69 Z80-B,         \ restore TOS (flags intact!)
        Z80-JP-Z-FWD >R
        Z80-JP                        \ back to loop start
        R> Z80-PATCH-JP
        Z80-POP-DE Z80-POP-DE
        R> Z80-PATCH-LEAVES
      ENDOF
      OP-PLOOP OF
        R> DROP
        Z80-CF-POP >R
        Z80-CF-POP
        $44 Z80-B, $4D Z80-B,         \ BC = step
        Z80-POP-HL Z80-POP-DE
        Z80-PUSH-DE Z80-PUSH-HL
        Z80-ADD-HL-BC                 \ HL = new idx
        Z80-EX-SPHL                   \ (SP) = new idx, HL = old idx
        $B7 Z80-B, Z80-SBC-HL-DE      \ old idx - lim
        $7C Z80-B, $EE Z80-B, $80 Z80-B, $67 Z80-B, \ H ^= $80
        $B7 Z80-B, Z80-ADC-HL-BC      \ sets P/V on signed 16-bit crossing
        Z80-PUSH-AF
        Z80-POP-TOS
        Z80-POP-AF
        Z80-JP-PE-FWD >R
        Z80-JP
        R> Z80-PATCH-JP
        Z80-POP-DE Z80-POP-DE
        R> Z80-PATCH-LEAVES
      ENDOF
      OP-EXIT OF
        R> DROP Z80-RET
      ENDOF
      OP-RECURSE OF
        R> DROP Z80-CUR-XT @ Z80-CALL
      ENDOF
      OP-DOES OF
        R> IR-ARG1 + @ B-V>H HDR-XT B-TH@ >R
        Z80-PUSH-TOS
        B-HERE B-VADDR >R
        0 Z80-LD-HL-I
        R> R> SWAP >R
        Z80-CALL
        Z80-RET
        B-HERE B-VADDR R> 1+ B-V>H Z80-W!
      ENDOF
      R> DROP
    ENDCASE
  LOOP
  Z80-RET
  R> DUP B-HERE B-VADDR SWAP - ;

\ ================================================================
\ Target Patching & CP/M .COM Flat Image Builder
\ ================================================================

: Z80-PATCH-TARGET-IMPL (: entry-xt:addr latest-va:any latptr-va:any -- )
  DUP 0<> IF
    DUP B-REL-MARK B-V>H B-T!
  ELSE 2DROP THEN
  Z80-ENTRY-PATCH @ 1+ B-V>H Z80-W! ;

: Z80-NAME-STR (: -- a:addr u:int ) S" z80" ;
: CPM-OS-NAME-STR (: -- a:addr u:int ) S" cpm" ;

: Z80-WIRE-TARGET-IMPL (: -- )
  S" Z80-COMPILE-IR-IMPL"  S" HOOK-COMPILE-IR"  TGT-WIRE-HOOK
  S" Z80-EMIT-DEFER-IMPL"  S" HOOK-EMIT-DEFER"  TGT-WIRE-HOOK
  S" Z80-EMIT-CONST-IMPL"  S" HOOK-EMIT-CONST"  TGT-WIRE-HOOK
  S" Z80-EMIT-CREATE-IMPL" S" HOOK-EMIT-CREATE" TGT-WIRE-HOOK
  S" Z80-EMIT-VALUE-IMPL"  S" HOOK-EMIT-VALUE"  TGT-WIRE-HOOK
  S" Z80-EMIT-DOES-IMPL"   S" HOOK-EMIT-DOES"   TGT-WIRE-HOOK
  S" Z80-NAME-STR"         S" HOOK-ARCH-NAME"   TGT-WIRE-HOOK ;

: CPM-WIRE-TARGET-IMPL (: -- )
  S" CPM-OS-NAME-STR" S" HOOK-OS-NAME" TGT-WIRE-HOOK
  S" CPM-EMIT"        S" NP-EMIT"      TGT-WIRE-HOOK
  S" CPM-EMIT"        S" EMIT"         TGT-WIRE-HOOK
  S" CPM-TYPE"        S" TYPE"         TGT-WIRE-HOOK
  S" CPM-KEY"         S" NP-KEY"       TGT-WIRE-HOOK
  S" CPM-BYE"         S" NP-BYE"       TGT-WIRE-HOOK ;

: CPM-EMIT-HEADER-IMPL (: buf:addr -- ) DROP ;
: CPM-EMIT-SYSCALLS-IMPL (: -- ) ;

: CPM-WRITE-FILE-IMPL (: buf:addr len:int na:addr nu:int -- ior:int )
  W/O CREATE-FILE ?DUP IF >R DROP 2DROP R> EXIT THEN
  >R R@ WRITE-FILE ?DUP IF R> CLOSE-FILE DROP EXIT THEN
  R> CLOSE-FILE ;

VARIABLE ZC-CSZ
VARIABLE ZC-DSZ
VARIABLE ZC-MSZ
VARIABLE ZC-CBUF
VARIABLE ZC-DBUF
VARIABLE ZC-MBUF
VARIABLE ZC-OUT
VARIABLE ZC-DDELTA
VARIABLE ZC-MDELTA
VARIABLE ZC-OFF
VARIABLE ZC-SLOT
VARIABLE ZC-TOT

: Z80-RELOC-SLOT (: ha:addr -- )
  DUP ZC-SLOT !
  B-W@
  DUP Z80-DATA-BASE >= OVER Z80-META-BASE < AND IF
    ZC-DDELTA @ + ZC-SLOT @ B-W! EXIT
  THEN
  ZC-MSZ @ 0> IF
    DUP Z80-META-BASE >= OVER Z80-STACK-BASE < AND IF
      ZC-MDELTA @ + ZC-SLOT @ B-W! EXIT
    THEN
  THEN
  DROP ;

VARIABLE ZB-BUF
VARIABLE ZB-SZ
VARIABLE ZB-BMAP

: Z80-RELOC-BMAP (: buf:addr bsz:int bmap:addr bits:int -- )
  >R ZB-BMAP ! ZB-SZ ! ZB-BUF ! R>
  ZB-BMAP @ 0= IF DROP EXIT THEN
  0 ?DO
    I 1 LSHIFT ZC-OFF !
    ZC-OFF @ 2 + ZB-SZ @ <= IF
      ZB-BMAP @ I B-BMAP-SET? IF
        ZB-BUF @ ZC-OFF @ + Z80-RELOC-SLOT
      THEN
    THEN
  LOOP ;

: Z80-BUILD-COM (: buf:addr entry:any csz:int msz:int -- sz:int )
  DROP NIP
  ZC-CSZ !
  DUP ZC-OUT ! B-STG-BUF !
  B-STG-DSZ @ ZC-DSZ !
  B-STG-MSZ @ ZC-MSZ !
  ZC-CSZ @ B-STG-CSZ !

  ZC-CSZ @ ZC-DSZ @ + ZC-MSZ @ + DUP ZC-TOT !
  Z80-TPA-MAX > IF
    ." Error: CP/M .COM image exceeds TPA (" ZC-TOT @ . ." bytes > " Z80-TPA-MAX . ." )" CR ABORT
  THEN

  Z80-CODE-BASE ZC-CSZ @ + Z80-DATA-BASE - ZC-DDELTA !
  Z80-CODE-BASE ZC-CSZ @ + ZC-DSZ @ + Z80-META-BASE - ZC-MDELTA !

  ZC-CSZ @ 2 MAX VT-ALLOCATE DROP ZC-CBUF !
  ZC-DSZ @ 2 MAX VT-ALLOCATE DROP ZC-DBUF !
  ZC-MSZ @ 2 MAX VT-ALLOCATE DROP ZC-MBUF !
  ZC-CSZ @ 0> IF ZC-OUT @ ZC-CBUF @ ZC-CSZ @ CMOVE THEN
  ZC-DSZ @ 0> IF ZC-OUT @ B-STG-DOFF @ + ZC-DBUF @ ZC-DSZ @ CMOVE THEN
  ZC-MSZ @ 0> IF ZC-OUT @ B-STG-MOFF @ + ZC-MBUF @ ZC-MSZ @ CMOVE THEN

  \ Relocate recorded 16-bit immediate address slots in code
  Z80-CREL-CNT @ 0 ?DO
    Z80-CREL-PTR @ I CELLS + @ ZC-OFF !
    ZC-OFF @ 2 + ZC-CSZ @ <= IF
      ZC-CBUF @ ZC-OFF @ + Z80-RELOC-SLOT
    THEN
  LOOP

  \ Relocate data/meta cells marked in REL-D-BMAP / REL-M-BMAP
  ZC-DBUF @ ZC-DSZ @ REL-D-BMAP @ REL-D-BITS @ Z80-RELOC-BMAP
  ZC-MSZ @ 0> IF
    ZC-MBUF @ ZC-MSZ @ REL-M-BMAP @ REL-M-BITS @ Z80-RELOC-BMAP
  THEN

  \ Pack flat .COM: code | data | optional meta
  ZC-CSZ @ 0> IF ZC-CBUF @ ZC-OUT @ ZC-CSZ @ CMOVE THEN
  ZC-DSZ @ 0> IF ZC-DBUF @ ZC-OUT @ ZC-CSZ @ + ZC-DSZ @ CMOVE THEN
  ZC-MSZ @ 0> IF ZC-MBUF @ ZC-OUT @ ZC-CSZ @ + ZC-DSZ @ + ZC-MSZ @ CMOVE THEN

  ZC-CBUF @ VT-FREE DROP
  ZC-DBUF @ VT-FREE DROP
  ZC-MBUF @ VT-FREE DROP
  Z80-CREL-RESET
  ZC-TOT @ ;

: REG-Z80 (: -- )
  ['] Z80-WIRE-TARGET-IMPL
  ['] Z80-PATCH-TARGET-IMPL
  ['] Z80-EMIT-PRIMS-IMPL
  ['] Z80-EMIT-DOES-IMPL
  ['] Z80-EMIT-VALUE-IMPL
  ['] Z80-EMIT-CREATE-IMPL
  ['] Z80-EMIT-CONST-IMPL
  ['] Z80-EMIT-DEFER-IMPL
  ['] Z80-COMPILE-IR-IMPL
  2 S" z80" REGISTER-ARCH DROP

  ['] CPM-WIRE-TARGET-IMPL
  ['] B-SET-OUTBUF-IMPL
  ['] B-SET-LAYOUT-IMPL
  ['] CPM-EMIT-SYSCALLS-IMPL
  ['] CPM-WRITE-FILE-IMPL
  ['] Z80-BUILD-COM
  ['] CPM-EMIT-HEADER-IMPL
  Z80-HDR-SZ Z80-STACK-BASE Z80-META-BASE Z80-DATA-BASE Z80-CODE-BASE
  S" z80" S" cpm" REGISTER-OS DROP ;
