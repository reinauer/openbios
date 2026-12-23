/*
 *
 */
#undef BOOTSTRAP
#include "config.h"
#include "libopenbios/bindings.h"
#include "libc/vsprintf.h"
#include "libopenbios/initprogram.h"
#include "libopenbios/sys_info.h"
#include "boot.h"

uint64_t kernel_image;
uint64_t kernel_size;
uint64_t initrd_image;
uint64_t initrd_size;
uint64_t qemu_cmdline;
uint64_t cmdline_size;
char *boot_device;

extern int sparc64_of_client_interface( int *params );

/* ( path len -- path len ) */

void boot(void)
{
	/* Boot preloaded kernel */
	if (kernel_size) {
		void (*entry)(unsigned long p1, unsigned long p2, unsigned long p3,
		              unsigned long p4, unsigned long p5);

		printk("[sparc64] Kernel already loaded\n");
		entry = (void *)(unsigned long)(IMAGE_VIRT_ADDR + 0x4000);
		entry(0, 0, 0, 0, (unsigned long)&sparc64_of_client_interface);
	}
}
