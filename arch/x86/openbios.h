/*
 *   Creation Date: <2004/01/15 16:14:05 samuel>
 *   Time-stamp: <2004/01/15 16:14:05 samuel>
 *
 *	<openbios.h>
 *
 *
 *
 *   Copyright (C) 2004 Samuel Rydh (samuel@ibrium.se)
 *
 *   This program is free software; you can redistribute it and/or
 *   modify it under the terms of the GNU General Public License
 *   version 2
 *
 */

#ifndef _H_OPENBIOS
#define _H_OPENBIOS

int openbios(void);

/* entry.S */
void init_exceptions(void);

struct sys_info;
void collect_sys_info(struct sys_info *info);
void x86_hwinfo_dt_init(const struct sys_info *info);

#endif   /* _H_OPENBIOS */
