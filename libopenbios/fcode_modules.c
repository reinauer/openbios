/*
 *   ROM FCode module registry (.rodata)
 *
 *   Exposes tokenized FCode modules linked into .rodata (outside the
 *   writable Forth dictionary) to Forth via find-fcode-module and
 *   (fcode-module-at).
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 */

#include "config.h"
#include "libc/string.h"
#include "libopenbios/bindings.h"
#include "libopenbios/fcode_modules.h"
#include "fcode-modules.h"

const unsigned char *
fcode_module_find(const char *name, unsigned int name_len,
                  unsigned int *size_out)
{
	const struct fcode_module_entry *e;

	for (e = fcode_modules; e->name != NULL; e++) {
		if (strlen(e->name) == name_len &&
		    memcmp(e->name, name, name_len) == 0) {
			if (size_out != NULL) {
				*size_out = e->size;
			}
			return e->data;
		}
	}
	return NULL;
}

/* ( name-str name-len -- addr len true | false ) */
static void
forth_find_fcode_module(void)
{
	ucell name_len = POP();
	const char *name = (const char *)cell2pointer(POP());
	unsigned int size = 0;
	const unsigned char *data;

	data = fcode_module_find(name, (unsigned int)name_len, &size);
	if (data != NULL) {
		PUSH(pointer2cell((void *)(uintptr_t)data));
		PUSH(size);
		PUSH(-1);
	} else {
		PUSH(0);
	}
}

/* ( idx -- name-str name-len addr len true | false ) */
static void
forth_fcode_module_at(void)
{
	ucell idx = POP();
	ucell i;

	for (i = 0; fcode_modules[i].name != NULL; i++) {
		if (i == idx) {
			PUSH(pointer2cell((void *)(uintptr_t)fcode_modules[i].name));
			PUSH(strlen(fcode_modules[i].name));
			PUSH(pointer2cell((void *)(uintptr_t)fcode_modules[i].data));
			PUSH(fcode_modules[i].size);
			PUSH(-1);
			return;
		}
	}
	PUSH(0);
}

void
fcode_modules_init(void)
{
	PUSH_xt(bind_noname_func(forth_find_fcode_module));
	feval("to find-fcode-module");
	PUSH_xt(bind_noname_func(forth_fcode_module_at));
	feval("to (fcode-module-at)");
}
