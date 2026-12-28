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
	uint32_t sectors, kernel_size;
	volatile uint8_t op;
	uint8_t pad[3];
	uint32_t sector, count, dtb_size;
	uint8_t padding[4096 - 32];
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

#ifdef CONFIG_SPARC64
#define LINUX_MB 64
#define LINUX_EXCLUSIVE (!sun4v_preemptible())
#else
#define LINUX_MB 128
#define LINUX_EXCLUSIVE 1
#endif
static unsigned long kernel_size, dtb_size;

static void linux_domain(void)
{
	struct domain *d = hype_lookup(POP());

	if (!kernel_size)
		return push_str("No Linux image");
	if (!d || d->state != STOPPED || d->cpu.initialized || d->owner ||
	    d->service || d->budget || d->peer || d->cpu.ethernet ||
	    d->size != LINUX_MB * MIB)
		return push_str(LINUX_MB == 64 ? "Need a fresh 64 MiB host-owned domain" :
				"Need a fresh 128 MiB host-owned domain");
	/* Only the full Niagara switch saves live Linux register banks
	 * and per-domain timer state across every scheduling point. */
	if (LINUX_EXCLUSIVE) {
		for (unsigned int i = 0; i < DOMAINS; i++)
			if (domains[i].cpu.boot)
				return push_str("Linux domain already exists");
	}
	d->cpu.boot = 1;
	hype_start(d);
	d->cpu.preempted = 1;
	push_str("Linux domain started");
}

void hype_linux_load(struct hype_pages *p)
{
	const uint8_t *base = (const void *)io;
	uint8_t *image = p->ram;
#ifdef CONFIG_SPARC64
	/* Enter the PROM shim after the firmware stub sets up its stack
	 * and the initial register window trap table. */
	image += 4 * MIB;
	p->arch.value = 4 * MIB;
#else
	unsigned long dtb = 120 * MIB;

#ifndef CONFIG_PPC64
	image += 2 * MIB;
#endif
#endif

	memcpy(image, base + MIB, kernel_size);
	if (arch_hooks.sync_icache)
		arch_hooks.sync_icache((char *)image, (char *)image + kernel_size);
#ifndef CONFIG_SPARC64
	memcpy(p->ram + dtb, base + MIB / 2, dtb_size);
	p->arch.pc = image - p->ram;
	p->arch.timed = 1;
	p->arch.deadline = ~0UL;
	native_linux_init(p, dtb);
#endif
}

void hype_host_init(void)
{
	int i;
	unsigned long length = MIB;

	bind_func("(linux-domain)", linux_domain);
	for (i = 0; i < sys_info.n_memranges; i++) {
		const struct memrange *r = &sys_info.memrange[i];

		if (r->type == MEMRANGE_RAM && r->base <= (uintptr_t)io &&
		    r->base + r->size >= (uintptr_t)io + MIB)
			break;
	}
	if (i == sys_info.n_memranges || sys_info.n_memranges > MEMMAP_MAX - 2 ||
	    memcmp(io->magic, "OFHYPE01", 8))
		return;
	{
		const struct memrange *r = &sys_info.memrange[i];
		uint32_t bytes = __be32_to_cpu(io->kernel_size);

		dtb_size = __be32_to_cpu(io->dtb_size);
#ifdef CONFIG_SPARC64
		if (bytes >= 0x4040 && bytes <= 12 * MIB && !dtb_size &&
#else
		if (bytes >= 64 && bytes <= 16 * MIB && dtb_size >= 40 &&
		    dtb_size <= MIB / 2 &&
#endif
		    r->base + r->size >= (uintptr_t)io + MIB + bytes) {
			kernel_size = bytes;
			length += bytes;
		}
	}
	memmap_add(&sys_info, (uintptr_t)io, length, MEMRANGE_FIRMWARE);
	capacity = __be32_to_cpu(io->sectors);
	if (capacity)
		REGISTER_NODE(hostdisk);
}
