#ifndef __GLUE_H
#define __GLUE_H

#include "asm/types.h"
#include "config.h"
#include "libc/byteorder.h"

typedef uint64_t sector_t;

int devopen(void);

int devread(unsigned long sector, unsigned long byte_offset,
	unsigned long byte_len, void *buf);

int file_open(const char *filename);
int file_read(void *buf, unsigned long len);
int file_seek(unsigned long offset);
unsigned long file_size(void);
void file_close(void);

int mount_fs(void);

extern int using_devsize;

#endif /* FS_H */
