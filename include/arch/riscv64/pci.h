/* tag: RISC-V 64-bit PCIe ECAM configuration accessors
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef RISCV64_PCI_H
#define RISCV64_PCI_H

#include "asm/types.h"

#define PCI_ADDR(bus, dev, fn) \
	((pci_addr)(((uint32_t)(bus) << 20) | \
		    ((uint32_t)(dev) << 15) | \
		    ((uint32_t)(fn) << 12)))

#define PCI_BUS(pcidev) ((uint8_t)(((pcidev) >> 20) & 0xff))
#define PCI_DEV(pcidev) ((uint8_t)(((pcidev) >> 15) & 0x1f))
#define PCI_FN(pcidev)  ((uint8_t)(((pcidev) >> 12) & 0x07))

#endif
