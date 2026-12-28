#!/usr/bin/env python3
"""Require an independent sun4v timer, even with guest interrupts masked."""
import argparse
from pathlib import Path
import re
import subprocess
import tempfile

from ports import Console, ConsoleError, PROMPT, host_resources, machine


def check(vm):
    def expect(line, token):
        text = vm.command(line)
        if token not in text:
            raise ConsoleError(f'{line}: {text}')

    vm.boot()
    expect('d# 64 mb create-domain', 'Created domain 1')
    expect('1 attach-disk /hostdisk', 'Attached disk')
    expect('1 start-domain', 'Domain started')
    expect('1 show-registers', 'timer=hstick real-tlb=yes')
    expect('1 console', 'OF Hype guest')
    expect('" disk" open-dev constant di', ' ok')
    expect('h# 400000 0 1 " read-blocks" di $call-method .', ' 1  ok')
    expect('h# 400040 call-c', ' ok')
    expect('h# 402000 l@ . h# 402004 l@ .', '1234ABCD 1234ABCD')
    vm.key('h# 400000 call-c\r', '400000 call-c')
    start = len(vm.log)
    vm.key('\x1d', 'Detached from domain', 5)
    vm.wait(PROMPT, 5, start)
    expect('1 stop-domain', 'Domain stopped')

    def masked_exit():
        registers = vm.command('1 show-registers')
        count = re.search(r'preemptions=(\d+)', registers)
        if not count or 'exit=5e' not in registers or not re.search(r'pc=40000[8c] ', registers):
            raise ConsoleError(f'expected HSTICK in masked loop: {registers}')
        return int(count[1])

    before = masked_exit()
    expect('1 start-domain', 'Domain started')
    expect('d# 32 mb create-domain', 'Created domain 2')
    expect('2 start-domain', 'Domain started')
    expect('2 console', 'OF Hype guest')
    expect('3 4 + .', '7  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 stop-domain', 'Domain stopped')
    if masked_exit() <= before:
        raise ConsoleError('no new timer exit after resuming the loop')
    expect('1 reset-domain', 'Domain reset')
    expect('1 start-domain', 'Domain started')
    expect('1 show-registers', 'timer=hstick real-tlb=yes')
    expect('1 console', 'OF Hype guest')
    expect('" disk" open-dev constant di', ' ok')
    expect('h# 400000 0 1 " read-blocks" di $call-method .', ' 1  ok')
    expect('h# 400080 call-c', 'Unexpected guest exit')
    expect('1 show-registers', 'exit=3f info=4000000')
    expect('1 destroy-domain', 'Domain destroyed')
    expect('2 stop-domain', 'Domain stopped')
    expect('2 destroy-domain', 'Domain destroyed')
    expect('hype-test', 'unmapped read trapped ok.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-ports'))
    parser.add_argument('--cross', default='sparc64-elf-')
    args = parser.parse_args()
    with tempfile.TemporaryDirectory() as directory:
        temp = Path(directory)
        obj = temp / 'spin.o'
        disk = temp / 'spin.raw'
        src = Path(__file__).with_name('sun4v-spin.S')
        subprocess.run([args.cross + 'as', '-64', '-Av9v', src, '-o', obj], check=True)
        subprocess.run([args.cross + 'objcopy', '-O', 'binary', obj, disk], check=True)
        disk.write_bytes(disk.read_bytes().ljust(512, b'\0'))
        cmd = machine('sparc64', args.build, temp)
        with host_resources(cmd, 'sparc64', temp, disk) as command, Console(command) as vm:
            try:
                check(vm)
            finally:
                print(vm.text())
    print('PASS sun4v masked guest preemption')


if __name__ == '__main__':
    main()
