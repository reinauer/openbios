# AMD64 architecture build rules (reuses shared x86 init.fs)

FORTH_INCDIRS += $(SRCDIR)/arch/amd64 $(SRCDIR)/arch/x86

OPENBIOS_AMD64_DICT_SRCS := \
	arch/amd64/cpu.fs \
	arch/x86/init.fs

$(eval $(call add-dict,openbios-amd64,openbios,$(OPENBIOS_AMD64_DICT_SRCS)))
