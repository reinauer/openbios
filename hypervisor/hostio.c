/* QEMU fixture for the host Open Firmware block device. See COPYING. */
#include "internal.h"
#include "libopenbios/arch.h"
#include "libc/byteorder.h"

/* Offset within QEMU main RAM. Never include this window in a domain. */
#ifdef CONFIG_PPC64
#define RAM_BASE 0UL
#elif defined(CONFIG_ARM64)
#define RAM_BASE 0x40000000UL
#else
#define RAM_BASE 0x80000000UL
#endif

struct host_io {
	char magic[8];
	uint32_t sectors, reserved;
	volatile uint8_t op;
	uint8_t pad[3];
	uint32_t sector, count;
	uint8_t padding[4096 - 28];
	uint8_t data[65536];
};

static struct host_io *const io = (void *)(RAM_BASE + 64 * MIB);
static uint32_t capacity;

static void host_open(void) { PUSH(-1); }
static void host_close(void) { }
static void host_size(void) { PUSH(512); }
static void host_blocks(void) { PUSH(capacity); }

static void transfer(int write)
{
	ucell count = POP(), sector = POP();
	void *data = cell2pointer(POP());
	unsigned long long start;

	if (!count || count > sizeof(io->data) / 512 || sector >= capacity ||
	    count > capacity - sector || io->op)
		RET(0);
	if (write)
		memcpy(io->data, data, count * 512);
	io->sector = __cpu_to_be32(sector);
	io->count = __cpu_to_be32(count);
	__sync_synchronize();
	start = arch_hooks.msecs();
	io->op = write ? 2 : 1;
	while (io->op < 3)
		if (arch_hooks.msecs() - start > 5000)
			RET(0); /* Leave the timed-out slot offline. */
	__sync_synchronize();
	if (io->op != 3) {
		io->op = 0;
		RET(0);
	}
	if (!write)
		memcpy(data, io->data, count * 512);
	io->op = 0;
	PUSH(count);
}

static void host_read(void) { transfer(0); }
static void host_write(void) { transfer(1); }

DECLARE_NODE(hostdisk, 0, 0, "+/hostdisk")
NODE_METHODS(hostdisk) = {
	{ "open", host_open }, { "close", host_close },
	{ "block-size", host_size }, { "#blocks", host_blocks },
	{ "read-blocks", host_read }, { "write-blocks", host_write },
};

void hype_host_init(void)
{
	int i;

	for (i = 0; i < sys_info.n_memranges; i++) {
		const struct memrange *r = &sys_info.memrange[i];

		if (r->type == MEMRANGE_RAM && r->base <= (uintptr_t)io &&
		    r->base + r->size >= (uintptr_t)io + MIB)
			break;
	}
	if (i == sys_info.n_memranges || sys_info.n_memranges > MEMMAP_MAX - 2 ||
	    memcmp(io->magic, "OFHYPE01", 8))
		return;
	memmap_add(&sys_info, (uintptr_t)io, MIB, MEMRANGE_FIRMWARE);
	capacity = __be32_to_cpu(io->sectors);
	if (capacity)
		REGISTER_NODE(hostdisk);
}
