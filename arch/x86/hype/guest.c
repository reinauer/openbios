/* Board setup for the virtual OpenBIOS machine. See COPYING. */
#include "hype.h"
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

static ucell channel(ucell op, ucell arg)
{
	asm volatile("hlt" : "+c"(arg) : "a"(GUEST_MAGIC), "d"(op) : "memory");
	return arg;
}

/* Only register values cross the control boundary. Return zero for a
 * denied or invalid request. The host decides who owns each target. */
static void control(enum hype_command op)
{
	ucell second = op >= CTL_CHANNEL ? POP() : 0;
	ucell arg = POP();

	asm volatile("hlt" : "+c"(arg) : "a"(GUEST_MAGIC), "d"(HYPE_CONTROL),
		     "S"((ucell)op), "D"(second) : "memory");
	PUSH(arg);
}

static void ctl_create(void) { control(CTL_CREATE); }
static void ctl_state(void) { control(CTL_STATE); }
static void ctl_start(void) { control(CTL_START); }
static void ctl_stop(void) { control(CTL_STOP); }
static void ctl_reset(void) { control(CTL_RESET); }
static void ctl_destroy(void) { control(CTL_DESTROY); }
static void ctl_boot(void) { control(CTL_BOOT); }
static void ctl_channel(void) { control(CTL_CHANNEL); }
static void ctl_network(void) { control(CTL_NETWORK); }
static void ctl_disk(void) { control(CTL_DISK); }

static void channel_peer(void)
{
	PUSH(channel(HYPE_PEER, 0));
}

static void send_message(void)
{
	ucell len = POP();
	void *addr = cell2pointer(POP());

	if (!len || len > PAGE_SIZE || !channel(HYPE_CAN_SEND, 0)) {
		PUSH(0);
		return;
	}
	memcpy((void *)HYPE_TX, addr, len);
	PUSH(-channel(HYPE_POST, len));
}

static void receive(ucell op)
{
	static uint8_t data[PAGE_SIZE];
	ucell len = channel(op, 0);

	if (len && len <= sizeof(data)) {
		memcpy(data, (void *)HYPE_RX, len);
		if (!channel(HYPE_ACK, 0))
			len = 0;
	} else {
		len = 0;
	}
	PUSH(pointer2cell(data));
	PUSH(len);
}

static void receive_message(void)
{
	receive(HYPE_POLL);
}

static void wait_message(void)
{
	receive(HYPE_WAIT);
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
	bind_func("ctl-create", ctl_create);
	bind_func("ctl-state", ctl_state);
	bind_func("ctl-start", ctl_start);
	bind_func("ctl-stop", ctl_stop);
	bind_func("ctl-reset", ctl_reset);
	bind_func("ctl-destroy", ctl_destroy);
	bind_func("ctl-boot", ctl_boot);
	bind_func("ctl-channel", ctl_channel);
	bind_func("ctl-network", ctl_network);
	bind_func("ctl-disk", ctl_disk);
	bind_func("channel-peer", channel_peer);
	bind_func("send-message", send_message);
	bind_func("receive-message", receive_message);
	bind_func("wait-message", wait_message);
	bind_func("detach", detach);
	bind_func("(wait-key)", wait_key);
	bind_func("(guest-msecs)", guest_msecs);
	feval("['] (guest-msecs) to (get-msecs)");
}
