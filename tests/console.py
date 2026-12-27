# Drive the Open Firmware prompt of an emulated machine
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.

import os
import re
import select
import subprocess
import time

PROMPT = re.compile(rb'(?:^|[\r\n])(?:\[guest \d+\] )?(-?[0-9A-Fa-f]+) > $')
ESCAPE = re.compile(rb'\x1b\[[0-9;?]*[A-Za-z]')


class ConsoleError(Exception):
    pass


class Console:
    """A QEMU whose serial port is connected to a pipe."""

    def __init__(self, argv, boot_timeout=60):
        self.argv = argv
        self.log = bytearray()
        self.proc = subprocess.Popen(argv, stdin=subprocess.PIPE,
                                     stdout=subprocess.PIPE,
                                     stderr=subprocess.STDOUT, bufsize=0)
        self.boot_timeout = boot_timeout

    def __enter__(self):
        return self

    def __exit__(self, *args):
        self.close()

    def close(self):
        if self.proc.poll() is None:
            self.proc.kill()
        self.proc.wait()
        self.proc.stdout.close()
        try:
            self.proc.stdin.close()
        except OSError:
            pass

    def text(self, start=0):
        return ESCAPE.sub(b'', bytes(self.log[start:])).decode('latin-1')

    def _fill(self, timeout):
        """Read what there is. False if nothing came, or QEMU has ended."""
        ready, _, _ = select.select([self.proc.stdout], [], [], timeout)
        if not ready:
            return False
        data = os.read(self.proc.stdout.fileno(), 65536)
        self.log += data
        return bool(data)

    def wait(self, pattern, timeout, start=0):
        """Wait until the output from START on matches a compiled PATTERN."""
        end = time.monotonic() + timeout
        while True:
            m = pattern.search(ESCAPE.sub(b'', bytes(self.log[start:])))
            if m:
                return m
            left = end - time.monotonic()
            if left <= 0:
                raise ConsoleError('timeout after %d s, waiting for %s' %
                                   (timeout, pattern.pattern.decode()))
            if not self._fill(left) and self.proc.poll() is not None:
                raise ConsoleError('QEMU ended with status %d' %
                                   self.proc.returncode)

    def boot(self):
        self.wait(PROMPT, self.boot_timeout)

    def send(self, line):
        self.proc.stdin.write(line.encode('latin-1') + b'\r')

    def key(self, key, answer, timeout=20):
        """Press a key, and wait for a text."""
        start = len(self.log)
        self.proc.stdin.write(key.encode('latin-1'))
        self.wait(re.compile(re.escape(answer.encode('latin-1'))), timeout,
                  start)

    def command(self, line, timeout=20):
        """Run a command line, and return what it printed."""
        start = len(self.log)
        self.send(line)
        # The echo of the line must not be taken for the next prompt
        self.wait(re.compile(rb'[\r\n]?' + re.escape(line.encode('latin-1'))),
                  timeout, start)
        self.wait(PROMPT, timeout, start)
        out = self.text(start).replace('\r', '')
        out = out.split(line, 1)[-1]
        return re.sub(PROMPT.pattern.decode('ascii'), '', out)

    def wait_exit(self, timeout):
        """Wait until QEMU ends by itself."""
        end = time.monotonic() + timeout
        while self.proc.poll() is None:
            if time.monotonic() > end:
                raise ConsoleError('the machine is still running')
            self._fill(0.1)
        return self.proc.returncode
