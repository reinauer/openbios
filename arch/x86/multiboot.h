/* multiboot.h
 * tag: header for multiboot
 *
 * Copyright (C) 2003 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

/* magic number for multiboot header */
#define MULTIBOOT_HEADER_MAGIC		0x1BADB002

/* flags for multiboot header */
#define MULTIBOOT_HEADER_FLAGS		0x00000003

/* magic number passed by multiboot-compliant boot loader.  */
#define MULTIBOOT_BOOTLOADER_MAGIC	0x2BADB002

/* The size of our stack (8KB).  */
#define STACK_SIZE			0x2000

/* C symbol format. HAVE_ASM_USCORE is defined by configure.  */
#ifdef HAVE_ASM_USCORE
# define EXT_C(sym)			_ ## sym
#else
# define EXT_C(sym)			sym
#endif

#ifndef ASM
/* We don't want these declarations in boot.S  */

/* multiboot header */
typedef struct multiboot_header {
	unsigned int magic;
	unsigned int flags;
	unsigned int checksum;
	unsigned int header_addr;
	unsigned int load_addr;
	unsigned int load_end_addr;
	unsigned int bss_end_addr;
	unsigned int entry_addr;
} multiboot_header_t;

/* symbol table for a.out */
typedef struct aout_symbol_table {
	unsigned int tabsize;
	unsigned int strsize;
	unsigned int addr;
	unsigned int reserved;
} aout_symbol_table_t;

/* section header table for ELF */
typedef struct elf_section_header_table {
	unsigned int num;
	unsigned int size;
	unsigned int addr;
	unsigned int shndx;
} elf_section_header_table_t;

/* multiboot information */
typedef struct multiboot_info {
	unsigned int flags;
	unsigned int mem_lower;
	unsigned int mem_upper;
	unsigned int boot_device;
	unsigned int cmdline;
	unsigned int mods_count;
	unsigned int mods_addr;
	union {
		aout_symbol_table_t aout_sym;
		elf_section_header_table_t elf_sec;
	} u;
	unsigned int mmap_length;
	unsigned int mmap_addr;
} multiboot_info_t;

/* module structure */
typedef struct module {
	unsigned int mod_start;
	unsigned int mod_end;
	unsigned int string;
	unsigned int reserved;
} module_t;

/* memory map. Be careful that the offset 0 is base_addr_low
   but no size.  */
typedef struct memory_map {
	unsigned int size;
	unsigned int base_addr_low;
	unsigned int base_addr_high;
	unsigned int length_low;
	unsigned int length_high;
	unsigned int type;
} memory_map_t;

#endif				/* ! ASM */
