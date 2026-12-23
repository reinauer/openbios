# x86 architecture build rules

FORTH_INCDIRS += $(SRCDIR)/arch/x86

OPENBIOS_X86_DICT_SRCS := \
	arch/x86/cpu.fs \
	arch/x86/init.fs

$(eval $(call add-dict,openbios-x86,openbios,$(OPENBIOS_X86_DICT_SRCS)))

x86-y := \
	openbios.o \
	exception.o \
	console.o \
	lib.o \
	boot.o \
	context.o \
	linux_load.o \
	segment.o \
	sys_info.o \
	entry.o

x86-$(CONFIG_XBOX) += \
	xbox/console.o \
	xbox/methods.o

X86_OBJS := $(addprefix $(ODIR)/target/arch/x86/,$(x86-y))

$(eval $(call add-target-lib,x86,$(X86_OBJS)))

X86_LIBS := \
	$(ODIR)/libx86.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a \
	$(ODIR)/liblibc.a

ifeq ($(CONFIG_IMAGE_ELF_MULTIBOOT),y)
$(ODIR)/openbios.multiboot: $(ODIR)/target/arch/x86/multiboot.o $(X86_LIBS) $(ODIR)/libgcc.a
	$(call quiet-command,$(LD) --warn-common -N -T $(SRCDIR)/arch/x86/ldscript -o $@.nostrip $(ODIR)/target/arch/x86/multiboot.o --whole-archive $(X86_LIBS) --no-whole-archive $(ODIR)/libgcc.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-multiboot.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios.multiboot
endif

ifeq ($(CONFIG_IMAGE_ELF),y)
$(ODIR)/openbios-plain.elf: $(ODIR)/target/arch/x86/plainboot.o $(X86_LIBS) $(ODIR)/libgcc.a
	$(call quiet-command,$(LD) --warn-common -N -T $(SRCDIR)/arch/x86/ldscript -o $@.nostrip $(ODIR)/target/arch/x86/plainboot.o --whole-archive $(X86_LIBS) --no-whole-archive $(ODIR)/libgcc.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-plain.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-plain.elf
endif

ifeq ($(CONFIG_IMAGE_ELF_EMBEDDED),y)
$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-x86.dict $(ODIR)/forthstrap
	$(call quiet-command,$(ODIR)/forthstrap -x -D $@ -d $< </dev/null,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/libopenbios/builtin_dict.o: $(ODIR)/target/include/static-dict.h

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/libopenbios/builtin_dict.o $(X86_LIBS) $(ODIR)/libgcc.a
	$(call quiet-command,$(LD) --warn-common -N -T $(SRCDIR)/arch/x86/ldscript -o $@.nostrip $(ODIR)/target/libopenbios/builtin_dict.o --whole-archive $(X86_LIBS) --no-whole-archive $(ODIR)/libgcc.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(STRIP) $@.nostrip -o $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf
endif
