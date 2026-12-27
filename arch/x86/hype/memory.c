/* Build the guest physical map and load the payload. See COPYING. */
#include "hype.h"
#include "../../../hypervisor/internal.h"
#include "kernel/stack.h"
#include "libopenbios/bindings.h"
#include "libopenbios/sys_info.h"
#include "libc/string.h"
#include "hype-image.h"

void hype_clear_range(uint8_t *ram, unsigned long bytes)
{
	unsigned long count = bytes / 8;

	asm volatile("rep stosq" : "+D"(ram), "+c"(count) : "a"(0UL) : "memory");
}

/* Calibrate the virtual board clock against the host firmware timer.
 * Some virtual CPUs lack a TSC frequency leaf. */
static uint32_t ticks_per_ms(void)
{
	static uint32_t khz;
	uint64_t before;

	if (!khz) {
		before = hype_ticks();
		PUSH(20);
		fword("ms");
		khz = (hype_ticks() - before) / 20;
	}
	return khz ? khz : 1;
}

/* Three guest tables identity-map RAM with 2 MiB pages. The monitor
 * uses 4 KiB leaves to confine the guest to its exact allocation. */
void hype_prepare(struct domain *d, unsigned int id)
{
	int vmx = backend == &hype_vmx;
	struct hype_pages *p = &d->cpu;
	uint64_t *guest = (uint64_t *)(d->ram + GUEST_CR3_PA);
	uint64_t *io = guest + 3 * 512;
	uint64_t flags = vmx ? 0x37 : 7;
	unsigned int i;

	hype_clear_range(d->ram, d->size);
	p->arch.root[0] = (uintptr_t)p->arch.pdpt | 7;
	p->arch.pdpt[0] = (uintptr_t)p->arch.pd | 7;
	guest[0] = 0x2003;
	guest[512] = 0x3003;
	for (i = 0; i < d->size / PAGE_SIZE; i++) {
		if (!(i % 512)) {
			p->arch.pd[i / 512] = (uintptr_t)d->leaves[i / 512] | 7;
			guest[1024 + i / 512] = (i * PAGE_SIZE) | 0x83;
		}
		d->leaves[i / 512][i % 512] = (uintptr_t)(d->ram + i * PAGE_SIZE) | flags;
	}
	p->ram = d->ram;
	p->size = d->size;
	if (d->service) {
		p->arch.khz = ticks_per_ms();
		p->arch.entry = GUEST_CODE;
		memcpy(d->ram + p->arch.entry, hype_service, hype_service_end - hype_service);
		return;
	}
	p->arch.entry = d->size - 2 * MIB;
	memcpy(d->ram + p->arch.entry, guest_image, guest_image_len);
	/* Keep the optional boot module below the 16 MiB load-base. */
	if (d->size >= 64 * MIB && sys_info.module_size &&
	    sys_info.module_size <= 8 * MIB) {
		memcpy(d->ram + GUEST_IMAGE, (void *)sys_info.module_base,
		       sys_info.module_size);
		p->arch.regs.rcx = sys_info.module_size;
		p->arch.legacy = 1;
	}
	/* A private guest page table covers just the device window.
	 * Leave MMIO absent in the second stage to intercept accesses. */
	if (d->disk.sectors || d->peer || p->ethernet || p->use_hvc)
		guest[1024 + (HYPE_DISK_BASE >> 21)] = 0x4003;
	if (d->peer) {
		io[1] = HYPE_RX | 1;
		io[2] = HYPE_TX | 3;
		p->arch.pd[HYPE_RX >> 21] = (uintptr_t)p->arch.pt | 7;
		/* NPT needs user permission. EPT uses WB and no execute. */
		p->arch.pt[1] = (uintptr_t)d->peer->tx | (vmx ? 0x31 : 5);
		p->arch.pt[2] = (uintptr_t)d->tx | (vmx ? 0x33 : 7);
	}
	if (p->use_hvc) {
		io[4] = HYPE_HVC_BASE | 0x1b;
		p->arch.regs.r10 = HYPE_HVC_BASE;
	}
	if (p->ethernet) {
		io[3] = HYPE_NET_BASE | 0x1b;
		p->arch.regs.r9 = HYPE_NET_BASE;
	}
	if (d->disk.sectors) {
		io[0] = HYPE_DISK_BASE | 0x1b;
		p->disk = &d->disk;
		p->arch.legacy = 1;
		p->arch.regs.r8 = HYPE_DISK_BASE;
	}
	p->arch.regs.rdi = d->size;
	p->arch.regs.rsi = id;
	p->arch.regs.rdx = p->arch.khz = ticks_per_ms();
}
