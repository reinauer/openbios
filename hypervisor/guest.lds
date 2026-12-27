ENTRY(_start)
PHDRS {
    text PT_LOAD FLAGS(5);
    data PT_LOAD FLAGS(6);
}
SECTIONS {
    . = 0x10000;
    .text : { *(.text.entry) *(.text .text.*) } :text
    .rodata ALIGN(4096) : { *(.rodata .rodata.* .srodata* .note.ELFBoot) }
    .data ALIGN(4096) : { _data = .; *(.data .data.* .sdata* .got .toc) } :data
    .bss ALIGN(4096) : { *(.bss .bss.* .sbss* COMMON) }
    . = ALIGN(16) + 65536;
    _stack_top = .;
    _end = .;
    ASSERT(_end < 0x100000, "guest overlaps service buffer")
    /DISCARD/ : { *(.comment* .note.* .eh_frame*) }
}
