# FCode hardware and bus drivers (tokenized with toke into .rodata modules)

# SPI controllers that are a PCI function of their own
comma := ,
empty :=
space := $(empty) $(empty)
ICH_SPI_IDS := 9d24 a124 a1a4 a224 a2a4 9da4 a324 2a4 6a4 a0a4 43a4 4b24 4da4 \
	51a4 54a4 7aa4 7a24 7e23 7f24 ae23

# I2C controllers of the same chips: 100, 300, 400 and 500 series for laptops
LPSS_I2C_IDS := 9d60 9d61 9d62 9d63 9d64 9d65 9de8 9de9 9dea 9deb 9dc5 9dc6 \
	2e8 2e9 2ea 2eb 2c5 2c6 a0e8 a0e9 a0ea a0eb a0c5 a0c6

# The graphics of the 100 to 300 series, in laptops
GFX_IDS := 1916 191e 1926 5916 5917 591c 591e 5926 3ea0 3ea5 9b41 9bca

# Format: source:module[:alias...]
# PCI drivers are registered under their IEEE 1275 compatible names so the
# generic PCI bus stack can dispatch them dynamically by walking "compatible".
drv-fcode-$(CONFIG_DRIVER_PCI)        += bus/pci.fs:pci
drv-fcode-$(CONFIG_DRIVER_OBIO)       += bus/obio.fs:obio
drv-fcode-$(CONFIG_DRIVER_SBUS)       += bus/sbus.fs:sbus
drv-fcode-$(CONFIG_DRIVER_ESP)        += storage/esp.fs:esp
drv-fcode-$(CONFIG_DRIVER_ESP)        += storage/scsi-tape.fs:scsi-tape
drv-fcode-$(CONFIG_DRIVER_FLOPPY)     += storage/floppy.fs:floppy
drv-fcode-$(CONFIG_DRIVER_IDE)        += storage/ide.fs:ide:pciclass,0101
drv-fcode-$(CONFIG_OF_HYPE)           += virtio/hype-blk.fs:hype-blk
drv-fcode-$(CONFIG_DRIVER_VIRTIO_BLK) += virtio/virtio-blk.fs:pci1af4,1001:pci1af4,1042
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio/virtio-net.fs:pci1af4,1000:pci1af4,1041
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio/virtio-scsi.fs:pci1af4,1004:pci1af4,1048
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio/virtio-gpu.fs:pci1af4,1050
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio/virtio-input.fs:pci1af4,1052
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio/virtio-rng.fs:pci1af4,1005:pci1af4,1044
drv-fcode-$(CONFIG_DRIVER_E1000)      += net/e1000.fs:pci8086,100c:pci8086,100e:pci8086,100f:pci8086,1076:pci8086,107c:pci8086,10d3
drv-fcode-$(CONFIG_DRIVER_RTL8139)    += net/rtl8139.fs:pci10ec,8139
drv-fcode-$(CONFIG_DRIVER_RTL8168)    += net/rtl8168.fs:pci10ec,8161:pci10ec,8168
drv-fcode-$(CONFIG_DRIVER_HME)        += net/hme.fs:SUNW,hme
drv-fcode-$(CONFIG_DRIVER_LE)         += net/le.fs:le
drv-fcode-$(CONFIG_DRIVER_IWM)        += net/iwm.fs:pci8086,95a:pci8086,95b
drv-fcode-$(CONFIG_DRIVER_HDA)        += audio/hda.fs:pciclass,0403
drv-fcode-$(CONFIG_DRIVER_HDA_DSP)    += audio/hda-dsp.fs:pci8086,9d71:pci8086,9d70
drv-fcode-$(CONFIG_DRIVER_HDA_DSP)    += audio/max98927.fs:max98927
drv-fcode-$(CONFIG_DRIVER_AHCI)       += storage/ahci.fs:pciclass,010601
drv-fcode-$(CONFIG_DRIVER_AHCI)       += storage/sata-disk.fs:sata-disk
drv-fcode-$(CONFIG_DRIVER_NVME)       += storage/nvme.fs:pciclass,010802
drv-fcode-$(CONFIG_DRIVER_SDMMC)      += storage/sdmmc.fs:pciclass,0805
drv-fcode-$(or $(CONFIG_DRIVER_NVME),$(CONFIG_DRIVER_SDMMC),$(CONFIG_OF_HYPE)) += storage/block-disk.fs:block-disk
drv-fcode-$(CONFIG_DRIVER_ICH_SPI)    += flash/ich-spi.fs:pciclass,0601:$(subst $(space),:,$(addprefix pci8086$(comma),$(ICH_SPI_IDS)))
drv-fcode-$(CONFIG_DRIVER_I2C_HID)    += i2c/i2c-designware.fs:$(subst $(space),:,$(addprefix pci8086$(comma),$(LPSS_I2C_IDS)))
drv-fcode-$(CONFIG_DRIVER_I2C_HID)    += i2c/i2c-hid.fs:i2c-hid
drv-fcode-$(CONFIG_DRIVER_TPM)        += tpm/tpm-tis.fs:tpm-tis
drv-fcode-$(CONFIG_DRIVER_TPM)        += tpm/tpm-gsc.fs:tpm-gsc
drv-fcode-$(CONFIG_DRIVER_CHROMEEC)   += platform/chromeec.fs:chromeec
drv-fcode-$(CONFIG_DRIVER_CFI_FLASH)  += flash/cfi-flash.fs:cfi-flash
drv-fcode-$(CONFIG_DRIVER_SMM_FLASH)  += flash/smm-flash.fs:smm-flash
drv-fcode-$(CONFIG_DRIVER_LSI_53C810) += storage/lsi.fs:pci1000,1:pci1000,3:pci1000,f
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/tcx.fs:QEMU,tcx
# Only the image for all sun4m machines runs on an SS-4, LX or SS-20
ifeq ($(CONFIG_SUN4M_ROM)$(CONFIG_SUN4C),)
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/tcx-onboard.fs:tcx-onboard
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/cgsix-onboard.fs:cgsix-onboard
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/cgfourteen.fs:cgfourteen
endif
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/cgthree.fs:QEMU,cgthree
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/bwtwo.fs:bwtwo
drv-fcode-$(CONFIG_DRIVER_SBUS)       += display/cgsix.fs:cgsix
drv-fcode-$(CONFIG_DRIVER_SBUS)       += audio/am7930.fs:am7930
drv-fcode-$(CONFIG_DRIVER_VGA)        += display/vga.fs:pci1234,1111:pciclass,030000
drv-fcode-$(CONFIG_DRIVER_INTEL_BACKLIGHT) += display/intel-backlight.fs:$(subst $(space),:,$(addprefix pci8086$(comma),$(GFX_IDS)))
drv-fcode-$(CONFIG_DRIVER_RAMFB)      += display/ramfb.fs:ramfb
drv-fcode-$(CONFIG_DRIVER_JH7110_DISPLAY) += display/jh7110-display.fs:jh7110-display
drv-fcode-$(CONFIG_COREBOOT)          += platform/coreboot.fs:coreboot
drv-fcode-$(CONFIG_DRIVER_FW_CFG)     += platform/fw_cfg.fs:fw_cfg
drv-fcode-$(CONFIG_DRIVER_IDE)        += platform/timer.fs:timer
drv-fcode-$(CONFIG_DRIVER_PC_SERIAL)  += serial/pc-serial.fs:pc-serial
drv-fcode-$(CONFIG_DRIVER_PL011)      += serial/pl011.fs:pl011
drv-fcode-$(CONFIG_DRIVER_ESCC)       += serial/escc.fs:escc
drv-fcode-$(CONFIG_DRIVER_PC_KBD)     += input/pc-kbd.fs:pc-kbd
drv-fcode-$(CONFIG_OFMEM)             += platform/m48t59.fs:m48t59
drv-fcode-$(CONFIG_DRIVER_ADB)        += mac/adb.fs:adb
drv-fcode-$(CONFIG_DRIVER_MACIO)      += mac/cuda.fs:cuda
drv-fcode-$(CONFIG_DRIVER_MACIO)      += mac/pmu.fs:pmu
drv-fcode-$(CONFIG_DRIVER_MACIO)      += mac/macio.fs:pci106b,10:pci106b,17:pci106b,22
drv-fcode-$(CONFIG_DRIVER_MACIO)      += net/sungem.fs:pci106b,21
drv-fcode-$(CONFIG_DRIVER_EBUS)       += bus/ebus.fs:pci108e,1000
drv-fcode-$(CONFIG_PPC)               += bus/i82378.fs:pci8086,484
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbhid.fs:usbhid
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbmouse.fs:usbmouse
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbhub.fs:usbhub
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbmsc.fs:usbmsc
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbecm.fs:usbecm
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbohci.fs:pciclass,0c0310:pci106b,3f
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbuhci.fs:pciclass,0c0300
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbehci.fs:pciclass,0c0320
drv-fcode-$(CONFIG_DRIVER_PCI)        += usb/usbxhci.fs:pciclass,0c0330

$(foreach spec,$(drv-fcode-y),\
  $(eval _parts := $(subst :, ,$(spec)))\
  $(eval _src := $(firstword $(_parts)))\
  $(eval $(call add-fcode,drivers/$(_src),fcode/$(basename $(notdir $(_src))).fc,$(wordlist 2,$(words $(_parts)),$(_parts)))))

$(filter $(ODIR)/fcode/virtio-%.fc,$(FCODE_FILES)): $(SRCDIR)/drivers/virtio/virtio-pci.fs
$(filter $(addprefix $(ODIR)/fcode/,nvme.fc sdmmc.fc),$(FCODE_FILES)): \
	$(SRCDIR)/drivers/storage/pci-disk.fs
$(filter $(addprefix $(ODIR)/fcode/,ich-spi.fc cfi-flash.fc smm-flash.fc),$(FCODE_FILES)): \
	$(SRCDIR)/drivers/flash/nor-flash.fs $(SRCDIR)/drivers/flash/option-store.fs
$(filter $(addprefix $(ODIR)/fcode/,sungem.fc hme.fc le.fc e1000.fc rtl8139.fc rtl8168.fc iwm.fc usbecm.fc),$(FCODE_FILES)): \
	$(SRCDIR)/drivers/net/pci-nic.fs $(SRCDIR)/drivers/net/pci-nic-methods.fs
$(filter $(ODIR)/fcode/hda%.fc,$(FCODE_FILES)): \
	$(SRCDIR)/drivers/net/pci-nic.fs $(SRCDIR)/drivers/audio/hda-stream.fs \
	$(SRCDIR)/drivers/audio/hda-methods.fs
$(filter $(ODIR)/fcode/iwm.fc,$(FCODE_FILES)): \
	$(SRCDIR)/drivers/net/wifi.fs $(SRCDIR)/drivers/net/wifi-methods.fs
$(filter $(ODIR)/fcode/tpm-%.fc,$(FCODE_FILES)): $(SRCDIR)/drivers/tpm/tpm-fifo.fs
$(filter $(addprefix $(ODIR)/fcode/,i2c-designware.fc jh7110-display.fc),$(FCODE_FILES)): \
	$(SRCDIR)/drivers/i2c/i2c-dw-transfer.fs
$(filter $(ODIR)/fcode/jh7110-display.fc,$(FCODE_FILES)): \
	$(SRCDIR)/drivers/display/edid.fs
