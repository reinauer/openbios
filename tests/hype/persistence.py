#!/usr/bin/env python3
"""Write a sector through OF Hype and read it back after restarting QEMU."""
import argparse
from pathlib import Path
import tempfile

from ports import Console, ConsoleError, PORTS, machine, host_resources


def run(arch, build, image, write):
    with tempfile.TemporaryDirectory() as directory:
        temp = Path(directory)
        cmd = machine(arch, build, temp)
        with host_resources(cmd, arch, temp, image) as command, Console(command) as vm:
            def expect(line, token=' ok'):
                text = vm.command(line, 40)
                if token not in text or 'undefined' in text:
                    raise ConsoleError(f'{line!r}: {text!r}')

            try:
                vm.boot()
                expect('d# 64 mb create-domain', 'Created domain 1')
                expect('1 attach-disk /hostdisk', 'Attached disk')
                expect('1 start-domain', 'Domain started')
                expect('1 console', 'OF Hype guest')
                expect('" disk" open-dev constant di')
                expect('h# 200 alloc-mem constant buf')
                if write:
                    expect('buf h# 200 h# 5a fill')
                    expect('buf 1 1 " write-blocks" di $call-method .', '1  ok')
                else:
                    expect('buf h# 200 erase')
                    expect('buf 1 1 " read-blocks" di $call-method .', '1  ok')
                    expect('buf c@ . buf h# 1ff + c@ .', '5A 5A  ok')
                expect('detach', 'Detached from domain 1')
            except ConsoleError:
                print(vm.text()[-1200:])
                raise


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-ports'))
    parser.add_argument('arch', choices=PORTS)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        image = Path(directory) / 'disk.raw'
        image.write_bytes(bytes(1024 * 1024))
        run(args.arch, args.build, image, True)
        data = image.read_bytes()
        if data != bytes(512) + b'Z' * 512 + bytes(len(data) - 1024):
            raise ConsoleError('unexpected backing image content')
        run(args.arch, args.build, image, False)
    print('PASS', args.arch, 'persistent disk')


if __name__ == '__main__':
    main()
