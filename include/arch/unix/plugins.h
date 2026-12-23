#ifndef __PLUGINS_H
#define __PLUGINS_H

#include <stdint.h>

struct io_ops {
	uint8_t  (*inb)(uint32_t reg);
	uint16_t (*inw)(uint32_t reg);
	uint32_t (*inl)(uint32_t reg);
	void (*outb)(uint32_t reg, uint8_t val);
	void (*outw)(uint32_t reg, uint16_t val);
	void (*outl)(uint32_t reg, uint32_t val);
};
typedef struct io_ops io_ops_t;

extern const char *plugindir;

#define PLUGIN_DEPENDENCIES(x...) const char *plugin_deps[] = { x, NULL };
#define PLUGIN_AUTHOR(author)     const char *plugin_author = author;
#define PLUGIN_LICENSE(license)   const char *plugin_license = license;
#define PLUGIN_DESCRIPTION(desc)  const char *plugin_description = desc;

int register_iorange(const char *name, io_ops_t *ops,
				unsigned int rstart, unsigned int rend);
io_ops_t *find_iorange(uint32_t reg);

int load_plugin(const char *plugin_name);
int is_loaded(const char *plugin_name);

#endif
