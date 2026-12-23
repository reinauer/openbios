/* tag: shared embedded Forth dictionary loader
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "config.h"
#include "asm/types.h"
#include "libc/string.h"
#include "libopenbios/sys_info.h"

#ifndef CONFIG_DICTIONARY_SIZE
#if defined(CONFIG_SPARC32)
#define CONFIG_DICTIONARY_SIZE (448 * 1024)
#elif defined(CONFIG_SPARC64) || BITS == 64
#define CONFIG_DICTIONARY_SIZE (1280 * 1024)
#else
#define CONFIG_DICTIONARY_SIZE (640 * 1024)
#endif
#endif

/* Keep the writable dictionary in .bss and only the initial snapshot in
 * .rodata so ROM images stay compact without zero-padded .data tails. */
#define DICTIONARY_SIZE (CONFIG_DICTIONARY_SIZE / sizeof(ucell))
#define DICTIONARY_BASE ((ucell)((char *)&forth_dictionary))

static ucell forth_dictionary[DICTIONARY_SIZE];

static const ucell static_forth_dictionary[] = {
#include "static-dict.h"
};

void collect_multiboot_info(struct sys_info *info);
void collect_multiboot_info(struct sys_info *info)
{
	memcpy(forth_dictionary, static_forth_dictionary,
	       sizeof(static_forth_dictionary));
	info->dict_start = (unsigned long *)forth_dictionary;
	info->dict_end = (unsigned long *)FORTH_DICTIONARY_END;
	info->dict_last = (ucell *)((unsigned char *)forth_dictionary +
	                            FORTH_DICTIONARY_LAST);
	info->dict_limit = sizeof(forth_dictionary);
}
