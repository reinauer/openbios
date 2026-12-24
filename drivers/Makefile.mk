# FCode hardware and bus drivers (tokenized with toke into .rodata modules)

# Format: source:module
drv-fcode-$(CONFIG_DRIVER_PCI)        += pci.fs:pci
drv-fcode-$(CONFIG_DRIVER_OBIO)       += obio.fs:obio
drv-fcode-$(CONFIG_DRIVER_SBUS)       += sbus.fs:sbus
drv-fcode-$(CONFIG_DRIVER_ESP)        += esp.fs:esp
drv-fcode-$(CONFIG_DRIVER_FLOPPY)     += floppy.fs:floppy
drv-fcode-$(CONFIG_DRIVER_IDE)        += ide.fs:ide
drv-fcode-$(CONFIG_DRIVER_VIRTIO_BLK) += virtio-blk.fs:virtio-blk
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio-net.fs:virtio-net
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio-scsi.fs:virtio-scsi
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio-gpu.fs:virtio-gpu
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio-input.fs:virtio-input
drv-fcode-$(CONFIG_DRIVER_VIRTIO)     += virtio-rng.fs:virtio-rng
drv-fcode-$(CONFIG_DRIVER_AHCI)       += ahci.fs:ahci
drv-fcode-$(CONFIG_DRIVER_AHCI)       += sata-disk.fs:sata-disk
drv-fcode-$(CONFIG_DRIVER_LSI_53C810) += lsi.fs:lsi
drv-fcode-$(CONFIG_DRIVER_SBUS)       += tcx.fs:QEMU,tcx
drv-fcode-$(CONFIG_DRIVER_SBUS)       += cgthree.fs:QEMU,cgthree
drv-fcode-$(CONFIG_DRIVER_VGA)        += vga.fs:QEMU,VGA
drv-fcode-$(CONFIG_DRIVER_RAMFB)      += ramfb.fs:ramfb
drv-fcode-$(CONFIG_COREBOOT)          += coreboot.fs:coreboot
drv-fcode-$(CONFIG_DRIVER_FW_CFG)     += fw_cfg.fs:fw_cfg
drv-fcode-$(CONFIG_DRIVER_IDE)        += timer.fs:timer
drv-fcode-$(CONFIG_DRIVER_PC_SERIAL)  += pc-serial.fs:pc-serial
drv-fcode-$(CONFIG_DRIVER_PL011)      += pl011.fs:pl011
drv-fcode-$(CONFIG_DRIVER_ESCC)       += escc.fs:escc
drv-fcode-$(CONFIG_DRIVER_PC_KBD)     += pc-kbd.fs:pc-kbd
drv-fcode-$(CONFIG_OFMEM)             += m48t59.fs:m48t59
drv-fcode-$(CONFIG_DRIVER_ADB)        += adb.fs:adb
drv-fcode-$(CONFIG_DRIVER_MACIO)      += cuda.fs:cuda
drv-fcode-$(CONFIG_DRIVER_MACIO)      += pmu.fs:pmu
drv-fcode-$(CONFIG_DRIVER_MACIO)      += macio.fs:macio
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbhid.fs:usbhid
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbmouse.fs:usbmouse
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbhub.fs:usbhub
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbmsc.fs:usbmsc
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbohci.fs:usbohci
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbuhci.fs:usbuhci
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbehci.fs:usbehci
drv-fcode-$(CONFIG_DRIVER_PCI)        += usbxhci.fs:usbxhci

$(foreach spec,$(drv-fcode-y),$(eval $(call add-fcode,drivers/$(word 1,$(subst :, ,$(spec))),fcode/$(word 2,$(subst :, ,$(spec))).fc,$(word 2,$(subst :, ,$(spec))))))
