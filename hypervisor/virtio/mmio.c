/* Modern virtio-mmio transport. See COPYING for license details. */
#include "virtio.h"
#include "libc/string.h"

void *hype_ram(struct hype_pages *p, uint64_t addr, uint64_t length)
{
	if (addr >= p->size || length > p->size - addr)
		return NULL;
	return p->ram + addr;
}

#define NEXT 1
#define FEATURES_OK 8
#define NEEDS_RESET 64
#define FAILED 128
#define BLOCK_FEATURES 6 /* SIZE_MAX and SEG_MAX */

struct descriptor {
	uint64_t addr;
	uint32_t len;
	uint16_t flags, next;
};

static int valid_queue(struct hype_pages *p, struct hype_queue *q)
{
	unsigned int n = q->size;

	return n && n <= QUEUE_MAX && !(n & (n - 1)) &&
	       !(q->desc & 15) && !(q->avail & 1) && !(q->used & 3) &&
	       hype_ram(p, q->desc, n * sizeof(struct descriptor)) &&
	       hype_ram(p, q->avail, 6 + 2 * n) && hype_ram(p, q->used, 6 + 8 * n);
}

int hype_broken(struct hype_device *dev)
{
	dev->status |= NEEDS_RESET;
	dev->interrupt |= 2;
	return 0;
}

static int enabled(struct hype_device *dev)
{
	return (dev->status & 15) == 15 && !(dev->status & (FAILED | NEEDS_RESET));
}

static uint32_t read_reg(struct hype_pages *p, struct hype_device *dev,
			 struct hype_queue *q, unsigned int offset)
{
	switch (offset) {
	case 0x000: return 0x74726976;
	case 0x004: return 2;
	case 0x008: return dev == &p->block ? 2 : dev == &p->net ? 1 : 3;
	case 0x00c: return 0x48595045; /* HYPE */
	case 0x010:
		if (!dev->device_sel)
			return dev == &p->block ? BLOCK_FEATURES : 0;
		return dev->device_sel == 1; /* VIRTIO_F_VERSION_1 */
	case 0x034: return q ? QUEUE_MAX : 0;
	case 0x044: return q ? q->ready : 0;
	case 0x060: return dev->interrupt;
	case 0x070: return dev->status;
	}
	if (dev == &p->block) {
		switch (offset) {
		case 0x100: return p->disk->sectors;
		case 0x104: return p->disk->sectors >> 32;
		case 0x108: return PAGE_SIZE;
		case 0x10c: return SEG_MAX;
		}
	}
	return 0;
}

uint32_t hype_virtio_reg(struct hype_pages *p, struct hype_device *dev,
			 unsigned int offset, int write, uint32_t value)
{
	int block = dev == &p->block;
	unsigned int queues = block ? 1 : 2;
	struct hype_queue *q = dev->select < queues ? &dev->q[dev->select] : NULL;
	uint64_t *address;

	if (!write)
		return read_reg(p, dev, q, offset);
	switch (offset) {
	case 0x014: dev->device_sel = value; break;
	case 0x020:
		if (dev->driver_sel < 2 && !(dev->status & FEATURES_OK))
			dev->features[dev->driver_sel] = value;
		break;
	case 0x024: dev->driver_sel = value; break;
	case 0x030: dev->select = value; break;
	case 0x038:
		if (q && !q->ready)
			q->size = value;
		break;
	case 0x044:
		if (q) {
			if (value && !valid_queue(p, q))
				hype_broken(dev);
			else
				q->ready = value == 1;
		}
		break;
	case 0x050:
		if (dev == &p->hvc && value == 0)
			hype_console_input(p);
		/* Network RX buffers are consumed on arrival from the peer. */
		if (value == queues - 1 && dev->q[value].ready && enabled(dev))
			p->kick = dev;
		break;
	case 0x064: dev->interrupt &= ~value; break;
	case 0x070:
		if (!value) {
			memset(dev, 0, sizeof(*dev));
			break;
		}
		dev->status |= value & 0x8f;
		if (dev->features[1] != 1 ||
		    (dev->features[0] & ~(block ? BLOCK_FEATURES : 0U)))
			dev->status &= ~FEATURES_OK;
		break;
	case 0x080: case 0x084: case 0x090: case 0x094: case 0x0a0: case 0x0a4:
		if (!q || q->ready)
			break;
		address = offset < 0x090 ? &q->desc : offset < 0x0a0 ? &q->avail : &q->used;
		if (offset & 4)
			*address = (uint32_t)*address | ((uint64_t)value << 32);
		else
			*address = (*address & 0xffffffff00000000UL) | value;
		break;
	}
	return 0;
}

/* Direct descriptors only. Snapshot the entire chain before touching
 * guest output buffers, including those that alias the descriptor table. */
int hype_next_chain(struct hype_pages *p, struct hype_device *dev,
		    struct hype_queue *q, struct hype_chain *chain)
{
	struct descriptor *table;
	uint16_t *avail, count, index;
	uint64_t seen = 0;

	if (!enabled(dev) || !q->ready)
		return 0;
	avail = (void *)(p->ram + q->avail);
	count = __le16_to_cpu(avail[1]) - q->last;
	if (!count)
		return 0;
	if (count > q->size)
		return hype_broken(dev);
	table = (void *)(p->ram + q->desc);
	chain->count = 0;
	index = chain->head = __le16_to_cpu(avail[2 + q->last % q->size]);
	for (;;) {
		struct descriptor d;
		unsigned int n = chain->count++;
		void *data;

		if (index >= q->size || (seen & (1UL << index)))
			return hype_broken(dev);
		seen |= 1UL << index;
		d = table[index];
		d.addr = __le64_to_cpu(d.addr);
		d.len = __le32_to_cpu(d.len);
		d.flags = __le16_to_cpu(d.flags);
		d.next = __le16_to_cpu(d.next);
		data = hype_ram(p, d.addr, d.len);
		if (!data || !d.len || (d.flags & ~(NEXT | VIRTQ_WRITE)))
			return hype_broken(dev);
		chain->segment[n].data = data;
		chain->segment[n].length = d.len;
		chain->segment[n].writable = !!(d.flags & VIRTQ_WRITE);
		if (!(d.flags & NEXT))
			return 1;
		index = d.next;
	}
}

void hype_complete(struct hype_pages *p, struct hype_device *dev,
		   struct hype_queue *q, struct hype_chain *chain, unsigned int bytes)
{
	uint16_t *avail = (void *)(p->ram + q->avail);
	uint16_t *used = (void *)(p->ram + q->used);
	uint32_t elem[2] = { __cpu_to_le32(chain->head), __cpu_to_le32(bytes) };

	memcpy(used + 2 + 4 * (q->done % q->size), elem, sizeof(elem));
	q->last++;
	q->done++;
	used[1] = __cpu_to_le16(q->done);
	if (!(__le16_to_cpu(avail[0]) & 1))
		dev->interrupt |= 1;
}

void hype_virtio_service(struct hype_pages *p)
{
	struct hype_device *dev = p->kick;
	struct hype_queue *q = &dev->q[dev != &p->block];
	struct hype_chain chain;
	unsigned int i;

	p->kick = NULL;
	p->preempted = 1;
	for (i = 0; i < q->size && hype_next_chain(p, dev, q, &chain); i++) {
		int len;

		if (dev == &p->block)
			len = hype_block(p, &chain);
		else if (dev == &p->net)
			len = hype_transmit(p, &chain);
		else {
			len = hype_console_output(p, &chain);
			if (p->uart.full) {
				p->kick = dev;
				break;
			}
		}

		if (len < 0) {
			hype_broken(dev);
			break;
		}
		hype_complete(p, dev, q, &chain, len);
	}
}
