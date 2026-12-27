/* Publish the selected virtualization backend in Open Firmware. See COPYING. */
#include "hype.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/string.h"

static const struct hype_backend *backend;
static const char *(*mapping_test)(void);

static void selftest(void)
{
	const char *error = mapping_test();

	PUSH(error ? -1 : 0);
	push_str(error ? error : "HYPE hypercall, unmapped read trapped");
	push_str(backend ? backend->name : "none");
}

void hype_register(const struct hype_backend *b, const char *(*test)(void))
{
	const char *name, *error, *status;
	phandle_t ph = find_dev("/hypervisor");

	backend = b;
	mapping_test = test;
	name = backend ? backend->name : "none";
	error = backend ? backend->probe() : "No VMX or SVM support";
	status = error ? "disabled" : "okay";
	if (ph) {
		set_property(ph, "backend", name, strlen(name) + 1);
		set_property(ph, "status", status, strlen(status) + 1);
		if (error)
			set_property(ph, "reason", error, strlen(error) + 1);
	}
	bind_func("(hype-test)", selftest);
	hype_domains_init(error ? NULL : backend);
}
