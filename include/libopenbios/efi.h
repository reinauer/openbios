/*
 * Entry points of the UEFI support
 *
 * Copyright (C) 2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#ifndef _H_LIBOPENBIOS_EFI
#define _H_LIBOPENBIOS_EFI

#define LS_PE	4	/* pe in forth/debugging/client.fs */

void efi_bind_forth(void);

/* Run the PE file at load-base and return its status */
unsigned int efi_go(void);

#endif /* _H_LIBOPENBIOS_EFI */
