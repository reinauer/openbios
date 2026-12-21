/*
 *
 */
#undef BOOTSTRAP
#include "config.h"
#include "libopenbios/bindings.h"
#include "libopenbios/initprogram.h"
#include "arch/common/nvram.h"

void boot(void);
void *load_elf(char *spec);

void
*load_elf(char *spec)
{
	return NULL;
}

void
boot( void )
{
	char *path;
	void *entry;

        /* Copy the incoming path */
        fword("2dup");
        path = pop_fstr_copy();

	if(!path) {
		printk("[unix] Booting default not supported.\n");
		return;
	}
	printk("[unix] Booting '%s'\n",path);
	entry=load_elf(path);
	if(entry)
                printk("successfully loaded client at %llx.\n", (unsigned long long)(ucell)entry);
	else
		printk("failed.\n");
}

unsigned int
start_elf(void)
{
	return 0;
}

struct context * volatile __context;

int
arch_init_program(void)
{
	return 0;
}

void forth_fw_cfg_read_file(void);

void
forth_fw_cfg_read_file(void)
{
	return;
}
