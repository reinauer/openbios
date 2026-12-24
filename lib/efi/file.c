/*
 * UEFI file system protocol on top of the FAT package
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Everything opened several times has one node, so that all users see the same
 * size and clusters.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define MAX_PATH	512
#define MAX_FILE_SIZE	0xffffffffULL
#define EFI_WARN_DELETE_FAILURE	2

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
	int read_only;
	struct node *nodes;		/* open files and directories */
};

struct node {
	struct node *next;
	unsigned int users;
	unsigned long ih;
	int deleted;
	int modified;			/* set the time when it is closed */
	struct efi_dirent info;
	char path[MAX_PATH];		/* "" for the root, or "\dir\file" */
};

struct file {
	efi_file_t proto;		/* first member */
	struct volume *volume;
	struct node *node;
	uint64_t pos;			/* number of the entry in directories */
	int writable;
};

static int is_dir(const struct file *f)
{
	return f->node->info.attr & EFI_FILE_DIRECTORY;
}

static void set_dos_time(struct efi_dirent *d, const efi_time_t *t)
{
	if (t->year < 1980 || t->year > 2107)
		return;
	d->date = (t->year - 1980) << 9 | t->month << 5 | t->day;
	d->time = t->hour << 11 | t->minute << 5 | t->second / 2;
}

static void set_current_time(struct efi_dirent *d)
{
	const efi_runtime_services_t *rt = efi_st.runtime_services;
	efi_time_t now;

	if (!d->date)
		d->date = 1 << 5 | 1;	/* 1 January 1980 */
	if (rt->get_time(&now, NULL) == EFI_SUCCESS)
		set_dos_time(d, &now);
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

/* The part of a path after the last backslash */
static char *base_name(char *path)
{
	char *s = strrchr(path, '\\');

	return s ? s + 1 : path;
}

static struct node *get_node(struct volume *v, const char *path)
{
	struct node *n = efi_alloc(sizeof(*n)), *old;

	if (!n)
		return NULL;
	n->ih = efi_open_fat(v->disk, v->offset, path);
	if (!n->ih) {
		efi_free(n);
		return NULL;
	}
	for (old = v->nodes; old; old = old->next) {
		if (!old->deleted && efi_same_fat(old->ih, n->ih)) {
			efi_close_fat(n->ih);
			efi_free(n);
			old->users++;
			return old;
		}
	}
	efi_stat_fat(n->ih, &n->info);
	strcpy(n->path, path);
	strncpy(n->info.name, base_name(n->path), sizeof(n->info.name) - 1);
	n->users = 1;
	n->next = v->nodes;
	v->nodes = n;
	return n;
}

static void put_node(struct volume *v, struct node *n)
{
	struct node **p;

	if (n->modified && !n->deleted) {
		n->modified = 0;
		efi_set_info_fat(n->ih, &n->info);
	}
	if (--n->users)
		return;
	for (p = &v->nodes; *p != n; p = &(*p)->next)
		;
	*p = n->next;
	efi_close_fat(n->ih);
	efi_free(n);
}

/* Is this a name that a FAT directory can hold? */
static int valid_name(const char *name)
{
	unsigned int len = strlen(name);
	const char *s;

	if (!len || len > 255 || name[len - 1] == '.' || name[len - 1] == ' ')
		return 0;
	for (s = name; *s; s++)
		if (*s < ' ' || *s > '~' || strchr("\"*/:<>?\\|", *s))
			return 0;
	return 1;
}

/* The directory that the last part of the path is in */
static struct node *get_parent(struct volume *v, const char *path)
{
	char parent[MAX_PATH], *s;
	struct node *n;

	strcpy(parent, path);
	s = strrchr(parent, '\\');
	if (!s)
		return NULL;
	*s = 0;
	n = get_node(v, parent);
	if (n && !(n->info.attr & EFI_FILE_DIRECTORY)) {
		put_node(v, n);
		return NULL;
	}
	return n;
}

static efi_status_t create(struct volume *v, char *path, uint32_t attributes)
{
	struct efi_dirent d = { .attr = attributes };
	struct node *dir;
	int ok;

	if (!valid_name(base_name(path)))
		return EFI_INVALID_PARAMETER;
	dir = get_parent(v, path);
	if (!dir)
		return EFI_NOT_FOUND;
	if (!(attributes & EFI_FILE_DIRECTORY))
		d.attr |= EFI_FILE_ARCHIVE;
	strcpy(d.name, base_name(path));
	set_current_time(&d);
	ok = efi_create_fat(dir->ih, &d);
	put_node(v, dir);
	return ok ? EFI_SUCCESS : EFI_VOLUME_FULL;
}

static const efi_file_t file_methods;

static efi_status_t open_file(struct volume *v, const char *base,
			      const efi_char16_t *name, uint64_t mode,
			      uint64_t attributes, efi_file_t **new)
{
	struct file *f = efi_alloc(sizeof(*f));
	char path[MAX_PATH];
	efi_status_t status = EFI_NOT_FOUND;
	int created = 0;

	if (!f)
		return EFI_OUT_OF_RESOURCES;
	f->proto = file_methods;
	f->volume = v;
	f->writable = (mode & EFI_FILE_MODE_WRITE) != 0;
	strcpy(path, base);
	if (!join_path(path, name))
		goto fail;
	f->node = get_node(v, path);
	if (!f->node && (mode & EFI_FILE_MODE_CREATE)) {
		status = create(v, path, attributes);
		if (status != EFI_SUCCESS)
			goto fail;
		f->node = get_node(v, path);
		status = EFI_DEVICE_ERROR;
		created = 1;
	}
	if (!f->node)
		goto fail;
	status = EFI_ACCESS_DENIED;
	if ((mode & EFI_FILE_MODE_CREATE) &&
	    (attributes & EFI_FILE_DIRECTORY) && !is_dir(f))
		goto fail;
	if (f->writable && !created && !is_dir(f) &&
	    (f->node->info.attr & EFI_FILE_READ_ONLY))
		goto fail;
	*new = &f->proto;
	return EFI_SUCCESS;
fail:
	if (f->node)
		put_node(v, f->node);
	efi_free(f);
	return status;
}

static efi_status_t EFIAPI file_open(efi_file_t *this, efi_file_t **new,
				     const efi_char16_t *name, uint64_t mode,
				     uint64_t attributes)
{
	struct file *f = (struct file *)this;
	char base[MAX_PATH], *s;

	if (!new || !name)
		return EFI_INVALID_PARAMETER;
	if (efi_exited)
		return EFI_UNSUPPORTED;
	if (mode != EFI_FILE_MODE_READ &&
	    mode != (EFI_FILE_MODE_READ | EFI_FILE_MODE_WRITE) &&
	    mode != (EFI_FILE_MODE_READ | EFI_FILE_MODE_WRITE |
		     EFI_FILE_MODE_CREATE))
		return EFI_INVALID_PARAMETER;
	if ((mode & EFI_FILE_MODE_CREATE) && (attributes & ~EFI_FILE_VALID_ATTR))
		return EFI_INVALID_PARAMETER;
	if (f->node->deleted)
		return EFI_DEVICE_ERROR;
	if (mode != EFI_FILE_MODE_READ && f->volume->read_only)
		return EFI_WRITE_PROTECTED;
	/* Names are relative to the directory that a file is in */
	strcpy(base, f->node->path);
	s = strrchr(base, '\\');
	if (!is_dir(f) && s)
		*s = 0;
	return open_file(f->volume, base, name, mode, attributes, new);
}

static efi_status_t EFIAPI file_close(efi_file_t *this)
{
	struct file *f = (struct file *)this;

	if (!efi_exited)
		put_node(f->volume, f->node);
	efi_free(f);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_delete(efi_file_t *this)
{
	struct file *f = (struct file *)this;
	struct node *n = f->node;
	int ok = !efi_exited && f->writable && !n->deleted && n->path[0] &&
		 !(n->info.attr & EFI_FILE_READ_ONLY) && efi_remove_fat(n->ih);

	if (ok)
		n->deleted = 1;
	file_close(this);
	return ok ? EFI_SUCCESS : EFI_WARN_DELETE_FAILURE;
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
	if (f->node->deleted)
		return EFI_DEVICE_ERROR;
	if (is_dir(f)) {
		if (!efi_readdir_fat(f->node->ih, f->pos, &d)) {
			*size = 0;
			return EFI_SUCCESS;
		}
		status = fill_info(f->volume, &d, size, buf);
		if (status == EFI_SUCCESS)
			f->pos++;
		return status;
	}
	if (f->pos > f->node->info.size)
		return EFI_DEVICE_ERROR;
	if (*size > f->node->info.size - f->pos)
		*size = f->node->info.size - f->pos;
	if (!*size)
		return EFI_SUCCESS;
	if (!buf)
		return EFI_INVALID_PARAMETER;
	n = efi_read_fat(f->node->ih, f->pos, buf, *size);
	if (n < 0 || (efi_uintn_t)n != *size)
		return EFI_DEVICE_ERROR;
	f->pos += n;
	return EFI_SUCCESS;
}

static efi_status_t write_at(struct node *n, uint64_t pos, efi_uintn_t *size,
			     const void *buf)
{
	efi_uintn_t len = *size;
	long done;

	if (!len)
		return EFI_SUCCESS;
	if (pos + len > MAX_FILE_SIZE)
		return EFI_VOLUME_FULL;
	done = efi_write_fat(n->ih, pos, buf, len);
	if (done < 0)
		done = 0;
	*size = done;
	if (n->info.size < pos + done)
		n->info.size = pos + done;
	if (done) {
		n->info.attr |= EFI_FILE_ARCHIVE;
		set_current_time(&n->info);
		n->modified = 1;
	}
	return done == len ? EFI_SUCCESS : EFI_VOLUME_FULL;
}

/* Change the size. New parts of the file are zero. */
static efi_status_t resize(struct node *n, uint64_t size)
{
	static const uint8_t zero[4096];
	efi_status_t status = EFI_SUCCESS;

	if (size > MAX_FILE_SIZE)
		return EFI_VOLUME_FULL;
	if (size < n->info.size) {
		if (!efi_truncate_fat(n->ih, size))
			return EFI_DEVICE_ERROR;
		n->info.size = size;
		return EFI_SUCCESS;
	}
	while (n->info.size < size && status == EFI_SUCCESS) {
		efi_uintn_t len = sizeof(zero);

		if (len > size - n->info.size)
			len = size - n->info.size;
		status = write_at(n, n->info.size, &len, zero);
	}
	return status;
}

static efi_status_t EFIAPI file_write(efi_file_t *this, efi_uintn_t *size, void *buf)
{
	struct file *f = (struct file *)this;
	efi_status_t status;

	if (!size || (*size && !buf))
		return EFI_INVALID_PARAMETER;
	if (efi_exited || is_dir(f))
		return EFI_UNSUPPORTED;
	if (f->node->deleted)
		return EFI_DEVICE_ERROR;
	if (!f->writable)
		return EFI_ACCESS_DENIED;
	if (f->pos > f->node->info.size && *size) {
		status = resize(f->node, f->pos);
		if (status != EFI_SUCCESS) {
			*size = 0;
			return status;
		}
	}
	status = write_at(f->node, f->pos, size, buf);
	if (status == EFI_SUCCESS || status == EFI_VOLUME_FULL)
		f->pos += status == EFI_SUCCESS ? *size : 0;
	return status;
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
	f->pos = pos == ~0ULL ? f->node->info.size : pos;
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
		return fill_info(f->volume, &f->node->info, size, buf);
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
		info->read_only = f->volume->read_only;
		info->free_space = efi_free_fat(f->node->ih);
		info->volume_size = f->volume->size;
		info->block_size = f->volume->block_size;
	}
	return EFI_SUCCESS;
}

/* A name in the information can have a path. Without one, the file stays in
 * its directory. */
static efi_status_t rename(struct volume *v, struct node *n,
			   const efi_char16_t *name)
{
	char path[MAX_PATH];
	struct node *dir, *old, *o;
	unsigned int len = strlen(n->path);
	int ok;

	if (!len)
		return EFI_ACCESS_DENIED;	/* the root */
	strcpy(path, n->path);
	base_name(path)[-1] = 0;
	if (!join_path(path, name))
		return EFI_INVALID_PARAMETER;
	if (!strcmp(path, n->path))
		return EFI_SUCCESS;
	if (!valid_name(base_name(path)))
		return EFI_INVALID_PARAMETER;
	/* Not into itself */
	if (!strncasecmp(path, n->path, len) && path[len] == '\\')
		return EFI_ACCESS_DENIED;
	/* The paths of open files in this directory would be wrong */
	for (o = v->nodes; o; o = o->next)
		if (o != n && !strncasecmp(o->path, n->path, len) &&
		    o->path[len] == '\\')
			return EFI_ACCESS_DENIED;

	old = get_node(v, path);
	if (old) {
		put_node(v, old);
		if (old != n)
			return EFI_ACCESS_DENIED;
	}
	dir = get_parent(v, path);
	if (!dir)
		return EFI_NOT_FOUND;
	ok = efi_rename_fat(n->ih, dir->ih, base_name(path));
	put_node(v, dir);
	if (!ok)
		return EFI_VOLUME_FULL;
	strcpy(n->path, path);
	strcpy(n->info.name, base_name(path));
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI file_set_info(efi_file_t *this, const efi_guid_t *type,
					 efi_uintn_t size, void *buf)
{
	struct file *f = (struct file *)this;
	const efi_file_info_t *info = buf;
	const efi_char16_t *name;
	struct efi_dirent *d = &f->node->info;
	efi_status_t status;
	efi_uintn_t i;

	if (!type || !buf)
		return EFI_INVALID_PARAMETER;
	if (efi_exited || !efi_guid_equal(type, &guid_file_info))
		return EFI_UNSUPPORTED;
	if (f->node->deleted)
		return EFI_DEVICE_ERROR;
	if (f->volume->read_only)
		return EFI_WRITE_PROTECTED;
	if (size < sizeof(*info) + sizeof(*name) || info->size > size)
		return EFI_BAD_BUFFER_SIZE;
	name = info->file_name;
	for (i = 0; name[i]; i++)
		if (sizeof(*info) + (i + 2) * sizeof(*name) > size)
			return EFI_BAD_BUFFER_SIZE;
	if (info->attribute & ~EFI_FILE_VALID_ATTR)
		return EFI_INVALID_PARAMETER;
	if ((info->attribute ^ d->attr) & EFI_FILE_DIRECTORY)
		return EFI_ACCESS_DENIED;
	if (!f->node->path[0])
		return EFI_ACCESS_DENIED;	/* the root */

	if (info->file_size != d->size) {
		if (!f->writable || is_dir(f))
			return EFI_ACCESS_DENIED;
		status = resize(f->node, info->file_size);
		if (status != EFI_SUCCESS)
			return status;
	}
	for (i = 0; name[i] && name[i] == (uint8_t)d->name[i]; i++)
		;
	if (name[i] || d->name[i]) {
		if (!f->writable)
			return EFI_ACCESS_DENIED;
		status = rename(f->volume, f->node, name);
		if (status != EFI_SUCCESS)
			return status;
	}
	d->attr = info->attribute;
	/* Zero means that the time does not change */
	if (info->modification_time.year)
		set_dos_time(d, &info->modification_time);
	f->node->modified = 0;
	return efi_set_info_fat(f->node->ih, d) ? EFI_SUCCESS : EFI_DEVICE_ERROR;
}

static efi_status_t EFIAPI file_flush(efi_file_t *this)
{
	struct file *f = (struct file *)this;
	struct node *n = f->node;

	if (!efi_exited && n->modified && !n->deleted) {
		n->modified = 0;
		efi_set_info_fat(n->ih, &n->info);
	}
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

static efi_status_t EFIAPI open_volume(efi_file_system_t *this, efi_file_t **root)
{
	if (!root)
		return EFI_INVALID_PARAMETER;
	if (efi_exited)
		return EFI_UNSUPPORTED;
	return open_file((struct volume *)this, "", u"", EFI_FILE_MODE_READ |
			 (((struct volume *)this)->read_only ? 0 :
			  EFI_FILE_MODE_WRITE), 0, root);
}

/* Returns NULL if there is no FAT file system */
efi_file_system_t *efi_mount(unsigned long disk, uint64_t offset, uint64_t size,
			     uint32_t block_size, int read_only)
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
	v->read_only = read_only;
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
	status = open_file((struct volume *)fs, "", path, EFI_FILE_MODE_READ, 0,
			   &file);
	if (status != EFI_SUCCESS)
		return status;
	*size = ((struct file *)file)->node->info.size;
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
