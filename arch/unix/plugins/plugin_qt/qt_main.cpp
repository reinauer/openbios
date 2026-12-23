/* tag: openbios qt6 plugin entrypoint
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <atomic>
#include <cstdint>
#include <cstdio>

extern "C" {
#include <pthread.h>
#include <unistd.h>
#include "arch/unix/plugins.h"
#include "arch/unix/plugin_pci.h"
}
#include "plugin_qt.h"
#include "pciconfig.h"
#include "fcode.h"

#define DEBUG

std::atomic<unsigned char *> fb{nullptr};
std::atomic<int> gui_running{0};

static char plugin_qt_arg0[] = "plugin_qt";
static char *plugin_qt_argv[] = { plugin_qt_arg0, nullptr };
static int plugin_qt_argc = 1;

static void *gui_thread(void *ptr)
{
	(void)ptr;

	QApplication app(plugin_qt_argc, plugin_qt_argv);
	FrameBufferWidget widget;

	widget.show();
	fb.store(widget.getFrameBuffer());

	gui_running.store(1);
	app.exec();
	gui_running.store(0);

	return nullptr;
}

extern "C" {

int plugin_qt_init(void);
int plugin_qt_init(void)
{
	pthread_t mythread;
	uintptr_t fb_addr;
	uintptr_t rom_addr;

#ifdef DEBUG
	std::printf("Initializing \"framebuffer\" plugin...");
#endif
	if (pthread_create(&mythread, nullptr, gui_thread, nullptr) != 0)
		return -1;

	while (!fb.load())
		usleep(20);

	fb_addr = reinterpret_cast<uintptr_t>(fb.load());
	rom_addr = reinterpret_cast<uintptr_t>(qt_fcode);

	/* Update PCI config space BAR0 with the framebuffer address */
	*(uint32_t *)(pci_config_space + 0x10) = static_cast<uint32_t>(fb_addr & 0xffffffffu);
#if UINTPTR_MAX > 0xffffffffu
	*(uint32_t *)(pci_config_space + 0x14) = static_cast<uint32_t>(fb_addr >> 32);
#else
	*(uint32_t *)(pci_config_space + 0x14) = 0;
#endif

	/* Store FCode ROM pointer in PCI ROM BAR slot */
	*(uint32_t *)(pci_config_space + 0x30) = static_cast<uint32_t>(rom_addr & 0xffffffffu);
#if UINTPTR_MAX > 0xffffffffu
	*(uint32_t *)(pci_config_space + 0x34) = static_cast<uint32_t>(rom_addr >> 32);
#else
	*(uint32_t *)(pci_config_space + 0x34) = 0;
#endif

	pci_register_device(0, 2, 0, pci_config_space);

#ifdef DEBUG
	std::printf("done.\n");
#endif
	return 0;
}

PLUGIN_AUTHOR("Stefan Reinauer <stefan.reinauer@coreboot.org>")
PLUGIN_DESCRIPTION("Qt 6 GUI plugin emulating framebuffer device")
PLUGIN_LICENSE("GPL v2")
PLUGIN_DEPENDENCIES("pci")

}
