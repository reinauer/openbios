/* Decode scalar long-mode virtio-mmio register accesses. See COPYING. */
#include "hype.h"
#include "libc/string.h"

void *hype_ram(struct hype_pages *p, uint64_t addr, uint64_t length)
{
	if (addr >= p->size || length > p->size - addr)
		return NULL;
	return p->ram + addr;
}

/* The exit supplies the physical operand address. Walk only the instruction
 * mapping, which may use 4 KiB, 2 MiB or 1 GiB pages. */
static uint8_t *instruction(struct hype_pages *p, uint64_t va)
{
	const uint64_t mask = 0x000ffffffffff000UL;
	uint64_t table = p->cr3 & mask;
	int shift;

	for (shift = 39; shift >= 12; shift -= 9) {
		uint64_t *page = hype_ram(p, table, PAGE_SIZE);
		uint64_t entry, offset;

		if (!page)
			return NULL;
		entry = page[(va >> shift) & 511];
		if (!(entry & 1))
			return NULL;
		table = entry & mask;
		if (shift == 12 || (shift != 39 && (entry & 128))) {
			offset = (1UL << shift) - 1;
			return hype_ram(p, (table & ~offset) | (va & offset), 1);
		}
	}
	return NULL;
}

/* Linux readl/writel use MOV r32,m32 and MOV m32,r32. Decode the
 * ModR/M, SIB and displacement to advance RIP without evaluating the
 * effective address twice. RSP is kept in the VMCS/VMCB, not the GPRs. */
int hype_mmio(struct hype_pages *p, uint64_t gpa, int write)
{
	struct hype_regs *r = &p->regs;
	uint64_t *regs[] = {
		&r->rax, &r->rcx, &r->rdx, &r->rbx, NULL, &r->rbp, &r->rsi, &r->rdi,
		&r->r8, &r->r9, &r->r10, &r->r11, &r->r12, &r->r13, &r->r14, &r->r15,
	};
	uint8_t code[8] = { 0 }, *src;
	unsigned int count, rex = 0, pos = 0, mod, reg, base;
	uint32_t value;

	struct hype_device *dev;

	if (gpa & 3)
		return 0;
	if (p->disk && gpa - HYPE_DISK_BASE < PAGE_SIZE)
		dev = &p->block;
	else if (p->ethernet && gpa - HYPE_NET_BASE < PAGE_SIZE)
		dev = &p->net;
	else if (p->use_hvc && gpa - HYPE_HVC_BASE < PAGE_SIZE)
		dev = &p->hvc;
	else
		return 0;
	src = instruction(p, p->rip);
	if (!src)
		return 0;
	count = PAGE_SIZE - (p->rip & (PAGE_SIZE - 1));
	if (count > sizeof(code))
		count = sizeof(code);
	memcpy(code, src, count);
	if (count < sizeof(code)) {
		src = instruction(p, p->rip + count);
		if (src) {
			memcpy(code + count, src, sizeof(code) - count);
			count = sizeof(code);
		}
	}
	if ((code[pos] & 0xf8) == 0x40)
		rex = code[pos++];
	if (code[pos++] != (write ? 0x89 : 0x8b))
		return 0;
	mod = code[pos] >> 6;
	reg = ((code[pos] >> 3) & 7) | ((rex & 4) << 1);
	base = code[pos++] & 7;
	if (mod == 3 || !regs[reg])
		return 0;
	if (base == 4)
		base = code[pos++] & 7;
	if (mod == 1)
		pos++;
	if (mod == 2 || (!mod && base == 5))
		pos += 4;
	if (pos > count)
		return 0;
	value = hype_virtio_reg(p, dev, gpa & (PAGE_SIZE - 1), write, *regs[reg]);
	if (!write)
		*regs[reg] = value;
	return pos;
}
