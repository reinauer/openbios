/* x86 domain operations. See COPYING. */
#include "hype.h"
#include "../../../hypervisor/internal.h"

void hype_revoke_page(struct hype_pages *p, uint8_t *empty)
{
	p->arch.pt[1] = (uintptr_t)empty | (backend == &hype_vmx ? 0x31 : 5);
}

const char *hype_pin_service(void)
{
	return hype_ap_startup();
}

const char *hype_service_run(struct domain *d, uint64_t offset, uint32_t length,
			     int write)
{
	struct hype_pages *p = &d->cpu;
	const char *error;
	unsigned int i;

	p->arch.regs.rsi = offset;
	p->arch.regs.rcx = length;
	p->arch.regs.rdi = write;
	p->channel_call = 0;
	for (i = 0; i < 16; i++) {
		error = d->pinned ? hype_ap_run(p) : hype_run(backend, p);
		if (error || !p->preempted)
			break;
	}
	if (error || !p->channel_call || p->op != HYPE_DISK_DONE ||
	    p->arg || p->arch.rip != GUEST_CODE + (hype_service_hlt - hype_service))
		return error ?: "Disk service failed to complete";
	return NULL;
}

void hype_dump(const struct domain *d, char *message, unsigned int length)
{
	const struct hype_pages *p = &d->cpu;
	const struct hype_regs *r = &p->arch.regs;

	snprintf(message, length,
		 "rip=%016lx rsp=%016lx flags=%lx cr3=%lx\n"
		 "rax=%016lx rbx=%016lx rcx=%016lx rdx=%016lx\n"
		 "rsi=%016lx rdi=%016lx rbp=%016lx\n"
		 "r8 =%016lx r9 =%016lx r10=%016lx r11=%016lx\n"
		 "r12=%016lx r13=%016lx r14=%016lx r15=%016lx\n",
		 p->arch.rip, p->arch.rsp, p->arch.flags, p->arch.cr3,
		 r->rax, r->rbx, r->rcx, r->rdx, r->rsi, r->rdi, r->rbp,
		 r->r8, r->r9, r->r10, r->r11, r->r12, r->r13, r->r14, r->r15);
}
