! A program for the test sparc-client-map in cases.py, as machine code in
! image.py:
!
!   sparc-elf-as -o map.o client-map-sparc32.S
!   sparc-elf-objcopy -O binary map.o map.bin && xxd -p -c 38 map.bin
!
! It asks the firmware to map 1 MB of memory at an address of its choice.
	.text
_start:	save	%sp, -96, %sp
	mov	%i0, %l0
	ld	[%l0 + 0xa4], %l1
	clr	%o0
	clr	%o1
	set	0x4000, %o2
	call	%l1
	 set	0x100000, %o3
	mov	%o0, %o1
1:	call	2f
	 add	%o7, 3f - 1b, %o0
2:	ld	[%l0 + 0x7c], %l1
	call	%l1
	 nop
	ret
	 restore
3:	.asciz	".\" map \" dup u. l@ u. .\" |\""
	.align	4
