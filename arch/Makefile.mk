# Architecture dispatch

ifeq ($(CONFIG_PPC),y)
include $(SRCDIR)/arch/ppc/Makefile.mk
endif
ifeq ($(CONFIG_SPARC32),y)
include $(SRCDIR)/arch/sparc32/Makefile.mk
endif
ifeq ($(CONFIG_SPARC64),y)
include $(SRCDIR)/arch/sparc64/Makefile.mk
endif
ifeq ($(CONFIG_X86),y)
include $(SRCDIR)/arch/x86/Makefile.mk
endif
ifeq ($(CONFIG_AMD64),y)
include $(SRCDIR)/arch/amd64/Makefile.mk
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
