# A second firmware with a private dictionary and a hypercall console.
$(eval $(call add-dict,hype-guest,openbios,hypervisor/serial.fs hypervisor/guest.fs))
$(ODIR)/target/include/hype-dict.h: $(ODIR)/hype-guest.dict $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c guest_dict --compress -o $@ $<,"  GEN   $@")

$(ODIR)/target/hypervisor/guest.o: $(ODIR)/target/include/hype-dict.h
NATIVE_GUEST := $(ODIR)/target/arch/$(ARCH)/hype/guest.o \
	$(ODIR)/target/hypervisor/guest.o $(ODIR)/target/hypervisor/client.o \
	$(ODIR)/target/hypervisor/guest-net.o $(ODIR)/libbootstrap.a $(ODIR)/libopenbios.a
GUEST_LDS := $(SRCDIR)/hypervisor/guest.lds
$(ODIR)/hype-guest.elf: $(NATIVE_GUEST) $(ODIR)/librt.a $(GUEST_LDS)
	$(call quiet-command,$(LD) -z noexecstack -N -T $(GUEST_LDS) -o $@ --start-group $(NATIVE_GUEST) $(ODIR)/librt.a --end-group,"  LINK  $@")

$(ODIR)/hype-guest.bin: $(ODIR)/hype-guest.elf
	$(call quiet-command,$(TARGET)objcopy -O binary $< $@,"  BIN   $@")

$(ODIR)/target/include/hype-image.h: $(ODIR)/hype-guest.bin $(GEN_FORTH_BUNDLE)
	$(call quiet-command,$(GEN_FORTH_BUNDLE) --bin-to-c guest_image -o $@ $<,"  GEN   $@")

$(ODIR)/target/hypervisor/native.o: $(ODIR)/target/include/hype-image.h
