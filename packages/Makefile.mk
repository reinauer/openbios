# FCode support packages (tokenized with toke into .rodata modules)

pkg-fcode-$(CONFIG_AFFS)            += affs-file-system
pkg-fcode-$(CONFIG_LOADER_AOUT)     += aout-loader
pkg-fcode-$(CONFIG_LOADER_BOOTCODE) += bootcode-loader
pkg-fcode-$(CONFIG_LOADER_BOOTINFO) += bootinfo-loader
pkg-fcode-$(CONFIG_LOADER_BZIMAGE)  += bzimage-loader
pkg-fcode-$(CONFIG_BOOT_MENU)       += boot-menu
pkg-fcode-$(CONFIG_CMDLINE)         += cmdline
pkg-fcode-$(CONFIG_DEBLOCKER)       += deblocker
pkg-fcode-$(CONFIG_DISK_LABEL)      += disk-label
pkg-fcode-$(CONFIG_LOADER_ELF)      += elf-loader
pkg-fcode-$(CONFIG_EXFAT)           += exfat-file-system
pkg-fcode-$(CONFIG_EXT2)            += ext2-file-system
pkg-fcode-$(CONFIG_FAT)             += fat-file-system
pkg-fcode-$(CONFIG_LOADER_FCODE)    += fcode-loader
pkg-fcode-$(CONFIG_LOADER_FORTH)    += forth-loader
pkg-fcode-$(CONFIG_HFS)             += hfs-file-system
pkg-fcode-$(CONFIG_HFSP)            += hfsplus-file-system
pkg-fcode-$(CONFIG_ISO9660)         += iso9660-file-system
pkg-fcode-$(CONFIG_MAC_PARTS)       += mac-parts
pkg-fcode-$(CONFIG_GPT_PARTS)       += gpt-parts
pkg-fcode-$(CONFIG_MBR_PARTS)       += mbr-parts
pkg-fcode-$(CONFIG_NEXT_PARTS)      += next-parts
pkg-fcode-$(CONFIG_NTFS)            += ntfs-file-system
pkg-fcode-y                         += nvram
pkg-fcode-$(CONFIG_EFI)             += android efi-volume pe-loader
pkg-fcode-$(CONFIG_LOADER_PREP)     += prep-loader
pkg-fcode-$(CONFIG_SUN_PARTS)       += sun-parts
pkg-fcode-$(CONFIG_UFS)             += ufs-file-system
pkg-fcode-$(CONFIG_LOADER_XCOFF)    += xcoff-loader

$(foreach m,$(pkg-fcode-y),$(eval $(call add-fcode,packages/$(m).fs,fcode/$(m).fc,$(m))))

$(filter $(ODIR)/fcode/fat-file-system.fc,$(FCODE_FILES)): $(SRCDIR)/packages/fat-write.fs
$(filter $(ODIR)/fcode/boot-menu.fc,$(FCODE_FILES)): $(SRCDIR)/packages/boot-setup.fs \
	$(SRCDIR)/packages/boot-platform.fs $(SRCDIR)/packages/boot-tpm.fs \
	$(SRCDIR)/packages/boot-secure.fs

ifeq ($(CONFIG_BOOT_MENU),y)
$(eval $(call add-romasset,packages/boot-icons.bin,boot-icons))
endif
