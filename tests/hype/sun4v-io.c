// SPDX-License-Identifier: GPL-2.0
/* Single-strand OF Hype transport for the Linux 6.12 Niagara fixture. */
#include <linux/init.h>
#include <asm/hypervisor.h>
#include <linux/interrupt.h>
#include <linux/virtio.h>
#include <linux/virtio_ids.h>
#include <linux/virtio_config.h>
#include <linux/virtio_mmio.h>
#include <linux/virtio_ring.h>
#include <linux/workqueue.h>
#include "hvc_console.h"
#include "guest.h"

static volatile struct mailbox *const box = (void *)MAILBOX;

/* Spill Linux windows before yielding. The host restores this leaf's
 * stack, frame and return address. Save the kernel's globals explicitly.
 */
extern void hype_yield(void);
asm(".text\n"
    "hype_yield:\n"
    "save %sp, -240, %sp\n"
    "flushw\n"
    ".set off, 2047+176\n"
    ".irp reg,g1,g2,g3,g4,g5,g6,g7\n"
    "stx %\\reg, [%sp + off]\n"
    ".set off, off+8\n"
    ".endr\n"
    "ta 0xfd\n"
    ".set off, 2047+176\n"
    ".irp reg,g1,g2,g3,g4,g5,g6,g7\n"
    "ldx [%sp + off], %\\reg\n"
    ".set off, off+8\n"
    ".endr\n"
    "ret\n"
    " restore\n");

static ssize_t hype_put(u32 vterm, const u8 *data, size_t len)
{
	unsigned long flags;
	size_t i;

	local_irq_save(flags);
	for (i = 0; i < len; i++)
		if (sun4v_con_putchar(data[i]))
			break;
	/* Stock QEMU still needs a cooperative scheduling point. */
	box->op = HYPE_FLUSH;
	hype_yield();
	local_irq_restore(flags);
	return i;
}

static ssize_t hype_get(u32 vterm, u8 *data, size_t len)
{
	unsigned long flags;
	long status, ch;

	if (!len)
		return 0;
	local_irq_save(flags);
	ch = sun4v_con_getchar(&status);
	if (status == HV_EWOULDBLOCK) {
		box->op = HYPE_FLUSH;
		hype_yield();
	}
	local_irq_restore(flags);
	if (status || ch < 0 || ch > 255)
		return 0;
	*data = ch;
	return 1;
}

static const struct hv_ops console_ops = {
	.get_chars = hype_get,
	.put_chars = hype_put,
};

/* Registers are native-endian mailbox words. Virtqueues and device
 * configuration use the modern virtio little-endian wire format.
 */
static u32 reg_op(unsigned int op, u32 offset, u32 value)
{
	unsigned long flags;

	local_irq_save(flags);
	box->op = op;
	box->peer = 0;
	box->command = offset;
	box->arg = value;
	hype_yield();
	value = box->arg;
	local_irq_restore(flags);
	return value;
}

static u32 read_reg(u32 offset)
{
	return reg_op(HYPE_REG_READ, offset, 0);
}

static void write_reg(u32 offset, u32 value)
{
	reg_op(HYPE_REG_WRITE, offset, value);
}

static u64 features(struct virtio_device *vdev)
{
	u64 bits;

	write_reg(VIRTIO_MMIO_DEVICE_FEATURES_SEL, 1);
	bits = read_reg(VIRTIO_MMIO_DEVICE_FEATURES);
	write_reg(VIRTIO_MMIO_DEVICE_FEATURES_SEL, 0);
	return bits << 32 | read_reg(VIRTIO_MMIO_DEVICE_FEATURES);
}

static int negotiate(struct virtio_device *vdev)
{
	vring_transport_features(vdev);
	if (!__virtio_test_bit(vdev, VIRTIO_F_VERSION_1))
		return -EINVAL;
	write_reg(VIRTIO_MMIO_DRIVER_FEATURES_SEL, 1);
	write_reg(VIRTIO_MMIO_DRIVER_FEATURES, upper_32_bits(vdev->features));
	write_reg(VIRTIO_MMIO_DRIVER_FEATURES_SEL, 0);
	write_reg(VIRTIO_MMIO_DRIVER_FEATURES, lower_32_bits(vdev->features));
	return 0;
}

static void config_get(struct virtio_device *vdev, unsigned int off,
		       void *buf, unsigned int len)
{
	u8 *p = buf;

	while (len) {
		u32 word = read_reg(VIRTIO_MMIO_CONFIG + (off & ~3));
		do {
			*p++ = word >> (8 * (off & 3));
			off++;
		} while (--len && (off & 3));
	}
}

static u8 status_get(struct virtio_device *vdev)
{
	return read_reg(VIRTIO_MMIO_STATUS);
}

static void status_set(struct virtio_device *vdev, u8 status)
{
	write_reg(VIRTIO_MMIO_STATUS, status);
}

static void reset(struct virtio_device *vdev)
{
	status_set(vdev, 0);
}

static struct virtqueue *queue;

/* The monitor completes a kick before resuming the caller. Defer the
 * callback until virtio-blk drops its submission lock. */
static void complete_io(struct work_struct *work)
{
	u32 status = read_reg(VIRTIO_MMIO_INTERRUPT_STATUS);

	write_reg(VIRTIO_MMIO_INTERRUPT_ACK, status);
	vring_interrupt(0, queue);
}
static DECLARE_WORK(completion_work, complete_io);

static bool notify(struct virtqueue *vq)
{
	write_reg(VIRTIO_MMIO_QUEUE_NOTIFY, 0);
	schedule_work(&completion_work);
	return true;
}

static void write_addr(u32 reg, u64 addr)
{
	write_reg(reg, lower_32_bits(addr));
	write_reg(reg + 4, upper_32_bits(addr));
}

static int find_vqs(struct virtio_device *vdev, unsigned int count,
		    struct virtqueue *vqs[], struct virtqueue_info info[],
		    struct irq_affinity *affinity)
{
	unsigned int num;

	if (count != 1)
		return -EINVAL;
	write_reg(VIRTIO_MMIO_QUEUE_SEL, 0);
	num = read_reg(VIRTIO_MMIO_QUEUE_NUM_MAX);
	if (!num)
		return -ENODEV;
	queue = vring_create_virtqueue(0, num, PAGE_SIZE, vdev, true, false,
				       info->ctx, notify, info->callback, info->name);
	if (!queue)
		return -ENOMEM;
	queue->num_max = num;
	write_reg(VIRTIO_MMIO_QUEUE_NUM, num);
	write_addr(VIRTIO_MMIO_QUEUE_DESC_LOW, virtqueue_get_desc_addr(queue));
	write_addr(VIRTIO_MMIO_QUEUE_AVAIL_LOW, virtqueue_get_avail_addr(queue));
	write_addr(VIRTIO_MMIO_QUEUE_USED_LOW, virtqueue_get_used_addr(queue));
	write_reg(VIRTIO_MMIO_QUEUE_READY, 1);
	vqs[0] = queue;
	return 0;
}

static void del_vqs(struct virtio_device *vdev)
{
	cancel_work_sync(&completion_work);
	if (queue) {
		write_reg(VIRTIO_MMIO_QUEUE_READY, 0);
		vring_del_virtqueue(queue);
		queue = NULL;
	}
}

static const struct virtio_config_ops transport = {
	.get_features = features,
	.finalize_features = negotiate,
	.get = config_get,
	.get_status = status_get,
	.set_status = status_set,
	.reset = reset,
	.find_vqs = find_vqs,
	.del_vqs = del_vqs,
};

static void release_disk(struct device *dev)
{
	kfree(container_of(dev, struct virtio_device, dev));
}

static int __init hype_init(void)
{
	struct virtio_device *disk;
	struct hvc_struct *hp;
	int ret;

	hvc_instantiate(0, 0, &console_ops);
	hp = hvc_alloc(0, 0, &console_ops, sizeof(box->output));
	if (IS_ERR(hp))
		return PTR_ERR(hp);
	if (!box->disk)
		return 0;
	if (read_reg(VIRTIO_MMIO_MAGIC_VALUE) != 0x74726976 ||
	    read_reg(VIRTIO_MMIO_VERSION) != 2 ||
	    read_reg(VIRTIO_MMIO_DEVICE_ID) != VIRTIO_ID_BLOCK)
		return -ENODEV;
	disk = kzalloc(sizeof(*disk), GFP_KERNEL);
	if (!disk)
		return -ENOMEM;
	disk->id.device = VIRTIO_ID_BLOCK;
	disk->id.vendor = read_reg(VIRTIO_MMIO_VENDOR_ID);
	disk->config = &transport;
	disk->dev.release = release_disk;
	ret = register_virtio_device(disk);
	if (ret)
		put_device(&disk->dev);
	return ret;
}
device_initcall(hype_init);
