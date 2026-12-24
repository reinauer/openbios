/* The runtime services image, linked at 0 and relocated when it is loaded */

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
		QUAD(ABSOLUTE(_rela))
		QUAD(ABSOLUTE(_erela))
		QUAD(ABSOLUTE(rt_data))
	}
	.text : { *(.text .text.*) }
	.rodata : { *(.rodata .rodata.*) }
	. = ALIGN(8);
	_rela = .;
	.rela.dyn : { *(.rela .rela.*) }
	_erela = .;
	.dynamic : { *(.dynamic) }
	.dynsym : { *(.dynsym) }
	.dynstr : { *(.dynstr) }
	.hash : { *(.hash) }
	.gnu.hash : { *(.gnu.hash) }

	. = ALIGN(4096);
	_data = .;
	.data : { *(.data .data.*) *(.got) *(.got.plt) }
	. = ALIGN(16);
	_edata = .;
	.bss : { *(.bss .bss.*) *(COMMON) }
	_end = .;

	/DISCARD/ : { *(.comment) *(.note .note.*) *(.eh_frame) *(.interp) }
}
