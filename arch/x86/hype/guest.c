/* Board setup for the virtual OpenBIOS machine. See COPYING. */
#include "hype.h"
#include "../../../hypervisor/client.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "libc/vsprintf.h"
#include "libc/string.h"
#include "hype-dict.h"

uint32_t guest_autoboot;
uint32_t guest_khz, guest_image_size, guest_disk, guest_net, guest_hvc; /* set by boot.S */

void collect_sys_info(struct sys_info *info)
{
	memmap_add(info, 0, info->boot_data, MEMRANGE_RAM);
	if (guest_image_size || guest_disk)
		memmap_add(info, 0xa0000, 0x60000, MEMRANGE_RESERVED);
	info->dict_start = (unsigned long *)guest_dict;
	info->dict_end = (unsigned long *)(guest_dict + guest_dict_len);
	info->dict_limit = guest_dict_len;
}

static void ramdisk(void)
{
	PUSH(GUEST_IMAGE);
	PUSH(guest_image_size);
}

/* Supply the measured frequency for CPUs without a TSC frequency
 * leaf. Timing individual PIT accesses through two VMMs is unreliable. */
static void boot_args(void)
{
	static char args[256], device[64], net[64], hvc[64];

	if (guest_disk)
		snprintf(device, sizeof(device), " virtio_mmio.device=4K@0x%x:%d",
			 guest_disk, HYPE_DISK_IRQ);

	if (guest_net)
		snprintf(net, sizeof(net), " virtio_mmio.device=4K@0x%x:%d",
			 guest_net, HYPE_NET_IRQ);
	if (guest_hvc)
		snprintf(hvc, sizeof(hvc), " virtio_mmio.device=4K@0x%x:%d",
			 guest_hvc, HYPE_HVC_IRQ);
	snprintf(args, sizeof(args),
		 "earlyprintk=serial,ttyS0,115200 console=%s "
		 "noapic nolapic tsc_early_khz=%u tsc=unstable%s%s%s%s",
		 guest_hvc ? "hvc0" : "ttyS0,115200", guest_khz, device, net, hvc,
		 guest_image_size ? "" : " rdinit=/skip root=/dev/vda rootfstype=ext2 ro");
	push_str(args);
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

ucell hype_request(ucell op, ucell arg, ucell command, ucell peer)
{
	asm volatile("hlt" : "+c"(arg) : "a"(GUEST_MAGIC), "d"(op),
		     "S"(command), "D"(peer) : "memory");
	return arg;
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
	if (guest_disk) {
		PUSH(guest_disk);
		PUSH(HYPE_DISK_IRQ);
		feval("to disk-irq to disk-base");
	}
	if (guest_net) {
		PUSH(guest_net);
		PUSH(HYPE_NET_IRQ);
		feval("to net-irq to net-base");
	}
	if (guest_hvc) {
		PUSH(guest_hvc);
		PUSH(HYPE_HVC_IRQ);
		feval("to hvc-irq to hvc-base");
	}
	if (guest_autoboot && guest_image_size)
		feval("true to guest-autoboot?");
	PUSH(sys_info.boot_arg);
	feval("to guest-id");
	bind_func("(ramdisk)", ramdisk);
	if (guest_image_size || guest_disk)
		bind_func("(linux-args)", boot_args);
	hype_bind_client();
	bind_func("detach", detach);
	bind_func("(wait-key)", wait_key);
	bind_func("(guest-msecs)", guest_msecs);
	feval("['] (guest-msecs) to (get-msecs)");
}
