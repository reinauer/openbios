# SPARC64 architecture build rules

FORTH_INCDIRS += $(SRCDIR)/arch/sparc64

OPENBIOS_SPARC64_DICT_SRCS := \
	arch/sparc64/cpu.fs \
	arch/sparc64/tree.fs \
	arch/sparc64/init.fs \
	arch/common/sparc.fs \
	arch/sparc64/platform.fs

$(eval $(call add-dict,openbios-sparc64,openbios,$(OPENBIOS_SPARC64_DICT_SRCS)))

SPARC64_OBJS := \
	$(ODIR)/target/arch/sparc64/openbios.o \
	$(ODIR)/target/arch/sparc64/console.o \
	$(ODIR)/target/arch/sparc64/lib.o \
	$(ODIR)/target/arch/sparc64/boot.o \
	$(ODIR)/target/arch/sparc64/context.o \
	$(ODIR)/target/arch/sparc64/switch.o \
	$(ODIR)/target/arch/sparc64/sys_info.o \
	$(ODIR)/target/arch/sparc64/ofmem_sparc64.o \
	$(ODIR)/target/arch/sparc64/entry.o \
	$(ODIR)/target/arch/sparc64/vectors.o \
	$(ODIR)/target/arch/sparc64/call-client.o

$(eval $(call add-target-lib,sparc64,$(SPARC64_OBJS)))

ifeq ($(CONFIG_IMAGE_ELF_EMBEDDED),y)

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-sparc64.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h

SPARC64_LIBS := \
	$(ODIR)/libsparc64.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/lib/builtin_dict.o $(SPARC64_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common -N -T $(SRCDIR)/arch/sparc64/ldscript -o $@.nostrip $(ODIR)/target/lib/builtin_dict.o --whole-archive $(SPARC64_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf

endif
