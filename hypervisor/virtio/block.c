/* Single-queue virtio 1.2 MMIO block device for OF Hype. See COPYING. */
#include "virtio.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libc/string.h"

#define SECTOR 512

struct header {
	uint32_t type, reserved;
	uint64_t sector;
};

/* Only one vCPU runs, and it is stopped throughout request processing.
 * Never pass a guest pointer or a guest scatterlist to a host driver. */
static uint8_t bounce[PAGE_SIZE * SEG_MAX] __attribute__((aligned(PAGE_SIZE)));

static int transfer(struct hype_disk *disk, uint64_t sector, uint32_t bytes, int out)
{
	uint32_t count = bytes / SECTOR;

	if (!count || bytes % SECTOR || sector >= disk->sectors ||
	    count > disk->sectors - sector)
		return 0;
	if (disk->remote)
		return hype_disk_request(disk, sector, bounce, bytes, out);
	if (disk->image) {
		uint8_t *data = disk->image + sector * SECTOR;

		if (out)
			memcpy(data, bounce, bytes);
		else
			memcpy(bounce, data, bytes);
		return 1;
	}
	PUSH(pointer2cell(bounce));
	PUSH(sector);
	PUSH(count);
	push_str(out ? "write-blocks" : "read-blocks");
	PUSH_ih(disk->handle);
	return !eword("$call-method", 6) && POP() == count;
}

/* Return the used length, or -1 if there is no safe completion path. */
int hype_block(struct hype_pages *p, struct hype_chain *chain)
{
	struct header h;
	unsigned int i, end = chain->count - 1, bytes = 0;
	uint8_t *status;

	if (!end || end > SEG_MAX + 1 ||
	    chain->segment[0].writable || chain->segment[0].length != sizeof(h) ||
	    !chain->segment[end].writable || chain->segment[end].length != 1)
		return -1;
	memcpy(&h, chain->segment[0].data, sizeof(h));
	h.type = __le32_to_cpu(h.type);
	h.sector = __le64_to_cpu(h.sector);
	status = chain->segment[end].data;
	if (h.type > 1) {
		*status = 2; /* VIRTIO_BLK_S_UNSUPP */
		return 1;
	}
	for (i = 1; i < end; i++) {
		unsigned int len = chain->segment[i].length;

		if (len > PAGE_SIZE || chain->segment[i].writable != !h.type)
			return -1;
		if (h.type)
			memcpy(bounce + bytes, chain->segment[i].data, len);
		bytes += len;
	}
	if (!transfer(p->disk, h.sector, bytes, h.type)) {
		*status = 1; /* VIRTIO_BLK_S_IOERR */
		return 1;
	}
	if (!h.type) {
		unsigned int off = 0;

		for (i = 1; i < end; i++) {
			memcpy(chain->segment[i].data, bounce + off, chain->segment[i].length);
			off += chain->segment[i].length;
		}
	}
	*status = 0;
	return h.type ? 1 : bytes + 1;
}
