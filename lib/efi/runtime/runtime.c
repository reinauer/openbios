/*
 * UEFI runtime services
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "runtime.h"
#include "varlog.h"

#define VAR_STORE_SIZE	(128 * 1024)
#define VAR_NAME_MAX	1024		/* characters */
#define VAR_RESERVED	(sizeof(struct variable) + 2 * (VAR_NAME_MAX + 1) + 6)

static efi_runtime_services_t rt;

/* The compiler may call these */
void *memcpy(void *dst, const void *src, unsigned long n);
void *memset(void *dst, int c, unsigned long n);

void *memcpy(void *dst, const void *src, unsigned long n)
{
	char *d = dst;
	const char *s = src;

	while (n--) {
		*d++ = *s++;
		__asm__ __volatile__("");	/* not a call to memcpy */
	}
	return dst;
}

void *memset(void *dst, int c, unsigned long n)
{
	char *d = dst;

	while (n--) {
		*d++ = c;
		__asm__ __volatile__("");
	}
	return dst;
}

uint32_t crc32(const void *data, uint32_t size)
{
	const uint8_t *p = data;
	uint32_t crc = ~0U;
	int i;

	while (size--) {
		crc ^= *p++;
		for (i = 0; i < 8; i++)
			crc = crc >> 1 ^ (crc & 1 ? 0xedb88320 : 0);
	}
	return ~crc;
}

static void update_crc(efi_table_hdr_t *hdr)
{
	hdr->crc32 = 0;
	hdr->crc32 = crc32(hdr, hdr->header_size);
}

/*
 * Time
 */
static efi_status_t EFIAPI get_time(efi_time_t *time, efi_time_caps_t *caps)
{
	if (!time)
		return EFI_INVALID_PARAMETER;
	if (caps) {
		caps->resolution = 1;
		caps->accuracy = 50000000;	/* 50 ppm */
		caps->sets_to_zero = 0;
	}
	return rt_get_time(time);
}

static efi_status_t EFIAPI set_time(efi_time_t *time)
{
	/* The limits are from UEFI 2.10, section 8.3 */
	if (!time || time->year < 1900 || time->year > 9999 ||
	    !time->month || time->month > 12 || !time->day ||
	    time->day > rt_days_in_month(time->year, time->month) ||
	    time->hour > 23 || time->minute > 59 || time->second > 59 ||
	    time->nanosecond > 999999999 ||
	    (time->time_zone != EFI_UNSPECIFIED_TIMEZONE &&
	     (time->time_zone < -1440 || time->time_zone > 1440)))
		return EFI_INVALID_PARAMETER;
	return rt_set_time(time);
}

static efi_status_t EFIAPI get_wakeup_time(efi_bool_t *enabled, efi_bool_t *pending,
					   efi_time_t *time)
{
	return EFI_UNSUPPORTED;
}

static efi_status_t EFIAPI set_wakeup_time(efi_bool_t enable, efi_time_t *time)
{
	return EFI_UNSUPPORTED;
}

/*
 * Virtual addresses
 */
static const efi_memory_desc_t *virtual_map;
static efi_uintn_t virtual_map_size, virtual_desc_size;

/* Distance from the physical to the virtual address */
static int find_delta(uint64_t addr, uint64_t *delta)
{
	const uint8_t *p = (const uint8_t *)virtual_map;
	efi_uintn_t i;

	for (i = 0; i + virtual_desc_size <= virtual_map_size;
	     i += virtual_desc_size) {
		const efi_memory_desc_t *d = (const void *)(p + i);

		if ((d->attribute & EFI_MEMORY_RUNTIME) &&
		    addr >= d->physical_start &&
		    addr - d->physical_start < d->number_of_pages * EFI_PAGE_SIZE) {
			*delta = d->virtual_start - d->physical_start;
			return 1;
		}
	}
	return 0;
}

static efi_status_t EFIAPI convert_pointer(efi_uintn_t optional, void **address)
{
	uint64_t delta;

	if (!address || (!*address && !(optional & 1)))
		return EFI_INVALID_PARAMETER;
	if (!virtual_map)
		return EFI_UNSUPPORTED;
	if (!*address)
		return EFI_SUCCESS;
	if (!find_delta((uint64_t)*address, &delta))
		return EFI_NOT_FOUND;
	*address = (void *)((uint64_t)*address + delta);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI set_virtual_address_map(efi_uintn_t map_size,
						   efi_uintn_t desc_size,
						   uint32_t version,
						   efi_memory_desc_t *map)
{
	static int done;
	uint64_t base = (uint64_t)_image;
	uint64_t delta, data_delta, *p;

	if (!rt_data.at_runtime || done)
		return EFI_UNSUPPORTED;
	if (version != 1 || desc_size < sizeof(*map) || !map)
		return EFI_INVALID_PARAMETER;

	virtual_map = map;
	virtual_map_size = map_size;
	virtual_desc_size = desc_size;
	/* Code refers to data relative to its own address */
	if (!find_delta(base, &delta) || !find_delta((uint64_t)_data, &data_delta) ||
	    delta != data_delta) {
		virtual_map = 0;
		return EFI_NOT_FOUND;
	}
	/* The clock and the flash can have registers in memory */
	if (rt_data.platform.rtc &&
	    find_delta(rt_data.platform.rtc, &data_delta))
		rt_data.platform.rtc += data_delta;
	if (rt_data.platform.flash.type &&
	    find_delta(rt_data.platform.flash.regs, &data_delta))
		rt_data.platform.flash.regs += data_delta;
	virtual_map = 0;
	done = 1;

	for (p = (uint64_t *)&rt.get_time; p < (uint64_t *)(&rt + 1); p++)
		*p += delta;
	rt_data.st.firmware_vendor = (void *)((uint64_t)rt_data.st.firmware_vendor + delta);
	rt_data.st.runtime_services = (void *)((uint64_t)rt_data.st.runtime_services + delta);
	rt_data.st.configuration_table = (void *)((uint64_t)rt_data.st.configuration_table + delta);
	update_crc(&rt_data.st.hdr);
	update_crc(&rt.hdr);
	return EFI_SUCCESS;
}

/*
 * Variables. The services work with a copy in RAM, varlog.c keeps the ones
 * that survive a reset. The records are stored one after the other, new ones
 * at the end.
 */
static uint8_t store[VAR_STORE_SIZE] __attribute__((aligned(8)));
static uint32_t store_used;

#define FIRST_VAR	((struct variable *)store)
#define NEXT_VAR(v)	((struct variable *)((uint8_t *)(v) + (v)->size))
#define END_VAR		((struct variable *)(store + store_used))
#define VAR_DATA(v)	((uint8_t *)(v)->name + (v)->name_size)

static int same_guid(const efi_guid_t *a, const efi_guid_t *b)
{
	const uint8_t *p = (const uint8_t *)a, *q = (const uint8_t *)b;
	unsigned int i;

	for (i = 0; i < sizeof(*a); i++)
		if (p[i] != q[i])
			return 0;
	return 1;
}

static int same_name(const efi_char16_t *a, const efi_char16_t *b)
{
	while (*a && *a == *b)
		a++, b++;
	return *a == *b;
}

static int visible(const struct variable *v)
{
	return !rt_data.at_runtime || (v->attributes & VAR_RUNTIME);
}

/* Also one that the operating system may not see */
static struct variable *find_any(const efi_char16_t *name,
				 const efi_guid_t *vendor)
{
	struct variable *v;

	for (v = FIRST_VAR; v < END_VAR; v = NEXT_VAR(v))
		if (same_guid(&v->vendor, vendor) && same_name(v->name, name))
			return v;
	return 0;
}

static struct variable *find_variable(const efi_char16_t *name,
				      const efi_guid_t *vendor)
{
	struct variable *v = find_any(name, vendor);

	return v && visible(v) ? v : 0;
}

static void remove_variable(struct variable *v)
{
	uint32_t size = v->size;
	uint8_t *end = (uint8_t *)END_VAR - size;
	uint8_t *p;

	for (p = (uint8_t *)v; p < end; p++)
		*p = p[size];
	store_used -= size;
}

struct variable *next_variable(struct variable *v)
{
	v = NEXT_VAR(v);
	return v < END_VAR ? v : 0;
}

struct variable *first_variable(void)
{
	return store_used ? FIRST_VAR : 0;
}

struct variable *new_variable(uint32_t *size)
{
	*size = VAR_STORE_SIZE - store_used;
	return END_VAR;
}

void add_variable(struct variable *v)
{
	struct variable *old = find_variable(v->name, &v->vendor);

	if (v->data_size)
		store_used += v->size;
	if (old)
		remove_variable(old);
}

static int same_data(const struct variable *v, const uint8_t *data)
{
	uint32_t i;

	for (i = 0; i < v->data_size; i++)
		if (VAR_DATA(v)[i] != data[i])
			return 0;
	return 1;
}

static efi_status_t EFIAPI get_variable(const efi_char16_t *name,
					const efi_guid_t *vendor,
					uint32_t *attributes, efi_uintn_t *size,
					void *buf)
{
	struct variable *v;
	efi_uintn_t have, skip;

	if (!name || !vendor || !size)
		return EFI_INVALID_PARAMETER;
	v = *name ? find_variable(name, vendor) : 0;
	if (!v)
		return EFI_NOT_FOUND;
	if (attributes)
		*attributes = v->attributes;
	have = *size;
	skip = v->attributes & VAR_AUTH ? sizeof(efi_time_t) : 0;
	*size = v->data_size - skip;
	if (have < *size)
		return EFI_BUFFER_TOO_SMALL;
	if (!buf)
		return EFI_INVALID_PARAMETER;
	memcpy(buf, VAR_DATA(v) + skip, *size);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI get_next_variable_name(efi_uintn_t *size,
						  efi_char16_t *name,
						  efi_guid_t *vendor)
{
	struct variable *v = FIRST_VAR;
	efi_uintn_t have;

	if (!size || !name || !vendor)
		return EFI_INVALID_PARAMETER;
	if (*name) {
		v = find_variable(name, vendor);
		if (!v)
			return EFI_INVALID_PARAMETER;
		v = NEXT_VAR(v);
	}
	while (v < END_VAR && !visible(v))
		v = NEXT_VAR(v);
	if (v >= END_VAR)
		return EFI_NOT_FOUND;
	have = *size;
	*size = v->name_size;
	if (have < v->name_size)
		return EFI_BUFFER_TOO_SMALL;
	memcpy(name, v->name, v->name_size);
	*vendor = v->vendor;
	return EFI_SUCCESS;
}

static int variable_time(const efi_char16_t *name, const efi_guid_t *vendor,
			 efi_time_t *time)
{
	struct variable *v = find_any(name, vendor);

	if (!v || !(v->attributes & VAR_AUTH))
		return 0;
	memcpy(time, VAR_DATA(v), sizeof(*time));
	return 1;
}

/* Only the firmware may change these, after it has checked who wants it */
static int is_secure(const efi_char16_t *name, const efi_guid_t *vendor)
{
	static const efi_guid_t guid_global =
		{ 0x8be4df61, 0x93ca, 0x11d2,
		  { 0xaa, 0x0d, 0x00, 0xe0, 0x98, 0x03, 0x2b, 0x8c } };
	static const efi_guid_t guid_security =
		{ 0xd719b2cb, 0x3d3a, 0x4596,
		  { 0xa3, 0xbc, 0xda, 0xd0, 0x0e, 0x67, 0x65, 0x6f } };
	static const efi_guid_t guid_openbios = EFI_GUID_OPENBIOS;

	if (same_guid(vendor, &guid_openbios))
		return 1;
	if (same_guid(vendor, &guid_security))
		return same_name(name, u"db") || same_name(name, u"dbx");
	return same_guid(vendor, &guid_global) &&
	       (same_name(name, u"PK") || same_name(name, u"KEK") ||
		same_name(name, u"SecureBoot") || same_name(name, u"SetupMode") ||
		same_name(name, u"SignatureSupport"));
}

/* Make a record behind the others. Before the new data there is space for
 * the old. */
static efi_status_t new_record(struct variable **record,
			       const efi_char16_t *name,
			       const efi_guid_t *vendor, uint32_t attributes,
			       uint32_t old_size, efi_uintn_t size,
			       const void *buf)
{
	struct variable *v;
	uint32_t name_size, need, i;

	for (name_size = 0; name[name_size]; name_size++)
		if (name_size >= VAR_NAME_MAX)
			return EFI_INVALID_PARAMETER;
	name_size = (name_size + 1) * sizeof(*name);
	if (size > VAR_STORE_SIZE - store_used)
		return EFI_OUT_OF_RESOURCES;
	need = (sizeof(*v) + name_size + old_size + size + 7) & ~7;
	/* The new record is complete before the old one goes away. There is
	 * always space to delete a variable. */
	if (need > VAR_STORE_SIZE - store_used - (size ? VAR_RESERVED : 0) ||
	    (size && VAR_STORE_SIZE - store_used < VAR_RESERVED))
		return EFI_OUT_OF_RESOURCES;

	v = END_VAR;
	v->size = need;
	v->attributes = attributes;
	v->name_size = name_size;
	v->data_size = old_size + size;
	v->vendor = *vendor;
	memcpy(v->name, name, name_size);
	memcpy(VAR_DATA(v) + old_size, buf, size);
	for (i = sizeof(*v) + name_size + old_size + size; i < need; i++)
		((uint8_t *)v)[i] = 0;
	*record = v;
	return EFI_SUCCESS;
}

static efi_status_t store_variable(const efi_char16_t *name,
				   const efi_guid_t *vendor,
				   uint32_t attributes, efi_uintn_t size,
				   const void *buf)
{
	struct variable *old, *v;
	uint32_t append = attributes & VAR_APPEND;
	uint32_t old_size;
	efi_status_t status;

	attributes &= ~VAR_APPEND;
	old = find_variable(name, vendor);
	if (rt_data.at_runtime && old && !(old->attributes & VAR_NV))
		return EFI_WRITE_PROTECTED;

	if (!attributes || (!size && !append)) {
		if (!old)
			return EFI_NOT_FOUND;
		attributes = old->attributes;	/* a record without data */
		size = 0;
		append = 0;
	} else {
		if (rt_data.at_runtime &&
		    (attributes & (VAR_NV | VAR_RUNTIME)) != (VAR_NV | VAR_RUNTIME))
			return EFI_INVALID_PARAMETER;
		if (old && old->attributes != attributes)
			return EFI_INVALID_PARAMETER;
		/* It would replace the hidden one after a reset */
		if (!old && find_any(name, vendor))
			return EFI_INVALID_PARAMETER;
		if (!size)
			return EFI_SUCCESS;
		/* Do not wear out the flash */
		if (old && !append && old->data_size == size && same_data(old, buf))
			return EFI_SUCCESS;
	}

	old_size = append && old ? old->data_size : 0;
	status = new_record(&v, name, vendor, attributes, old_size, size, buf);
	if (status != EFI_SUCCESS)
		return status;
	if (old_size)
		memcpy(VAR_DATA(v), VAR_DATA(old), old_size);

	if (attributes & VAR_NV) {
		status = varlog_write(v, old);
		if (status != EFI_SUCCESS)
			return status;
	}
	add_variable(v);
	return EFI_SUCCESS;
}

static efi_status_t EFIAPI set_variable(const efi_char16_t *name,
					const efi_guid_t *vendor,
					uint32_t attributes, efi_uintn_t size,
					const void *buf)
{
	struct variable *v;
	efi_status_t status;

	if (!name || !*name || !vendor || (size && !buf))
		return EFI_INVALID_PARAMETER;
	if (attributes & ~(VAR_KNOWN | VAR_AUTH))
		return EFI_UNSUPPORTED;
	if ((attributes & VAR_RUNTIME) && !(attributes & VAR_BOOT))
		return EFI_INVALID_PARAMETER;
	if (is_secure(name, vendor)) {
		/* The code for this does not stay in memory. It checks the
		 * change at the next start. */
		if (rt_data.at_runtime && (attributes & VAR_AUTH) &&
		    (attributes & VAR_NV)) {
			status = new_record(&v, name, vendor, attributes, 0,
					    size, buf);
			return status == EFI_SUCCESS ? varlog_append(v) : status;
		}
		if (rt_data.at_runtime || !rt_data.secure_write)
			return EFI_WRITE_PROTECTED;
		return rt_data.secure_write(name, vendor, attributes, size, buf);
	}
	if (attributes & VAR_AUTH)
		return EFI_UNSUPPORTED;
	return store_variable(name, vendor, attributes, size, buf);
}

/* A change by the last operating system. It has no more rights than while it
 * was running. */
static void take_change(struct variable *v)
{
	const uint32_t visible = VAR_NV | VAR_BOOT | VAR_RUNTIME;
	struct variable *old = find_any(v->name, &v->vendor);

	if (v->attributes & VAR_AUTH) {
		if (is_secure(v->name, &v->vendor) && rt_data.secure_write)
			rt_data.secure_write(v->name, &v->vendor, v->attributes,
					     v->data_size, VAR_DATA(v));
	} else if (!is_secure(v->name, &v->vendor) && v->attributes == visible &&
		   (!old || old->attributes == visible)) {
		store_variable(v->name, &v->vendor, visible, v->data_size,
			       VAR_DATA(v));
	}
}

static void merge_changes(void *buf, uint32_t size)
{
	varlog_merge(buf, size, take_change);
}

static efi_status_t EFIAPI query_variable_info(uint32_t attributes, uint64_t *max,
					       uint64_t *remaining, uint64_t *max_size)
{
	if (!max || !remaining || !max_size || !attributes)
		return EFI_INVALID_PARAMETER;
	if (attributes & ~(VAR_KNOWN | VAR_AUTH))
		return EFI_UNSUPPORTED;
	*max = VAR_STORE_SIZE - VAR_RESERVED;
	if ((attributes & VAR_NV) && varlog_size() && varlog_size() < *max)
		*max = varlog_size();
	*remaining = *max > store_used ? *max - store_used : 0;
	*max_size = *remaining > sizeof(struct variable) ?
		    *remaining - sizeof(struct variable) : 0;
	return EFI_SUCCESS;
}

/*
 * Everything else
 */
static efi_status_t EFIAPI get_next_high_monotonic_count(uint32_t *count)
{
	static uint32_t high;

	if (!count)
		return EFI_INVALID_PARAMETER;
	*count = ++high;
	return EFI_SUCCESS;
}

static void EFIAPI reset_system(uint32_t type, efi_status_t status,
				efi_uintn_t size, void *reason)
{
	rt_reset(type);
}

static efi_status_t EFIAPI update_capsule(void **capsules, efi_uintn_t count,
					  uint64_t list)
{
	return EFI_UNSUPPORTED;
}

static efi_status_t EFIAPI query_capsule_capabilities(void **capsules,
						      efi_uintn_t count,
						      uint64_t *max, uint32_t *type)
{
	return EFI_UNSUPPORTED;
}

static efi_runtime_services_t rt = {
	.hdr = {
		.signature = EFI_RUNTIME_SERVICES_SIGNATURE,
		.revision = EFI_REVISION,
		.header_size = sizeof(rt),
	},
};

struct efi_rt_data rt_data = {
	.st = {
		.hdr = {
			.signature = EFI_SYSTEM_TABLE_SIGNATURE,
			.revision = EFI_REVISION,
			.header_size = sizeof(rt_data.st),
		},
		.firmware_revision = 0x00010001,
	},
	.vendor = u"OpenBIOS",
};

/*
 * Called once after loading. The image has no relocations, so all pointers
 * are set here, where the code computes them from its own address.
 */
void rt_init(void)
{
	rt.get_time = get_time;
	rt.set_time = set_time;
	rt.get_wakeup_time = get_wakeup_time;
	rt.set_wakeup_time = set_wakeup_time;
	rt.set_virtual_address_map = set_virtual_address_map;
	rt.convert_pointer = convert_pointer;
	rt.get_variable = get_variable;
	rt.get_next_variable_name = get_next_variable_name;
	rt.set_variable = set_variable;
	rt.get_next_high_monotonic_count = get_next_high_monotonic_count;
	rt.reset_system = reset_system;
	rt.update_capsule = update_capsule;
	rt.query_capsule_capabilities = query_capsule_capabilities;
	rt.query_variable_info = query_variable_info;

	rt_data.load_variables = varlog_load;
	rt_data.store_variable = store_variable;
	rt_data.merge_changes = merge_changes;
	rt_data.lock_variables = varlog_lock;
	rt_data.variable_time = variable_time;
	rt_data.st.firmware_vendor = rt_data.vendor;
	rt_data.st.runtime_services = &rt;
	rt_data.st.configuration_table = rt_data.config_tables;
}
