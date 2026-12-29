/* Registers of the sun4d machines
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef SPARC32_SUN4D_H
#define SPARC32_SUN4D_H

#define SUN4D_MACHINE_ID    96

/* Interrupts of the cache controller, with ASI_CONTROL */
#define SUN4D_CC_IMSK       0x01f00506      /* 16 bits, one for each level */
#define SUN4D_CC_ICLR       0x01f00606
#define SUN4D_CC_IGEN       0x01f00704      /* message to a CPU */

#endif
