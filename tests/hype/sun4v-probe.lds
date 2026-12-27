ENTRY(_start)
SECTIONS {
    . = 0x400000;
    .text : { *(.text.entry) *(.text .text.*) }
    .rodata : { *(.rodata .rodata.*) }
    .bss : { *(.bss .bss.*) }
    ASSERT(. <= 0x402000, "client interface overlaps swapper_pg_dir")
    /DISCARD/ : { *(.comment* .note.* .eh_frame*) }
}
