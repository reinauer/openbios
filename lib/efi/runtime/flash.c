/*
 * Flash memory for the UEFI variables
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 *
 * The operating system can change variables, when the drivers in Forth
 * (drivers/flash/ich-spi.fs and drivers/flash/cfi-flash.fs) are not there any more. They
 * have found the flash and made it writable, so only the commands to read,
 * program and erase are needed here.
 */

#include "flash.h"

void *memcpy(void *dst, const void *src, unsigned long n);	/* runtime.c */

#define flash	(rt_data.platform.flash)

/* There is no clock to rely on. A register access takes 100 ns or more, and
 * erasing a block may take seconds. */
#define TIMEOUT	50000000

/*
 * Intel SPI controller
 */
#define HSFS		0x04
#define  HSFS_DONE	0x0001
#define  HSFS_ERROR	0x0002
#define  HSFS_CLEAR	0x0007
#define  HSFS_BUSY	0x0020
#define  HSFS_LOCKED	0x8000
#define HSFC		0x06
#define  HSFC_GO	0x0001
#define FADDR		0x08
#define FDATA		0x10
#define SSFS		0x90		/* the upper 3 bytes are SSFC */
#define  SSFS_BUSY	0x00000001
#define  SSFS_DONE	0x00000004
#define  SSFS_ERROR	0x00000008
#define  SSFS_CLEAR	0x0000001c
#define  SSFC_GO	0x00000200
#define  SSFC_ATOMIC	0x00000400	/* with a prefix command */
#define  SSFC_PREFIX1	0x00000800	/* the second one */
#define  SSFC_INDEX	12
#define  SSFC_COUNT	16
#define  SSFC_DATA	0x00400000
#define PREOP		0x94
#define OPTYPE		0x96
#define  OP_WRITE	1
#define  OP_ADDRESS	2
#define OPMENU		0x98

#define CMD_WREN	0x06
#define CMD_PROGRAM	0x02
#define CMD_READ	0x03
#define CMD_STATUS	0x05

enum { CYCLE_READ = 0, CYCLE_PROGRAM = 2, CYCLE_ERASE = 3 };

static volatile uint32_t *reg32(uint32_t reg)
{
	return (volatile uint32_t *)(flash.regs + reg);
}

static volatile uint16_t *reg16(uint32_t reg)
{
	return (volatile uint16_t *)(flash.regs + reg);
}

static int wait16(uint32_t reg, uint16_t mask, uint16_t value)
{
	uint32_t i;

	for (i = 0; i < TIMEOUT; i++)
		if ((*reg16(reg) & mask) == value)
			return 0;
	return -1;
}

static int hw_cycle(unsigned int cycle, uint32_t addr, uint32_t size)
{
	int err;

	if (wait16(HSFS, HSFS_BUSY, 0))
		return -1;
	*reg16(HSFS) = HSFS_CLEAR;
	*reg32(FADDR) = addr;
	*reg16(HSFC) = (size - 1) << 8 | cycle << 1 | HSFC_GO;
	err = wait16(HSFS, HSFS_DONE, HSFS_DONE);
	if (*reg16(HSFS) & HSFS_ERROR)
		err = -1;
	*reg16(HSFS) = HSFS_CLEAR;
	return err;
}

static int sw_cycle(uint8_t opcode, unsigned int type, uint32_t addr,
		    uint32_t size)
{
	uint32_t ctl, i;
	int err;

	if (wait16(SSFS, SSFS_BUSY, 0))
		return -1;
	if (*reg16(HSFS) & HSFS_LOCKED) {
		for (i = 0; i < 8; i++)
			if ((uint8_t)(*reg32(OPMENU + (i & 4)) >> 8 * (i & 3)) == opcode)
				break;
		if (i == 8)
			return -1;
	} else {
		/* The operating system may have its own menu */
		i = 0;
		*reg16(PREOP) = CMD_WREN;
		*reg16(OPTYPE) = type;
		*reg32(OPMENU) = opcode;
	}
	ctl = SSFS_CLEAR | SSFC_GO | i << SSFC_INDEX;
	if (type & OP_WRITE) {
		ctl |= SSFC_ATOMIC;
		if ((*reg16(PREOP) & 0xff) != CMD_WREN)
			ctl |= SSFC_PREFIX1;
	}
	if (size)
		ctl |= SSFC_DATA | (size - 1) << SSFC_COUNT;
	*reg32(FADDR) = addr;
	*reg32(SSFS) = ctl;
	err = wait16(SSFS, SSFS_DONE, SSFS_DONE);
	ctl = *reg32(SSFS);
	*reg32(SSFS) = (ctl & ~0xff) | SSFS_CLEAR;
	return ctl & SSFS_ERROR ? -1 : err;
}

/* Programs or erases, and waits for the end of it */
static int sw_write(uint8_t opcode, uint32_t addr, uint32_t size)
{
	uint32_t i;

	if (sw_cycle(opcode, OP_WRITE | OP_ADDRESS, addr, size))
		return -1;
	for (i = 0; i < TIMEOUT / 10; i++) {
		if (sw_cycle(CMD_STATUS, 0, 0, 1))
			return -1;
		if (!(*reg32(FDATA) & 1))
			return 0;
	}
	return -1;
}

static int spi_read(uint32_t addr, uint8_t *p, uint32_t size)
{
	uint32_t i, n, data = 0;

	for (; size; size -= n, addr += n, p += n) {
		n = size < 64 ? size : 64;
		if (flash.type == EFI_FLASH_SPI_HW ? hw_cycle(CYCLE_READ, addr, n) :
		    sw_cycle(CMD_READ, OP_ADDRESS, addr, n))
			return -1;
		for (i = 0; i < n; i++, data >>= 8) {
			if (!(i & 3))
				data = *reg32(FDATA + i);
			p[i] = data;
		}
	}
	return 0;
}

static int spi_program(uint32_t addr, const uint8_t *p, uint32_t size)
{
	uint32_t i, n;

	for (; size; size -= n, addr += n, p += n) {
		/* Not across the end of a page */
		n = 256 - (addr & 255);
		if (n > 64)
			n = 64;
		if (n > size)
			n = size;
		for (i = 0; i < n; i += 4)
			*reg32(FDATA + i) = p[i] | p[i + 1] << 8 |
					    p[i + 2] << 16 |
					    (uint32_t)p[i + 3] << 24;
		if (flash.type == EFI_FLASH_SPI_HW ?
		    hw_cycle(CYCLE_PROGRAM, addr, n) :
		    sw_write(CMD_PROGRAM, addr, n))
			return -1;
	}
	return 0;
}

/*
 * Parallel flash with the Intel command set. flash.regs is the address of the
 * region.
 */
#define CFI_PROGRAM	0x40
#define CFI_ERASE	0x20
#define CFI_CONFIRM	0xd0
#define CFI_CLEAR	0x50
#define CFI_ARRAY	0xff
#define  CFI_READY	0x80
#define  CFI_ERRORS	0x3a

static uint32_t cfi_get(uint32_t offset)
{
	uint64_t addr = flash.regs + offset;

	switch (flash.bank_width) {
	case 1:
		return *(volatile uint8_t *)addr;
	case 2:
		return *(volatile uint16_t *)addr;
	default:
		return *(volatile uint32_t *)addr;
	}
}

static void cfi_put(uint32_t offset, uint32_t data)
{
	uint64_t addr = flash.regs + offset;

	switch (flash.bank_width) {
	case 1:
		*(volatile uint8_t *)addr = data;
		break;
	case 2:
		*(volatile uint16_t *)addr = data;
		break;
	default:
		*(volatile uint32_t *)addr = data;
	}
}

/* The same byte for all chips next to each other */
static uint32_t all_chips(uint8_t byte)
{
	uint32_t data = 0;
	unsigned int i;

	for (i = 0; i < flash.bank_width; i += flash.device_width)
		data |= (uint32_t)byte << 8 * i;
	return data;
}

static int cfi_finish(uint32_t offset)
{
	uint32_t ready = all_chips(CFI_READY), status = 0, i;

	for (i = 0; i < TIMEOUT; i++) {
		status = cfi_get(offset);
		if ((status & ready) == ready)
			break;
	}
	if (i < TIMEOUT && !(status & all_chips(CFI_ERRORS)))
		return 0;
	cfi_put(offset, all_chips(CFI_CLEAR));
	return -1;
}

static int cfi_program(uint32_t offset, const uint8_t *p, uint32_t size)
{
	uint32_t data, i;
	unsigned int j;
	int err = 0;

	for (i = 0; !err && i < size; i += flash.bank_width) {
		for (data = 0, j = 0; j < flash.bank_width; j++)
			data |= (uint32_t)p[i + j] << 8 * j;
		cfi_put(offset + i, all_chips(CFI_PROGRAM));
		cfi_put(offset + i, data);
		err = cfi_finish(offset + i);
	}
	cfi_put(offset, all_chips(CFI_ARRAY));
	return err;
}

static int cfi_erase(uint32_t offset)
{
	int err;

	cfi_put(offset, all_chips(CFI_ERASE));
	cfi_put(offset, all_chips(CFI_CONFIRM));
	err = cfi_finish(offset);
	cfi_put(offset, all_chips(CFI_ARRAY));
	return err;
}

/*
 * coreboot writes to the flash in system management mode. The data goes
 * through a buffer, where it has the same place as in the block of the flash.
 */
#define SMM_READ	5
#define SMM_WRITE	6
#define SMM_CLEAR	7
#define SMM_LOCK	8
#define SMM_APPEND	9

struct smm_params {
	uint32_t a, b, c;
};

/* The parameters are at an unused place of the buffer */
static int smm_call(unsigned int command, uint32_t place, uint32_t a,
		    uint32_t b, uint32_t c)
{
#ifdef __x86_64__
	volatile struct smm_params *p = (void *)(flash.regs + place);
	uint32_t request = command << 8 | flash.smi_command, eax;
	int i, j;

	p->a = a;
	p->b = b;
	p->c = c;
	/* With a processor that has not left SMM yet after the last call, the
	 * request can get lost. Then the register still has the command. */
	for (i = 0; i < 1000; i++) {
		eax = request;
		__asm__ __volatile__("outb %%al, $0xb2"
				     : "+a" (eax)
				     : "b" ((uint64_t)flash.buffer + place)
				     : "memory");
		if (eax != request)
			break;
		for (j = 0; j < 1000; j++)
			__asm__ __volatile__("pause");
	}
	return (uint8_t)eax ? -1 : 0;
#else
	return -1;
#endif
}

/* Up to the end of half a block, so that the other half is free */
static uint32_t smm_part(uint32_t addr, uint32_t size)
{
	uint32_t half = flash.block / 2, n = half - (addr & (half - 1));

	return n < size ? n : size;
}

static int smm_transfer(unsigned int command, uint32_t addr, uint32_t size)
{
	uint32_t pos = addr & (flash.block - 1);

	return smm_call(command, pos < flash.block / 2 ? flash.block / 2 : 0,
			size, pos, addr / flash.block);
}

static int smm_read(uint32_t addr, uint8_t *p, uint32_t size)
{
	uint32_t n;

	for (; size; size -= n, addr += n, p += n) {
		n = smm_part(addr, size);
		if (smm_transfer(SMM_READ, addr, n))
			return -1;
		memcpy(p, (void *)(flash.regs + (addr & (flash.block - 1))), n);
	}
	return 0;
}

static int smm_program(uint32_t addr, const uint8_t *p, uint32_t size)
{
	uint32_t n;

	for (; size; size -= n, addr += n, p += n) {
		n = smm_part(addr, size);
		memcpy((void *)(flash.regs + (addr & (flash.block - 1))), p, n);
		if (smm_transfer(SMM_WRITE, addr, n))
			return -1;
	}
	return 0;
}

static int smm_clear(uint32_t addr)
{
	return smm_call(SMM_CLEAR, 0, addr / flash.block, 0, 0);
}

static int has_append(void)
{
	return flash.type == EFI_FLASH_SMM && flash.append_size;
}

int flash_lock(void)
{
	return has_append() ? smm_call(SMM_LOCK, 0, 0, 0, 0) : -1;
}

int flash_append(const void *head, uint32_t head_size, const void *data,
		 uint32_t size)
{
	uint32_t place = flash.block - sizeof(uint64_t) * 2;

	if (!has_append() || size > place - head_size)
		return -1;
	memcpy((void *)flash.regs, head, head_size);
	memcpy((void *)(flash.regs + head_size), data, size);
	return smm_call(SMM_APPEND, place, head_size + size, 0, 0);
}

int flash_read_append(uint32_t offset, void *buf, uint32_t size)
{
	if (!has_append() || offset > flash.append_size ||
	    size > flash.append_size - offset)
		return 1;
	return smm_read(flash.append + offset, buf, size);
}

int flash_clear_append(void)
{
	uint32_t i;

	if (!has_append())
		return -1;
	/* From the end. A cut off list of records would be fine as well, but
	 * one without its start would not be found. */
	for (i = flash.append_size; i; i -= flash.block)
		if (smm_clear(flash.append + i - flash.block))
			return -1;
	return 0;
}

/*
 * All types
 */
static int outside(uint32_t offset, uint32_t size)
{
	return offset > flash.size || size > flash.size - offset;
}

int flash_read(uint32_t offset, void *buf, uint32_t size)
{
	uint8_t *p = buf;
	uint32_t i;

	if (outside(offset, size))
		return -1;
	if (flash.type == EFI_FLASH_SMM)
		return smm_read(flash.offset + offset, p, size);
	if (flash.type != EFI_FLASH_CFI)
		return spi_read(flash.offset + offset, p, size);
	for (i = 0; i < size; i++)
		p[i] = *(volatile uint8_t *)(flash.regs + offset + i);
	return 0;
}

int flash_program(uint32_t offset, const void *buf, uint32_t size)
{
	if (outside(offset, size))
		return -1;
	if (flash.type == EFI_FLASH_SMM)
		return smm_program(flash.offset + offset, buf, size);
	return flash.type == EFI_FLASH_CFI ? cfi_program(offset, buf, size) :
	       spi_program(flash.offset + offset, buf, size);
}

int flash_erase(uint32_t offset)
{
	if (outside(offset, flash.block))
		return -1;
	switch (flash.type) {
	case EFI_FLASH_CFI:
		return cfi_erase(offset);
	case EFI_FLASH_SMM:
		return smm_clear(flash.offset + offset);
	case EFI_FLASH_SPI_HW:
		return hw_cycle(CYCLE_ERASE, flash.offset + offset, 1);
	default:
		return sw_write(flash.erase_command, flash.offset + offset, 0);
	}
}
