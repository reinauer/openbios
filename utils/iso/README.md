# Boot CD

The files for the CD image that `make runiso` makes for x86 and amd64. GRUB
starts from the CD and loads `openbios-builtin.elf`, which is added to them.

`make runiso` needs `mkisofs`, and starts the image in QEMU.
