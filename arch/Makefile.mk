# Architecture dispatch

ifeq ($(CONFIG_OF_HYPE),y)
HYPE_ARCH := $(if $(CONFIG_AMD64),x86,$(ARCH))
INCLUDES += -I$(SRCDIR)/arch/$(HYPE_ARCH)/hype
HYPE_FS := hypervisor/hype.fs
HYPE_OBJS := $(addprefix $(ODIR)/target/hypervisor/,core.o domain.o view.o \
	channel.o control.o memory.o scheduler.o virtio/mmio.o virtio/block.o \
	virtio/net.o virtio/console.o)
ifneq ($(CONFIG_AMD64),y)
include $(SRCDIR)/hypervisor/guest.mk
HYPE_OBJS += $(ODIR)/target/hypervisor/hostio.o $(ODIR)/target/hypervisor/native.o \
	$(ODIR)/target/arch/$(ARCH)/hype/backend.o \
	$(ODIR)/target/arch/$(ARCH)/hype/entry.o
endif
endif

ifeq ($(CONFIG_HYPE_SERIAL),y)
include $(SRCDIR)/hypervisor/serial.mk
else
ifeq ($(CONFIG_PPC),y)
include $(SRCDIR)/arch/ppc/Makefile.mk
endif
ifeq ($(CONFIG_SPARC32),y)
include $(SRCDIR)/arch/sparc32/Makefile.mk
endif
ifeq ($(CONFIG_SPARC64),y)
include $(SRCDIR)/arch/sparc64/Makefile.mk
endif
endif
ifeq ($(CONFIG_X86),y)
include $(SRCDIR)/arch/x86/Makefile.mk
endif
ifeq ($(CONFIG_RISCV64),y)
include $(SRCDIR)/arch/riscv64/Makefile.mk
endif
ifeq ($(CONFIG_ARM64),y)
ifneq ($(CONFIG_HOST_UNIX),y)
include $(SRCDIR)/arch/arm64/Makefile.mk
endif
endif
ifeq ($(CONFIG_ARM),y)
ifneq ($(CONFIG_HOST_UNIX),y)
include $(SRCDIR)/arch/arm/Makefile.mk
endif
endif
ifeq ($(CONFIG_HOST_UNIX),y)
include $(SRCDIR)/arch/unix/Makefile.mk
endif
