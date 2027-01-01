# The machines the tests run on
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

import glob
import os


class Machine:
    def __init__(self, name, target, qemu, args, firmware, traits='',
                 bits=32, big=False, disks=('ide',), nics=(), pci_bus=None,
                 released=True):
        self.name = name
        self.target = target            # obj-<target>
        self.qemu = qemu
        self.args = args
        self.firmware = firmware        # options, with {} for the directory
        self.traits = set(traits.split())
        self.bits = bits
        self.big = big
        self.disks = disks
        self.nics = nics
        self.pci_bus = pci_bus          # where to add PCI cards
        self.released = released        # False: only in a changed QEMU

    def disk_args(self, kind, path):
        args = [a.replace('{}', path) for a in DISK_ARGS[kind]]
        if kind == 'virtio' and self.pci_bus:
            args[-1] += ',bus=' + self.pci_bus
        return args

    def nic_args(self, model, tftp, bootfile, user=None):
        """USER is a network to use in place of QEMU's own."""
        user = user or 'user,id=n,tftp=%s,bootfile=%s' % (tftp, bootfile)
        if model in ('sungem', 'lance'):        # on the board
            return ['-nic', user + ',model=' + model]
        bus = ',bus=' + self.pci_bus if self.pci_bus else ''
        if model.startswith('usb-net'):
            hub = model == 'usb-net-hub'
            return (['-netdev', user, '-device', 'qemu-xhci,id=x' + bus] +
                    (['-device', 'usb-hub,bus=x.0,port=1'] if hub else []) +
                    ['-device', 'usb-net,netdev=n,bus=x.0,port=' +
                     ('1.2' if hub else '1')])
        return ['-netdev', user, '-device', model + ',netdev=n' + bus]

    def command(self, objdir, extra=()):
        exe = os.environ.get('QEMU_' + self.qemu.upper(),
                             'qemu-system-' + self.qemu)
        out = [exe] + self.args.split()
        for word in self.firmware.split():
            out.append(word.replace('{}', objdir))
        out += ['-nographic', '-monitor', 'none', '-serial', 'stdio']
        extra = list(extra)
        if '-nic' not in extra and '-netdev' not in extra:
            out += ['-net', 'none']
        return out + extra


ELF = '-kernel {}/openbios-builtin.elf'
BIOS = '-bios {}/openbios-builtin.elf'
SPARC = BIOS + ' -prom-env auto-boot?=false'
# A ROM image, which has to find out everything about the machine
ROM = ('-bios {}/openbios-%s.rom -prom-env auto-boot?=false '
       '-prom-env input-device=ttya -prom-env output-device=ttya')
PPC = '-bios {}/openbios-qemu.elf -prom-env auto-boot?=false'

MACHINES = [
    Machine('x86-pc', 'x86', 'x86_64', '-M pc -m 256', ELF,
            'pci usb wifi sound smbios', disks=('ide', 'virtio', 'usb'),
            nics=('virtio-net-pci', 'e1000', 'rtl8139')),
    Machine('x86-q35', 'x86', 'x86_64', '-M q35 -m 256', ELF,
            'pci usb wifi sound smbios', disks=('sata', 'nvme', 'sd', 'emmc', 'usb'),
            nics=('e1000e',)),
    Machine('amd64-pc', 'amd64', 'x86_64', '-M pc -m 256', ELF,
            'pci usb efi wifi sound smbios', 64, disks=('ide', 'virtio', 'usb'),
            nics=('virtio-net-pci', 'e1000', 'rtl8139')),
    Machine('amd64-q35', 'amd64', 'x86_64', '-M q35 -m 256', ELF,
            'pci usb efi wifi sound smbios', 64,
            disks=('sata', 'nvme', 'sd', 'emmc', 'virtio', 'usb'),
            nics=('virtio-net-pci', 'e1000e')),
    Machine('arm-virt', 'arm', 'arm', '-M virt -m 256', ELF, 'flash',
            disks=()),
    Machine('arm64-virt', 'arm64', 'aarch64',
            '-M virt -cpu cortex-a72 -m 256', ELF, 'pci usb efi flash', 64,
            disks=('virtio', 'nvme', 'emmc', 'usb'),
            nics=('virtio-net-pci', 'e1000', 'rtl8139')),
    Machine('riscv64-virt', 'riscv64', 'riscv64', '-M virt -m 256', BIOS,
            'pci usb flash', 64, disks=('virtio', 'nvme', 'sd', 'usb'),
            nics=('virtio-net-pci', 'e1000', 'rtl8139')),
    # With a monitor, the board starts with the boot menu. QEMU versions
    # without the display ignore this.
    Machine('visionfive2', 'visionfive2', 'riscv64',
            '-M visionfive2 -global jh7110-display.connected=off',
            '-kernel {}/openbios-sbi.elf', 'pci usb visionfive2 mmio-only', 64,
            disks=('nvme', 'usb'), released=False),
    Machine('ppc-mac99', 'ppc', 'ppc', '-M mac99,via=pmu -m 512', PPC,
            'pci mac newworld usb locals', big=True, disks=('ide', 'virtio', 'usb'),
            nics=('sungem', 'virtio-net-pci', 'e1000', 'rtl8139')),
    Machine('ppc-g3beige', 'ppc', 'ppc', '-M g3beige -m 256', PPC,
            'pci mac locals', big=True,
            nics=('virtio-net-pci', 'e1000', 'rtl8139')),
    Machine('ppc-40p', 'ppc', 'ppc', '-M 40p -m 128', PPC,
            'pci locals', big=True,
            disks=('scsi',),
            nics=('e1000', 'rtl8139')),
    Machine('ppc-g5', 'ppc', 'ppc64', '-M mac99 -cpu 970fx -m 512', PPC,
            'pci mac newworld locals', big=True,
            nics=('sungem',)),
    Machine('ppc64-g5', 'ppc64', 'ppc64', '-M mac99 -cpu 970fx -m 512', PPC,
            'pci mac newworld', 64, big=True,
            nics=('sungem', 'e1000', 'rtl8139')),
    Machine('sparc32-ss5', 'sparc32', 'sparc', '-M SS-5 -m 128', SPARC,
            'sparc', big=True, disks=('sbus',), nics=('lance',)),
    Machine('ss5-rom', 'ss5', 'sparc', '-M SS-5 -m 64', ROM % 'ss5',
            'sparc', big=True, disks=('sbus',), nics=('lance',)),
    # QEMU itself does not have these two
    Machine('mrcoffee', 'mrcoffee', 'sparc', '-M JavaStation-1 -m 16',
            ROM % 'mrcoffee', 'sparc', big=True, disks=(), nics=('lance',),
            released=False),
    Machine('sparc32-ss1000', 'sparc32', 'sparc', '-M SS-1000 -m 128', SPARC,
            'sparc', big=True, disks=('sbus',), released=False),
    Machine('sparc64-sun4u', 'sparc64', 'sparc64', '-M sun4u -m 256', SPARC,
            'pci sparc simba', 64, big=True,
            disks=('ide', 'virtio', 'lsi'), pci_bus='pciB',
            nics=('sunhme', 'virtio-net-pci', 'e1000', 'rtl8139')),
    # The host bridges of an Ultra 60, a Blade 1000 and a Blade 1500. The
    # devices of the board are on one bus, and cards on the other. QEMU itself
    # does not have these machines.
    *(Machine('sparc64-' + bridge, 'sparc64', 'sparc64',
              '-M sun4u-%s -m 256' % bridge, SPARC, 'pci sparc', 64, big=True,
              disks=('ide', 'virtio', 'lsi'), pci_bus='pciA',
              nics=('sunhme', 'virtio-net-pci', 'e1000'), released=False)
      for bridge in ('psycho', 'schizo', 'tomatillo')),
]

DISK_ARGS = {
    'ide': ['-drive', 'if=ide,format=raw,file={}'],
    'sata': ['-drive', 'if=ide,format=raw,file={}'],
    'sbus': ['-drive', 'if=scsi,format=raw,file={}'],
    'scsi': ['-drive', 'if=scsi,format=raw,file={}'],
    'lsi': ['-device', 'lsi53c810,id=s,bus=pciB',
            '-drive', 'if=none,id=d,format=raw,file={}',
            '-device', 'scsi-hd,drive=d,bus=s.0'],
    'virtio': ['-drive', 'if=none,id=d,format=raw,file={}',
               '-device', 'virtio-blk-pci,drive=d'],
    'nvme': ['-drive', 'if=none,id=d,format=raw,file={}',
             '-device', 'nvme,serial=1,drive=d'],
    'sd': ['-drive', 'if=none,id=d,format=raw,file={}',
           '-device', 'sdhci-pci', '-device', 'sd-card,drive=d'],
    'emmc': ['-drive', 'if=none,id=d,format=raw,file={}',
             '-device', 'sdhci-pci', '-device', 'emmc,drive=d'],
    'usb': ['-drive', 'if=none,id=d,format=raw,file={}',
            '-device', 'qemu-xhci', '-device', 'usb-storage,drive=d'],
}


def find_objdir(root, target):
    """obj-<target> in ROOT, or in a subdirectory of it."""
    for pat in ('obj-' + target, '*/obj-' + target):
        for d in sorted(glob.glob(os.path.join(root, pat))):
            if (glob.glob(d + '/openbios-builtin.elf') or
                    glob.glob(d + '/openbios-sbi.elf') or
                    glob.glob(d + '/openbios-qemu.elf') or
                    glob.glob(d + '/openbios-%s.rom' % target)):
                return os.path.abspath(d)
    return None
