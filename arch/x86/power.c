/*
 * x86 power off and reset
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * Power off enters the ACPI S5 state. The registers come from the FADT and
 * the sleep type from the \_S5_ package in the DSDT or an SSDT, so no AML
 * interpreter is needed. Without ACPI tables, fall back to the PM registers
 * of Intel south bridges, as coreboot's FILO boot loader does. The Xbox has
 * neither and leaves both jobs to its system management controller.
 */

#include "config.h"
#include "asm/types.h"
#include "asm/io.h"
#include "kernel/kernel.h"
#include "libc/string.h"
#include "libopenbios/arch.h"
#include "libopenbios/sys_info.h"
#include "openbios.h"

/* PM1 registers, ACPI 4.8.3 */
#define PM1_STS_PWRBTN	(1 << 8)
#define PM1_STS_WAK	(1 << 15)
#define PM1_CNT_SCI_EN	(1 << 0)
#define PM1_CNT_TYP(t)	(((t) & 7) << 10)
#define PM1_CNT_SLP_EN	(1 << 13)

/* Sleep control register of hardware-reduced ACPI, ACPI 4.8.3.7 */
#define SLEEP_CNT_TYP(t) (((t) & 7) << 2)
#define SLEEP_CNT_SLP_EN (1 << 5)

/* FADT fields, ACPI 5.2.9 */
#define FADT_DSDT		40
#define FADT_SMI_CMD		48
#define FADT_ACPI_ENABLE	52
#define FADT_PM1A_EVT		56
#define FADT_PM1B_EVT		60
#define FADT_PM1A_CNT		64
#define FADT_PM1B_CNT		68
#define FADT_GPE0		80
#define FADT_GPE1		84
#define FADT_GPE0_LEN		92
#define FADT_GPE1_LEN		93
#define FADT_FLAGS		112
#define FADT_RESET_REG		116
#define FADT_RESET_VALUE	128
#define FADT_X_DSDT		140
#define FADT_X_PM1A_CNT		172
#define FADT_X_PM1B_CNT		184
#define FADT_SLEEP_CONTROL	244

#define FADT_FLAG_RESET_REG	(1 << 10)
#define FADT_FLAG_HW_REDUCED	(1 << 20)

#define SDT_HEADER_SIZE		36
#define GAS_SIZE		12
#define GAS_MEMORY		0
#define GAS_IO			1

static uint32_t le32(const uint8_t *p)
{
	return p[0] | (p[1] << 8) | (p[2] << 16) | ((uint32_t)p[3] << 24);
}

static int checksum_ok(const uint8_t *p, uint32_t len)
{
	uint8_t sum = 0;

	while (len--)
		sum += *p++;
	return sum == 0;
}

static void short_delay(int usecs)
{
	/* An access to the POST port takes about 1 us */
	while (usecs-- > 0)
		inb(0x80);
}

/* Map a 64-bit table address; tables above 4 GiB are out of reach */
static const uint8_t *map_table(const uint8_t *addr64)
{
	if (le32(addr64 + 4) || !le32(addr64) ||
	    le32(addr64) > 0xffffffffU - (SDT_HEADER_SIZE - 1))
		return NULL;
	return phys_to_virt(le32(addr64));
}

static const uint8_t *scan_rsdp(unsigned long start, unsigned long len)
{
	unsigned long addr;

	for (addr = start & ~15UL; addr < start + len; addr += 16) {
		const uint8_t *p = phys_to_virt(addr);

		if (!memcmp(p, "RSD PTR ", 8) && checksum_ok(p, 20))
			return p;
	}
	return NULL;
}

static const uint8_t *find_rsdp(void)
{
	const uint8_t *rsdp;
	unsigned long ebda;

	if (sys_info.cb.acpi_rsdp && !(sys_info.cb.acpi_rsdp >> 32)) {
		rsdp = phys_to_virt((unsigned long)sys_info.cb.acpi_rsdp);
		if (!memcmp(rsdp, "RSD PTR ", 8))
			return rsdp;
	}
	ebda = (unsigned long)*(volatile uint16_t *)phys_to_virt(0x40e) << 4;
	if (ebda >= 0x80000 && ebda < 0xa0000) {
		rsdp = scan_rsdp(ebda, 1024);
		if (rsdp)
			return rsdp;
	}
	return scan_rsdp(0xe0000, 0x20000);
}

const void *x86_find_rsdp(void)
{
	return find_rsdp();
}

/* Bound checksum walks to the identity map, including corrupt sizes. */
static int valid_sdt(const uint8_t *table, uint32_t len)
{
	return len >= SDT_HEADER_SIZE && len <= (16U << 20) &&
	       (uint64_t)(unsigned long)table + len <= (1ULL << 32) &&
	       checksum_ok(table, len);
}

/* Return the n-th table with the given signature */
static const uint8_t *find_table(const char *sig, int n)
{
	const uint8_t *rsdp = find_rsdp(), *sdt = NULL;
	uint32_t i, len, entry = 4;

	if (!rsdp)
		return NULL;
	if (rsdp[15] >= 2) {
		sdt = map_table(rsdp + 24);
		if (sdt && !memcmp(sdt, "XSDT", 4))
			entry = 8;
		else
			sdt = NULL;
	}
	if (!sdt) {
		if (!le32(rsdp + 16) || le32(rsdp + 16) > 0xffffffffU - (SDT_HEADER_SIZE - 1))
			return NULL;
		sdt = phys_to_virt(le32(rsdp + 16));
		if (memcmp(sdt, "RSDT", 4))
			return NULL;
	}

	len = le32(sdt + 4);
	if (!valid_sdt(sdt, len) || (len - SDT_HEADER_SIZE) % entry)
		return NULL;
	for (i = SDT_HEADER_SIZE; i + entry <= len; i += entry) {
		const uint8_t *t;

		if (entry == 8)
			t = map_table(sdt + i);
		else
			t = le32(sdt + i) && le32(sdt + i) <= 0xffffffffU - (SDT_HEADER_SIZE - 1)
				? phys_to_virt(le32(sdt + i)) : NULL;
		if (t && !memcmp(t, sig, 4) && valid_sdt(t, le32(t + 4)) &&
		    !n--)
			return t;
	}
	return NULL;
}

const uint8_t *x86_find_acpi_table(const char *signature)
{
	return find_table(signature, 0);
}

/* Read a constant integer in AML, ACPI 20.2.3; return its length or 0 */
static int aml_integer(const uint8_t *p, const uint8_t *end, uint8_t *val)
{
	static const uint8_t sizes[] = { 2, 3, 5 };	/* byte, word, dword */

	if (p >= end)
		return 0;
	if (p[0] == 0x00 || p[0] == 0x01) {	/* ZeroOp, OneOp */
		*val = p[0];
		return 1;
	}
	if (p[0] >= 0x0a && p[0] <= 0x0c && p + sizes[p[0] - 0x0a] <= end) {
		*val = p[1];
		return sizes[p[0] - 0x0a];
	}
	return 0;
}

/* Find Name (_S5_, Package () { typ_a, typ_b, ... }) in a definition block */
static int find_s5(const uint8_t *table, uint8_t *typ_a, uint8_t *typ_b)
{
	const uint8_t *p, *end;

	if (!table)
		return 0;
	end = table + le32(table + 4);
	for (p = table + SDT_HEADER_SIZE + 2; p + 8 < end; p++) {
		const uint8_t *q = p + 4;
		int n;

		if (memcmp(p, "_S5_", 4))
			continue;
		/* NameOp, optionally with a root prefix */
		if (p[-1] != 0x08 && !(p[-1] == '\\' && p[-2] == 0x08))
			continue;
		if (*q++ != 0x12)		/* PackageOp */
			continue;
		q += 1 + (*q >> 6);		/* PkgLength */
		q++;				/* NumElements */
		n = aml_integer(q, end, typ_a);
		if (!n)
			continue;
		if (!aml_integer(q + n, end, typ_b))
			*typ_b = *typ_a;
		return 1;
	}
	return 0;
}

static uint16_t pm1_control(const uint8_t *fadt, uint32_t len, int x_off,
			    int off)
{
	const uint8_t *gas = fadt + x_off;

	if (len >= (uint32_t)x_off + GAS_SIZE && gas[0] == GAS_IO &&
	    le32(gas + 4))
		return (uint16_t)le32(gas + 4);
	return (uint16_t)le32(fadt + off);
}

/* Write one byte to the register described by a generic address structure */
static int gas_write8(const uint8_t *gas, uint8_t val)
{
	uint32_t addr = le32(gas + 4);

	if (!addr || le32(gas + 8))
		return 0;
	if (gas[0] == GAS_IO)
		outb(val, addr);
	else if (gas[0] == GAS_MEMORY)
		*(volatile uint8_t *)phys_to_virt(addr) = val;
	else
		return 0;
	return 1;
}

static uint32_t pci_read(int bus, int devfn, int reg)
{
	outl(0x80000000U | (bus << 16) | (devfn << 8) | reg, 0xcf8);
	return inl(0xcfc);
}

/* Some chipsets do not reach S5 while devices still access memory */
static void disable_bus_masters(void)
{
	int bus, devfn;

	for (bus = 0; bus < 256; bus++) {
		for (devfn = 0; devfn < 256; devfn++) {
			if ((pci_read(bus, devfn, 0) & 0xffff) == 0xffff) {
				if (!(devfn & 7))
					devfn |= 7;
				continue;
			}
			outw((pci_read(bus, devfn, 4) & 0xffff) & ~4, 0xcfc);
			if (!(devfn & 7) &&
			    !(pci_read(bus, devfn, 0xc) & 0x800000))
				devfn |= 7;	/* single function */
		}
	}
}

static void pm1_sleep(uint16_t cnt_a, uint8_t typ_a, uint16_t cnt_b,
		      uint8_t typ_b)
{
	uint16_t a, b = 0;

	disable_bus_masters();

	/* Set the sleep types first, then start the transition */
	a = (inw(cnt_a) & ~(PM1_CNT_TYP(7) | PM1_CNT_SLP_EN)) |
	    PM1_CNT_TYP(typ_a);
	outw(a, cnt_a);
	if (cnt_b) {
		b = (inw(cnt_b) & ~(PM1_CNT_TYP(7) | PM1_CNT_SLP_EN)) |
		    PM1_CNT_TYP(typ_b);
		outw(b, cnt_b);
	}
	outw(a | PM1_CNT_SLP_EN, cnt_a);
	if (cnt_b)
		outw(b | PM1_CNT_SLP_EN, cnt_b);
	short_delay(1000000);
}

/* Disable all general-purpose wake events of a block */
static void disable_gpes(uint16_t block, uint8_t len)
{
	int i;

	for (i = len / 2; block && i < len; i++)
		outb(0, block + i);
}

/* Get the sleep types for S5. Returns the FADT, or NULL if they are unknown. */
static const uint8_t *get_s5(uint8_t *typ_a, uint8_t *typ_b)
{
	const uint8_t *fadt = find_table("FACP", 0), *dsdt = NULL, *ssdt;
	uint32_t len;
	int i, found;

	if (!fadt)
		return NULL;
	len = le32(fadt + 4);
	if (len < FADT_FLAGS + 4)
		return NULL;

	if (len >= FADT_X_DSDT + 8)
		dsdt = map_table(fadt + FADT_X_DSDT);
	if (!dsdt && le32(fadt + FADT_DSDT))
		dsdt = phys_to_virt(le32(fadt + FADT_DSDT));
	found = find_s5(dsdt, typ_a, typ_b);
	for (i = 0; !found && (ssdt = find_table("SSDT", i)); i++)
		found = find_s5(ssdt, typ_a, typ_b);
	return found ? fadt : NULL;
}

int x86_acpi_s5(uint16_t *cnt_a, uint8_t *typ_a, uint16_t *cnt_b, uint8_t *typ_b)
{
	const uint8_t *fadt = get_s5(typ_a, typ_b);
	uint32_t len;

	if (!fadt || (le32(fadt + FADT_FLAGS) & FADT_FLAG_HW_REDUCED))
		return 0;
	len = le32(fadt + 4);
	*cnt_a = pm1_control(fadt, len, FADT_X_PM1A_CNT, FADT_PM1A_CNT);
	*cnt_b = pm1_control(fadt, len, FADT_X_PM1B_CNT, FADT_PM1B_CNT);
	return *cnt_a != 0;
}

static void acpi_power_off(void)
{
	uint8_t typ_a, typ_b;
	const uint8_t *fadt = get_s5(&typ_a, &typ_b);
	uint16_t cnt_a, cnt_b;
	uint32_t len;
	int i;

	if (!fadt)
		return;
	len = le32(fadt + 4);

	if (le32(fadt + FADT_FLAGS) & FADT_FLAG_HW_REDUCED) {
		if (len >= FADT_SLEEP_CONTROL + GAS_SIZE &&
		    gas_write8(fadt + FADT_SLEEP_CONTROL,
			       SLEEP_CNT_TYP(typ_a) | SLEEP_CNT_SLP_EN))
			short_delay(1000000);
		return;
	}

	cnt_a = pm1_control(fadt, len, FADT_X_PM1A_CNT, FADT_PM1A_CNT);
	cnt_b = pm1_control(fadt, len, FADT_X_PM1B_CNT, FADT_PM1B_CNT);
	if (!cnt_a)
		return;

	/* Take the PM registers over from SMM if it still owns them */
	if (!(inw(cnt_a) & PM1_CNT_SCI_EN) && le32(fadt + FADT_SMI_CMD) &&
	    fadt[FADT_ACPI_ENABLE]) {
		outb(fadt[FADT_ACPI_ENABLE], le32(fadt + FADT_SMI_CMD));
		for (i = 0; i < 3000 && !(inw(cnt_a) & PM1_CNT_SCI_EN); i++)
			short_delay(1000);
	}

	/* Keep pending events from waking the machine right away */
	disable_gpes(le32(fadt + FADT_GPE0), fadt[FADT_GPE0_LEN]);
	disable_gpes(le32(fadt + FADT_GPE1), fadt[FADT_GPE1_LEN]);
	if (le32(fadt + FADT_PM1A_EVT))
		outw(PM1_STS_PWRBTN | PM1_STS_WAK, le32(fadt + FADT_PM1A_EVT));
	if (le32(fadt + FADT_PM1B_EVT))
		outw(PM1_STS_PWRBTN | PM1_STS_WAK, le32(fadt + FADT_PM1B_EVT));

	pm1_sleep(cnt_a, typ_a, cnt_b, typ_b);
}

/*
 * ICH and PCH up to Broadwell have PMBASE in the LPC bridge at 00:1f.0,
 * Sunrise Point in the power management controller at 00:1f.2. Bit 0 reads
 * as 1 to mark an I/O address. S5 is sleep type 7 on all of them.
 */
static void intel_power_off(void)
{
	static const struct {
		uint8_t devfn;
		uint16_t class;
	} pmc[] = {
		{ (0x1f << 3) | 0, 0x0601 },
		{ (0x1f << 3) | 2, 0x0580 },
	};
	unsigned int i;

	for (i = 0; i < sizeof(pmc) / sizeof(pmc[0]); i++) {
		uint32_t base;

		if ((pci_read(0, pmc[i].devfn, 0) & 0xffff) != 0x8086 ||
		    pci_read(0, pmc[i].devfn, 8) >> 16 != pmc[i].class)
			continue;
		base = pci_read(0, pmc[i].devfn, 0x40);
		if (!(base & 1) || !(base & 0xff80))
			continue;
		base &= 0xff80;
		outw(PM1_STS_PWRBTN | PM1_STS_WAK, base);
		pm1_sleep(base + 4, 7, 0, 0);
	}
}

#ifdef CONFIG_XBOX
/* SMBus controller of the MCPX, similar to the AMD-756 */
#define SMBUS_STATUS		0xc000
#define SMBUS_CONTROL		0xc002
#define SMBUS_ADDRESS		0xc004
#define SMBUS_DATA		0xc006
#define SMBUS_COMMAND		0xc008
#define SMBUS_STS_COLLISION	(1 << 1)
#define SMBUS_STS_BUSY		(1 << 3)
#define SMBUS_START_BYTE	0x0a

#define SMC_ADDRESS		0x10
#define SMC_POWER		0x02	/* power control register */
#define SMC_POWER_RESET		0x01
#define SMC_POWER_OFF		0x80

static void smbus_wait_idle(void)
{
	int i;

	for (i = 0; i < 100000 && (inw(SMBUS_STATUS) & SMBUS_STS_BUSY); i++)
		short_delay(1);
}

static void smc_power(uint8_t val)
{
	int tries;

	for (tries = 0; tries < 10; tries++) {
		smbus_wait_idle();
		outw(inw(SMBUS_STATUS), SMBUS_STATUS);	/* clear old status */
		outb(SMC_ADDRESS << 1, SMBUS_ADDRESS);
		outb(SMC_POWER, SMBUS_COMMAND);
		outw(val, SMBUS_DATA);
		outb(SMBUS_START_BYTE, SMBUS_CONTROL);
		short_delay(10);
		smbus_wait_idle();
		if (!(inw(SMBUS_STATUS) & SMBUS_STS_COLLISION))
			break;
	}
	short_delay(1000000);
}
#endif

/* Returns only if the machine is still on */
static void x86_power_off(void)
{
#ifdef CONFIG_XBOX
	smc_power(SMC_POWER_OFF);
#endif
	acpi_power_off();
	intel_power_off();
	printk("power-off: not supported on this machine\n");
}

static void x86_reset(void)
{
	const uint8_t *fadt = find_table("FACP", 0);
	struct {
		uint16_t limit;
		uint32_t base;
	} __attribute__((packed)) no_idt = { 0, 0 };
	int i;

#ifdef CONFIG_XBOX
	smc_power(SMC_POWER_RESET);
#endif
	if (fadt && le32(fadt + 4) > FADT_RESET_VALUE &&
	    (le32(fadt + FADT_FLAGS) & FADT_FLAG_RESET_REG) &&
	    gas_write8(fadt + FADT_RESET_REG, fadt[FADT_RESET_VALUE]))
		short_delay(50000);

	/* Reset control register of the PCI chipset: hard reset */
	outb(0x02, 0xcf9);
	short_delay(50);
	outb(0x06, 0xcf9);
	short_delay(50000);

	/* Pulse the reset line through the keyboard controller */
	for (i = 0; i < 100000 && (inb(0x64) & 2); i++)
		;
	outb(0xfe, 0x64);
	short_delay(50000);

	/* An exception without an interrupt table resets the CPU */
	__asm__ __volatile__("lidt %0\n\tint3" : : "m"(no_idt));
	arch_halt();
}

/* clock.c or the PIT driver provide get-msecs */
const struct arch_hooks arch_hooks = {
	.power_off = x86_power_off,
	.reset = x86_reset,
};
