/*
 *   ROM FCode module registry (.rodata)
 *
 *   Exposes tokenized FCode modules linked into .rodata (outside the
 *   writable Forth dictionary) to Forth via find-fcode-module and
 *   (fcode-module-at).
 *
 *   The modules are compressed, and unpacked when they are first used.
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 */

#include "config.h"
#include "libc/stdlib.h"
#include "libc/string.h"
#include "kernel/kernel.h"
#include "libopenbios/bindings.h"
#include "libopenbios/fcode_modules.h"
#include "fcode-modules.h"

static const unsigned char *
fcode_module_data(const struct fcode_module_entry *e, unsigned int *size_out)
{
	struct fcode_module_data *d = e->data;

	if (d->data == NULL) {
		d->data = vtfz_unpack(d->packed, d->packed_size, &d->size);
		if (d->data == NULL) {
			printk("%s: cannot unpack this module\n", e->name);
			return NULL;
		}
	}
	if (size_out != NULL)
		*size_out = d->size;
	return d->data;
}

const unsigned char *
fcode_module_find(const char *name, unsigned int name_len,
                  unsigned int *size_out)
{
	const struct fcode_module_entry *e;
	const unsigned char *data;

	for (e = fcode_modules; e->name != NULL; e++) {
		if (strlen(e->name) == name_len &&
		    memcmp(e->name, name, name_len) == 0) {
			data = fcode_module_data(e, size_out);
			if (data != NULL)
				e->data->users++;
			return data;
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
	const unsigned char *data;
	unsigned int size = 0;

	for (i = 0; fcode_modules[i].name != NULL; i++) {
		if (i == idx) {
			data = fcode_module_data(&fcode_modules[i], &size);
			if (data == NULL)
				break;
			fcode_modules[i].data->users++;
			PUSH(pointer2cell((void *)(uintptr_t)fcode_modules[i].name));
			PUSH(strlen(fcode_modules[i].name));
			PUSH(pointer2cell((void *)(uintptr_t)data));
			PUSH(size);
			PUSH(-1);
			return;
		}
	}
	PUSH(0);
}

/* ( addr -- ) The caller of find-fcode-module does not read it any more */
static void
forth_release_fcode_module(void)
{
	const unsigned char *data = cell2pointer(POP());
	const struct fcode_module_entry *e;

	for (e = fcode_modules; e->name != NULL; e++) {
		struct fcode_module_data *d = e->data;

		if (d->data == NULL || d->data != data)
			continue;
		if (d->users > 0)
			d->users--;
		if (d->users == 0) {
			free(d->data);
			d->data = NULL;
		}
		return;
	}
}

void
fcode_modules_init(void)
{
	PUSH_xt(bind_noname_func(forth_find_fcode_module));
	feval("to find-fcode-module");
	PUSH_xt(bind_noname_func(forth_fcode_module_at));
	feval("to (fcode-module-at)");
	PUSH_xt(bind_noname_func(forth_release_fcode_module));
	feval("to release-fcode-module");
}
