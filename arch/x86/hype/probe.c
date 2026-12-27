/* Read-only OF Hype host discovery. See COPYING for license details. */
#include "hype.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/string.h"
#include "libc/vsprintf.h"

static void report(const char *fmt, ...) __attribute__((format(printf, 1, 2)));

static void report(const char *fmt, ...)
{
	char buf[192];
	va_list args;

	va_start(args, fmt);
	vsnprintf(buf, sizeof(buf), fmt, args);
	va_end(args);
	push_str(buf);
	fword("type");
}

static int has_vmx(void)
{
	uint32_t a, b, c, d;

	x86_cpuid(1, &a, &b, &c, &d);
	if (c & (1 << 5))
		return 1;
	report("VMX unavailable\n");
	return 0;
}

static void vmx(void)
{
	uint64_t control, basic;
	const char *error;

	if (!has_vmx())
		return;
	control = read_msr(0x3a);
	basic = read_msr(0x480);
	report("VMX feature-control=%lx locked=%u outside-SMX=%u basic=%lx\n",
	       control, (unsigned)control & 1, (unsigned)(control >> 2) & 1, basic);
	if (basic & (1UL << 55))
		report("true controls: preemption-timer=%u\n",
		       (unsigned)(read_msr(0x48d) >> 38) & 1);
	error = hype_vmx.probe();
	report("OF Hype VMX probe: %s\n", error ?: "okay");
}

static void ept(void)
{
	uint64_t cpu, secondary, cap;

	if (!has_vmx())
		return;
	cpu = read_msr(0x482);
	if (!(cpu >> 63) || !((secondary = read_msr(0x48b)) & (1UL << 33))) {
		report("EPT unavailable\n");
		return;
	}
	cap = read_msr(0x48c);
	report("EPT cap=%lx walk4=%u WB=%u INVEPT=%u single=%u all=%u\n",
	       cap, (unsigned)(cap >> 6) & 1, (unsigned)(cap >> 14) & 1,
	       (unsigned)(cap >> 20) & 1, (unsigned)(cap >> 25) & 1,
	       (unsigned)(cap >> 26) & 1);
	report("VPID=%u unrestricted-guest=%u\n",
	       (unsigned)(secondary >> 37) & 1, (unsigned)(secondary >> 39) & 1);
}

static void topology(void)
{
	uint32_t max, a, b, c, d, leaf, i;

	x86_cpuid(0, &max, &b, &c, &d);
	x86_cpuid(1, &a, &b, &c, &d);
	report("Boot CPU APIC ID=%u logical-ID capacity=%u\n",
	       b >> 24, (b >> 16) & 255);
	for (leaf = 0x1f; leaf; leaf = leaf == 0x1f ? 0xb : 0) {
		if (max < leaf)
			continue;
		for (i = 0; i < 32; i++) {
			unsigned int type;

			asm volatile("cpuid" : "=a"(a), "=b"(b), "=c"(c), "=d"(d)
				     : "a"(leaf), "c"(i));
			type = (c >> 8) & 255;
			if (!type || !(b & 65535))
				break;
			report("CPUID %x.%u x2APIC=%u %s level=%u logical=%u shift=%u\n",
			       leaf, i, d, type == 1 ? "SMT" : type == 2 ? "core" : "other",
			       type, b & 65535, a & 31);
		}
		if (i)
			return;
	}
	report("Extended topology unavailable\n");
}

static uint64_t field(const uint8_t *p, unsigned int bytes)
{
	uint64_t value = 0;

	memcpy(&value, p, bytes);
	return value;
}

/* Validate all variable-length records before reading any MMIO.
 * DRHD and RMRR scopes contain a start bus and a sequence of PCI hops. */
static int valid_dmar(const uint8_t *p, unsigned int size)
{
	unsigned int len, type, i;

	while (size) {
		if (size < 4)
			return 0;
		type = field(p, 2);
		len = field(p + 2, 2);
		if (len < 4 || len > size)
			return 0;
		if (type <= 1) {
			i = type ? 24 : 16;
			if (len < i)
				return 0;
			if (type && field(p + 8, 8) > field(p + 16, 8))
				return 0;
			while (i < len) {
				if (len - i < 8 || p[i + 1] < 8 || (p[i + 1] & 1) ||
				    p[i + 1] > len - i)
					return 0;
				i += p[i + 1];
			}
		}
		size -= len;
		p += len;
	}
	return 1;
}

static void unit(uint64_t base)
{
	const volatile uint32_t *regs = (const volatile uint32_t *)base;
	uint32_t version, status;
	uint64_t cap, ext;

	if (base < 0x100000 || base >= (1UL << 32) || (base & 4095)) {
		report("  Register page outside supported MMIO range\n");
		return;
	}
	version = regs[0];
	if (!version || version == 0xffffffff) {
		report("  Invalid VT-d version register\n");
		return;
	}
	cap = *(const volatile uint64_t *)(base + 8);
	ext = *(const volatile uint64_t *)(base + 16);
	status = regs[7];
	report("  VT-d version=%x CAP=%lx ECAP=%lx GSTS=%x\n",
	       version, cap, ext, status);
	report("  SAGAW=%x interrupt-remap-capable=%u translation-on=%u remap-on=%u\n",
	       (unsigned)(cap >> 8) & 31, (unsigned)(ext >> 3) & 1,
	       status >> 31, (status >> 25) & 1);
}

static void describe_dmar(int registers)
{
	const uint8_t *p = x86_find_acpi_table("DMAR"), *end;
	unsigned int len, type, i, j;

	if (!p) {
		report("No valid ACPI DMAR table\n");
		return;
	}
	len = field(p + 4, 4);
	if (len < 48 || !valid_dmar(p + 48, len - 48)) {
		report("Malformed DMAR records\n");
		return;
	}
	report("DMAR host address bits=%u flags=%02x\n", p[36] + 1, p[37]);
	end = p + len;
	for (p += 48; p < end; p += len) {
		type = field(p, 2);
		len = field(p + 2, 2);
		if (type > 1) {
			report("DMAR type=%u length=%u\n", type, len);
			continue;
		}
		report("%s segment=%lu ", type ? "RMRR" : "DRHD", field(p + 6, 2));
		if (type) {
			report("reserved=%lx-%lx\n", field(p + 8, 8), field(p + 16, 8));
		} else {
			report("base=%lx include-all=%u\n", field(p + 8, 8), p[4] & 1);
			if (registers)
				unit(field(p + 8, 8));
		}
		for (i = type ? 24 : 16; i < len; i += p[i + 1]) {
			report("  scope=%u bus=%02x", p[i], p[i + 5]);
			for (j = 6; j < p[i + 1]; j += 2)
				report("/%02x.%u", p[i + j], p[i + j + 1]);
			report("\n");
		}
	}
}

static void dmar(void)
{
	describe_dmar(0);
}

static void vtd(void)
{
	describe_dmar(1);
}

void hype_probe_init(void)
{
	bind_func(".vmx", vmx);
	bind_func(".ept", ept);
	bind_func(".cpu-topology", topology);
	bind_func(".dmar", dmar);
	bind_func(".vtd", vtd);
}
