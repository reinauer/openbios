# SPARC32 architecture build rules

FORTH_INCDIRS += $(SRCDIR)/arch/sparc32

OPENBIOS_SPARC32_DICT_SRCS := \
	arch/sparc32/cpu.fs \
	arch/sparc32/bus.fs \
	arch/sparc32/tree.fs \
	arch/sparc32/init.fs \
	arch/common/sparc.fs \
	arch/sparc32/platform.fs

$(eval $(call add-dict,openbios-sparc32,openbios,$(OPENBIOS_SPARC32_DICT_SRCS)))

SPARC32_OBJS := \
	$(ODIR)/target/arch/sparc32/openbios.o \
	$(ODIR)/target/arch/sparc32/common.o \
	$(ODIR)/target/arch/sparc32/mmu-srmmu.o \
	$(ODIR)/target/arch/sparc32/iommu.o \
	$(ODIR)/target/arch/sparc32/console.o \
	$(ODIR)/target/arch/sparc32/lib.o \
	$(ODIR)/target/arch/sparc32/boot.o \
	$(ODIR)/target/arch/sparc32/context.o \
	$(ODIR)/target/arch/sparc32/switch.o \
	$(ODIR)/target/arch/sparc32/udiv.o \
	$(ODIR)/target/arch/sparc32/sys_info.o \
	$(ODIR)/target/arch/sparc32/ofmem_sparc32.o \
	$(ODIR)/target/arch/sparc32/romvec.o \
	$(ODIR)/target/arch/sparc32/call-romvec.o \
	$(ODIR)/target/arch/sparc32/entry.o \
	$(ODIR)/target/arch/sparc32/vectors.o

$(eval $(call add-target-lib,sparc32,$(SPARC32_OBJS)))

ifeq ($(CONFIG_IMAGE_ELF_EMBEDDED),y)

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-sparc32.vtf $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h

SPARC32_LIBS := \
	$(ODIR)/libsparc32.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/lib/builtin_dict.o $(SPARC32_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common -N -T $(SRCDIR)/arch/sparc32/ldscript -o $@.nostrip $(ODIR)/target/lib/builtin_dict.o --whole-archive $(SPARC32_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf

endif
