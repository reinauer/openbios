/*
 * The boot entries that operating systems leave in UEFI variables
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

#define VOLATILE_ATTR	6	/* for the boot and the runtime services */
#define ENTRY_ACTIVE	1
#define MAX_ENTRY	4096
#define MAX_ORDER	64

/* The node of a partition, with its header */
struct dp_partition {
	efi_device_path_t node;
	uint32_t number;
	uint8_t place[16];
	uint8_t signature[16];
	uint8_t format;
	uint8_t signature_type;
} __attribute__((packed));

static const efi_guid_t guid_global =
	{ 0x8be4df61, 0x93ca, 0x11d2,
	  { 0xaa, 0x0d, 0x00, 0xe0, 0x98, 0x03, 0x2b, 0x8c } };
static const efi_guid_t guid_shim =
	{ 0x605dab50, 0xe046, 0x4300,
	  { 0xab, 0xb6, 0x3d, 0xd8, 0x10, 0xdd, 0x8b, 0x23 } };

static efi_runtime_services_t *runtime(void)
{
	return efi_st.runtime_services;
}

static efi_uintn_t read_variable(const efi_char16_t *name, void *data,
				 efi_uintn_t size)
{
	if (runtime()->get_variable(name, &guid_global, NULL, &size, data) !=
	    EFI_SUCCESS)
		return 0;
	return size;
}

static const efi_device_path_t *next_node(const efi_device_path_t *dp)
{
	return (const void *)((const uint8_t *)dp + EFI_DP_LENGTH(dp));
}

static const struct dp_partition *find_partition(const efi_device_path_t *dp)
{
	for (; dp->type != EFI_DP_END; dp = next_node(dp))
		if (dp->type == EFI_DP_MEDIA && dp->subtype == EFI_DP_HARDDRIVE &&
		    EFI_DP_LENGTH(dp) == sizeof(struct dp_partition))
			return (const void *)dp;
	return NULL;
}

/* Has it an end within size bytes? */
static int path_ok(const efi_device_path_t *dp, efi_uintn_t size)
{
	efi_uintn_t len;

	for (;;) {
		if (size < sizeof(*dp))
			return 0;
		len = EFI_DP_LENGTH(dp);
		if (len < sizeof(*dp) || len > size)
			return 0;
		if (dp->type == EFI_DP_END)
			return 1;
		size -= len;
		dp = next_node(dp);
	}
}

/* The volume of the partition on the device, or on any if that is 0 */
static efi_handle_t find_volume(const struct dp_partition *wanted,
				unsigned long device)
{
	const struct dp_partition *p;
	efi_handle_t volume = NULL;

	while ((volume = efi_next_volume(volume, device))) {
		p = find_partition(efi_get_protocol(volume, &efi_guid_device_path));
		if (p && p->number == wanted->number &&
		    p->signature_type == wanted->signature_type &&
		    !memcmp(p->signature, wanted->signature, sizeof(p->signature)))
			return volume;
	}
	return NULL;
}

/* The path of a program from a web server ends with its address. In the
 * arguments of a device that has backslashes, see forth/packages/obp-tftp.fs. */
static efi_device_path_t *net_path(const efi_device_path_t *device,
				   const char *args)
{
	efi_device_path_t *path;
	efi_uintn_t i, len;
	char *uri;

	if (*args == ',')
		args++;
	if (strncmp(args, "http:", 5)) {
		len = efi_device_path_size(device) + sizeof(*path);
		path = efi_alloc(len);
		if (path)
			memcpy(path, device, len);
		return path;
	}
	for (len = 0; args[len] && args[len] != '#'; len++)
		;
	uri = efi_alloc(len);
	if (!uri)
		return NULL;
	for (i = 0; i < len; i++)
		uri[i] = args[i] == '\\' ? '/' : args[i];
	path = efi_append_node(device, EFI_DP_MESSAGING, EFI_DP_URI, uri, len);
	efi_free(uri);
	return path;
}

/* Returns the path of the program that the load command has put in memory, or
 * NULL if it is not from a volume that UEFI programs can read. Loaders like
 * shim look for their other files next to their own. */
efi_device_path_t *efi_loaded_path(const void *program, efi_uintn_t size)
{
	phandle_t chosen = find_dev("/chosen");
	const char *args, *file;
	char *bootpath, *device;
	const struct dp_partition *p;
	efi_device_path_t *dp, *found = NULL;
	efi_char16_t *name;
	efi_handle_t volume = NULL;
	efi_uintn_t i, len, n;
	unsigned long ph;
	uint32_t number;
	void *data;
	int prop_len, same;

	bootpath = chosen ? get_property(chosen, "bootpath", &prop_len) : NULL;
	if (!bootpath || prop_len <= 0 || bootpath[prop_len - 1])
		return NULL;
	args = strchr(bootpath, ':');
	if (!args)
		return NULL;
	device = efi_alloc(args - bootpath + 1);
	if (!device)
		return NULL;
	memcpy(device, bootpath, args - bootpath);
	device[args - bootpath] = 0;
	ph = find_dev(device);
	efi_free(device);

	if (ph && efi_net_path(ph))
		return net_path(efi_net_path(ph), args + 1);

	/* The arguments are a partition, a comma and the file */
	for (number = 0, args++; *args >= '0' && *args <= '9'; args++)
		number = 10 * number + *args - '0';
	file = strchr(args, ',');
	file = file ? file + 1 : args;
	len = strlen(file) + 1;
	if (!ph || len < 2)
		return NULL;
	name = efi_alloc(len * sizeof(*name));
	if (!name)
		return NULL;
	for (i = 0; i < len; i++)
		name[i] = (uint8_t)file[i];

	while ((volume = efi_next_volume(volume, ph))) {
		dp = efi_get_protocol(volume, &efi_guid_device_path);
		p = find_partition(dp);
		if (number && p && p->number != number)
			continue;
		/* The path may belong to a file that was loaded earlier */
		if (efi_read_file(volume, name, &data, &n) != EFI_SUCCESS)
			continue;
		same = n == size && !memcmp(data, program, n);
		efi_free_pool(data);
		if (same) {
			found = efi_append_node(dp, EFI_DP_MEDIA, EFI_DP_FILE,
						name, len * sizeof(*name));
			break;
		}
	}
	efi_free(name);
	return found;
}

/* An entry has attributes, the length of the path, a name, the path and what
 * the program gets as its options. Returns the status of the program. */
static efi_status_t start_entry(uint16_t number, unsigned long device, int once)
{
	static uint8_t entry[MAX_ENTRY];
	static const char hex[] = "0123456789ABCDEF";
	efi_char16_t name[] = u"Boot0000";
	efi_uintn_t size, pos;
	uint32_t attributes;
	uint16_t path_len, c;
	const efi_device_path_t *path;
	const struct dp_partition *partition;
	efi_device_path_t *full, *more;
	efi_loaded_image_t *image;
	efi_handle_t volume, handle;
	efi_status_t status;
	int i;

	for (i = 0; i < 4; i++)
		name[4 + i] = hex[number >> (12 - 4 * i) & 15];
	size = read_variable(name, entry, sizeof(entry));
	if (size < 8)
		return EFI_NOT_FOUND;
	memcpy(&attributes, entry, 4);
	memcpy(&path_len, entry + 4, 2);
	if (!(attributes & ENTRY_ACTIVE) && !once)
		return EFI_NOT_FOUND;
	pos = 6;
	do {
		if (pos + 2 > size)
			return EFI_NOT_FOUND;
		memcpy(&c, entry + pos, 2);
		pos += 2;
	} while (c);
	path = (const void *)(entry + pos);
	if (path_len > size - pos || !path_ok(path, path_len))
		return EFI_NOT_FOUND;
	pos += path_len;

	partition = find_partition(path);
	if (!partition)
		return EFI_NOT_FOUND;
	volume = find_volume(partition, device);
	if (!volume)
		return EFI_NOT_FOUND;

	/* The path of our volume, and the file from the entry */
	full = efi_get_protocol(volume, &efi_guid_device_path);
	for (path = next_node(&partition->node); path->type != EFI_DP_END;
	     path = next_node(path)) {
		more = efi_append_node(full, path->type, path->subtype, path + 1,
				       EFI_DP_LENGTH(path) - sizeof(*path));
		if (!more)
			return EFI_OUT_OF_RESOURCES;
		full = more;
	}

	if (once)
		runtime()->set_variable(u"BootNext", &guid_global, 0, 0, NULL);
	runtime()->set_variable(u"BootCurrent", &guid_global, VOLATILE_ATTR,
				sizeof(number), &number);
	status = efi_load_image(1, NULL, full, NULL, 0, &handle);
	if (status != EFI_SUCCESS)
		return status;
	image = efi_get_protocol(handle, &efi_guid_loaded_image);
	if (size > pos) {
		image->load_options = efi_alloc(size - pos);
		if (image->load_options) {
			memcpy(image->load_options, entry + pos, size - pos);
			image->load_options_size = size - pos;
		}
	}
	status = efi_start_image(handle, NULL, NULL);
	printk("\nThe EFI program of boot entry %x returned status %lx\n",
	       number, status);
	return status;
}

int efi_boot_entries(unsigned long device)
{
	uint16_t order[MAX_ORDER], next;
	efi_uintn_t n, i;

	if (read_variable(u"BootNext", &next, sizeof(next)) == sizeof(next) &&
	    start_entry(next, device, 1) == EFI_SUCCESS)
		return 1;
	n = read_variable(u"BootOrder", order, sizeof(order)) / sizeof(order[0]);
	for (i = 0; i < n; i++)
		if (start_entry(order[i], device, 0) == EFI_SUCCESS)
			return 1;
	return 0;
}

/* The default boot loader of many Linux systems only writes a boot entry. It
 * then resets the machine if there is a TPM, for the same measurements each
 * time, and would do so forever if we could not use or keep that entry. */
void efi_no_fallback_reset(void)
{
	uint32_t yes = 1;

	runtime()->set_variable(u"FB_NO_REBOOT", &guid_shim, VOLATILE_ATTR,
				sizeof(yes), &yes);
}
