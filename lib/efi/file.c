/*
 * UEFI file system protocol on top of the FAT package
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Volumes are read-only.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define MAX_PATH	512

static const efi_guid_t guid_file_info =
	{ 0x09576e92, 0x6d3f, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
static const efi_guid_t guid_file_system_info =
	{ 0x09576e93, 0x6d3f, 0x11d2, { 0x8e, 0x39, 0x00, 0xa0, 0xc9, 0x69, 0x72, 0x3b } };
static const efi_guid_t guid_volume_label =
	{ 0xdb47d7d3, 0xfe81, 0x11d3, { 0x9a, 0x35, 0x00, 0x90, 0x27, 0x3f, 0xc1, 0x4d } };

struct volume {
	efi_file_system_t fs;		/* first member */
	unsigned long disk;
	uint64_t offset;
	uint64_t size;
	uint32_t block_size;
};

struct file {
	efi_file_t proto;		/* first member */
	struct volume *volume;
	unsigned long ih;
	struct efi_dirent info;
	uint64_t pos;			/* number of the entry in directories */
	char path[MAX_PATH];		/* "" for the root, or "\dir\file" */
};

static int is_dir(const struct file *f)
{
	return f->info.attr & EFI_FILE_DIRECTORY;
}

/* Add a name to a path and resolve "." and "..". Returns 0 if it is too long
 * or has characters that the FAT package does not know. */
static int join_path(char *path, const efi_char16_t *name)
{
	unsigned int len = strlen(path);

	if (*name == '\\')
		len = 0;
	while (*name) {
		unsigned int start = len;

		while (*name == '\\')
			name++;
		if (!*name)
			break;
		if (len + 1 >= MAX_PATH)
			return 0;
		path[len++] = '\\';
		for (; *name && *name != '\\'; name++) {
			if (*name >= 0x80 || len + 1 >= MAX_PATH)
				return 0;
			path[len++] = *name;
		}
		if (len - start == 2 && path[start + 1] == '.')
			len = start;
		else if (len - start == 3 && path[start + 1] == '.' &&
			 path[start + 2] == '.')
			for (len = start; len && path[--len] != '\\'; )
				;
	}
	path[len] = 0;
	return 1;
}

static efi_status_t open_file(struct volume *v, const char *base,
			      const efi_char16_t *name, efi_file_t **new);

static efi_status_t EFIAPI file_open(efi_file_t *this, efi_file_t **new,
				     const efi_char16_t *name, uint64_t mode,
				     uint64_t attributes)
{
	struct file *f = (struct file *)this;

	if (!new || !name)
		return EFI_INVALID_PARAMETER;
	if (efi_exited)
		return EFI_UNSUPPORTED;
	if (mode != EFI_FILE_MODE_READ)
		return EFI_WRITE_PROTECTED;
	return open_file(f->volume, f->path, name, new);
}

static efi_status_t EFIAPI file_close(efi_file_t *this)
{
	struct file *f = (struct file *)this;

	if (!efi_exited)
		efi_close_fat(f->ih);
	efi_free(f);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_delete(efi_file_t *this)
{
	file_close(this);
	return 2;	/* EFI_WARN_DELETE_FAILURE */
}

static void dos_time(efi_time_t *t, const struct efi_dirent *d)
{
	memset(t, 0, sizeof(*t));
	if (!d->date)
		return;
	t->year = 1980 + (d->date >> 9);
	t->month = d->date >> 5 & 15;
	t->day = d->date & 31;
	t->hour = d->time >> 11;
	t->minute = d->time >> 5 & 63;
	t->second = (d->time & 31) * 2;
	t->time_zone = 0x7ff;		/* unspecified */
}

static efi_status_t fill_info(const struct volume *v, const struct efi_dirent *d,
			      efi_uintn_t *size, void *buf)
{
	efi_file_info_t *info = buf;
	unsigned int len = strlen(d->name) + 1, i;
	efi_uintn_t need = sizeof(*info) + len * sizeof(efi_char16_t);

	if (*size < need) {
		*size = need;
		return EFI_BUFFER_TOO_SMALL;
	}
	if (!buf)
		return EFI_INVALID_PARAMETER;
	*size = need;
	info->size = need;
	info->file_size = d->size;
	info->physical_size = (d->size + v->block_size - 1) &
			      ~(uint64_t)(v->block_size - 1);
	dos_time(&info->modification_time, d);
	info->create_time = info->last_access_time = info->modification_time;
	info->attribute = d->attr & 0x37;
	for (i = 0; i < len; i++)
		info->file_name[i] = (uint8_t)d->name[i];
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_read(efi_file_t *this, efi_uintn_t *size, void *buf)
{
	struct file *f = (struct file *)this;
	struct efi_dirent d;
	efi_status_t status;
	long n;

	if (!size)
		return EFI_INVALID_PARAMETER;
	if (efi_exited)
		return EFI_UNSUPPORTED;
	if (is_dir(f)) {
		if (!efi_readdir_fat(f->ih, f->pos, &d)) {
			*size = 0;
			return EFI_SUCCESS;
		}
		status = fill_info(f->volume, &d, size, buf);
		if (status == EFI_SUCCESS)
			f->pos++;
		return status;
	}
	if (f->pos > f->info.size)
		return EFI_DEVICE_ERROR;
	if (*size > f->info.size - f->pos)
		*size = f->info.size - f->pos;
	if (!*size)
		return EFI_SUCCESS;
	if (!buf)
		return EFI_INVALID_PARAMETER;
	n = efi_read_fat(f->ih, f->pos, buf, *size);
	if (n < 0 || (efi_uintn_t)n != *size)
		return EFI_DEVICE_ERROR;
	f->pos += n;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_write(efi_file_t *this, efi_uintn_t *size, void *buf)
{
	return EFI_WRITE_PROTECTED;
}

static efi_status_t EFIAPI file_get_position(efi_file_t *this, uint64_t *pos)
{
	struct file *f = (struct file *)this;

	if (is_dir(f))
		return EFI_UNSUPPORTED;
	*pos = f->pos;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_set_position(efi_file_t *this, uint64_t pos)
{
	struct file *f = (struct file *)this;

	if (is_dir(f) && pos)
		return EFI_UNSUPPORTED;
	f->pos = pos == ~0ULL ? f->info.size : pos;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_get_info(efi_file_t *this, const efi_guid_t *type,
					 efi_uintn_t *size, void *buf)
{
	struct file *f = (struct file *)this;
	efi_file_system_info_t *info = buf;
	/* The structure without padding at the end, and an empty label */
	efi_uintn_t need = __builtin_offsetof(efi_file_system_info_t, volume_label) +
			   sizeof(efi_char16_t);

	if (!type || !size)
		return EFI_INVALID_PARAMETER;
	if (efi_guid_equal(type, &guid_file_info))
		return fill_info(f->volume, &f->info, size, buf);
	if (efi_guid_equal(type, &guid_volume_label))
		need = sizeof(efi_char16_t);
	else if (!efi_guid_equal(type, &guid_file_system_info))
		return EFI_UNSUPPORTED;

	if (*size < need) {
		*size = need;
		return EFI_BUFFER_TOO_SMALL;
	}
	if (!buf)
		return EFI_INVALID_PARAMETER;
	*size = need;
	memset(buf, 0, need);
	if (need > sizeof(efi_char16_t)) {
		info->size = need;
		info->read_only = 1;
		info->volume_size = f->volume->size;
		info->block_size = f->volume->block_size;
	}
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_set_info(efi_file_t *this, const efi_guid_t *type,
					 efi_uintn_t size, void *buf)
{
	return EFI_WRITE_PROTECTED;
}

static efi_status_t EFIAPI file_flush(efi_file_t *this)
{
	return EFI_SUCCESS;
}

static const efi_file_t file_methods = {
	.revision = 0x00010000,
	.open = file_open,
	.close = file_close,
	.delete = file_delete,
	.read = file_read,
	.write = file_write,
	.get_position = file_get_position,
	.set_position = file_set_position,
	.get_info = file_get_info,
	.set_info = file_set_info,
	.flush = file_flush,
};

static efi_status_t open_file(struct volume *v, const char *base,
			      const efi_char16_t *name, efi_file_t **new)
{
	struct file *f = efi_alloc(sizeof(*f));
	const char *s;

	if (!f)
		return EFI_OUT_OF_RESOURCES;
	f->proto = file_methods;
	f->volume = v;
	strcpy(f->path, base);
	if (join_path(f->path, name))
		f->ih = efi_open_fat(v->disk, v->offset, f->path);
	if (!f->ih) {
		efi_free(f);
		return EFI_NOT_FOUND;
	}
	efi_stat_fat(f->ih, &f->info);
	s = strrchr(f->path, '\\');
	if (s)
		strncpy(f->info.name, s + 1, sizeof(f->info.name) - 1);
	*new = &f->proto;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI open_volume(efi_file_system_t *this, efi_file_t **root)
{
	if (!root)
		return EFI_INVALID_PARAMETER;
	if (efi_exited)
		return EFI_UNSUPPORTED;
	return open_file((struct volume *)this, "", u"", root);
}

/* Returns NULL if there is no FAT file system */
efi_file_system_t *efi_mount(unsigned long disk, uint64_t offset, uint64_t size,
			     uint32_t block_size)
{
	struct volume *v;
	unsigned long ih = efi_open_fat(disk, offset, "");

	if (!ih)
		return NULL;
	efi_close_fat(ih);
	v = efi_alloc(sizeof(*v));
	if (!v)
		return NULL;
	v->fs.revision = 0x00010000;
	v->fs.open_volume = open_volume;
	v->disk = disk;
	v->offset = offset;
	v->size = size;
	v->block_size = block_size;
	return &v->fs;
}

/* The caller frees the data */
efi_status_t efi_read_file(efi_handle_t volume, const efi_char16_t *path,
			   void **data, efi_uintn_t *size)
{
	efi_file_system_t *fs = efi_get_protocol(volume, &efi_guid_file_system);
	efi_file_t *file;
	efi_status_t status;

	if (!fs)
		return EFI_NOT_FOUND;
	status = open_file((struct volume *)fs, "", path, &file);
	if (status != EFI_SUCCESS)
		return status;
	*size = ((struct file *)file)->info.size;
	if (is_dir((struct file *)file)) {
		status = EFI_NOT_FOUND;
	} else {
		status = efi_allocate_pool(EFI_BOOT_SERVICES_DATA, *size, data);
		if (status == EFI_SUCCESS) {
			status = file_read(file, size, *data);
			if (status != EFI_SUCCESS)
				efi_free_pool(*data);
		}
	}
	file_close(file);
	return status;
}
