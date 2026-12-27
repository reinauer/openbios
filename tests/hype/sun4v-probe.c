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

static void __attribute__((noreturn)) stop(void)
{
	asm volatile("wrpr %%g0, 0, %%pil" ::: "memory");
	box->op = HYPE_DETACH;
	for (;;)
		asm volatile("flushw; ta 0x80" ::: "memory");
}

static int property(cell *a, const void *value, cell len)
{
	const char *s = value;
	char *dest = (char *)a[2];

	for (cell i = 0; i < len && i < a[3]; i++)
		dest[i] = s[i];
	return len;
}

long cif(cell *block)
{
	const char *name = (const char *)block[0];
	cell *a = block + 3;
	cell *ret = a + block[1];
	static const unsigned int mmu = 5, stdout = 6;

	log_string(name);
	log_string(" ");
	if (equal(name, "peer")) {
		*ret = a[0] ? 0 : 1;
	} else if (equal(name, "finddevice")) {
		const char *path = (const char *)a[0];

		log_string(path);
		*ret = equal(path, "/chosen") ? 2 : equal(path, "/cpu") ? 3 :
		       equal(path, "/openprom") ? 4 : -1;
	} else if (equal(name, "getproplen")) {
		const char *key = (const char *)a[1];

		log_string(key);
		*ret = equal(key, "stdout") ? 4 : equal(key, "version") ? 8 : -1;
	} else if (equal(name, "getprop")) {
		const char *key = (const char *)a[1];

		log_string(key);
		if (equal(key, "compatible") && a[0] == 1)
			*ret = property(a, "sun4v", sizeof("sun4v"));
		else if (equal(key, "compatible") && a[0] == 3)
			*ret = property(a, "SUNW,UltraSPARC-T1", sizeof("SUNW,UltraSPARC-T1"));
		else if (equal(key, "mmu") && a[0] == 2)
			*ret = property(a, &mmu, 4);
		else if (equal(key, "stdout") && a[0] == 2)
			*ret = property(a, &stdout, 4);
		else if (equal(key, "version") && a[0] == 4)
			*ret = property(a, "OF Hype", sizeof("OF Hype"));
		else
			*ret = -1;
	} else if (equal(name, "call-method")) {
		const char *method = (const char *)a[0];

		log_string(method);
		if (equal(method, "translate") && block[1] == 3 && block[2] == 5) {
			ret[0] = 0;
			ret[1] = -1;
			ret[2] = -1;
			ret[3] = 0;
			ret[4] = a[2];
		} else if (equal(method, "map") && block[1] == 7 && a[4] == a[6]) {
			*ret = 0; /* The entire domain already has identity mappings. */
		} else {
			*ret = -1;
		}
	} else if (equal(name, "write") && a[0] == stdout) {
		/* End the entry test at the first prom_init console write.
		 * The kernel owns the window state. Never return to Forth. */
		log_string("stdout");
		stop();
	} else {
		log_string("unsupported");
		stop();
	}
	log_string("\n");
	return 0;
}

/* Linux expects the client interface in %o4 and a valid stack. */
asm(".section .text.entry,\"ax\"\n"
    ".global _start\n"
    "_start:\n"
    "set 0x404000, %o0\n"
    "set cif, %o4\n"
    "jmp %o0\n"
    " nop\n"
    ".previous\n");
