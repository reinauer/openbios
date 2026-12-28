/* Guest-side IEEE 1275 subset for the Linux sun4v entry test. See COPYING. */
#include "../../hypervisor/calls.h"
#include "../../hypervisor/guest.h"

typedef unsigned long cell;
static volatile struct mailbox *const box = (void *)MAILBOX;

static int equal(const char *s, const char *t)
{
	while (*s && *s == *t) {
		s++;
		t++;
	}
	return *s == *t;
}

static void log_string(const char *s)
{
	while (*s && box->count < sizeof(box->output))
		box->output[box->count++] = *s++;
}

static cell old_tba;

static void __attribute__((noreturn)) stop(void)
{
	asm volatile("wrpr %%g0, 4, %%pstate" ::: "memory");
	if (old_tba)
		asm volatile("wrpr %0, 0, %%tba" :: "r"(old_tba) : "memory");
	asm volatile("wrpr %%g0, 0, %%pil" ::: "memory");
	box->op = HYPE_DETACH;
	for (;;)
		asm volatile("flushw; ta 0xfd" ::: "memory");
}

/* Linux uses getproplen before reading most properties. */
static const unsigned int mmu = 5, stdout = 7, stick = 100000000, cells = 2;
static const unsigned int cpu_id = 0;
static const unsigned char idprom[32] = { 1, 0x80, 2, 0, 0, 0, 0, 1, [15] = 0x82 };
static const char *const paths[] = {
	0, "/", "/chosen", "/cpu", "/openprom", "/virtual-memory", "/memory", "/console"
};
static const cell memory[] = { 0, 64 << 20 };
static const cell available[] = { 4 << 20, 60 << 20 };
static const cell translations[] = { 0, 4 << 20, 0x8000000000000143UL };

static const struct prop {
	cell node;
	const char *name;
	const void *value;
	cell len;
} properties[] = {
#define PROP(node, key, data) { node, key, &(data), sizeof(data) }
	PROP(1, "name", "OF-Hype"),
	PROP(1, "#address-cells", cells),
	PROP(1, "#size-cells", cells),
	PROP(2, "name", "chosen"),
	PROP(3, "name", "cpu"),
	PROP(3, "device_type", "cpu"),
	PROP(3, "cpuid", cpu_id),
	PROP(4, "name", "openprom"),
	PROP(5, "name", "virtual-memory"),
	PROP(6, "name", "memory"),
	PROP(6, "device_type", "memory"),
	PROP(7, "name", "console"),
	PROP(7, "device_type", "serial"),
	PROP(1, "compatible", "sun4v"),
	PROP(1, "stick-frequency", stick),
	PROP(1, "idprom", idprom),
	PROP(2, "mmu", mmu),
	PROP(2, "stdout", stdout),
	PROP(2, "bootargs", "console=hvc0 panic=1"),
	PROP(3, "compatible", "SUNW,UltraSPARC-T1"),
	PROP(4, "version", "OF Hype"),
	PROP(5, "translations", translations),
	PROP(6, "reg", memory),
	PROP(6, "available", available),
	{ 0 }
};

static long property(cell *a, int copy)
{
	for (const struct prop *p = properties; p->node; p++) {
		if (a[0] == p->node && equal((const char *)a[1], p->name)) {
			if (copy) {
				const char *s = p->value;
				char *dest = (char *)a[2];

				for (cell i = 0; i < p->len && i < a[3]; i++)
					dest[i] = s[i];
			}
			return p->len;
		}
	}
	return -1;
}

static cell fast(cell fn, cell a, cell b, cell c)
{
	register cell arg0 asm("o0") = a;
	register cell arg1 asm("o1") = b;
	register cell arg2 asm("o2") = c;
	register cell call asm("o5") = fn;

	asm volatile("ta 0x80" : "+r"(arg0), "+r"(arg1), "+r"(arg2)
		     : "r"(call) : "memory", "cc");
	return arg0;
}

static cell map_addr(cell va, cell ctx, cell tte, cell flags)
{
	register cell arg0 asm("o0") = va;
	register cell arg1 asm("o1") = ctx;
	register cell arg2 asm("o2") = tte;
	register cell arg3 asm("o3") = flags;

	asm volatile("ta 0x83" : "+r"(arg0)
		     : "r"(arg1), "r"(arg2), "r"(arg3) : "memory", "cc");
	return arg0;
}

/* Use scratch RAM below the loader for a pair of translation buffers.
 * The second VA falls through the small-page table to the 4 MiB TSB. */
void check_hcalls(void)
{
	static const cell desc[] = {
		0x0000000100000800, 1, 0x300000, 0,
		0x0003000100001000, 8, 0x310000, 0,
	};
	volatile cell *small = (void *)desc[2];
	volatile cell *large = (void *)desc[6];
	volatile cell *alias = (void *)0x100000000UL;
	cell first = *(volatile cell *)0x400000;

	small[0] = 0x400;
	small[1] = 0x8000000000400140UL;
	large[2 * 0x401] = 0x401;
	large[2 * 0x401 + 1] = 0x8000000000400143UL;
	if (fast(1, 1, 4096, 0) != 8 || /* misaligned machine description */
	    fast(1, 1UL << 32, 4096, 0) != 2 ||
	    fast(0x14, 0x3c, 0, 3) != 6 || /* invalid queue length */
	    fast(0x20, 2, 0x4000000 - 32, 0) != 2 ||
	    fast(0x20, 2, (cell)desc, 0) ||
	    alias[0] != first || alias[0x400000 / sizeof(cell)] != first ||
	    map_addr((cell)alias, 0x2000, small[1], 1) != 6 ||
	    map_addr((cell)alias, 0, small[1], 0) != 6 ||
	    map_addr((cell)alias, 0, small[1] | 1, 1) != 4 ||
	    map_addr((cell)alias, 0, small[1] | 0x4000000, 1) != 2 ||
	    map_addr((cell)alias, 0, small[1], 2) != 6 ||
	    map_addr((cell)alias + 0x2000, 0, small[1], 1) ||
	    alias[0x2000 / sizeof(cell)] != first ||
	    fast(0x20, 0, 0, 0)) {
		log_string("sun4v hypercall check failed\n");
		stop();
	}
}

long cif(cell *block)
{
	const char *name = (const char *)block[0];
	cell *a = block + 3;
	cell *ret = a + block[1];

	if (equal(name, "peer")) {
		*ret = a[0] == 0 ? 1 : a[0] >= 2 && a[0] < 7 ? a[0] + 1 : 0;
	} else if (equal(name, "child")) {
		*ret = a[0] == 1 ? 2 : 0;
	} else if (equal(name, "nextprop")) {
		const char *prev = (const char *)a[1];
		char *buf = (char *)a[2];
		int next = !prev || !*prev;

		*ret = 0;
		for (const struct prop *p = properties; p->node; p++) {
			if (p->node != a[0])
				continue;
			if (next) {
				const char *s = p->name;

				while (*s)
					*buf++ = *s++;
				*ret = 1;
				break;
			}
			next = equal(prev, p->name);
		}
		*buf = 0;
	} else if (equal(name, "instance-to-path") && a[0] == stdout) {
		const char *s = paths[stdout];
		char *buf = (char *)a[1];
		cell i = 0;

		while (i < a[2] && (buf[i] = s[i]))
			i++;
		*ret = i;
	} else if (equal(name, "instance-to-package")) {
		*ret = a[0] == stdout || a[0] == mmu ? a[0] : -1;
	} else if (equal(name, "SUNW,set-trap-table") && block[1] == 2) {
		if ((a[0] & 0x7fff) || a[0] > memory[1] - 0x8000 ||
		    (a[1] & 63) || a[1] > memory[1] - 128)
			stop();
		asm volatile("rdpr %%tba, %0" : "=r"(old_tba));
		asm volatile("wrpr %0, 0, %%tba" :: "r"(a[0]) : "memory");
	} else if (equal(name, "finddevice")) {
		*ret = -1;
		for (cell i = 1; i < sizeof(paths) / sizeof(paths[0]); i++)
			if (equal((const char *)a[0], paths[i]))
				*ret = i;
	} else if (equal(name, "getproplen") || equal(name, "getprop")) {
		*ret = property(a, block[1] == 4);
	} else if (equal(name, "call-method")) {
		const char *method = (const char *)a[0];

		if (equal(method, "translate") && block[1] == 3 && block[2] == 5) {
			ret[0] = 0;
			ret[1] = -1;
			ret[2] = -1;
			ret[3] = 0;
			ret[4] = a[2];
		} else if (equal(method, "map") && block[1] == 7 && a[4] == a[6]) {
			*ret = 0;
		} else {
			*ret = -1;
		}
	} else if (equal(name, "write") && a[0] == stdout) {
		const unsigned char *s = (const unsigned char *)a[1];

		for (cell i = 0; i < a[2]; i++)
			if (fast(0x61, s[i], 0, 0))
				stop();
		*ret = a[2];
	} else {
		log_string(name);
		if (equal(name, "boot") && block[1] == 1) {
			log_string(" ");
			log_string((const char *)a[0]);
		}
		log_string("\n");
		stop();
	}
	return 0;
}

/* Linux expects the client interface in %o4 and a valid stack. */
asm(".section .text.entry,\"ax\"\n"
    ".global _start\n"
    "_start:\n"
    "wrpr %g0, 15, %pil\n"
    "call check_hcalls\n"
    " nop\n"
    "set 0x404000, %o0\n"
    "set cif, %o4\n"
    "jmp %o0\n"
    " nop\n"
    ".previous\n");
