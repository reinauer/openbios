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

typedef int (*gui_mainloop_fn)(void (*forth_entry)(void *), void *arg);
typedef void (*gui_set_color_fn)(uint8_t index, uint8_t r, uint8_t g, uint8_t b);
typedef int (*gui_poll_key_fn)(void);

void register_gui_mainloop(gui_mainloop_fn fn);
int has_gui_mainloop(void);
int run_gui_mainloop(void (*forth_entry)(void *), void *arg);

void register_gui_color_cb(gui_set_color_fn fn);
void gui_set_color(uint8_t index, uint8_t r, uint8_t g, uint8_t b);

void register_gui_key_cb(gui_poll_key_fn fn);
int gui_poll_key(void);

#endif
