/*
 * Direct OpenFirmware ihandle I/O wrappers for Mac-on-Linux (CONFIG_MOL),
 * replacing the removed libc/diskio.c layer.
 *
 * Copyright (C) 2026 Stefan Reinauer
 * Based on earlier libc/diskio.c:
 *   Copyright (C) 2003, 2004 Samuel Rydh (samuel@ibrium.se)
 *
 * This program is free software; you can redistribute it and/or
 * modify it under the terms of the GNU General Public License
 * version 2
 */

#ifndef _H_MOL_DISKIO
#define _H_MOL_DISKIO

#include "libopenbios/bindings.h"

typedef struct {
	ihandle_t ih;
	xt_t read_xt;
	xt_t seek_xt;
	xt_t tell_xt;
	xt_t reopen_xt;
	xt_t open_nwrom_xt;
	xt_t get_path_xt;
	xt_t volume_name_xt;
	xt_t get_fstype_xt;
	char strbuf[256];
} mol_fd_t;

#define MOL_MAX_FD 16
static mol_fd_t *mol_fds[MOL_MAX_FD];

static inline int mol_lookup_xt(ihandle_t ih, const char *meth, xt_t *xt)
{
	if (*xt)
		return 0;
	*xt = find_ih_method(meth, ih);
	return (*xt) ? 0 : -1;
}

static inline int open_io(const char *spec)
{
	ihandle_t ih = open_dev(spec);
	mol_fd_t *fdp;
	int fd;

	if (!ih)
		return -1;
	for (fd = 0; fd < MOL_MAX_FD; fd++) {
		if (!mol_fds[fd])
			break;
	}
	if (fd == MOL_MAX_FD) {
		close_dev(ih);
		return -1;
	}
	fdp = malloc(sizeof(*fdp));
	if (!fdp) {
		close_dev(ih);
		return -1;
	}
	memset(fdp, 0, sizeof(*fdp));
	fdp->ih = ih;
	if (mol_lookup_xt(ih, "read", &fdp->read_xt) ||
	    mol_lookup_xt(ih, "seek", &fdp->seek_xt)) {
		free(fdp);
		close_dev(ih);
		return -1;
	}
	mol_fds[fd] = fdp;
	return fd;
}

static inline int close_io(int fd)
{
	if (fd >= 0 && fd < MOL_MAX_FD && mol_fds[fd]) {
		close_dev(mol_fds[fd]->ih);
		free(mol_fds[fd]);
		mol_fds[fd] = NULL;
	}
	return 0;
}

static inline int read_io(int fd, void *buf, size_t cnt)
{
	ucell ret;
	if (fd < 0 || fd >= MOL_MAX_FD || !mol_fds[fd])
		return -1;
	PUSH(pointer2cell(buf));
	PUSH(cnt);
	call_package(mol_fds[fd]->read_xt, mol_fds[fd]->ih);
	ret = POP();
	if (!ret && cnt)
		return -1;
	return ret;
}

static inline int seek_io(int fd, long long offs)
{
	if (fd < 0 || fd >= MOL_MAX_FD || !mol_fds[fd])
		return -1;
	DPUSH(offs);
	call_package(mol_fds[fd]->seek_xt, mol_fds[fd]->ih);
	return (((cell)POP()) >= 0) ? 0 : -1;
}

static inline long long tell(int fd)
{
	mol_fd_t *fdp;
	if (fd < 0 || fd >= MOL_MAX_FD || !mol_fds[fd])
		return -1;
	fdp = mol_fds[fd];
	if (mol_lookup_xt(fdp->ih, "tell", &fdp->tell_xt))
		return -1;
	call_package(fdp->tell_xt, fdp->ih);
	return DPOP();
}

static inline int reopen(int fd, const char *filename)
{
	mol_fd_t *fdp;
	if (fd < 0 || fd >= MOL_MAX_FD || !mol_fds[fd])
		return -1;
	fdp = mol_fds[fd];
	if (mol_lookup_xt(fdp->ih, "reopen", &fdp->reopen_xt))
		return -1;
	push_str(filename);
	call_package(fdp->reopen_xt, fdp->ih);
	return (POP() == (ucell)-1) ? 0 : -1;
}

static inline int reopen_nwrom(int fd)
{
	mol_fd_t *fdp;
	if (fd < 0 || fd >= MOL_MAX_FD || !mol_fds[fd])
		return -1;
	fdp = mol_fds[fd];
	if (mol_lookup_xt(fdp->ih, "open-nwrom", &fdp->open_nwrom_xt))
		return -1;
	call_package(fdp->open_nwrom_xt, fdp->ih);
	return (POP() == (ucell)-1) ? 0 : -1;
}

static inline ihandle_t get_ih_from_fd(int fd)
{
	if (fd < 0 || fd >= MOL_MAX_FD || !mol_fds[fd])
		return 0;
	return mol_fds[fd]->ih;
}

static inline const char *mol_pop_str(mol_fd_t *fdp)
{
	ucell len = POP();
	const char *p = (const char *)cell2pointer(POP());
	if (len >= sizeof(fdp->strbuf))
		len = sizeof(fdp->strbuf) - 1;
	if (p && len)
		memcpy(fdp->strbuf, p, len);
	fdp->strbuf[len] = '\0';
	return fdp->strbuf;
}

static inline const char *get_file_path(int fd)
{
	mol_fd_t *fdp = mol_fds[fd];
	if (mol_lookup_xt(fdp->ih, "get-path", &fdp->get_path_xt))
		return NULL;
	call_package(fdp->get_path_xt, fdp->ih);
	return mol_pop_str(fdp);
}

static inline const char *get_volume_name(int fd)
{
	mol_fd_t *fdp = mol_fds[fd];
	if (mol_lookup_xt(fdp->ih, "volume-name", &fdp->volume_name_xt))
		return NULL;
	call_package(fdp->volume_name_xt, fdp->ih);
	return mol_pop_str(fdp);
}

static inline const char *get_fstype(int fd)
{
	mol_fd_t *fdp = mol_fds[fd];
	if (mol_lookup_xt(fdp->ih, "get-fstype", &fdp->get_fstype_xt))
		return NULL;
	call_package(fdp->get_fstype_xt, fdp->ih);
	return mol_pop_str(fdp);
}

#endif /* _H_MOL_DISKIO */
