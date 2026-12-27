ENTRY(_start)
SECTIONS {
    . = 0x400000;
    .text : { *(.text.entry) *(.text .text.*) }
    .rodata : { *(.rodata .rodata.*) }
    /DISCARD/ : { *(.comment* .note.* .eh_frame*) }
}
