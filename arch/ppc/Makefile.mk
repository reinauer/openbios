# PowerPC architecture and board build rules

ifeq ($(CONFIG_QEMU),y)

FORTH_INCDIRS += $(SRCDIR)/arch/ppc $(SRCDIR)/arch/ppc/boards/qemu

OPENBIOS_QEMU_DICT_SRCS := \
	arch/ppc/ppc.fs \
	arch/ppc/boards/qemu/tree.fs \
	arch/ppc/boards/qemu/qemu.fs

$(eval $(call add-dict,openbios-qemu,openbios,$(OPENBIOS_QEMU_DICT_SRCS)))

$(ODIR)/target/include/qemu-dict.h: $(ODIR)/openbios-qemu.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/arch/ppc/kernel.o: $(ODIR)/target/include/qemu-dict.h
$(ODIR)/target/arch/ppc/%.o: EXTRA_CFLAGS := -I$(SRCDIR)/arch/ppc

QEMU_LIB_OBJS := \
	$(ODIR)/target/arch/ppc/ofmem.o \
	$(ODIR)/target/arch/ppc/arch.o \
	$(ODIR)/target/arch/ppc/kernel.o \
	$(ODIR)/target/arch/ppc/boards/qemu/init.o

$(eval $(call add-target-lib,qemu,$(QEMU_LIB_OBJS)))

OPENBIOS_QEMU_OBJS := \
	$(ODIR)/target/arch/ppc/start.o \
	$(ODIR)/target/arch/ppc/switch.o \
	$(ODIR)/target/arch/ppc/context.o \
	$(ODIR)/target/arch/ppc/timebase.o

OPENBIOS_QEMU_LIBS := \
	$(ODIR)/libqemu.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

$(ODIR)/openbios-qemu.elf: $(OPENBIOS_QEMU_OBJS) $(OPENBIOS_QEMU_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common -z noexecstack -N -T $(SRCDIR)/arch/$(ARCH)/boards/qemu/ldscript -o $@.nostrip $(OPENBIOS_QEMU_OBJS) --whole-archive $(OPENBIOS_QEMU_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-qemu.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-qemu.elf

endif
