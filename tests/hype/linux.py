#!/usr/bin/env python3
"""Boot the test bzImage under OF Hype and switch between two domains."""

import argparse
import os
from pathlib import Path
import re
import sys

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
from console import Console, PROMPT


def check(c):
    def expect(cmd, result):
        out = c.command(cmd, 60)
        if result not in out:
            raise RuntimeError(f'{cmd!r} returned {out!r}')

    def detach():
        start = len(c.log)
        c.key('\x1d', 'Detached from domain 1')
        c.wait(PROMPT, 10, start)

    c.boot()
    expect('d# 256 mb create-domain', 'Created domain 1')
    expect('1 start-domain', 'Domain started')
    expect('1 console', 'OF Hype guest')
    start = len(c.log)
    c.send('boot')
    c.wait(re.compile(rb'OF Hype Linux ready.*# ', re.S), 60, start)
    c.key('uname -a\r', 'x86_64 GNU/Linux')
    c.key('sleep 1 && echo $((11*11))\r', '\n121\r\n')
    detach()
    expect('1 show-registers', 'amd-svm exit=')
    expect('1 stop-domain', 'Domain stopped')
    expect('d# 64 mb create-domain', 'Created domain 2')
    expect('2 start-domain', 'Domain started')
    expect('2 console', 'OF Hype guest')
    expect('6 7 * .', '2A  ok')
    expect('detach', 'Detached from domain 2')
    expect('1 start-domain', 'Domain started')
    c.key('1 console\r', 'Ctrl-]')
    c.key('echo $((33*33))\r', '\n1089\r\n')
    detach()
    for i in (1, 2):
        expect(f'{i} stop-domain', 'Domain stopped')
        expect(f'{i} destroy-domain', 'Domain destroyed')
    expect('hype-test', 'unmapped read trapped ok.')


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument('-b', '--build', type=Path, default=Path('obj-hype'))
    parser.add_argument('-i', '--interactive', action='store_true',
                        help='open a serial console instead of running the test')
    parser.add_argument('--qemu', default='qemu-system-x86_64')
    parser.add_argument('kernel', type=Path)
    args = parser.parse_args()
    build = args.build / 'obj-amd64'
    if not 0 < args.kernel.stat().st_size <= 8 * 1024 * 1024:
        parser.error('the optional boot module must fit in 8 MiB')
    command = [args.qemu, '-machine', 'q35,accel=tcg', '-cpu', 'max,+svm,+npt,enforce',
               '-m', '640', '-display', 'none', '-monitor', 'none', '-serial', 'stdio',
               '-nic', 'none', '-kernel', build / 'openbios.multiboot',
               '-initrd', str(build / 'openbios-amd64.dict') + ',' + str(args.kernel)]
    if args.interactive:
        os.execvp(args.qemu, command)
    with Console(command) as c:
        try:
            check(c)
        finally:
            print(c.text())


if __name__ == '__main__':
    main()
