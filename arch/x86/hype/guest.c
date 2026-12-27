/* Board setup for the virtual OpenBIOS machine. See COPYING. */
#include "hype.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "hype-dict.h"

uint32_t guest_khz; /* set by boot.S */

void collect_sys_info(struct sys_info *info)
{
	memmap_add(info, 0, info->boot_data, MEMRANGE_RAM);
	info->dict_start = (unsigned long *)guest_dict;
	info->dict_end = (unsigned long *)(guest_dict + guest_dict_len);
	info->dict_limit = guest_dict_len;
}

static void wait_key(void)
{
	/* Interrupts stay masked. The host resumes after HLT with input. */
	asm volatile("hlt" :: "a"(GUEST_MAGIC), "d"(HYPE_WAIT_KEY) : "memory");
}

static void detach(void)
{
	/* The next console attachment resumes this word without a key. */
	asm volatile("hlt" :: "a"(GUEST_MAGIC), "d"(HYPE_DETACH) : "memory");
}

static void guest_msecs(void)
{
	PUSH(hype_ticks() / guest_khz);
}

void hype_init(void)
{
	phandle_t root = find_dev("/");
	static const char model[] = "OF Hype guest";

	set_property(root, "model", model, sizeof(model));
	set_property(root, "banner-name", model, sizeof(model));
	set_int_property(root, "domain-id", sys_info.boot_arg);
	PUSH(sys_info.boot_arg);
	feval("to guest-id");
	bind_func("detach", detach);
	bind_func("(wait-key)", wait_key);
	bind_func("(guest-msecs)", guest_msecs);
	feval("['] (guest-msecs) to (get-msecs)");
}
