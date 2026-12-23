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
ifeq ($(CONFIG_HOST_UNIX),y)
include $(SRCDIR)/arch/unix/Makefile.mk
endif
