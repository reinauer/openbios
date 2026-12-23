/* tag: openbios qt6 plugin entrypoint
 *
 * Runs QApplication on the process main thread (required by macOS Cocoa
 * and clean on Linux/X11/Wayland) while running the Forth engine on a
 * dedicated worker thread.
 *
 * Copyright (C) 2003-2026 Stefan Reinauer
 *
 * See the file "COPYING" for further information about
 * the copyright and warranty status of this work.
 */

#include <QMetaObject>
#include <atomic>
#include <cstdint>
#include <cstdio>
#include <cstring>

extern "C" {
#include <pthread.h>
#include <unistd.h>
#include "arch/unix/plugins.h"
#include "arch/unix/plugin_pci.h"
extern volatile int interruptforth;
}
#include "plugin_qt.h"
#include "pciconfig.h"
#include "fcode.h"

#define DEBUG

std::atomic<int> gui_running{0};

static unsigned char fb_mem[FrameBufferWidget::kWidth * FrameBufferWidget::kHeight];

static char plugin_qt_arg0[] = "openbios-unix";
static char *plugin_qt_argv[] = { plugin_qt_arg0, nullptr };
static int plugin_qt_argc = 1;

struct forth_worker_args {
	void (*entry)(void *);
	void *arg;
	QApplication *app;
};

static void *forth_worker_thread(void *ptr)
{
	auto *wa = static_cast<forth_worker_args *>(ptr);
	wa->entry(wa->arg);
	QMetaObject::invokeMethod(wa->app, "quit", Qt::QueuedConnection);
	return nullptr;
}

static int qt_gui_mainloop(void (*forth_entry)(void *), void *arg)
{
	QApplication app(plugin_qt_argc, plugin_qt_argv);
	FrameBufferWidget widget(fb_mem);

	widget.show();
	widget.raise();
	widget.activateWindow();
	widget.setFocus();
	gui_running.store(1);

	forth_worker_args wa{ forth_entry, arg, &app };
	pthread_t worker;
	bool started = (pthread_create(&worker, nullptr, forth_worker_thread, &wa) == 0);

	int rc = app.exec();
	gui_running.store(0);
	interruptforth = 1;

	if (started)
		pthread_join(worker, nullptr);

	return rc;
}

extern "C" {

int plugin_qt_init(void);
int plugin_qt_init(void)
{
	uintptr_t fb_addr;
	uintptr_t rom_addr;

#ifdef DEBUG
	std::printf("Initializing \"framebuffer\" plugin...");
#endif
	std::memset(fb_mem, 0, sizeof(fb_mem));
	fb_addr = reinterpret_cast<uintptr_t>(fb_mem);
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
	register_gui_mainloop(qt_gui_mainloop);
	register_gui_color_cb(plugin_qt_set_palette_entry);
	register_gui_key_cb(plugin_qt_poll_key);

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
