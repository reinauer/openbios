/*
 *   ROM FCode module registry (.rodata)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 */

#ifndef _H_FCODE_MODULES
#define _H_FCODE_MODULES

extern const unsigned char *fcode_module_find(const char *name,
                                              unsigned int name_len,
                                              unsigned int *size_out);
extern void fcode_modules_init(void);

#endif /* _H_FCODE_MODULES */
