#!/usr/bin/env python3
"""Check Linux sun4v entry up to the first prom_init console write."""

import argparse
from pathlib import Path
import re
import subprocess
import tempfile

from ports import Console, ConsoleError, PROMPT, host_resources, machine


def probe_disk(temp, kernel, cross):
    src = Path(__file__).with_name('sun4v-probe.c')
    elf = temp / 'probe.elf'
    binary = temp / 'probe.bin'
    subprocess.run([cross + 'gcc', '-m64', '-mcpu=niagara', '-mno-app-regs',
                    '-mno-fpu', '-mcmodel=medany', '-fno-builtin', '-fno-pic',
                    '-fno-stack-protector', '-nostdlib', '-Os',
                    '-T', src.with_suffix('.lds'), src, '-o', elf], check=True)
    subprocess.run([cross + 'objcopy', '-O', 'binary', elf, binary], check=True)
    # Run entirely in the guest, below the firmware heap at 16 MiB.
    loader = binary.read_bytes()
    with kernel.open('rb') as stream:
        image = stream.read(12 << 20)
    if (len(loader) > 0x4000 or len(image) + 0x4000 > 12 << 20 or
            image[8:12] != b'HdrS' or len(image) < 64 or
            int.from_bytes(image[56:60], 'big') > 16 << 20):
        raise ValueError('expected a small raw SPARC64 Linux kernel')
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
    if not re.search(r'call-method translate\ncall-method map\n'
                     r'finddevice /cpu\ngetprop compatible\n'
                     r'finddevice /chosen\ngetproplen stdout\ngetprop stdout\n'
                     r'finddevice /openprom\ngetproplen version\n'
                     r'getprop version\nwrite stdout', trace):
        raise ConsoleError('Linux did not reach the prom_init console write')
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
    print('PASS sun4v early Linux entry only')


if __name__ == '__main__':
    main()
