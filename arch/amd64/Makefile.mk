# AMD64 architecture build rules

FORTH_INCDIRS += $(SRCDIR)/arch/amd64

OPENBIOS_AMD64_DICT_SRCS := \
	arch/amd64/cpu.fs \
	arch/amd64/init.fs

$(eval $(call add-dict,openbios-amd64,openbios,$(OPENBIOS_AMD64_DICT_SRCS)))
