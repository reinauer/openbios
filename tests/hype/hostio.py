"""QEMU test fixture for a host disk on boards without a common disk bus."""
import contextlib
import fcntl
import mmap
import os
import stat
import struct
import threading

MIB = 1 << 20
OFFSET = 64 * MIB
DATA = 4096
MAX_IO = 65536


def serve(mem, fd, sectors, stop):
    while not stop.wait(0.0005):
        op = mem[16]
        if op not in (1, 2):
            continue
        sector, count = struct.unpack_from('>II', mem, 20)
        size = count * 512
        if not 0 < size <= MAX_IO or sector + count > sectors:
            mem[16] = 4
            continue
        try:
            if op == 2:
                done = os.pwrite(fd, mem[DATA:DATA + size], sector * 512)
                os.fsync(fd)
            else:
                data = os.pread(fd, size, sector * 512)
                done = len(data)
                mem[DATA:DATA + done] = data
            mem[16] = 3 if done == size else 4
        except OSError:
            mem[16] = 4


@contextlib.contextmanager
def host_resources(cmd, arch, temp, disk):
    if disk is None:
        yield cmd
        return
    size = 1024 if arch == 'ppc64' else 256
    with contextlib.ExitStack() as stack:
        image = stack.enter_context(disk.open('r+b'))
        fcntl.flock(image, fcntl.LOCK_EX | fcntl.LOCK_NB)
        info = os.fstat(image.fileno())
        if not stat.S_ISREG(info.st_mode) or info.st_size % 512 or not 0 < info.st_size < 1 << 41:
            raise ValueError('expected a nonempty raw image of whole 512-byte sectors')
        sectors = info.st_size // 512
        ram = temp / 'host.ram'
        backing = stack.enter_context(ram.open('x+b'))
        backing.truncate(size * MIB)
        mem = stack.enter_context(mmap.mmap(backing.fileno(), MIB, offset=OFFSET))
        struct.pack_into('>8sI', mem, 0, b'OFHYPE01', sectors)
        stop = threading.Event()
        worker = threading.Thread(target=serve, args=(mem, image.fileno(), sectors, stop))
        worker.start()
        stack.callback(worker.join)
        stack.callback(stop.set)
        cmd = cmd.copy()
        cmd[cmd.index('-M') + 1] += ',memory-backend=ram'
        path = str(ram).replace(',', ',,')
        yield cmd + ['-object', f'memory-backend-file,id=ram,size={size}M,mem-path={path},share=on']
