/*
 * ACPI and SMBIOS tables from QEMU
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * QEMU generates the tables, but only the firmware knows where they are going
 * to be in memory. The file "etc/table-loader" is a list of commands that
 * tell how to put them in place. Each has 128 bytes, the numbers in them are
 * little-endian and not aligned.
 */

#include "config.h"
#include "libc/string.h"
#include "libc/stdlib.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define NAME_SIZE	56
#define COMMAND_SIZE	128
#define MAX_FILES	16

enum {
	CMD_ALLOCATE = 1,	/* name, alignment, zone */
	CMD_ADD_POINTER,	/* name, name of the target, offset, size */
	CMD_ADD_CHECKSUM,	/* name, offset, start, length */
	CMD_WRITE_POINTER,	/* tells QEMU an address */
};

static struct file {
	const char *name;
	uint8_t *data;
	uint32_t size;
} files[MAX_FILES];
static int n_files;

static uint32_t get32(const uint8_t *p)
{
	return p[0] | p[1] << 8 | p[2] << 16 | (uint32_t)p[3] << 24;
}

static struct file *find_file(const uint8_t *name)
{
	int i;

	for (i = 0; i < n_files; i++)
		if (!strncmp(files[i].name, (const char *)name, NAME_SIZE))
			return &files[i];
	return NULL;
}

/* Put a file into memory that the operating system leaves alone */
static void *place_file(const char *name, uint32_t align, uint32_t *size)
{
	uint8_t *buf = efi_read_fw_cfg(name, size);
	uint64_t base;

	if (!buf)
		return NULL;
	if (align < EFI_PAGE_SIZE)
		align = EFI_PAGE_SIZE;
	if (efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_ACPI_RECLAIM_MEMORY,
			       EFI_PAGES((uint64_t)*size + align - EFI_PAGE_SIZE),
			       &base) != EFI_SUCCESS) {
		free(buf);
		return NULL;
	}
	base = (base + align - 1) & ~((uint64_t)align - 1);
	memcpy((void *)base, buf, *size);
	free(buf);
	return (void *)base;
}

static int allocate(const uint8_t *cmd)
{
	struct file *f = &files[n_files];
	uint32_t align = get32(cmd + NAME_SIZE);

	if (n_files == MAX_FILES || cmd[NAME_SIZE - 1] || (align & (align - 1)))
		return -1;
	f->name = (const char *)cmd;
	f->data = place_file(f->name, align, &f->size);
	if (!f->data)
		return -1;
	n_files++;
	return 0;
}

static int add_pointer(const uint8_t *cmd)
{
	struct file *f = find_file(cmd), *target = find_file(cmd + NAME_SIZE);
	uint32_t offset = get32(cmd + 2 * NAME_SIZE);
	unsigned int size = cmd[2 * NAME_SIZE + 4], i;
	uint64_t val = 0;

	if (!f || !target || size > 8 || (uint64_t)offset + size > f->size)
		return -1;
	for (i = size; i--;)
		val = val << 8 | f->data[offset + i];
	val += (uintptr_t)target->data;
	for (i = 0; i < size; i++)
		f->data[offset + i] = val >> (8 * i);
	/* The address has to fit */
	return size < 8 && val >> (8 * size) ? -1 : 0;
}

static int add_checksum(const uint8_t *cmd)
{
	struct file *f = find_file(cmd);
	uint32_t offset = get32(cmd + NAME_SIZE);
	uint32_t start = get32(cmd + NAME_SIZE + 4);
	uint32_t len = get32(cmd + NAME_SIZE + 8);
	uint8_t sum = 0;

	if (!f || offset >= f->size || (uint64_t)start + len > f->size)
		return -1;
	while (len--)
		sum += f->data[start++];
	f->data[offset] -= sum;
	return 0;
}

static int run_command(const uint8_t *cmd)
{
	switch (get32(cmd)) {
	case CMD_ALLOCATE:
		return allocate(cmd + 4);
	case CMD_ADD_POINTER:
		return add_pointer(cmd + 4);
	case CMD_ADD_CHECKSUM:
		return add_checksum(cmd + 4);
	case CMD_WRITE_POINTER:
		return 0;		/* only optional devices use it */
	default:
		return 0;		/* to be ignored */
	}
}

/*
 * QEMU puts the tables one after the other without gaps. Windows on ARM maps
 * them as device memory and gets an alignment fault if they start at odd
 * addresses, so copy them to better ones. The offsets are from the ACPI
 * specification 6.5, section 5.2.
 */
#define TABLE_ALIGN	64
#define TABLE_HEADER	36

#define RSDP_CHECKSUM	8
#define RSDP_REVISION	15
#define RSDP_XSDT	24
#define RSDP_CHECKSUM2	32
#define TABLE_LENGTH	4
#define TABLE_CHECKSUM	9
#define FADT_DSDT	40
#define FADT_ARM_BOOT_ARCH	129
#define FADT_X_DSDT	140

static uint8_t *arena, *arena_end;

static uint64_t get64(const uint8_t *p)
{
	return get32(p) | (uint64_t)get32(p + 4) << 32;
}

static void put(uint8_t *p, uint64_t val, int size)
{
	while (size--) {
		*p++ = val;
		val >>= 8;
	}
}

static void fix_checksum(uint8_t *table, uint32_t len, uint32_t offset)
{
	uint8_t sum = 0;
	uint32_t i;

	table[offset] = 0;
	for (i = 0; i < len; i++)
		sum += table[i];
	table[offset] = -sum;
}

/* Returns the copy, or the table itself if there is no room */
static uint8_t *copy_table(uint64_t addr)
{
	uint8_t *table = (uint8_t *)(uintptr_t)addr, *copy = arena;
	uint32_t len = get32(table + TABLE_LENGTH);

	if (len < TABLE_HEADER || len > (uint64_t)(arena_end - arena))
		return table;
	memcpy(copy, table, len);
	arena += (len + TABLE_ALIGN - 1) & ~(TABLE_ALIGN - 1);
	if (arena > arena_end)
		arena = arena_end;
	return copy;
}

static void align_tables(uint8_t *rsdp, uint8_t arm_boot_arch)
{
	uint8_t *old, *xsdt, *table, *dsdt;
	uint32_t len, i, j, next = TABLE_HEADER;
	uint64_t base, size = 0;
	int n;

	if (rsdp[RSDP_REVISION] < 2 || !get64(rsdp + RSDP_XSDT))
		return;
	old = (uint8_t *)(uintptr_t)get64(rsdp + RSDP_XSDT);
	len = get32(old + TABLE_LENGTH);

	/* Each table needs less than TABLE_ALIGN more than in the files */
	for (n = 0; n < n_files; n++)
		size += files[n].size;
	size += (len / 8 + 2) * TABLE_ALIGN;
	if (efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, EFI_ACPI_RECLAIM_MEMORY,
			       EFI_PAGES(size), &base) != EFI_SUCCESS)
		return;
	arena = (uint8_t *)(uintptr_t)base;
	arena_end = arena + size;

	xsdt = copy_table((uintptr_t)old);
	if (xsdt == old)
		return;
	for (i = TABLE_HEADER; i + 8 <= len; i += 8) {
		/* QEMU 11.2 lists a table twice if there is no watchdog */
		for (j = TABLE_HEADER; j < i; j += 8)
			if (get64(old + j) == get64(old + i))
				break;
		if (j < i)
			continue;
		table = copy_table(get64(old + i));
		put(xsdt + next, (uintptr_t)table, 8);
		next += 8;
		if (memcmp(table, "FACP", 4) ||
		    get32(table + TABLE_LENGTH) < FADT_X_DSDT + 8)
			continue;
		if (!(table[FADT_ARM_BOOT_ARCH] & 1)) {
			table[FADT_ARM_BOOT_ARCH] |= arm_boot_arch;
			fix_checksum(table, get32(table + TABLE_LENGTH),
				     TABLE_CHECKSUM);
		}
		base = get64(table + FADT_X_DSDT);
		if (!base)
			base = get32(table + FADT_DSDT);
		if (!base)
			continue;
		dsdt = copy_table(base);
		put(table + FADT_X_DSDT, (uintptr_t)dsdt, 8);
		if (get32(table + FADT_DSDT))
			put(table + FADT_DSDT, (uintptr_t)dsdt >> 32 ? 0 :
			    (uintptr_t)dsdt, 4);
		fix_checksum(table, get32(table + TABLE_LENGTH), TABLE_CHECKSUM);
	}
	put(xsdt + TABLE_LENGTH, next, 4);
	fix_checksum(xsdt, next, TABLE_CHECKSUM);
	put(rsdp + RSDP_XSDT, (uintptr_t)xsdt, 8);
	fix_checksum(rsdp, 20, RSDP_CHECKSUM);
	fix_checksum(rsdp, 36, RSDP_CHECKSUM2);
}

/* Returns the RSDP, or NULL */
const void *efi_qemu_acpi(uint8_t arm_boot_arch)
{
	uint32_t size, i;
	uint8_t *script = efi_read_fw_cfg("etc/table-loader", &size);
	struct file *rsdp;

	if (!script)
		return NULL;
	for (i = 0; i + COMMAND_SIZE <= size; i += COMMAND_SIZE)
		if (run_command(script + i)) {
			printk("Cannot load the ACPI tables of QEMU\n");
			return NULL;
		}
	/* The names in files[] point into the script, so it stays */
	rsdp = find_file((const uint8_t *)"etc/acpi/rsdp");
	if (!rsdp || rsdp->size < 36)
		return NULL;
	align_tables(rsdp->data, arm_boot_arch);
	return rsdp->data;
}

/* Returns an SMBIOS 3 entry point, or NULL */
const void *efi_qemu_smbios3(void)
{
	uint32_t size, tables_size, i;
	uint8_t *anchor = place_file("etc/smbios/smbios-anchor", 0, &size);
	uint8_t *tables = place_file("etc/smbios/smbios-tables", 0, &tables_size);
	uint8_t sum = 0;

	/* SMBIOS specification 3.0, section 5.2.2 */
	if (!anchor || !tables || size < 24 || memcmp(anchor, "_SM3_", 5))
		return NULL;
	for (i = 0; i < 8; i++)
		anchor[16 + i] = (uint64_t)(uintptr_t)tables >> (8 * i);
	anchor[5] = 0;
	for (i = 0; i < anchor[6] && i < size; i++)
		sum += anchor[i];
	anchor[5] = -sum;
	return anchor;
}
