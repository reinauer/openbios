# x86 / AMD64 architecture build rules

FORTH_INCDIRS += $(SRCDIR)/arch/x86

OPENBIOS_X86_DICT_SRCS := \
	arch/x86/cpu.fs \
	arch/x86/init.fs $(HYPE_FS)

$(eval $(call add-dict,openbios-$(ARCH),openbios,$(OPENBIOS_X86_DICT_SRCS)))

# The hosted Unix program brings its own C code
ifneq ($(CONFIG_AMD64)$(CONFIG_HOST_UNIX),yy)

x86-y := \
	openbios.o \
	clock.o \
	hwinfo.o \
	exception.o \
	console.o \
	linux_load.o \
	power.o \
	relocate.o \
	sys_info.o

ifeq ($(CONFIG_AMD64),y)
x86-y += start64.o entry64.o
x86-$(CONFIG_OF_HYPE) += hype/core.o hype/adapter.o hype/probe.o hype/mmio.o hype/pc.o \
	hype/ap.o hype/apboot.o hype/svm.o hype/vmx.o hype/entry.o
x86-$(CONFIG_EFI) += efi.o efi_entry.o efi_timer.o

# Position independent, see start64.c. Boot loaders only take ELF32 files.
X86_LDFLAGS := -pie --no-dynamic-linker -z noexecstack -z norelro \
	--no-warn-rwx-segments -N -T $(SRCDIR)/arch/x86/ldscript.amd64
X86_STRIP := $(TARGET)objcopy -S -O elf32-i386
else
x86-y += context.o segment.o entry.o

# The addresses in the image are corrected when it moves, see context.c
X86_LDFLAGS := -pie --no-dynamic-linker -z notext -z noexecstack -z norelro \
	--no-warn-rwx-segments -N -T $(SRCDIR)/arch/x86/ldscript
X86_STRIP := $(TARGET)objcopy -S
endif

X86_OBJS := $(addprefix $(ODIR)/target/arch/x86/,$(x86-y))

ifeq ($(CONFIG_OF_HYPE),y)
# Link a separate OpenBIOS payload. It shares the interpreter and drivers
# but has its own board setup, dictionary and no host virtualization code.
$(eval $(call add-dict,hype-guest,openbios,arch/x86/cpu.fs arch/x86/hype/guest.fs))
HYPE_DIR := $(ODIR)/target/arch/x86/hype
HYPE_GUEST := $(ODIR)/target/hypervisor/client.o $(HYPE_DIR)/boot.o $(HYPE_DIR)/guest.o \
	$(filter-out $(HYPE_DIR)/% %/sys_info.o,$(X86_OBJS))

$(ODIR)/target/include/hype-dict.h: $(ODIR)/hype-guest.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c guest_dict --compress -o $@ $<,"  GEN   $@")

$(HYPE_DIR)/guest.o: $(ODIR)/target/include/hype-dict.h

HYPE_GUEST += $(ODIR)/libbootstrap.a $(ODIR)/libopenbios.a
$(ODIR)/hype-guest.elf: $(HYPE_GUEST) $(ODIR)/librt.a $(SRCDIR)/arch/x86/ldscript.amd64
	$(call quiet-command,$(LD) $(X86_LDFLAGS) -e guest_entry -o $@ --whole-archive $(HYPE_GUEST) --no-whole-archive $(ODIR)/librt.a,"  LINK  $@")

$(ODIR)/hype-guest.bin: $(ODIR)/hype-guest.elf
	$(call quiet-command,$(TARGET)objcopy -O binary $< $@,"  BIN   $@")

$(ODIR)/target/include/hype-image.h: $(ODIR)/hype-guest.bin $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c guest_image -o $@ $<,"  GEN   $@")

$(HYPE_DIR)/memory.o: $(ODIR)/target/include/hype-image.h
X86_OBJS += $(HYPE_DIR)/memory.o $(HYPE_OBJS)
endif

$(eval $(call add-target-lib,x86,$(X86_OBJS)))

X86_LIBS := \
	$(ODIR)/libx86.a \
	$(ODIR)/libbootstrap.a \
	$(ODIR)/libopenbios.a

ifeq ($(CONFIG_IMAGE_ELF_MULTIBOOT),y)
$(ODIR)/openbios.multiboot: $(ODIR)/target/arch/x86/multiboot.o $(X86_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common $(X86_LDFLAGS) -o $@.nostrip $(ODIR)/target/arch/x86/multiboot.o --whole-archive $(X86_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-multiboot.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(X86_STRIP) $@.nostrip $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios.multiboot
endif

ifeq ($(CONFIG_IMAGE_ELF),y)
$(ODIR)/openbios-plain.elf: $(ODIR)/target/arch/x86/plainboot.o $(X86_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common $(X86_LDFLAGS) -o $@.nostrip $(ODIR)/target/arch/x86/plainboot.o --whole-archive $(X86_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-plain.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(X86_STRIP) $@.nostrip $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-plain.elf
endif

ifeq ($(CONFIG_IMAGE_ELF_EMBEDDED),y)
$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-$(ARCH).dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $(TARGET_DIR)$@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h

$(ODIR)/openbios-builtin.elf: $(ODIR)/target/lib/builtin_dict.o $(X86_LIBS) $(ODIR)/librt.a
	$(call quiet-command,$(LD) --warn-common $(X86_LDFLAGS) -o $@.nostrip $(ODIR)/target/lib/builtin_dict.o --whole-archive $(X86_LIBS) --no-whole-archive $(ODIR)/librt.a,"  LINK  $(TARGET_DIR)$@")
	$(call quiet-command,$(NM) $@.nostrip | sort > $(ODIR)/openbios-builtin.syms,"  GEN   $(TARGET_DIR)$@.syms")
	$(call quiet-command,$(X86_STRIP) $@.nostrip $@,"  STRIP $(TARGET_DIR)$@")

TARGET_EXECUTABLES += $(ODIR)/openbios-builtin.elf
endif

endif
