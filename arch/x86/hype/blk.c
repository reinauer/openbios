/* Single-queue virtio 1.2 MMIO block device for OF Hype. See COPYING. */
#include "hype.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/string.h"

#define QUEUE_MAX 64
#define SEG_MAX 16
#define SECTOR 512
#define NEXT 1
#define WRITE 2
#define FEATURES_OK 8
#define DRIVER_OK 4
#define NEEDS_RESET 64
#define FAILED 128

struct descriptor {
	uint64_t addr;
	uint32_t len;
	uint16_t flags, next;
};

struct header {
	uint32_t type, reserved;
	uint64_t sector;
};

/* Only one vCPU runs, and it is stopped throughout request processing.
 * Never pass a guest pointer or a guest scatterlist to a host driver. */
static uint8_t bounce[PAGE_SIZE * SEG_MAX] __attribute__((aligned(PAGE_SIZE)));

static int valid_queue(struct hype_pages *p)
{
	struct hype_queue *q = &p->queue;
	unsigned int n = q->size;

	return n && n <= QUEUE_MAX && !(n & (n - 1)) &&
	       !(q->desc & 15) && !(q->avail & 1) && !(q->used & 3) &&
	       hype_ram(p, q->desc, n * sizeof(struct descriptor)) &&
	       hype_ram(p, q->avail, 6 + 2 * n) && hype_ram(p, q->used, 6 + 8 * n);
}

static void broken(struct hype_queue *q)
{
	q->status |= NEEDS_RESET;
	q->interrupt |= 2;
}

static uint32_t read_reg(struct hype_pages *p, unsigned int offset)
{
	struct hype_queue *q = &p->queue;

	switch (offset) {
	case 0x000: return 0x74726976;
	case 0x004: return 2; /* modern transport */
	case 0x008: return 2; /* block device */
	case 0x00c: return GUEST_MAGIC;
	case 0x010:
		if (!q->device_sel)
			return 6; /* VIRTIO_BLK_F_SIZE_MAX and SEG_MAX */
		return q->device_sel == 1; /* VIRTIO_F_VERSION_1 */
	case 0x034: return q->select ? 0 : QUEUE_MAX;
	case 0x044: return q->select ? 0 : q->ready;
	case 0x060: return q->interrupt;
	case 0x070: return q->status;
	case 0x100: return p->disk->sectors;
	case 0x104: return p->disk->sectors >> 32;
	case 0x108: return PAGE_SIZE;
	case 0x10c: return SEG_MAX;
	default: return 0;
	}
}

uint32_t hype_blk_reg(struct hype_pages *p, unsigned int offset, int write,
		      uint32_t value)
{
	struct hype_queue *q = &p->queue;
	uint64_t *address;

	if (!write)
		return read_reg(p, offset);
	switch (offset) {
	case 0x014: q->device_sel = value; break;
	case 0x020:
		if (q->driver_sel < 2 && !(q->status & FEATURES_OK))
			q->features[q->driver_sel] = value;
		break;
	case 0x024: q->driver_sel = value; break;
	case 0x030: q->select = value; break;
	case 0x038:
		if (!q->select && !q->ready)
			q->size = value;
		break;
	case 0x044:
		if (!q->select) {
			if (value && !valid_queue(p))
				broken(q);
			else
				q->ready = value == 1;
		}
		break;
	case 0x050:
		if (!value && q->ready && (q->status & 15) == 15 &&
		    !(q->status & (FAILED | NEEDS_RESET)))
			q->kick = 1;
		break;
	case 0x064: q->interrupt &= ~value; break;
	case 0x070:
		if (!value) {
			memset(q, 0, sizeof(*q));
			break;
		}
		q->status |= value & 0x8f;
		if (q->features[1] != 1 || (q->features[0] & ~6U))
			q->status &= ~FEATURES_OK;
		break;
	case 0x080: case 0x084: case 0x090: case 0x094: case 0x0a0: case 0x0a4:
		if (q->select || q->ready)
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

static int transfer(struct hype_disk *disk, uint64_t sector, uint32_t bytes, int out)
{
	uint32_t count = bytes / SECTOR;

	if (!count || bytes % SECTOR || sector >= disk->sectors ||
	    count > disk->sectors - sector)
		return 0;
	PUSH(pointer2cell(bounce));
	PUSH(sector);
	PUSH(count);
	push_str(out ? "write-blocks" : "read-blocks");
	PUSH_ih(disk->handle);
	return !eword("$call-method", 6) && POP() == count;
}

/* Return bytes written to the guest, including the status byte.
 * A malformed chain without a safe completion path stops the queue. */
static unsigned int request(struct hype_pages *p, uint16_t head)
{
	struct hype_queue *q = &p->queue;
	struct descriptor *table = (void *)(p->ram + q->desc);
	struct descriptor d;
	struct header h;
	struct {
		void *data;
		unsigned int len;
	} segments[SEG_MAX];
	unsigned int i, n = 0, length = 0;
	uint64_t seen;
	uint8_t *status;
	void *ptr;

	if (head >= q->size)
		return 0;
	seen = 1UL << head;
	d = table[head];
	ptr = hype_ram(p, d.addr, d.len);
	if (!ptr || d.flags != NEXT || d.len != sizeof(h))
		return 0;
	memcpy(&h, ptr, sizeof(h));
	for (;;) {
		if (d.next >= q->size || (seen & (1UL << d.next)))
			return 0;
		seen |= 1UL << d.next;
		d = table[d.next];
		ptr = hype_ram(p, d.addr, d.len);
		if (!ptr || !d.len)
			return 0;
		if (d.flags == WRITE && d.len == 1) {
			status = ptr;
			break;
		}
		if (n == SEG_MAX || d.len > PAGE_SIZE ||
		    d.flags != (NEXT | (h.type == 1 ? 0 : WRITE)))
			return 0;
		segments[n].data = ptr;
		segments[n++].len = d.len;
		length += d.len;
	}
	if (h.type > 1) {
		*status = 2; /* VIRTIO_BLK_S_UNSUPP */
		return 1;
	}
	if (h.type == 1) {
		unsigned int off = 0;

		for (i = 0; i < n; i++) {
			memcpy(bounce + off, segments[i].data, segments[i].len);
			off += segments[i].len;
		}
	}
	if (!transfer(p->disk, h.sector, length, h.type)) {
		*status = 1; /* VIRTIO_BLK_S_IOERR */
		return 1;
	}
	if (!h.type) {
		unsigned int off = 0;

		for (i = 0; i < n; i++) {
			memcpy(segments[i].data, bounce + off, segments[i].len);
			off += segments[i].len;
		}
	}
	*status = 0;
	return h.type ? 1 : length + 1;
}

void hype_blk_service(struct hype_pages *p)
{
	struct hype_queue *q = &p->queue;
	uint16_t *avail = (void *)(p->ram + q->avail);
	uint16_t *used = (void *)(p->ram + q->used);
	uint16_t count = avail[1] - q->last;

	q->kick = 0;
	p->preempted = 1; /* poll the host console before resuming */
	if (count > q->size) {
		broken(q);
		return;
	}
	while (count--) {
		uint16_t head = avail[2 + q->last % q->size];
		uint32_t elem[2] = { head, request(p, head) };

		if (!elem[1]) {
			broken(q);
			return;
		}
		memcpy(used + 2 + 4 * (q->done % q->size), elem, sizeof(elem));
		q->last++;
		used[1] = ++q->done;
		if (!(avail[0] & 1))
			q->interrupt |= 1;
	}
}
