# PowerPC (QEMU) architecture build rules

ifeq ($(CONFIG_QEMU),y)

FORTH_INCDIRS += $(SRCDIR)/arch/ppc $(SRCDIR)/arch/ppc/qemu

OPENBIOS_QEMU_DICT_SRCS := \
	arch/ppc/ppc.fs \
	arch/ppc/qemu/tree.fs \
	arch/ppc/qemu/qemu.fs

$(eval $(call add-dict,openbios-qemu,openbios,$(OPENBIOS_QEMU_DICT_SRCS)))

$(ODIR)/target/include/qemu-dict.h: $(ODIR)/openbios-qemu.dict $(ODIR)/forthstrap
	$(call quiet-command,$(ODIR)/forthstrap -x -D $@ -d $< </dev/null,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/arch/ppc/qemu/kernel.o: $(ODIR)/target/include/qemu-dict.h
$(ODIR)/target/arch/ppc/qemu/%.o: EXTRA_CFLAGS := -I$(SRCDIR)/arch/ppc

QEMU_LIB_OBJS := \
	$(ODIR)/target/arch/ppc/qemu/ofmem.o \
	$(ODIR)/target/arch/ppc/qemu/qemu.o \
	$(ODIR)/target/arch/ppc/qemu/init.o \
	$(ODIR)/target/arch/ppc/qemu/kernel.o \
	$(ODIR)/target/arch/ppc/qemu/main.o \
	$(ODIR)/target/arch/ppc/qemu/methods.o \
	$(ODIR)/target/arch/ppc/qemu/vfd.o \
	$(ODIR)/target/arch/ppc/qemu/console.o

$(eval $(call add-target-lib,qemu,$(QEMU_LIB_OBJS)))

OPENBIOS_QEMU_OBJS := \
	$(ODIR)/target/arch/ppc/qemu/start.o \
	$(ODIR)/target/arch/ppc/qemu/switch.o \
	$(ODIR)/target/arch/ppc/qemu/context.o \
	$(ODIR)/target/arch/ppc/timebase.o

OPENBIOS_QEMU_LIBS := \
	$(ODIR)/libqemu.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a \
	$(ODIR)/liblibc.a

$(ODIR)/openbios-qemu.elf: $(OPENBIOS_QEMU_OBJS) $(OPENBIOS_QEMU_LIBS) $(ODIR)/libgcc.a
	$(call quiet-command,$(LD) --warn-common -z noexecstack -N -T $(SRCDIR)/arch/$(ARCH)/qemu/ldscript -o $@.nostrip $(OPENBIOS_QEMU_OBJS) --whole-archive $(OPENBIOS_QEMU_LIBS) --no-whole-archive $(ODIR)/libgcc.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-qemu.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-qemu.elf

endif
