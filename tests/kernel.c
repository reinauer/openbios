/*
 * A UEFI program for the tests that stands in for a Linux kernel
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Prints its command line and the RAM disk that it gets from the firmware,
 * as text, and A or D for the ACPI tables and the device tree. The machine code is in image.py, made with
 *
 *   clang -target TARGET -Os -ffreestanding -fno-stack-protector -fpic
 *         -mno-red-zone -c kernel.c
 *   llvm-objcopy -O binary -j .text.start kernel.o kernel.bin
 *
 * for x86_64-elf and aarch64-elf. It must not have relocations or constants
 * in other sections.
 */

typedef unsigned long long u64;
typedef unsigned short u16;

#ifdef __x86_64__
#define EFIAPI __attribute__((ms_abi))
#else
#define EFIAPI
#endif

typedef u64 (EFIAPI *fn2)(void *, void *);
typedef u64 (EFIAPI *fn3)(void *, void *, void *);
typedef u64 (EFIAPI *fn5)(void *, void *, u64, u64 *, void *);

/* Offsets in the tables */
#define FIELD(p, offset) (*(void **)((char *)(p) + (offset)))
#define CON_OUT			64
#define BOOT_SERVICES		96
#define NUM_TABLES		104
#define TABLES			112
#define OUTPUT_STRING		8
#define ALLOCATE_POOL		64
#define HANDLE_PROTOCOL		152
#define LOCATE_DEVICE_PATH	184
#define LOAD_OPTIONS		56

#define PUT64(p, a, b) ((p)[0] = (a), (p)[1] = (b))

EFIAPI __attribute__((section(".text.start")))
u64 start(void *handle, void *st)
{
	void *con = FIELD(st, CON_OUT), *bs = FIELD(st, BOOT_SERVICES);
	fn2 print = (fn2)FIELD(con, OUTPUT_STRING);
	volatile u64 loaded_image[2], load_file2[2], path[3];
	void *image, *disk, *load, *p = (void *)path;
	char *data;
	u64 size = 0, i;
	unsigned int id;
	volatile u16 c[2];

	PUT64(loaded_image, 0x11d295625b1b31a1, 0x3b7269c9a0003f8e);
	PUT64(load_file2, 0x403efcb34006c0c1, 0x6de024876c4a6d99);
	/* Vendor media node with the GUID of Linux, then the end */
	path[0] = 0x5568e42700140304;
	path[1] = 0x55ca74ac4f3d68fc;
	path[2] = 0x0004ff7f68cc3152;

	((fn3)FIELD(bs, HANDLE_PROTOCOL))(handle, (void *)loaded_image, &image);
	print(con, FIELD(image, LOAD_OPTIONS));
	c[1] = 0;
	c[0] = '|';
	print(con, (void *)c);
	for (i = 0; i < (u64)FIELD(st, NUM_TABLES); i++) {
		id = *(volatile unsigned int *)
			((char *)FIELD(st, TABLES) + 24 * i);
		/* ACPI 2.0 and 1.0 */
		c[0] = id == 0x8868e871 || id == 0xeb9d2d30 ? 'A' : 'D';
		if (c[0] == 'A' || id == 0xb1b621d5)
			print(con, (void *)c);
	}
	c[0] = '|';
	print(con, (void *)c);
	if (((fn3)FIELD(bs, LOCATE_DEVICE_PATH))((void *)load_file2, &p, &disk))
		return 0;
	((fn3)FIELD(bs, HANDLE_PROTOCOL))(disk, (void *)load_file2, &load);
	((fn5)FIELD(load, 0))(load, p, 0, &size, 0);
	((fn3)FIELD(bs, ALLOCATE_POOL))((void *)4, (void *)size, &data);
	if (((fn5)FIELD(load, 0))(load, p, 0, &size, data))
		return 0;
	for (i = 0; i < size; i++) {
		c[0] = data[i] == '\n' ? ';' :
		       data[i] < ' ' || data[i] > '~' ? '?' : data[i];
		print(con, (void *)c);
	}
	c[0] = '|';
	print(con, (void *)c);
	return 0;
}
