/*
 * x86 / AMD64 SMBIOS/DMI and CPUID hardware identification
 *
 * Populates Open Firmware root mainboard properties (banner-name, model,
 * serial-number) from SMBIOS/DMI tables and creates /cpus/@0 with CPU
 * model and frequency from CPUID / SMBIOS Type 4 / coreboot TSC info so
 * the OpenBIOS banner displays both board and processor like SPARC/PPC.
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "asm/io.h"
#include "libc/string.h"
#include "libc/vsprintf.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"

struct smbios2_eps {
	char     anchor[4];       /* "_SM_" */
	uint8_t  checksum;
	uint8_t  length;
	uint8_t  major_ver;
	uint8_t  minor_ver;
	uint16_t max_struct_size;
	uint8_t  revision;
	uint8_t  formatted[5];
	char     inter_anchor[5]; /* "_DMI_" */
	uint8_t  inter_checksum;
	uint16_t table_length;
	uint32_t table_address;
	uint16_t num_structs;
	uint8_t  bcd_revision;
} __attribute__((packed));

struct smbios3_eps {
	char     anchor[5];       /* "_SM3_" */
	uint8_t  checksum;
	uint8_t  length;
	uint8_t  major_ver;
	uint8_t  minor_ver;
	uint8_t  docrev;
	uint8_t  revision;
	uint8_t  reserved;
	uint32_t table_max_size;
	uint64_t table_address;
} __attribute__((packed));

struct smbios_hdr {
	uint8_t  type;
	uint8_t  length;
	uint16_t handle;
} __attribute__((packed));

struct x86_hwinfo {
	char sys_vendor[64];
	char sys_product[64];
	char sys_serial[64];
	char board_vendor[64];
	char board_product[64];
	char smbios_cpu[64];
	char cpuid_brand[64];
	uint32_t cpu_mhz;
	uint32_t cpu_count;
	uint32_t mem_mib;
	uint8_t mem_type;
	uint16_t mem_speed;
};

static uint8_t byte_checksum(const uint8_t *buf, size_t len)
{
	uint8_t sum = 0;
	size_t i;

	for (i = 0; i < len; i++)
		sum += buf[i];
	return sum;
}

static void trim_copy(char *dst, size_t dstlen, const char *src)
{
	size_t len;

	if (!src || !dstlen)
		return;
	while (*src == ' ' || *src == '\t')
		src++;
	len = strlen(src);
	while (len > 0 && (src[len - 1] == ' ' || src[len - 1] == '\t' ||
			   src[len - 1] == '\r' || src[len - 1] == '\n'))
		len--;
	if (len >= dstlen)
		len = dstlen - 1;
	memcpy(dst, src, len);
	dst[len] = '\0';
}

static const char *smbios_get_string(const uint8_t *strtab, const uint8_t *end,
				     uint8_t index)
{
	const uint8_t *p = strtab;
	uint8_t cur = 1;

	if (!index)
		return NULL;
	while (p < end && *p) {
		if (cur == index)
			return (const char *)p;
		while (p < end && *p)
			p++;
		if (p < end)
			p++;
		cur++;
	}
	return NULL;
}

static uint16_t get_le16(const uint8_t *p)
{
	return p[0] | (p[1] << 8);
}

/* Type 17: Memory Device, one for each socket */
static void parse_memory_device(const uint8_t *p, size_t len,
				struct x86_hwinfo *hw)
{
	uint32_t size = get_le16(p + 0x0c);
	uint16_t speed = 0;

	if (!size || size == 0xffff)	/* empty, or unknown */
		return;
	if (size == 0x7fff && len >= 0x20)
		size = (get_le16(p + 0x1c) | ((uint32_t)get_le16(p + 0x1e) << 16)) &
		       0x7fffffff;
	else if (size & 0x8000)
		size = (size & 0x7fff) / 1024;
	hw->mem_mib += size;

	if (hw->mem_type)
		return;
	hw->mem_type = p[0x12];
	/* The speed it runs at, or else the one it is made for */
	if (len >= 0x22)
		speed = get_le16(p + 0x20);
	if ((!speed || speed == 0xffff) && len >= 0x17)
		speed = get_le16(p + 0x15);
	hw->mem_speed = speed == 0xffff ? 0 : speed;
}

static const char *memory_type_name(uint8_t type)
{
	switch (type) {
	case 0x0f: return "SDRAM";
	case 0x11: return "RDRAM";
	case 0x12: return "DDR";
	case 0x13: return "DDR2";
	case 0x14: return "DDR2 FB-DIMM";
	case 0x18: return "DDR3";
	case 0x1a: return "DDR4";
	case 0x1b: return "LPDDR";
	case 0x1c: return "LPDDR2";
	case 0x1d: return "LPDDR3";
	case 0x1e: return "LPDDR4";
	case 0x20: return "HBM";
	case 0x21: return "HBM2";
	case 0x22: return "DDR5";
	case 0x23: return "LPDDR5";
	default: return NULL;
	}
}

/* Speeds are multiples of 133 1/3, and their names are rounded down */
static unsigned int memory_speed_name(unsigned int speed)
{
	unsigned int name = (speed * 3 + 200) / 400 * 400 / 3;

	return speed == name + 1 ? name : speed;
}

static void parse_smbios_table(const uint8_t *table, size_t len,
			       uint16_t max_structs, struct x86_hwinfo *hw)
{
	const uint8_t *p = table;
	const uint8_t *end = table + len;
	uint16_t seen = 0;

	while (p + sizeof(struct smbios_hdr) <= end) {
		const struct smbios_hdr *h = (const struct smbios_hdr *)p;
		const uint8_t *strtab;
		const uint8_t *next;

		if (max_structs && seen >= max_structs)
			break;
		if (h->length < sizeof(struct smbios_hdr) || p + h->length > end)
			break;

		strtab = p + h->length;
		next = strtab;
		while (next + 1 < end && !(next[0] == 0 && next[1] == 0))
			next++;
		if (next + 2 > end)
			break;

		if (h->type == 1 && h->length >= 0x08) {
			/* Type 1: System Information */
			const char *v = smbios_get_string(strtab, next + 1, p[0x04]);
			const char *pr = smbios_get_string(strtab, next + 1, p[0x05]);
			const char *sn = smbios_get_string(strtab, next + 1, p[0x07]);
			if (v && !hw->sys_vendor[0])
				trim_copy(hw->sys_vendor, sizeof(hw->sys_vendor), v);
			if (pr && !hw->sys_product[0])
				trim_copy(hw->sys_product, sizeof(hw->sys_product), pr);
			if (sn && !hw->sys_serial[0])
				trim_copy(hw->sys_serial, sizeof(hw->sys_serial), sn);
		} else if (h->type == 2 && h->length >= 0x06) {
			/* Type 2: Baseboard Information */
			const char *v = smbios_get_string(strtab, next + 1, p[0x04]);
			const char *pr = smbios_get_string(strtab, next + 1, p[0x05]);
			if (v && !hw->board_vendor[0])
				trim_copy(hw->board_vendor, sizeof(hw->board_vendor), v);
			if (pr && !hw->board_product[0])
				trim_copy(hw->board_product, sizeof(hw->board_product), pr);
		} else if (h->type == 4 && h->length >= 0x18) {
			/* Type 4: Processor Information */
			const char *ver = smbios_get_string(strtab, next + 1, p[0x10]);
			uint16_t max_mhz = (uint16_t)(p[0x14] | ((uint16_t)p[0x15] << 8));
			uint16_t cur_mhz = (uint16_t)(p[0x16] | ((uint16_t)p[0x17] << 8));
			hw->cpu_count++;
			if (ver && !hw->smbios_cpu[0])
				trim_copy(hw->smbios_cpu, sizeof(hw->smbios_cpu), ver);
			if (!hw->cpu_mhz)
				hw->cpu_mhz = cur_mhz ? cur_mhz : max_mhz;
		} else if (h->type == 17 && h->length >= 0x15) {
			parse_memory_device(p, h->length, hw);
		} else if (h->type == 127) {
			break;
		}

		p = next + 2;
		seen++;
	}
}

/* The entry points are in the BIOS area. Version 3 has 64-bit addresses. */
void x86_find_smbios(const void **smbios, const void **smbios3)
{
	uintptr_t addr;

	*smbios = *smbios3 = NULL;
	for (addr = 0xf0000; addr < 0x100000; addr += 16) {
		const uint8_t *p = (const uint8_t *)phys_to_virt(addr);

		if (!*smbios3 && memcmp(p, "_SM3_", 5) == 0) {
			const struct smbios3_eps *e3 = (const struct smbios3_eps *)p;

			if (e3->length >= sizeof(*e3) && e3->length <= 64 &&
			    byte_checksum(p, e3->length) == 0 &&
			    e3->table_address && e3->table_max_size)
				*smbios3 = p;
		}
		if (!*smbios && memcmp(p, "_SM_", 4) == 0) {
			const struct smbios2_eps *e2 = (const struct smbios2_eps *)p;

			if (e2->length >= sizeof(*e2) && e2->length <= 64 &&
			    byte_checksum(p, e2->length) == 0 &&
			    memcmp(e2->inter_anchor, "_DMI_", 5) == 0 &&
			    byte_checksum((const uint8_t *)e2->inter_anchor, 15) == 0 &&
			    e2->table_address && e2->table_length)
				*smbios = p;
		}
	}
}

static void scan_smbios(struct x86_hwinfo *hw)
{
	const void *v2, *v3;

	x86_find_smbios(&v2, &v3);
	if (v3) {
		const struct smbios3_eps *e3 = v3;

		parse_smbios_table(
			(const uint8_t *)phys_to_virt((uintptr_t)e3->table_address),
			e3->table_max_size, 0, hw);
	} else if (v2) {
		const struct smbios2_eps *e2 = v2;

		parse_smbios_table(
			(const uint8_t *)phys_to_virt((uintptr_t)e2->table_address),
			e2->table_length, e2->num_structs, hw);
	}
}

int x86_has_cpuid(void)
{
#if defined(__x86_64__)
	return 1;
#else
	uint32_t a, b;

	__asm__ __volatile__(
		"pushfl\n\t"
		"popl %0\n\t"
		"movl %0, %1\n\t"
		"xorl $0x200000, %0\n\t"
		"pushl %0\n\t"
		"popfl\n\t"
		"pushfl\n\t"
		"popl %0\n\t"
		"pushl %1\n\t"
		"popfl"
		: "=&r"(a), "=&r"(b)
		:
		: "cc");
	return ((a ^ b) & 0x200000) != 0;
#endif
}

void x86_cpuid(uint32_t leaf, uint32_t *eax, uint32_t *ebx,
		     uint32_t *ecx, uint32_t *edx)
{
	__asm__ __volatile__(
		"cpuid"
		: "=a"(*eax), "=b"(*ebx), "=c"(*ecx), "=d"(*edx)
		: "a"(leaf), "c"(0));
}

static void identify_cpuid(struct x86_hwinfo *hw)
{
	uint32_t eax, ebx, ecx, edx;
	uint32_t max_std, max_ext;

	if (!x86_has_cpuid()) {
		trim_copy(hw->cpuid_brand, sizeof(hw->cpuid_brand), "i486");
		return;
	}

	x86_cpuid(0, &max_std, &ebx, &ecx, &edx);
	x86_cpuid(0x80000000U, &max_ext, &ebx, &ecx, &edx);

	if (max_ext >= 0x80000004U) {
		uint32_t brand[12];
		char raw[49];
		int i;

		for (i = 0; i < 3; i++) {
			x86_cpuid(0x80000002U + (uint32_t)i,
				 &brand[i * 4 + 0], &brand[i * 4 + 1],
				 &brand[i * 4 + 2], &brand[i * 4 + 3]);
		}
		memcpy(raw, brand, 48);
		raw[48] = '\0';
		trim_copy(hw->cpuid_brand, sizeof(hw->cpuid_brand), raw);
	}

	if (!hw->cpuid_brand[0]) {
		char vendor[13];
		uint32_t family, model, stepping;

		x86_cpuid(0, &eax, &ebx, &ecx, &edx);
		memcpy(vendor + 0, &ebx, 4);
		memcpy(vendor + 4, &edx, 4);
		memcpy(vendor + 8, &ecx, 4);
		vendor[12] = '\0';

		if (max_std >= 1) {
			x86_cpuid(1, &eax, &ebx, &ecx, &edx);
			family = (eax >> 8) & 0xf;
			model = (eax >> 4) & 0xf;
			stepping = eax & 0xf;
			if (family == 0xf)
				family += (eax >> 20) & 0xff;
			if (family == 0x6 || family == 0xf)
				model |= ((eax >> 16) & 0xf) << 4;
			snprintf(hw->cpuid_brand, sizeof(hw->cpuid_brand),
				 "%s Family %u Model %u Stepping %u",
				 vendor, family, model, stepping);
		} else {
			trim_copy(hw->cpuid_brand, sizeof(hw->cpuid_brand), vendor);
		}
	}

	/* Leaf 0x16 provides base frequency in MHz on modern Intel CPUs */
	if (!hw->cpu_mhz && max_std >= 0x16) {
		x86_cpuid(0x16, &eax, &ebx, &ecx, &edx);
		if (eax & 0xffff)
			hw->cpu_mhz = eax & 0xffff;
	}
}

static int prop_exists(phandle_t ph, const char *name)
{
	int len = 0;

	return get_property(ph, name, &len) != NULL && len > 0;
}

static void format_board_name(char *out, size_t outlen,
			      const char *vendor, const char *product)
{
	if (vendor && vendor[0] && product && product[0]) {
		size_t vlen = strlen(vendor);
		if (strncmp(product, vendor, vlen) == 0)
			snprintf(out, outlen, "%s", product);
		else
			snprintf(out, outlen, "%s %s", vendor, product);
	} else if (product && product[0]) {
		snprintf(out, outlen, "%s", product);
	} else if (vendor && vendor[0]) {
		snprintf(out, outlen, "%s", vendor);
	} else {
		out[0] = '\0';
	}
}

static void memory_dt_init(const struct x86_hwinfo *hw,
			   const struct sys_info *info)
{
	phandle_t memory = find_dev("/memory");
	const char *type = memory_type_name(hw->mem_type);
	uint32_t mib = hw->mem_mib;
	char name[32];

	if (!memory)
		return;
	if (!mib && info) {
		/* The firmware keeps a little of it for itself */
		unsigned long long bytes = 0;
		int i;

		for (i = 0; i < info->n_memranges; i++)
			if (info->memrange[i].type <= MEMRANGE_ACPI_NVS)
				bytes += info->memrange[i].size;
		mib = ((bytes >> 20) + 31) & ~31;
	}
	if (mib)
		set_int_property(memory, "installed-size", mib);
	if (type) {
		if (hw->mem_speed)
			snprintf(name, sizeof(name), "%s-%u", type,
				 memory_speed_name(hw->mem_speed));
		else
			snprintf(name, sizeof(name), "%s", type);
		set_property(memory, "memory-type", name, strlen(name) + 1);
	}
}

void x86_hwinfo_dt_init(const struct sys_info *info)
{
	struct x86_hwinfo hw;
	phandle_t root;
	char board[128];
	const char *vendor, *product, *cpu_name;

	memset(&hw, 0, sizeof(hw));
	scan_smbios(&hw);
	identify_cpuid(&hw);

	if (!hw.cpu_mhz && info && info->cb.tsc_khz)
		hw.cpu_mhz = info->cb.tsc_khz / 1000;

	/* Prefer System Information (Type 1), fall back to Baseboard (Type 2) */
	vendor = hw.sys_vendor[0] ? hw.sys_vendor : hw.board_vendor;
	product = hw.sys_product[0] ? hw.sys_product : hw.board_product;
	format_board_name(board, sizeof(board), vendor, product);

	root = find_dev("/");
	if (root) {
		if (board[0] && !prop_exists(root, "banner-name"))
			set_property(root, "banner-name", board, strlen(board) + 1);
		if (board[0] && !prop_exists(root, "model"))
			set_property(root, "model", board, strlen(board) + 1);
		if (hw.sys_serial[0] && !prop_exists(root, "serial-number"))
			set_property(root, "serial-number", hw.sys_serial,
				     strlen(hw.sys_serial) + 1);
	}

	memory_dt_init(&hw, info);

	/* Prefer CPUID brand string, fall back to SMBIOS Type 4 processor version */
	cpu_name = hw.cpuid_brand[0] ? hw.cpuid_brand :
		   (hw.smbios_cpu[0] ? hw.smbios_cpu : "x86");

	push_str("/cpus");
	fword("find-device");
	fword("new-device");
	push_str(cpu_name);
	fword("device-name");
	push_str("cpu");
	fword("device-type");
	set_int_property(get_cur_dev(), "reg", 0);
	if (hw.cpu_mhz)
		set_int_property(get_cur_dev(), "clock-frequency",
				 hw.cpu_mhz * 1000000U);
	fword("finish-device");
	device_end();
}
