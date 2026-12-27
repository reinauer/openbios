#!/usr/bin/env python3
"""Boot a native sun4v Linux kernel, run PID 1 and return to the host."""

import argparse
from pathlib import Path
import re
import subprocess
import tempfile

from ports import Console, ConsoleError, PROMPT, host_resources, machine


def initramfs(temp, cross):
    src = Path(__file__).with_name('sun4v-init.S')
    subprocess.run([cross + 'gcc', '-m64', '-mcpu=niagara', '-nostdlib',
                    '-static', '-Wl,-Ttext=0x10002000,-z,max-page-size=8192',
                    src, '-o', temp / 'init'], check=True)
    return subprocess.run(['cpio', '-o', '-H', 'newc'], cwd=temp,
                          input=b'init\n', stdout=subprocess.PIPE,
                          check=True).stdout


def probe_disk(temp, kernel, cross):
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
    # The HdrS ramdisk fields are 32-bit big-endian addresses and sizes.
    # Put initrd beyond the kernel's BSS, aligned to an 8 KiB page.
    archive = initramfs(temp, cross)
    end = max(int.from_bytes(image[56:60], 'big'), 0x404000 + len(image))
    addr = (end + 8191) & ~8191
    if addr + len(archive) > 16 << 20:
        raise ValueError('kernel and initramfs overlap the firmware heap')
    image = (image[:24] + addr.to_bytes(4, 'big') +
             len(archive).to_bytes(4, 'big') + image[32:])
    image = image.ljust(addr - 0x404000, b'\0') + archive
    disk = temp / 'probe.raw'
    disk.write_bytes(loader.ljust(0x4000, b'\0') + image + bytes(-len(image) % 4096))
    return disk


def check(vm, sectors):
    def expect(line, token):
        text = vm.command(line, 120)
        if token not in text or 'undefined word' in text:
            raise ConsoleError(f'{line}: {text}')

    vm.boot()
    expect('d# 64 mb create-domain', 'Created domain 1')
    expect('1 attach-disk /hostdisk', 'Attached disk')
    expect('1 start-domain', 'Domain started')
    expect('1 console', 'OF Hype guest')
    expect('" disk" open-dev constant di', ' ok')
    expect(f'h# 400000 0 h# {sectors:x} " read-blocks" di $call-method .',
           f' {sectors:X}  ok')
    expect('h# 404008 l@ .', '48647253  ok')
    start = len(vm.log)
    vm.send('h# 400000 call-c')
    vm.wait(re.compile(rb'Detached from domain 1'), 30, start)
    vm.wait(PROMPT, 10, start)
    trace = vm.text(start).replace('\r', '')
    for marker in ('ARCH: SUN4V', 'PLATFORM: banner-name [OF Hype Niagara]',
                   'clocksource: stick:', 'Run /init as init process',
                   'boot sun4v-pid1-awake'):
        if marker not in trace:
            raise ConsoleError(f'missing Linux milestone: {marker}')
    if 'Kernel panic' in trace or 'Oops:' in trace:
        raise ConsoleError('Linux failed during boot')
    expect('1 stop-domain', 'Domain stopped')
    expect('1 destroy-domain', 'Domain destroyed')
    expect('hype-test', 'unmapped read trapped ok.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-ports'))
    parser.add_argument('--cross', default='sparc64-elf-')
    parser.add_argument('kernel', type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        temp = Path(directory)
        disk = probe_disk(temp, args.kernel, args.cross)
        cmd = machine('sparc64', args.build, temp)
        with host_resources(cmd, 'sparc64', temp, disk) as command, Console(command) as vm:
            try:
                check(vm, disk.stat().st_size // 512)
            finally:
                print(vm.text())
    print('PASS sun4v Linux PID 1, timer and PROM reboot')


if __name__ == '__main__':
    main()
