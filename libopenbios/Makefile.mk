# Shared OpenBIOS C core library and Forth bindings

libopenbios-y := \
	bindings.o \
	client.o \
	console.o \
	elf_info.o \
	fcode_modules.o \
	init.o \
	ipchecksum.o

libopenbios-$(CONFIG_DRIVER_FW_CFG) += fw_cfg.o
libopenbios-$(CONFIG_LINUXBIOS)     += linuxbios_info.o
libopenbios-$(CONFIG_OFMEM)         += ofmem_common.o
ifeq ($(CONFIG_HOST_UNIX),)
libopenbios-y                       += heap.o
endif

LIBOPENBIOS_OBJS := $(addprefix $(ODIR)/target/libopenbios/,$(libopenbios-y))

$(eval $(call add-target-lib,openbios,$(LIBOPENBIOS_OBJS)))

OPENBIOS_DICT_SRCS += \
	libopenbios/clib.fs \
	libopenbios/helpers.fs
