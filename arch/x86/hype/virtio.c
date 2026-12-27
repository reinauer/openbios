/* Modern virtio-mmio transport. See COPYING for license details. */
#include "virtio.h"
#include "libc/string.h"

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

static int broken(struct hype_device *dev)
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
	case 0x00c: return GUEST_MAGIC;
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
				broken(dev);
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
	count = avail[1] - q->last;
	if (!count)
		return 0;
	if (count > q->size)
		return broken(dev);
	table = (void *)(p->ram + q->desc);
	chain->count = 0;
	index = chain->head = avail[2 + q->last % q->size];
	for (;;) {
		struct descriptor d;
		unsigned int n = chain->count++;
		void *data;

		if (index >= q->size || (seen & (1UL << index)))
			return broken(dev);
		seen |= 1UL << index;
		d = table[index];
		data = hype_ram(p, d.addr, d.len);
		if (!data || !d.len || (d.flags & ~(NEXT | VIRTQ_WRITE)))
			return broken(dev);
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
	uint32_t elem[2] = { chain->head, bytes };

	memcpy(used + 2 + 4 * (q->done % q->size), elem, sizeof(elem));
	q->last++;
	used[1] = ++q->done;
	if (!(avail[0] & 1))
		dev->interrupt |= 1;
}

/* Single-port console. Input stays on COM1 until driver negotiation. */
void hype_console_input(struct hype_pages *p)
{
	struct hype_uart *u = &p->uart;
	struct hype_device *dev = &p->hvc;
	struct hype_queue *q = &dev->q[0];
	struct hype_chain chain;

	while (u->head != u->tail && hype_next_chain(p, dev, q, &chain)) {
		unsigned int i, n = 0;

		for (i = 0; i < chain.count && u->head != u->tail; i++) {
			unsigned int j;

			if (!chain.segment[i].writable) {
				broken(dev);
				return;
			}
			for (j = 0; j < chain.segment[i].length && u->head != u->tail; j++) {
				chain.segment[i].data[j] = u->input[u->head++];
				n++;
			}
		}
		hype_complete(p, dev, q, &chain, n);
	}
}

/* A single chain may span several host console drains. Keep the guest
 * paused until completion, with an offset into the unchanged chain. */
static int console_output(struct hype_pages *p, struct hype_chain *chain)
{
	unsigned int i, skip = p->tx_offset, total = 0;

	for (i = 0; i < chain->count; i++) {
		unsigned int len = chain->segment[i].length;

		if (chain->segment[i].writable || len > 65536 - total)
			return -1;
		total += len;
	}
	for (i = 0; i < chain->count; i++) {
		unsigned int len = chain->segment[i].length;

		if (skip >= len) {
			skip -= len;
			continue;
		}
		for (; skip < len; skip++) {
			if (!hype_putc(&p->uart, chain->segment[i].data[skip]))
				return 0;
			p->tx_offset++;
		}
		skip = 0;
	}
	p->tx_offset = 0;
	return 0;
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
			len = console_output(p, &chain);
			if (p->uart.full) {
				p->kick = dev;
				break;
			}
		}

		if (len < 0) {
			broken(dev);
			break;
		}
		hype_complete(p, dev, q, &chain, len);
	}
}
