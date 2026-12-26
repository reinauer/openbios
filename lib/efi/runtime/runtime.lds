/* The runtime services image, linked at 0. It has to run at any address,
 * so it must not need relocations. */

SECTIONS
{
	. = 0;
	_image = .;
	/* struct efi_rt_header */
	.header : {
		QUAD(0x5452494645424f4f)
		QUAD(ABSOLUTE(_data))
		QUAD(ABSOLUTE(_edata))
		QUAD(ABSOLUTE(_end))
		QUAD(ABSOLUTE(rt_init))
		QUAD(ABSOLUTE(rt_data))
	}
	.text : { *(.text .text.*) }
	.rodata : { *(.rodata .rodata.* .srodata .srodata.*) }
	.rela.dyn : { *(.rela .rela.*) }
	ASSERT(SIZEOF(.rela.dyn) == 0, "The runtime services need relocations")
	.dynamic : { *(.dynamic) }
	.dynsym : { *(.dynsym) }
	.dynstr : { *(.dynstr) }
	.hash : { *(.hash) }
	.gnu.hash : { *(.gnu.hash) }

	. = ALIGN(DEFINED(RT_ALIGN) ? RT_ALIGN : 4096);
	_data = .;
	.data : { *(.data .data.* .sdata .sdata.*) *(.got) *(.got.plt) }
	. = ALIGN(16);
	_edata = .;
	.bss : { *(.bss .bss.* .sbss .sbss.*) *(COMMON) }
	_end = .;

	/DISCARD/ : { *(.comment) *(.note .note.*) *(.eh_frame) *(.interp) }
}
