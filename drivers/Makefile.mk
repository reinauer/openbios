# FCode hardware and bus drivers (tokenized with toke into .rodata modules)

# Format: source:output:module
drv-fcode-$(CONFIG_DRIVER_PCI)        += pci.fs:pci.bin:pci
drv-fcode-$(CONFIG_DRIVER_OBIO)       += obio.fs:obio.bin:obio
drv-fcode-$(CONFIG_DRIVER_SBUS)       += sbus.fs:sbus.bin:sbus
drv-fcode-$(CONFIG_DRIVER_ESP)        += esp.fs:esp.bin:esp
drv-fcode-$(CONFIG_DRIVER_FLOPPY)     += floppy.fs:floppy.bin:floppy
drv-fcode-$(CONFIG_DRIVER_IDE)        += ide.fs:ide.bin:ide
drv-fcode-$(CONFIG_DRIVER_VIRTIO_BLK) += virtio-blk.fs:virtio-blk.bin:virtio-blk
drv-fcode-$(CONFIG_DRIVER_LSI_53C810) += lsi.fs:lsi.bin:lsi
drv-fcode-$(CONFIG_DRIVER_SBUS)       += tcx.fs:QEMU,tcx.bin:QEMU,tcx
drv-fcode-$(CONFIG_DRIVER_SBUS)       += cgthree.fs:QEMU,cgthree.bin:QEMU,cgthree
drv-fcode-$(CONFIG_DRIVER_VGA)        += vga.fs:QEMU,VGA.bin:QEMU,VGA
drv-fcode-$(CONFIG_DRIVER_FW_CFG)     += fw_cfg.fs:fw_cfg.bin:fw_cfg
drv-fcode-$(CONFIG_DRIVER_IDE)        += timer.fs:timer.bin:timer
drv-fcode-$(CONFIG_DRIVER_PC_SERIAL)  += pc-serial.fs:pc-serial.bin:pc-serial
drv-fcode-$(CONFIG_DRIVER_ESCC)       += escc.fs:escc.bin:escc
drv-fcode-$(CONFIG_DRIVER_PC_KBD)     += pc-kbd.fs:pc-kbd.bin:pc-kbd
drv-fcode-$(CONFIG_OFMEM)             += m48t59.fs:m48t59.bin:m48t59
drv-fcode-$(CONFIG_DRIVER_ADB)        += adb.fs:adb.bin:adb
drv-fcode-$(CONFIG_DRIVER_MACIO)      += cuda.fs:cuda.bin:cuda
drv-fcode-$(CONFIG_DRIVER_MACIO)      += pmu.fs:pmu.bin:pmu
drv-fcode-$(CONFIG_DRIVER_MACIO)      += macio.fs:macio.bin:macio
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbhid.fs:usbhid.bin:usbhid
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbhub.fs:usbhub.bin:usbhub
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbmsc.fs:usbmsc.bin:usbmsc
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbohci.fs:usbohci.bin:usbohci
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbuhci.fs:usbuhci.bin:usbuhci
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbehci.fs:usbehci.bin:usbehci

$(foreach spec,$(drv-fcode-y),$(eval $(call add-fcode,drivers/$(word 1,$(subst :, ,$(spec))),$(word 2,$(subst :, ,$(spec))),$(word 3,$(subst :, ,$(spec))))))
