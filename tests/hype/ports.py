#!/usr/bin/env python3
"""Run the same OF Hype lifecycle on all four native machines."""

import argparse
import re
from pathlib import Path
import shutil
import subprocess
import sys
import tempfile

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from hostio import host_resources
from console import Console, ConsoleError, PROMPT

PORTS = {
    'ppc64': ('power9-hv', 'powernv9', 'ppc64'),
    'sparc64': ('sun4v', 'niagara', 'sparc64'),
    'arm64': ('arm-el2', 'virt,virtualization=on', 'aarch64'),
    'riscv64': ('riscv-h', 'virt', 'riscv64'),
}


def machine(arch, build, temp, disabled=False):
    _, board, cpu = PORTS[arch]
    out = build / ('obj-' + arch)
    if arch == 'arm64' and disabled:
        board = 'virt,virtualization=off'
    args = ['qemu-system-' + cpu, '-M', board, '-smp', '1',
            '-m', '1G' if arch == 'ppc64' else '256M', '-accel', 'tcg',
            '-display', 'none', '-monitor', 'none', '-serial', 'stdio',
            '-nic', 'none']
    if arch == 'ppc64':
        return args + ['-bios', str(out / 'openbios-hype.bin')]
    if arch == 'sparc64':
        # Niagara requires these ROM names even with our own reset vector.
        # None is executed. The generic loader populates HV RAM at reset.
        for name in ('1up-md.bin', '1up-hv.bin', 'nvram1', 'q.bin', 'openboot.bin'):
            (temp / name).write_bytes(b'\0')
        shutil.copyfile(out / 'reset.bin', temp / 'reset.bin')
        image = str(out / 'openbios-hype.bin').replace(',', ',,')
        return args + ['-L', str(temp), '-device',
                       f'loader,file={image},addr=0x100000,force-raw=on']
    if arch == 'riscv64':
        return args + ['-cpu', 'rv64,h=' + ('off' if disabled else 'on'),
                       '-kernel', str(out / 'openbios-sbi.elf')]
    return args + ['-cpu', 'cortex-a57', '-kernel', str(out / 'openbios-builtin.elf')]


def check(vm, arch, disabled):
    def expect(line, token):
        start = len(vm.log)
        vm.command(line, 40)
        text = vm.text(start)
        if token not in text or 'undefined word' in text:
            raise ConsoleError(f'{line!r} expected {token!r}, got {text!r}')

    vm.boot()
    tree = 'dev /hypervisor .properties device-end'
    if disabled:
        expect(tree, '"disabled"')
        expect('d# 32 mb create-domain', 'Virtualization unavailable')
        expect('1 2 + .', '3  ok')
        return
    expect(tree, PORTS[arch][0])
    expect('hype-test', 'unmapped read trapped ok.')
    for i in (1, 2):
        expect('d# 32 mb create-domain', f'Created domain {i}')
    expect('1 2 link-domains', 'Channel connected')
    expect('1 2 link-network', 'Network connected')
    send = '" 123456789abcde" " write" nic $call-method .'
    read = 'packet h# 600 " read" nic $call-method .'
    expect('1 d# 32 mb grant-control', 'Control granted')
    for i in (1, 2):
        expect(f'{i} start-domain', 'Domain started')
        expect(f'{i} console', f'[guest {i}]')
        expect('" /network" open-dev constant nic', ' ok')
        expect('h# 600 alloc-mem constant packet', ' ok')
        expect(read, '-2  ok')
        expect(f': identity-value {i} ;', ' ok')
        if i == 1:
            expect('d# 32 ctl-create .', ' 3  ok')
            expect('d# 32 ctl-create .', ' 0  ok')
            expect('2 ctl-destroy .', ' 0  ok')
            expect('3 ctl-destroy .', ' 1  ok')
            expect('" hello" send-message .', '-1  ok')
        else:
            expect(send, ' E  ok')
            expect('receive-message type', 'hello ok')
            expect('d# 32 ctl-create .', ' 0  ok')
            expect('" reply" send-message .', '-1  ok')
        expect('detach', f'Detached from domain {i}')
    expect('1 console', '[guest 1]')
    expect(read, ' E  ok')
    expect('packet h# e type', '123456789abcde ok')
    expect('detach', 'Detached from domain 1')
    expect('1 unlink-network', 'Network disconnected')
    expect('2 console', '[guest 2]')
    expect(send, ' E  ok')
    expect('detach', 'Detached from domain 2')
    expect('hype-test', 'unmapped read trapped ok.')
    for i in (1, 2):
        expect(f'{i} stop-domain', 'Domain stopped')
        expect(f'{i} start-domain', 'Domain started')
        expect(f'{i} console', f'[guest {i}]')
        expect('identity-value .', f'{i}  ok')
        expect(read, '-2  ok')
        if i == 1:
            expect('receive-message type', 'reply ok')
        else:
            expect('channel-peer .', ' 0  ok')
        if i == 1:
            vm.key('wait-message send-message .\r', 'wait-message send-message .')
        start = len(vm.log)
        vm.key('\x1d', 'Detached from domain')
        vm.wait(PROMPT, 10, start)
        if i == 1:
            expect('2 console', '[guest 2]')
            expect('" ping" send-message . wait-message type', '-1 ping ok')
            expect('detach', 'Detached from domain 2')
        expect(f'{i} show-registers', 'pc=')
        expect(f'{i} reset-domain', 'Domain reset')
        expect(f'{i} start-domain', 'Domain started')
        expect(f'{i} console', 'OF Hype guest')
        expect('" identity-value" $find . 2drop', ' 0  ok')
        expect('detach', f'Detached from domain {i}')
        expect(f'{i} stop-domain', 'Domain stopped')
        expect(f'{i} destroy-domain', 'Domain destroyed')
    check_disk(expect)
    check_preemption(vm, expect)
    expect('1 2 + .', '3  ok')


def check_preemption(vm, expect):
    for i in (1, 2):
        expect('d# 32 mb create-domain', f'Created domain {i}')
        expect(f'{i} start-domain', 'Domain started')
    expect('1 console', '[guest 1]')
    expect(': spin begin again ;', ' ok')
    vm.key('spin\r', 'spin')
    start = len(vm.log)
    vm.key('\x1d', 'Detached from domain')
    vm.wait(PROMPT, 10, start)
    expect('2 console', '[guest 2]')
    expect('3 4 + .', '7  ok')
    expect('detach', 'Detached from domain 2')
    out = vm.command('1 show-registers', 20)
    if not re.search(r'preemptions=[1-9]', out):
        raise ConsoleError(f'no timer exit: {out!r}')
    expect('1 reset-domain', 'Domain reset')
    expect('2 stop-domain', 'Domain stopped')
    for i in (1, 2):
        expect(f'{i} destroy-domain', 'Domain destroyed')


def check_disk(expect):
    for i in (1, 2):
        expect('d# 32 mb create-domain', f'Created domain {i}')
    expect('1 2 serve-disk', 'Disk service connected')
    for i in (1, 2):
        expect(f'{i} start-domain', 'Domain started')
    expect('2 console', '[guest 2]')
    expect('" disk" open-dev constant disk-ih', ' ok')
    expect('h# 200 alloc-mem constant buf', ' ok')
    expect('buf h# 200 h# 55 fill', ' ok')
    expect('buf 1 1 " write-blocks" disk-ih $call-method .', ' 1  ok')
    expect('buf h# 200 erase', ' ok')
    read = 'buf 1 1 " read-blocks" disk-ih $call-method .'
    expect('detach', 'Detached from domain 2')
    expect('1 stop-domain', 'Domain stopped')
    expect('2 console', '[guest 2]')
    expect(read, ' 0  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 start-domain', 'Domain started')
    expect('2 console', '[guest 2]')
    expect(read, ' 1  ok')
    expect('buf c@ .', ' 55  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 show-registers', 'requests=')
    expect('1 stop-domain', 'Domain stopped')
    expect('1 destroy-domain', 'Domain destroyed')
    expect('d# 32 mb create-domain', 'Created domain 1')
    expect('1 start-domain', 'Domain started')
    expect('2 console', '[guest 2]')
    expect(read, ' 0  ok')
    expect('detach', 'Detached from domain 2')
    for i in (1, 2):
        expect(f'{i} stop-domain', 'Domain stopped')
        expect(f'{i} destroy-domain', 'Domain destroyed')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-ports'))
    parser.add_argument('-i', '--interactive', action='store_true')
    parser.add_argument('--kernel', type=Path, help='native Linux Image')
    parser.add_argument('--disk', type=Path, help='writable raw image for /hostdisk')
    parser.add_argument('--disk2', type=Path, help='second raw image for /hostdisk2')
    parser.add_argument('arch', choices=PORTS)
    args = parser.parse_args()
    if args.disk2 and not args.disk:
        parser.error('--disk2 requires --disk')
    with tempfile.TemporaryDirectory() as directory:
        for disabled in ([False, True] if args.arch in ('arm64', 'riscv64') else [False]):
            cmd = machine(args.arch, args.build, Path(directory), disabled)
            if args.interactive:
                with host_resources(cmd, args.arch, Path(directory), args.disk, args.kernel, args.disk2) as command:
                    try:
                        return subprocess.call(command)
                    except KeyboardInterrupt:
                        return 130
            if args.disk or args.kernel:
                parser.error('--disk or --kernel requires --interactive')
            with Console(cmd) as vm:
                try:
                    check(vm, args.arch, disabled)
                finally:
                    print(vm.text())
            print('PASS', args.arch, 'disabled' if disabled else 'enabled')


if __name__ == '__main__':
    sys.exit(main())
