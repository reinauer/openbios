#!/usr/bin/env python3
"""Run the OpenBIOS tests in QEMU.

  tests/run.py                      everything that has been built
  tests/run.py ppc sparc64          some targets, or machines (ppc-mac99)
  tests/run.py -k disk              tests whose name contains "disk"
"""
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

import argparse
import concurrent.futures
import functools
import os
import shutil
import subprocess
import sys
import tempfile
import time
import traceback

import cases
import machines
from console import Console, ConsoleError


class Test:
    def __init__(self, machine, objdir, name, fn, param, options):
        self.machine = machine
        self.objdir = objdir
        self.name = '%s/%s' % (machine.name, name)
        self.fn = fn
        self.param = param
        self.options = options
        self.consoles = []
        self.dir = None

    def path(self, name):
        return os.path.join(self.dir, name)

    def disk(self, kind, data, name='disk.img'):
        if kind == 'emmc' and not has_device(self.machine, 'emmc'):
            raise cases.Skip('this QEMU has no eMMC')
        if kind in ('sd', 'emmc'):      # QEMU wants a power of two
            size = 1 << max(20, (len(data) - 1).bit_length())
            data = data + bytes(size - len(data))
        with open(self.path(name), 'wb') as f:
            f.write(data)
        return self.machine.disk_args(kind, self.path(name))

    def network(self, model, files, bootfile):
        """A network card, and a server that offers FILES with TFTP."""
        root = self.path('tftp')
        os.makedirs(root, exist_ok=True)
        for name, data in files.items():
            with open(os.path.join(root, name), 'wb') as f:
                f.write(data)
        return self.machine.nic_args(model, root, bootfile)

    def boot(self, extra=(), reset=False, without=(), prompt=True):
        extra = list(extra)
        if not reset:
            extra.append('-no-reboot')
        command = [word for word in self.machine.command(self.objdir, extra)
                   if word not in without]
        console = Console(command, self.options.timeout)
        self.consoles.append(console)
        if not prompt:
            return console
        try:
            console.boot()
        except ConsoleError:
            console.close()
            raise
        return console

    def run(self):
        start = time.monotonic()
        self.dir = tempfile.mkdtemp(prefix='obtest-')
        error = None
        try:
            if self.param is None:
                self.fn(self)
            else:
                self.fn(self, self.param)
        except cases.Skip as e:
            return self, 'skip', str(e), time.monotonic() - start
        except (AssertionError, ConsoleError) as e:
            error = str(e) or traceback.format_exc()
        except Exception:
            error = traceback.format_exc()
        finally:
            for c in self.consoles:
                c.close()
            shutil.rmtree(self.dir, ignore_errors=True)
        if error and self.options.logs:
            os.makedirs(self.options.logs, exist_ok=True)
            log = os.path.join(self.options.logs,
                               self.name.replace('/', '.') + '.log')
            with open(log, 'w') as f:
                for c in self.consoles:
                    f.write(' '.join(c.argv) + '\n' + c.text() + '\n')
                f.write('\n' + error + '\n')
            error += '\nlog: ' + log
        return (self, 'FAIL' if error else 'ok', error,
                time.monotonic() - start)


@functools.lru_cache(maxsize=None)
def device_list(exe):
    return subprocess.run([exe, '-device', 'help'], stdout=subprocess.PIPE,
                          stderr=subprocess.STDOUT, text=True).stdout


def has_device(machine, name):
    return 'name "%s"' % name in device_list(machine.command('')[0])


def has_qemu(machine):
    exe = machine.command('')[0]
    return shutil.which(exe) is not None


@functools.lru_cache(maxsize=None)
def machine_list(exe):
    out = subprocess.run([exe, '-M', 'help'], stdout=subprocess.PIPE,
                         stderr=subprocess.STDOUT, text=True).stdout
    return {line.split()[0] for line in out.splitlines()[1:] if line.strip()}


def has_machine(machine):
    exe, _, name = machine.command('')[:3]
    return name.split(',')[0] in machine_list(exe)


def main():
    p = argparse.ArgumentParser(description=__doc__,
                                formatter_class=argparse.RawTextHelpFormatter)
    p.add_argument('names', nargs='*', help='targets or machines')
    p.add_argument('-b', '--build', default=cases.ROOT,
                   help='directory with the obj-* directories')
    p.add_argument('-k', '--filter', default='', help='part of a test name')
    p.add_argument('-j', '--jobs', type=int,
                   default=max(1, (os.cpu_count() or 2) // 2))
    p.add_argument('-t', '--timeout', type=int, default=60,
                   help='seconds to wait for the prompt')
    p.add_argument('-l', '--logs', help='keep the output of failed tests here')
    p.add_argument('--list', action='store_true', help='only list the tests')
    p.add_argument('--strict', action='store_true',
                   help='fail when a target or a QEMU is missing, but\n'
                        'only if you name it for the machines that no\n'
                        'release of QEMU has')
    options = p.parse_args()

    known = {m.name for m in machines.MACHINES}
    known |= {m.target for m in machines.MACHINES}
    for name in options.names:
        if name not in known:
            p.error('unknown target or machine: ' + name)

    tests, missing, required = [], [], 0
    for m in machines.MACHINES:
        if options.names and not {m.name, m.target} & set(options.names):
            continue
        objdir = machines.find_objdir(options.build, m.target)
        if not objdir:
            missing.append('%s: obj-%s is not built' % (m.name, m.target))
        elif not has_qemu(m):
            missing.append('%s: no qemu-system-%s' % (m.name, m.qemu))
        elif not has_machine(m):
            missing.append('%s: this QEMU does not have the machine' % m.name)
        else:
            for name, fn, param in cases.cases_for(m):
                if options.filter in name:
                    tests.append(Test(m, objdir, name, fn, param, options))
            continue
        required += m.released or bool(options.names)
    for line in missing:
        print('skip  ' + line)
    if options.list:
        for t in tests:
            print(t.name)
        return 0

    failed = 0
    with concurrent.futures.ThreadPoolExecutor(options.jobs) as pool:
        for done in concurrent.futures.as_completed(
                [pool.submit(t.run) for t in tests]):
            t, state, detail, seconds = done.result()
            print('%-5s %-32s %5.1fs' % (state, t.name, seconds))
            if detail:
                print('      ' + detail.strip().replace('\n', '\n      '))
            sys.stdout.flush()
            failed += state == 'FAIL'
    print('%d tests, %d failed, %d machines skipped' %
          (len(tests), failed, len(missing)))
    return 1 if failed or not tests or (required and options.strict) else 0


if __name__ == '__main__':
    sys.exit(main())
