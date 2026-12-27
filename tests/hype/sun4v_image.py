"""Place a PROM client interface before a raw SPARC64 Linux image."""
from pathlib import Path
import subprocess


def boot_image(temp, kernel, cross='sparc64-elf-', archive=None):
    src = Path(__file__).with_name('sun4v-probe.c')
    elf = temp / 'probe.elf'
    binary = temp / 'probe.bin'
    subprocess.run([cross + 'gcc', '-m64', '-mcpu=niagara', '-mno-app-regs',
                    '-ffixed-g4', '-ffixed-g5', '-ffixed-g6', '-ffixed-g7',
                    '-mno-fpu', '-mcmodel=medany', '-fno-builtin', '-fno-pic',
                    '-fno-stack-protector', '-nostdlib', '-Os',
                    '-T', src.with_suffix('.lds'), src, '-o', elf], check=True)
    subprocess.run([cross + 'objcopy', '-O', 'binary', elf, binary], check=True)
    # Run entirely in the guest, below the firmware heap at 16 MiB.
    loader = binary.read_bytes()
    with kernel.open('rb') as stream:
        image = stream.read(12 << 20)
    if (len(loader) > 0x2000 or len(image) + 0x4000 > 12 << 20 or
            image[8:12] != b'HdrS' or len(image) < 64 or
            int.from_bytes(image[56:60], 'big') > 16 << 20):
        raise ValueError('expected a small raw SPARC64 Linux kernel')
    if archive is None:
        return loader.ljust(0x4000, b'\0') + image
    # The HdrS ramdisk fields are 32-bit big-endian addresses and sizes.
    # Put initrd beyond the kernel's BSS, aligned to an 8 KiB page.
    end = max(int.from_bytes(image[56:60], 'big'), 0x404000 + len(image))
    addr = (end + 8191) & ~8191
    if addr + len(archive) > 16 << 20:
        raise ValueError('kernel and initramfs overlap the firmware heap')
    image = (image[:24] + addr.to_bytes(4, 'big') +
             len(archive).to_bytes(4, 'big') + image[32:])
    image = image.ljust(addr - 0x404000, b'\0') + archive
    return loader.ljust(0x4000, b'\0') + image
