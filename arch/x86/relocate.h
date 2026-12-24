#ifndef X86_RELOCATE_H
#define X86_RELOCATE_H

struct sys_info;

unsigned long relocate_target(const struct sys_info *info,
			      unsigned long prog_addr, unsigned long prog_size);

/* 32-bit only: move the image and hide the new address behind segments */
void relocate_image(const struct sys_info *info);

#endif
