/*
 * UEFI block devices and partitions
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "efi.h"

#define SCRATCH_SIZE	4096	/* the largest block size */
#define CD_BLOCK_SIZE	2048
#define GPT_SIGNATURE	0x5452415020494645ULL	/* "EFI PART" */

struct disk {
	efi_block_io_t bio;		/* first, see to_disk() */
	efi_disk_io_t dio;
	efi_block_io_media_t media;
	efi_handle_t handle;
	efi_device_path_t *path;
	struct efi_disk_info info;
	uint64_t start;			/* in blocks, 0 for whole disks */
	struct disk *next;
};

struct gpt_header {
	uint64_t signature;
	uint32_t revision;
	uint32_t header_size;
	uint32_t crc32;
	uint32_t reserved;
	uint64_t lba[4];		/* this, other, first and last usable */
	efi_guid_t disk_guid;
	uint64_t entries;
	uint32_t n_entries;
	uint32_t entry_size;
	uint32_t entries_crc32;
};

struct gpt_entry {
	efi_guid_t type;
	efi_guid_t guid;
	uint64_t first;
	uint64_t last;
};

struct mbr_entry {
	uint8_t status, chs_first[3], type, chs_last[3];
	uint32_t start;
	uint32_t size;
};

struct dp_harddrive {
	uint32_t number;
	uint64_t start;
	uint64_t size;
	uint8_t signature[16];
	uint8_t format;			/* 1 MBR, 2 GPT */
	uint8_t signature_type;		/* 1 MBR, 2 GUID */
} __attribute__((packed));

struct dp_cdrom {
	uint32_t entry;
	uint64_t start;
	uint64_t size;
} __attribute__((packed));

static struct disk *disks;
static uint8_t scratch[SCRATCH_SIZE] __attribute__((aligned(16)));

static struct disk *to_disk(efi_block_io_t *bio)
{
	return (struct disk *)bio;
}

static efi_status_t check(struct disk *d, uint32_t media_id, uint64_t lba,
			  efi_uintn_t size, const void *buf, uint64_t *count)
{
	if (efi_exited)
		return EFI_UNSUPPORTED;
	if (media_id != d->media.media_id)
		return EFI_MEDIA_CHANGED;
	if (size % d->media.block_size)
		return EFI_BAD_BUFFER_SIZE;
	*count = size / d->media.block_size;
	if (!buf || lba > d->media.last_block + 1 ||
	    *count > d->media.last_block + 1 - lba)
		return EFI_INVALID_PARAMETER;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI disk_read(efi_block_io_t *this, uint32_t media_id,
				     uint64_t lba, efi_uintn_t size, void *buf)
{
	struct disk *d = to_disk(this);
	uint64_t count;
	efi_status_t status = check(d, media_id, lba, size, buf, &count);

	if (status != EFI_SUCCESS || !count)
		return status;
	if (efi_read_disk(d->info.disk, d->start + lba, count, buf))
		return EFI_DEVICE_ERROR;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI disk_write(efi_block_io_t *this, uint32_t media_id,
				      uint64_t lba, efi_uintn_t size, void *buf)
{
	struct disk *d = to_disk(this);
	uint64_t count;
	efi_status_t status = check(d, media_id, lba, size, buf, &count);

	if (status == EFI_SUCCESS && d->media.read_only)
		status = EFI_WRITE_PROTECTED;
	if (status != EFI_SUCCESS || !count)
		return status;
	if (efi_write_disk(d->info.disk, d->start + lba, count, buf))
		return EFI_DEVICE_ERROR;
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI disk_reset(efi_block_io_t *this, efi_bool_t extended)
{
	return EFI_SUCCESS;
}

/* Writes are not cached */
static efi_status_t EFIAPI disk_flush(efi_block_io_t *this)
{
	return EFI_SUCCESS;
}

/*
 * Disk I/O takes any offset and size in bytes. Blocks at the ends that are not
 * complete go through a buffer.
 */
static efi_status_t disk_io(efi_disk_io_t *this, uint32_t media_id,
			    uint64_t offset, efi_uintn_t size, uint8_t *buf,
			    int write)
{
	struct disk *d = (void *)((char *)this - __builtin_offsetof(struct disk, dio));
	uint32_t bs = d->media.block_size, skip;
	uint64_t total = (d->media.last_block + 1) * bs;
	uint8_t *block = NULL;
	efi_status_t status = EFI_SUCCESS;
	efi_uintn_t n;

	if (efi_exited)
		return EFI_UNSUPPORTED;
	if (media_id != d->media.media_id)
		return EFI_MEDIA_CHANGED;
	if (write && d->media.read_only)
		return EFI_WRITE_PROTECTED;
	if (!buf || offset > total || size > total - offset)
		return EFI_INVALID_PARAMETER;

	while (size && status == EFI_SUCCESS) {
		uint64_t lba = offset / bs;

		skip = offset % bs;
		if (!skip && size >= bs) {
			n = size - size % bs;
			status = write ? disk_write(&d->bio, media_id, lba, n, buf)
				       : disk_read(&d->bio, media_id, lba, n, buf);
		} else {
			n = bs - skip;
			if (n > size)
				n = size;
			if (!block)
				block = efi_alloc(bs);
			if (!block)
				return EFI_OUT_OF_RESOURCES;
			status = disk_read(&d->bio, media_id, lba, bs, block);
			if (status == EFI_SUCCESS && write) {
				memcpy(block + skip, buf, n);
				status = disk_write(&d->bio, media_id, lba, bs,
						    block);
			} else if (status == EFI_SUCCESS) {
				memcpy(buf, block + skip, n);
			}
		}
		offset += n;
		size -= n;
		buf += n;
	}
	if (block)
		efi_free(block);
	return status;
}

static efi_status_t EFIAPI disk_io_read(efi_disk_io_t *this, uint32_t media_id,
					uint64_t offset, efi_uintn_t size,
					void *buf)
{
	return disk_io(this, media_id, offset, size, buf, 0);
}

static efi_status_t EFIAPI disk_io_write(efi_disk_io_t *this, uint32_t media_id,
					 uint64_t offset, efi_uintn_t size,
					 void *buf)
{
	return disk_io(this, media_id, offset, size, buf, 1);
}

static struct disk *add_disk(const struct efi_disk_info *info, uint64_t start,
			     uint64_t blocks, efi_device_path_t *path)
{
	struct disk *d = efi_alloc(sizeof(*d));
	struct disk **last;
	efi_file_system_t *fs;

	if (!d || !path)
		return NULL;
	d->info = *info;
	d->start = start;
	d->path = path;
	d->media.media_id = 1;
	d->media.removable_media = info->removable;
	d->media.media_present = 1;
	d->media.read_only = info->removable;
	d->media.logical_partition = start != 0;
	d->media.block_size = info->block_size;
	d->media.last_block = blocks - 1;
	d->bio.revision = 0x00010000;
	d->bio.media = &d->media;
	d->bio.reset = disk_reset;
	d->bio.read_blocks = disk_read;
	d->bio.write_blocks = disk_write;
	d->bio.flush_blocks = disk_flush;
	d->dio.revision = 0x00010000;
	d->dio.read_disk = disk_io_read;
	d->dio.write_disk = disk_io_write;
	for (last = &disks; *last; last = &(*last)->next)
		;
	*last = d;
	efi_bs.install_multiple(&d->handle, &efi_guid_device_path, path,
				&efi_guid_block_io, &d->bio,
				&efi_guid_disk_io, &d->dio, NULL);

	fs = efi_mount(info->disk, start * info->block_size,
		       blocks * info->block_size, info->block_size,
		       info->removable);
	if (fs)
		efi_bs.install_protocol(&d->handle, &efi_guid_file_system, 0, fs);
	return d;
}

static void add_harddrive(struct disk *disk, uint32_t number, uint64_t start,
			  uint64_t size, const void *signature, int gpt)
{
	struct dp_harddrive node = {
		.number = number,
		.start = start,
		.size = size,
		.format = gpt ? 2 : 1,
		.signature_type = gpt ? 2 : 1,
	};

	if (!size || start + size < start ||
	    start + size > disk->media.last_block + 1)
		return;
	memcpy(node.signature, signature, gpt ? 16 : 4);
	add_disk(&disk->info, start, size,
		 efi_append_node(disk->path, EFI_DP_MEDIA, EFI_DP_HARDDRIVE,
				 &node, sizeof(node)));
}

static int read_scratch(struct disk *d, uint64_t block)
{
	return block > d->media.last_block ||
	       efi_read_disk(d->info.disk, block, 1, scratch);
}

static int scan_gpt(struct disk *d, uint64_t header)
{
	static const efi_guid_t unused;
	struct gpt_header h;
	uint32_t bs = d->media.block_size;
	uint64_t size;
	uint32_t crc, i;
	uint8_t *table;

	if (read_scratch(d, header))
		return 0;
	h = *(struct gpt_header *)scratch;
	if (h.signature != GPT_SIGNATURE || h.header_size < sizeof(h) - 4 ||
	    h.header_size > bs || h.entry_size < 128 || h.entry_size > 4096 ||
	    !h.n_entries || h.n_entries > 4096)
		return 0;
	((struct gpt_header *)scratch)->crc32 = 0;
	efi_bs.calculate_crc32(scratch, h.header_size, &crc);
	if (crc != h.crc32)
		return 0;

	size = ((uint64_t)h.n_entries * h.entry_size + bs - 1) / bs;
	if (h.entries > d->media.last_block ||
	    size > d->media.last_block + 1 - h.entries)
		return 0;
	table = efi_alloc(size * bs);
	if (!table)
		return 0;
	if (efi_read_disk(d->info.disk, h.entries, size, table))
		goto fail;
	efi_bs.calculate_crc32(table, h.n_entries * h.entry_size, &crc);
	if (crc != h.entries_crc32)
		goto fail;

	for (i = 0; i < h.n_entries; i++) {
		struct gpt_entry *e = (void *)(table + i * h.entry_size);

		if (!efi_guid_equal(&e->type, &unused) && e->last >= e->first)
			add_harddrive(d, i + 1, e->first, e->last - e->first + 1,
				      &e->guid, 1);
	}
	efi_free(table);
	return 1;
fail:
	efi_free(table);
	return 0;
}

/* Bootable CDs: every boot image is a partition */
static int scan_el_torito(struct disk *d)
{
	static const char id[] = "\0CD001\1EL TORITO SPECIFICATION";
	uint32_t catalog, i, entry = 0;
	uint8_t *table;

	if (d->media.block_size != CD_BLOCK_SIZE || read_scratch(d, 17) ||
	    memcmp(scratch, id, sizeof(id) - 1))
		return 0;
	memcpy(&catalog, scratch + 0x47, sizeof(catalog));
	table = efi_alloc(CD_BLOCK_SIZE);
	if (!table)
		return 0;
	if (catalog > d->media.last_block ||
	    efi_read_disk(d->info.disk, catalog, 1, table) ||
	    table[0] != 1 || table[30] != 0x55 || table[31] != 0xaa) {
		efi_free(table);
		return 0;
	}

	for (i = 1; i < CD_BLOCK_SIZE / 32; i++) {
		const uint8_t *e = table + i * 32;
		struct dp_cdrom node;
		uint32_t start;
		uint16_t sectors;

		if (e[0] != 0x88)	/* section header or not bootable */
			continue;
		memcpy(&sectors, e + 6, sizeof(sectors));
		memcpy(&start, e + 8, sizeof(start));
		if (!start || start > d->media.last_block)
			continue;
		/* The size has 16 bits, 0 and 1 stand for the rest of the CD */
		node.entry = entry++;
		node.start = start;
		node.size = (sectors + 3) / 4;
		if (sectors < 2 || node.size > d->media.last_block + 1 - start)
			node.size = d->media.last_block + 1 - start;
		add_disk(&d->info, start, node.size,
			 efi_append_node(d->path, EFI_DP_MEDIA, EFI_DP_CDROM,
					 &node, sizeof(node)));
	}
	efi_free(table);
	return 1;
}

/* Primary partitions only */
static void scan_mbr(struct disk *d)
{
	struct mbr_entry e[4];
	uint8_t signature[4];
	int i;

	if (read_scratch(d, 0) || scratch[510] != 0x55 || scratch[511] != 0xaa)
		return;
	memcpy(e, scratch + 446, sizeof(e));
	memcpy(signature, scratch + 440, sizeof(signature));
	/* The boot sector of a file system has the same mark */
	for (i = 0; i < 4; i++)
		if ((e[i].status & 0x7f) || (e[i].type && !e[i].start))
			return;
	for (i = 0; i < 4; i++)
		if (e[i].type && e[i].type != 0xee)
			add_harddrive(d, i + 1, e[i].start, e[i].size, signature, 0);
}

void efi_disk_init(void)
{
	/* Device path node for our disks: this GUID and a number */
	struct {
		efi_guid_t guid;
		uint32_t number;
	} __attribute__((packed)) node = {
		{ 0x2a8e1f4c, 0x6d0b, 0x4f7e,
		  { 0x9c, 0x35, 0x71, 0xe2, 0x08, 0xb4, 0x5d, 0xa6 } }, 0
	};
	struct efi_disk_info info = { 0 };
	struct disk *d;

	while (efi_open_next_disk(&info)) {
		if (info.block_size < 512 || info.block_size > SCRATCH_SIZE)
			continue;
		d = add_disk(&info, 0, info.blocks,
			     efi_append_node(NULL, EFI_DP_HARDWARE, EFI_DP_VENDOR,
					     &node, sizeof(node)));
		if (!d)
			return;
		node.number++;
		if (!scan_gpt(d, 1) && !scan_gpt(d, d->media.last_block) &&
		    !scan_el_torito(d))
			scan_mbr(d);
	}
}

efi_handle_t efi_next_volume(efi_handle_t last, unsigned long device)
{
	struct disk *d;

	for (d = disks; d && last; d = d->next)
		if (d->handle == last)
			last = NULL;
	for (; d; d = d->next)
		if ((!device || d->info.device == device) &&
		    efi_get_protocol(d->handle, &efi_guid_file_system))
			return d->handle;
	return NULL;
}
