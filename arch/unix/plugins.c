/* tag: plugin interface for openbios forth kernel
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include "sysinclude.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <dlfcn.h>

#include "arch/unix/plugins.h"

const char *plugindir = "/usr/share/OpenBIOS/plugins";
#define PATHSIZE 512

#ifdef __APPLE__
#define PLUGIN_EXT ".dylib"
#else
#define PLUGIN_EXT ".so"
#endif

#define CONFIG_DEBUG_PLUGINS

typedef struct iorange iorange_t;
struct iorange {
	const char *name;
	unsigned int start;
	unsigned int end;
	io_ops_t *ops;
	iorange_t *next;
};

static iorange_t *ioranges = NULL;

typedef struct plugin plugin_t;
struct plugin {
	const char *name;
	plugin_t *next;
};

static plugin_t *plugins = NULL;
static gui_mainloop_fn registered_gui_mainloop = NULL;
static gui_set_color_fn registered_gui_color_cb = NULL;
static gui_poll_key_fn registered_gui_key_cb = NULL;

void register_gui_mainloop(gui_mainloop_fn fn)
{
	registered_gui_mainloop = fn;
}

int has_gui_mainloop(void)
{
	return registered_gui_mainloop != NULL;
}

int run_gui_mainloop(void (*forth_entry)(void *), void *arg)
{
	if (registered_gui_mainloop)
		return registered_gui_mainloop(forth_entry, arg);
	forth_entry(arg);
	return 0;
}

void register_gui_color_cb(gui_set_color_fn fn)
{
	registered_gui_color_cb = fn;
}

void gui_set_color(uint8_t index, uint8_t r, uint8_t g, uint8_t b)
{
	if (registered_gui_color_cb)
		registered_gui_color_cb(index, r, g, b);
}

void register_gui_key_cb(gui_poll_key_fn fn)
{
	registered_gui_key_cb = fn;
}

int gui_poll_key(void)
{
	if (registered_gui_key_cb)
		return registered_gui_key_cb();
	return -1;
}

io_ops_t *find_iorange(uint32_t reg)
{
	iorange_t *range = ioranges;
	while (range) {
		if (range->start <= reg && range->end >= reg)
			return range->ops;
		range = range->next;
	}
	return NULL;
}

int register_iorange(const char *name, io_ops_t *ops, unsigned int rstart,
		     unsigned int rend)
{
	iorange_t *newrange;

	/* intersection check */
	newrange = ioranges;
	while (newrange) {
		int fail = 0;
		/* new section swallows old section */
		if (newrange->start >= rstart && newrange->end <= rend)
			fail = -1;
		/* new section start or end point are within range */
		if (newrange->start <= rstart && newrange->end >= rstart)
			fail = -1;
		if (newrange->start <= rend && newrange->end >= rend)
			fail = -1;
		if (fail) {
			printf("Error: overlapping IO regions: %s and %s\n",
			       newrange->name, name);
			return -1;
		}
		newrange = newrange->next;
	}

	newrange = malloc(sizeof(iorange_t));
	if (!newrange)
		return -1;

	newrange->name = name;
	newrange->ops = ops;
	newrange->start = rstart;
	newrange->end = rend;
	newrange->next = ioranges;

	ioranges = newrange;

	return 0;
}

int is_loaded(const char *plugin_name)
{
	plugin_t *p = plugins;
	while (p) {
		if (!strcmp(plugin_name, p->name))
			return -1;
		p = p->next;
	}
	return 0;
}

int load_plugin(const char *plugin_name)
{
	void *handle;
	const char *error;
	char path[PATHSIZE];
	char sym[PATHSIZE];
	int (*init_plugin)(void) = NULL;
	const char **deps;
	const char **plugin_info;
	plugin_t *p;

	if (is_loaded(plugin_name)) {
		printf("Plugin %s already loaded.\n", plugin_name);
		return 0;
	}

	snprintf(path, sizeof(path), "%s/plugin_%s%s",
		 plugindir, plugin_name, PLUGIN_EXT);
	handle = dlopen(path, RTLD_LAZY | RTLD_GLOBAL);
	if (!handle) {
		snprintf(path, sizeof(path), "%s/libplugin_%s%s",
			 plugindir, plugin_name, PLUGIN_EXT);
		handle = dlopen(path, RTLD_LAZY | RTLD_GLOBAL);
	}
#ifdef __APPLE__
	if (!handle) {
		snprintf(path, sizeof(path), "%s/plugin_%s.so",
			 plugindir, plugin_name);
		handle = dlopen(path, RTLD_LAZY | RTLD_GLOBAL);
	}
#endif
	if (!handle) {
		error = dlerror();
		printf("Error: Could not open plugin \"%s\": %s\n",
		       plugin_name, error ? error : "unknown error");
		exit(1);
	}

#ifdef CONFIG_DEBUG_PLUGINS
	dlerror();
	plugin_info = (const char **)dlsym(handle, "plugin_author");
	if (dlerror() == NULL && plugin_info)
		printf("Plugin %s author:  %s\n", plugin_name, *plugin_info);
	dlerror();
	plugin_info = (const char **)dlsym(handle, "plugin_license");
	if (dlerror() == NULL && plugin_info)
		printf("Plugin %s license: %s\n", plugin_name, *plugin_info);
	dlerror();
	plugin_info = (const char **)dlsym(handle, "plugin_description");
	if (dlerror() == NULL && plugin_info)
		printf("Plugin %s descr.: %s\n", plugin_name, *plugin_info);
#endif

	p = malloc(sizeof(plugin_t));
	if (!p)
		exit(1);
	p->next = plugins;
	p->name = plugin_name;
	plugins = p;

	dlerror();
	deps = (const char **)dlsym(handle, "plugin_deps");
	if (dlerror() != NULL)
		deps = NULL;

	snprintf(sym, sizeof(sym), "plugin_%s_init", plugin_name);
	dlerror();
	*(void **)(&init_plugin) = dlsym(handle, sym);
	if ((error = dlerror()) != NULL || !init_plugin) {
		printf("error: %s\n", error ? error : "missing init symbol");
		exit(1);
	}

	if (deps) {
		int i = 0;
		const char *walk = deps[0];
#ifdef CONFIG_DEBUG_PLUGINS
		printf("\nPlugin %s dependencies:", plugin_name);
#endif
		while (walk) {
			printf(" %s", walk);
			if (!is_loaded(walk)) {
#ifdef CONFIG_DEBUG_PLUGINS
				printf("(loading)\n");
#endif
				load_plugin(walk);
			} else {
#ifdef CONFIG_DEBUG_PLUGINS
				printf("(loaded)");
#endif
			}
			walk = deps[++i];
		}
	}

	printf("\n");
	return init_plugin();
}
