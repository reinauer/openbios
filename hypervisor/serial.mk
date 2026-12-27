# PowerNV and Niagara start at reset in hypervisor mode.
$(eval $(call add-dict,openbios-$(ARCH),openbios,hypervisor/serial.fs $(HYPE_FS)))

$(ODIR)/target/include/static-dict.h: $(ODIR)/openbios-$(ARCH).dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c openbios_dict_data --compress -o $@ $<,"  GEN   $@")

$(ODIR)/target/lib/builtin_dict.o: $(ODIR)/target/include/static-dict.h
HYPE_LDS := $(SRCDIR)/arch/$(ARCH)/hype/ldscript
HYPE_ROM := $(ODIR)/target/arch/$(ARCH)/hype/reset.o \
	$(ODIR)/target/hypervisor/serial.o $(ODIR)/target/lib/builtin_dict.o \
	$(HYPE_OBJS) $(ODIR)/libbootstrap.a $(ODIR)/libopenbios.a

$(ODIR)/openbios-hype.elf: $(HYPE_ROM) $(ODIR)/librt.a $(HYPE_LDS)
	$(call quiet-command,$(LD) -z noexecstack -N -T $(HYPE_LDS) -o $@ --whole-archive $(HYPE_ROM) --no-whole-archive $(ODIR)/librt.a,"  LINK  $@")

$(ODIR)/openbios-hype.bin: $(ODIR)/openbios-hype.elf
	$(call quiet-command,$(TARGET)objcopy -O binary $< $@,"  BIN   $@")

TARGET_EXECUTABLES += $(ODIR)/openbios-hype.bin

ifeq ($(CONFIG_SPARC64),y)
$(ODIR)/reset.bin: $(ODIR)/target/arch/sparc64/hype/prom.o
	$(call quiet-command,$(TARGET)objcopy -O binary -j .text $< $@,"  BIN   $@")
TARGET_EXECUTABLES += $(ODIR)/reset.bin
endif
