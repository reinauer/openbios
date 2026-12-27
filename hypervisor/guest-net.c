/* Polled virtio-net for a cooperative Open Firmware guest. See COPYING. */
#include "hype.h"
#include "guest.h"
#include "client.h"
#include "libc/byteorder.h"
#include "libc/string.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"

/* One direct descriptor per queue. A notification yields to the
 * monitor, which completes TX before resuming this guest. */
struct ring {
	uint64_t addr;
	uint32_t length;
	uint16_t flags, next;
	uint16_t avail_flags, avail_idx, head, used_event;
	uint16_t used_flags, used_idx;
	uint32_t id, bytes;
	uint16_t avail_event;
	uint8_t header[12], frame[1518];
} __attribute__((aligned(16)));

static struct ring rx, tx;
static int ready;

static void put(unsigned int reg, uint32_t value)
{
	hype_request(HYPE_REG_WRITE, value, reg, 1);
}

static uint32_t get(unsigned int reg)
{
	return hype_request(HYPE_REG_READ, 0, reg, 1);
}

static void setup(struct ring *q, int output)
{
	memset(q, 0, sizeof(*q));
	q->addr = __cpu_to_le64((uintptr_t)q->header);
	q->avail_flags = __cpu_to_le16(1); /* Poll for completion. */
	if (!output) {
		q->flags = __cpu_to_le16(2);
		q->length = __cpu_to_le32(sizeof(q->header) + sizeof(q->frame));
		q->avail_idx = __cpu_to_le16(1);
	}
	/* The reset device has zero upper address bits. All guest
	 * RAM lies below 4 GiB. */
	put(0x30, output);
	put(0x38, 1);
	put(0x80, (uintptr_t)q);
	put(0x90, (uintptr_t)&q->avail_flags);
	put(0xa0, (uintptr_t)&q->used_flags);
	put(0x44, 1);
}

static void net_open(void)
{
	if (!ready) {
		put(0x70, 0);
		put(0x70, 3);
		put(0x24, 1);
		put(0x20, 1); /* VIRTIO_F_VERSION_1 */
		put(0x70, 11);
		if (get(0x70) == 11) {
			setup(&rx, 0);
			setup(&tx, 1);
			put(0x70, 15);
			ready = get(0x70) == 15;
		}
	}
	PUSH(-ready);
}

static void net_write(void)
{
	ucell len = POP();
	void *data = cell2pointer(POP());
	uint16_t idx = __le16_to_cpu(tx.avail_idx) + 1;

	if (len < 14 || len > sizeof(tx.frame)) {
		PUSH(-1);
		return;
	}
	memcpy(tx.frame, data, len);
	tx.length = __cpu_to_le32(sizeof(tx.header) + len);
	tx.avail_idx = __cpu_to_le16(idx);
	put(0x50, 1);
	PUSH(tx.used_idx == tx.avail_idx ? len : (ucell)-1);
}

static void net_read(void)
{
	ucell capacity = POP();
	void *data = cell2pointer(POP());
	uint16_t idx = __le16_to_cpu(rx.avail_idx) + 1;
	uint32_t len;

	if (rx.used_idx != rx.avail_idx) {
		PUSH(-2);
		return;
	}
	len = __le32_to_cpu(rx.bytes) - sizeof(rx.header);
	if (len > sizeof(rx.frame) || len > capacity) {
		PUSH(-1);
	} else {
		memcpy(data, rx.frame, len);
		PUSH(len);
	}
	rx.avail_idx = __cpu_to_le16(idx);
	put(0x50, 0);
}

static void net_close(void) { }

DECLARE_NODE(net, 0, 0, "/network")
NODE_METHODS(net) = {
	{ "open", net_open }, { "close", net_close },
	{ "read", net_read }, { "write", net_write },
};

void hype_bind_net(void)
{
	REGISTER_NODE(net);
}
