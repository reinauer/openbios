# Core OpenBIOS Forth dictionaries and binary ROM assets

BOOTSTRAP_DICT_SRCS := forth/bootstrap/start.fs

# Preserve exact Forth load order across subdirectories
OPENBIOS_DICT_SRCS := \
	forth/lib/rstack.fs \
	forth/lib/vocabulary.fs \
	forth/lib/string.fs \
	forth/lib/preprocessor.fs \
	forth/lib/preinclude.fs \
	forth/lib/creation.fs \
	forth/lib/split.fs \
	forth/lib/lists.fs \
	forth/lib/64bit.fs \
	forth/lib/locals.fs \
	forth/device/structures.fs \
	forth/device/fcode.fs \
	forth/device/property.fs \
	forth/device/device.fs \
	forth/device/package.fs \
	forth/device/other.fs \
	forth/device/pathres.fs \
	forth/device/preof.fs \
	forth/device/font.fs \
	forth/device/logo.fs \
	forth/device/display.fs \
	forth/device/terminal.fs \
	forth/device/extra.fs \
	forth/device/feval.fs \
	forth/device/table.fs \
	forth/device/tree.fs \
	forth/device/mmu.fs \
	forth/device/builtin.fs \
	forth/debugging/client.fs

ifeq ($(CONFIG_PPC),y)
OPENBIOS_DICT_SRCS += forth/debugging/dis-ppc.fs
endif
ifeq ($(or $(CONFIG_SPARC32),$(CONFIG_SPARC64)),y)
OPENBIOS_DICT_SRCS += forth/debugging/dis-sparc.fs
endif
ifeq ($(CONFIG_X86),y)
OPENBIOS_DICT_SRCS += forth/debugging/dis-x86.fs
endif

OPENBIOS_DICT_SRCS += \
	forth/debugging/fcode.fs \
	forth/debugging/firmware.fs \
	forth/debugging/see.fs \
	forth/admin/devices.fs \
	forth/admin/hotplug.fs \
	forth/admin/listdevs.fs \
	forth/admin/nvram.fs \
	forth/admin/callback.fs \
	forth/admin/help.fs \
	forth/admin/iocontrol.fs \
	forth/admin/banner.fs \
	forth/admin/reset.fs \
	forth/admin/power.fs \
	forth/admin/script.fs \
	forth/admin/security.fs \
	forth/admin/selftest.fs \
	forth/admin/userboot.fs \
	forth/admin/wifi.fs \
	forth/admin/audio.fs \
	forth/admin/brightness.fs \
	forth/util/util.fs \
	forth/util/pci.fs \
	forth/packages/packages.fs \
	forth/packages/init.fs \
	forth/packages/terminal-emulator.fs

ifeq ($(CONFIG_OBP_TFTP),y)
OPENBIOS_DICT_SRCS += forth/packages/obp-tftp.fs
endif

OPENBIOS_DICT_SRCS += \
	forth/system/main.fs \
	forth/system/ciface.fs \
	forth/system/preopen.fs \
	forth/system/memmap.fs \
	forth/system/load-base.fs \
	forth/system/efi.fs

# Embedded binary ROM assets (.rodata)
$(eval $(call add-romasset,forth/device/font_8x8.bin,romfont-8x8))
$(eval $(call add-romasset,forth/device/font_8x16.bin,romfont-8x16))
$(eval $(call add-romasset,forth/device/font_10x20.bin,romfont-10x20))
$(eval $(call add-romasset,forth/device/font_12x24.bin,romfont-12x24))
$(eval $(call add-romasset,forth/device/font_14x28.bin,romfont-14x28))
$(eval $(call add-romasset,forth/device/font_16x32.bin,romfont-16x32))
$(eval $(call add-romasset,forth/device/logo-color.bin,romlogo-color))
