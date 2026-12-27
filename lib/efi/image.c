/*
 * UEFI images: loading, relocating, starting and leaving PE32+ files
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/arch.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define PE_SIGNATURE		0x00004550	/* "PE\0\0" */
#define PE32PLUS_MAGIC		0x20b
#define PE_DIR_SECURITY		4
#define PE_DIR_BASERELOC	5
#define PE_RELOCS_STRIPPED	0x0001

#define REL_ABSOLUTE	0
#define REL_HIGHLOW	3
#define REL_DIR64	10

struct pe_header {
	uint32_t signature;
	uint16_t machine;
	uint16_t n_sections;
	uint32_t timestamp;
	uint32_t symbols;
	uint32_t n_symbols;
	uint16_t optional_size;
	uint16_t characteristics;

	/* Optional header, PE32+ */
	uint16_t magic;
	uint8_t linker[2];
	uint32_t code_size;
	uint32_t data_size;
	uint32_t bss_size;
	uint32_t entry;
	uint32_t code_base;
	uint64_t image_base;
	uint32_t section_align;
	uint32_t file_align;
	uint16_t versions[6];
	uint32_t win32_version;
	uint32_t image_size;
	uint32_t headers_size;
	uint32_t checksum;
	uint16_t subsystem;
	uint16_t dll_characteristics;
	uint64_t stack_heap[4];
	uint32_t loader_flags;
	uint32_t n_dirs;
	struct {
		uint32_t rva;
		uint32_t size;
	} dir[];
};

struct pe_section {
	char name[8];
	uint32_t virtual_size;
	uint32_t rva;
	uint32_t raw_size;
	uint32_t raw_offset;
	uint32_t unused[3];
	uint32_t characteristics;
};

struct pe_reloc_block {
	uint32_t rva;
	uint32_t size;
	uint16_t entry[];
};

struct image {
	efi_loaded_image_t info;
	struct image *parent;		/* the image that started this one */
	efi_handle_t handle;
	efi_device_path_t *path;
	void *entry;
	uint64_t base;
	uint64_t link_base;
	efi_uintn_t pages;
	uint16_t subsystem;
	int started;
	void *frame;
	efi_uintn_t exit_data_size;
	efi_char16_t *exit_data;
};

static struct image *current;

static efi_status_t relocate(uint8_t *base, uint32_t image_size,
			     uint32_t rva, uint32_t size, uint64_t delta)
{
	uint32_t end = rva + size;

	if (end < rva || end > image_size)
		return EFI_LOAD_ERROR;
	while (end - rva >= sizeof(struct pe_reloc_block)) {
		struct pe_reloc_block *b = (void *)(base + rva);
		uint32_t n, i;

		if (b->size < sizeof(*b) || b->size > end - rva)
			return EFI_LOAD_ERROR;
		n = (b->size - sizeof(*b)) / 2;
		for (i = 0; i < n; i++) {
			uint64_t at = (uint64_t)b->rva + (b->entry[i] & 0xfff);

			if (at + 8 > image_size && b->entry[i] >> 12)
				return EFI_LOAD_ERROR;
			switch (b->entry[i] >> 12) {
			case REL_ABSOLUTE:
				break;
			case REL_HIGHLOW:
				*(uint32_t *)(base + at) += delta;
				break;
			case REL_DIR64:
				*(uint64_t *)(base + at) += delta;
				break;
			default:
				return EFI_UNSUPPORTED;
			}
		}
		rva += b->size;
	}
	return EFI_SUCCESS;
}

/* Check the headers and return the position of the PE header, or 0 */
static uint32_t check_headers(const uint8_t *file, efi_uintn_t size)
{
	const struct pe_header *pe;
	uint64_t offset;

	if (size < 0x40 || file[0] != 'M' || file[1] != 'Z')
		return 0;
	offset = *(const uint32_t *)(file + 0x3c);
	if (offset < 0x40 || offset + sizeof(*pe) > size)
		return 0;
	pe = (const struct pe_header *)(file + offset);
	if (pe->signature != PE_SIGNATURE || pe->magic != PE32PLUS_MAGIC ||
	    pe->optional_size < sizeof(*pe) - 24 ||
	    pe->n_dirs > (pe->optional_size - (sizeof(*pe) - 24)) / 8 ||
	    offset + 24 + pe->optional_size +
	    pe->n_sections * sizeof(struct pe_section) > size ||
	    pe->headers_size > size || pe->headers_size > pe->image_size ||
	    pe->entry >= pe->image_size)
		return 0;
	return offset;
}

/* This leaves out the checksum, the signatures, and the entry that tells
 * where they are. The sections are taken in the order of the file. */
int efi_hash_image(const void *data, efi_uintn_t size,
		   void (*update)(void *, const void *, efi_uintn_t),
		   void *context)
{
	const uint8_t *file = data;
	const struct pe_header *pe;
	const struct pe_section *s, *next;
	uint32_t offset = check_headers(file, size), signatures = 0;
	uint64_t pos, done, last = 0;
	int i, left = 0;

	if (!offset)
		return -1;
	pe = (const struct pe_header *)(file + offset);
	pos = (const uint8_t *)&pe->checksum - file;
	update(context, file, pos);
	pos += sizeof(pe->checksum);
	if (pe->n_dirs > PE_DIR_SECURITY) {
		uint64_t entry = (const uint8_t *)&pe->dir[PE_DIR_SECURITY] - file;

		update(context, file + pos, entry - pos);
		pos = entry + sizeof(pe->dir[0]);
		signatures = pe->dir[PE_DIR_SECURITY].size;
	}
	/* The table of the sections has to be covered, too */
	if (pos > pe->headers_size ||
	    offset + 24 + pe->optional_size +
	    pe->n_sections * sizeof(struct pe_section) > pe->headers_size)
		return -1;
	update(context, file + pos, pe->headers_size - pos);
	done = pe->headers_size;

	s = (const struct pe_section *)((const uint8_t *)pe + 24 +
					pe->optional_size);
	for (i = 0; i < pe->n_sections; i++)
		if (s[i].raw_size)
			left++;
	/* Two at the same place would leave some of them out */
	for (; left; left--) {
		next = NULL;
		for (i = 0; i < pe->n_sections; i++)
			if (s[i].raw_size && s[i].raw_offset >= last &&
			    (!next || s[i].raw_offset < next->raw_offset))
				next = &s[i];
		if (!next || (uint64_t)next->raw_offset + next->raw_size > size)
			return -1;
		update(context, file + next->raw_offset, next->raw_size);
		done += next->raw_size;
		last = (uint64_t)next->raw_offset + 1;
	}
	if (done + signatures < size)
		update(context, file + done, size - signatures - done);
	return 0;
}

const uint8_t *efi_signature_table(const void *file, efi_uintn_t size,
				   uint32_t *len)
{
	uint32_t offset = check_headers(file, size);
	const struct pe_header *pe;

	*len = 0;
	if (!offset)
		return NULL;
	pe = (const struct pe_header *)((const uint8_t *)file + offset);
	/* This one is a place in the file */
	if (pe->n_dirs <= PE_DIR_SECURITY ||
	    pe->dir[PE_DIR_SECURITY].rva > size ||
	    pe->dir[PE_DIR_SECURITY].size > size - pe->dir[PE_DIR_SECURITY].rva)
		return NULL;
	*len = pe->dir[PE_DIR_SECURITY].size;
	return (const uint8_t *)file + pe->dir[PE_DIR_SECURITY].rva;
}

static efi_status_t load_pe(struct image *image, const uint8_t *file,
			    efi_uintn_t size)
{
	const struct pe_header *pe;
	const struct pe_section *s;
	uint32_t offset = check_headers(file, size);
	uint32_t code_type, data_type;
	uint64_t align, start;
	efi_status_t status;
	uint8_t *base;
	int i;

	if (!offset)
		return EFI_LOAD_ERROR;
	pe = (const struct pe_header *)(file + offset);
	if (pe->machine != EFI_MACHINE)
		return EFI_UNSUPPORTED;

	switch (pe->subsystem) {
	case EFI_SUBSYSTEM_APPLICATION:
		code_type = EFI_LOADER_CODE;
		data_type = EFI_LOADER_DATA;
		break;
	case EFI_SUBSYSTEM_BOOT_DRIVER:
		code_type = EFI_BOOT_SERVICES_CODE;
		data_type = EFI_BOOT_SERVICES_DATA;
		break;
	case EFI_SUBSYSTEM_RUNTIME_DRIVER:
		code_type = EFI_RUNTIME_SERVICES_CODE;
		data_type = EFI_RUNTIME_SERVICES_DATA;
		break;
	default:
		return EFI_UNSUPPORTED;
	}

	/* Without relocations it has to go where it was linked */
	align = pe->section_align > EFI_PAGE_SIZE ? pe->section_align : 0;
	if (align & (align - 1))
		return EFI_LOAD_ERROR;
	image->pages = EFI_PAGES((uint64_t)pe->image_size + align);
	image->base = pe->image_base;
	if (pe->characteristics & PE_RELOCS_STRIPPED)
		status = efi_allocate_pages(EFI_ALLOCATE_ADDRESS, code_type,
					    image->pages, &image->base);
	else
		status = efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES, code_type,
					    image->pages, &image->base);
	if (status != EFI_SUCCESS) {
		image->pages = 0;
		return status;
	}
	start = align ? (image->base + align - 1) & ~(align - 1) : image->base;
	base = (uint8_t *)start;

	memset(base, 0, pe->image_size);
	memcpy(base, file, pe->headers_size);
	s = (const struct pe_section *)((const uint8_t *)pe + 24 + pe->optional_size);
	for (i = 0; i < pe->n_sections; i++, s++) {
		uint32_t len = s->raw_size;

		if (s->virtual_size && len > s->virtual_size)
			len = s->virtual_size;
		if ((uint64_t)s->rva + (len > s->virtual_size ? len : s->virtual_size)
		    > pe->image_size)
			return EFI_LOAD_ERROR;
		if (!len)
			continue;
		if ((uint64_t)s->raw_offset + len > size)
			return EFI_LOAD_ERROR;
		memcpy(base + s->rva, file + s->raw_offset, len);
	}

	if (start != pe->image_base && pe->n_dirs > PE_DIR_BASERELOC &&
	    pe->dir[PE_DIR_BASERELOC].size) {
		status = relocate(base, pe->image_size,
				  pe->dir[PE_DIR_BASERELOC].rva,
				  pe->dir[PE_DIR_BASERELOC].size,
				  start - pe->image_base);
		if (status != EFI_SUCCESS)
			return status;
	}
	if (arch_hooks.sync_icache)
		arch_hooks.sync_icache((char *)base, (char *)base + pe->image_size);

	image->subsystem = pe->subsystem;
	image->link_base = pe->image_base;
	image->entry = base + pe->entry;
	image->info.image_base = base;
	image->info.image_size = pe->image_size;
	image->info.image_code_type = code_type;
	image->info.image_data_type = data_type;
	return EFI_SUCCESS;
}

static struct image *find_image(efi_handle_t handle)
{
	/* info is the first member */
	return efi_get_protocol(handle, &efi_guid_loaded_image);
}

static void free_image(struct image *image)
{
	if (image->pages)
		efi_free_pages(image->base, image->pages);
	efi_free_pool(image->path);
	efi_free_pool(image->info.file_path);
	efi_free(image);
}

static efi_device_path_t *copy_path(const efi_device_path_t *path)
{
	efi_uintn_t size = efi_device_path_size(path) + sizeof(*path);
	void *copy = efi_alloc(size);

	if (copy)
		memcpy(copy, path, size);
	return copy;
}

/* Read the file named by the file path nodes of a device path */
static efi_status_t read_image(efi_handle_t volume, const efi_device_path_t *path,
			       void **data, efi_uintn_t *size)
{
	efi_char16_t name[256];
	unsigned int n = 0, i, len;

	for (; path->type != EFI_DP_END;
	     path = (const void *)((const uint8_t *)path + EFI_DP_LENGTH(path))) {
		const uint8_t *s = (const uint8_t *)(path + 1);

		if (path->type != EFI_DP_MEDIA || path->subtype != EFI_DP_FILE)
			return EFI_NOT_FOUND;
		if (n && name[n - 1] != '\\' && n < 255)
			name[n++] = '\\';
		len = (EFI_DP_LENGTH(path) - sizeof(*path)) / 2;
		for (i = 0; i < len && (s[2 * i] | s[2 * i + 1]); i++) {
			if (n == 255)
				return EFI_NOT_FOUND;
			name[n++] = s[2 * i] | s[2 * i + 1] << 8;
		}
	}
	name[n] = 0;
	return efi_read_file(volume, name, data, size);
}

efi_status_t EFIAPI efi_load_image(efi_bool_t boot_policy, efi_handle_t parent,
				   efi_device_path_t *path, void *source,
				   efi_uintn_t source_size, efi_handle_t *handle)
{
	struct image *image;
	efi_device_path_t *file = path;
	efi_handle_t device = NULL;
	efi_status_t status;
	void *data = NULL;

	if (!handle || (!source && !path))
		return EFI_INVALID_PARAMETER;
	if (path && efi_bs.locate_device_path(&efi_guid_file_system, &file,
					      &device) != EFI_SUCCESS && source)
		efi_bs.locate_device_path(&efi_guid_network, &file, &device);
	if (!source) {
		if (!device)
			return EFI_NOT_FOUND;
		status = read_image(device, file, &data, &source_size);
		if (status != EFI_SUCCESS)
			return status;
		source = data;
	}
	status = efi_check_program(source, source_size);
	if (status != EFI_SUCCESS) {
		efi_free_pool(data);
		return status;
	}

	image = efi_alloc(sizeof(*image));
	if (!image) {
		efi_free_pool(data);
		return EFI_OUT_OF_RESOURCES;
	}
	if (path) {
		/* The program may free its path */
		image->path = copy_path(path);
		image->info.file_path = copy_path(file);
	}
	image->info.device_handle = device;
	image->info.revision = 0x1000;
	image->info.parent_handle = parent;
	image->info.system_table = &efi_st;

	status = load_pe(image, source, source_size);
	if (status == EFI_SUCCESS)
		efi_measure_image(source, source_size, &image->info,
				  image->link_base, image->subsystem, path);
	efi_free_pool(data);
	if (status == EFI_SUCCESS)
		status = efi_bs.install_multiple(&image->handle,
				&efi_guid_loaded_image, &image->info,
				&efi_guid_loaded_image_device_path, image->path, NULL);
	if (status != EFI_SUCCESS) {
		free_image(image);
		return status;
	}
	*handle = image->handle;
	return EFI_SUCCESS;
}

static efi_status_t unload(struct image *image)
{
	efi_handle_t handle = image->handle;

	efi_bs.uninstall_protocol(handle, &efi_guid_loaded_image_device_path,
		efi_get_protocol(handle, &efi_guid_loaded_image_device_path));
	efi_bs.uninstall_protocol(handle, &efi_guid_loaded_image, &image->info);
	free_image(image);
	return EFI_SUCCESS;
}

efi_status_t EFIAPI efi_unload_image(efi_handle_t handle)
{
	struct image *image = find_image(handle);
	efi_status_t status;

	if (!image)
		return EFI_INVALID_PARAMETER;
	if (image->started) {
		if (!image->info.unload)
			return EFI_UNSUPPORTED;
		status = image->info.unload(handle);
		if (status != EFI_SUCCESS)
			return status;
	}
	return unload(image);
}

efi_status_t EFIAPI efi_start_image(efi_handle_t handle, efi_uintn_t *data_size,
				    efi_char16_t **data)
{
	struct image *image = find_image(handle);
	void *stack = NULL;
	uint64_t memory = 0;
	efi_status_t status;

	if (!image || image->started)
		return EFI_INVALID_PARAMETER;

	/* The first program gets a stack, others go on with their parent's */
	if (!current) {
		status = efi_allocate_pages(EFI_ALLOCATE_ANY_PAGES,
					    EFI_BOOT_SERVICES_DATA,
					    EFI_PAGES(EFI_STACK_SIZE), &memory);
		if (status != EFI_SUCCESS)
			return status;
		stack = (void *)(memory + EFI_STACK_SIZE);
	}

	image->started = 1;
	image->parent = current;
	current = image;
	if (stack)
		arch_efi_wakeup(1);
	status = efi_enter(&image->frame, image->entry, handle, &efi_st, stack);
	if (stack) {
		arch_efi_wakeup(0);
		efi_network_close();
	}
	current = image->parent;

	if (memory)
		efi_free_pages(memory, EFI_PAGES(EFI_STACK_SIZE));
	if (data_size)
		*data_size = image->exit_data_size;
	if (data)
		*data = image->exit_data;
	else if (image->exit_data)
		efi_free_pool(image->exit_data);

	/* Drivers stay in memory if they were successful */
	if (image->subsystem == EFI_SUBSYSTEM_APPLICATION || status != EFI_SUCCESS)
		unload(image);
	return status;
}

efi_status_t EFIAPI efi_exit(efi_handle_t handle, efi_status_t status,
			     efi_uintn_t data_size, efi_char16_t *data)
{
	struct image *image = find_image(handle);

	if (!image)
		return EFI_INVALID_PARAMETER;
	if (!image->started)
		return unload(image);
	if (image != current)
		return EFI_INVALID_PARAMETER;
	if (data) {
		image->exit_data_size = data_size;
		image->exit_data = data;
	}
	efi_leave(image->frame, status);
}
