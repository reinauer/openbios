/* QEMU Niagara POR and WDR vectors. The loader places the image in HV RAM. */
	.text
	.org 0x20
	sethi %hi(0x100000), %g1
	jmp %g1
	 nop
	.org 0x40
	sethi %hi(0x100000), %g1
	jmp %g1
	 nop
