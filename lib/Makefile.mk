# Shared OpenBIOS C core library, minimal libc, and compiler runtime helpers

lib-y := \
	bindings.o \
	client.o \
	console.o \
	ctype.o \
	fcode_modules.o \
	hooks.o \
	init.o \
	ipchecksum.o \
	misc.o \
	string.o \
	vsprintf.o

lib-$(CONFIG_DRIVER_FW_CFG) += fw_cfg.o
lib-$(CONFIG_OFMEM)         += ofmem_common.o
ifneq ($(filter y,$(CONFIG_ARM) $(CONFIG_ARM64) $(CONFIG_RISCV64)),)
lib-$(if $(CONFIG_HOST_UNIX),,y) += fdt.o startup.o
endif
ifeq ($(CONFIG_HOST_UNIX),)
lib-y                       += elf_info.o heap.o memmap.o runtime.o
lib-$(CONFIG_COREBOOT)      += coreboot_info.o
lib-$(CONFIG_EFI)           += $(addprefix efi/,boottime.o bridge.o console.o disk.o file.o image.o memory.o)
lib-$(CONFIG_EFI)           += efi/enter_$(ARCH).o
endif

LIBOPENBIOS_OBJS := $(addprefix $(ODIR)/target/lib/,$(lib-y))

$(eval $(call add-target-lib,openbios,$(LIBOPENBIOS_OBJS)))

OPENBIOS_DICT_SRCS += \
	lib/clib.fs \
	lib/helpers.fs

# Freestanding compiler runtime helpers (linked after --no-whole-archive)

rt-y := \
	__udivdi3.o \
	__udivmoddi4.o \
	__umoddi3.o

rt-$(CONFIG_PPC) += crtsavres.o

rt-ti := \
	__udivti3.o \
	__udivmodti4.o \
	__umodti3.o \
	multi3.o

rt-$(CONFIG_SPARC64) += $(rt-ti)
rt-$(CONFIG_RISCV64) += $(rt-ti)
rt-$(CONFIG_ARM64)   += $(rt-ti)

RT_OBJS := $(addprefix $(ODIR)/target/lib/rt/,$(rt-y))

$(eval $(call add-target-lib,rt,$(RT_OBJS)))
