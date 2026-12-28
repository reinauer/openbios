#!/usr/bin/env python3
"""Boot a native Linux domain with a disposable writable disk."""
import argparse
from pathlib import Path
import re
import tempfile

from ports import Console, ConsoleError, PROMPT, host_resources, machine


def check(vm, arch, require_preemption=False):
    def host(cmd, token):
        result = vm.command(cmd, 45)
        if token not in result:
            raise ConsoleError(f'{cmd}: {result}')

    def shell(command, result):
        start = len(vm.log)
        vm.send(command)
        vm.wait(re.compile(rb'~ # $'), 60, start)
        if result not in vm.text(start).replace('\r', ''):
            raise ConsoleError(f'expected {result!r}')

    def detach():
        start = len(vm.log)
        vm.key('\x1d', 'Detached from domain')
        vm.wait(PROMPT, 10, start)

    vm.boot()
    mb = 64 if arch == 'sparc64' else 128
    host(f'd# {mb} mb create-domain', 'Created domain 1')
    host('1 attach-disk /hostdisk', 'Attached disk')
    host('1 linux-domain', 'Linux domain started')
    start = len(vm.log)
    vm.send('1 console')
    vm.wait(re.compile(rb'OF Hype Linux ready'), 90, start)
    vm.wait(re.compile(rb'~ # $'), 30, start)
    shell('uname -m', '\n' + arch + '\n')
    shell('sleep 1 && cat /sys/block/vda/size', '\n8192\n')
    shell('dd if=/dev/vda bs=6 count=1 2>/dev/null; echo', '\nBEFORE\n')
    shell('printf OFHYPE | dd of=/dev/vda bs=512 seek=2; sync', 'records out')
    shell('echo $$ > /tmp/pid; cat /tmp/pid', '\n1\n')
    detach()
    host('1 stop-domain', 'Domain stopped')
    host('d# 32 mb create-domain', 'Created domain 2')
    host('2 linux-domain', f'Need a fresh {mb} MiB')
    host('2 start-domain', 'Domain started')
    host('2 console', 'OF Hype guest')
    host('3 4 + .', '7  ok')
    detach()
    host('1 start-domain', 'Domain started')
    start = len(vm.log)
    vm.send('1 console')
    vm.wait(re.compile(rb'Type detach'), 20, start)
    vm.send('')
    vm.wait(re.compile(rb'~ # $'), 30, start)
    shell('cat /tmp/pid', '\n1\n')
    shell('dd if=/dev/vda bs=512 skip=2 count=1 2>/dev/null | '
          'head -c 6; echo', '\nOFHYPE\n')
    detach()
    registers = vm.command('1 show-registers', 20)
    if arch == 'sparc64' and not require_preemption:
        # Stock Niagara only yields on console polls and disk requests.
        if not re.search(r'exits=[1-9]', registers):
            raise ConsoleError('no sun4v mailbox exits')
    elif not re.search(r'preemptions=[1-9]', registers):
        raise ConsoleError('no Linux timer exits')
    for i in (1, 2):
        host(f'{i} stop-domain', 'Domain stopped')
        host(f'{i} destroy-domain', 'Domain destroyed')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-ports'))
    parser.add_argument('arch', choices=['arm64', 'riscv64', 'ppc64', 'sparc64'])
    parser.add_argument('--require-preemption', action='store_true',
                        help='also require Linux timer exits on Niagara')
    parser.add_argument('kernel', type=Path)
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        temp = Path(directory)
        disk = temp / 'disk.img'
        contents = bytearray(4 << 20)
        contents[:6] = b'BEFORE'
        disk.write_bytes(contents)
        cmd = machine(args.arch, args.build, temp)
        with host_resources(cmd, args.arch, temp, disk, args.kernel) as command, Console(command) as vm:
            try:
                check(vm, {'arm64': 'aarch64', 'ppc64': 'ppc64le'}.get(args.arch, args.arch),
                      args.require_preemption)
            finally:
                print(vm.text())
        contents[1024:1030] = b'OFHYPE'
        if disk.read_bytes() != contents:
            raise ConsoleError('unexpected changes to backing image')
        print('PASS', args.arch, 'Linux')


if __name__ == '__main__':
    main()
