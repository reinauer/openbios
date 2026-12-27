"""A web server on a bad network, for a network card in QEMU.

It has an Ethernet of its own, and answers DHCP, ARP, DNS and TCP itself. So it
can lose packets, send them twice or in the wrong order, which QEMU's own
network never does.

Copyright (C) 2026 Stefan Reinauer

See the file "COPYING" for further information about
the copyright and warranty status of this work.
"""

import socket
import struct
import threading
import time

SERVER_MAC = b'\x02\0\0\0\0\1'
SERVER = bytes([10, 0, 0, 1])
CLIENT = bytes([10, 0, 0, 2])
NAME = 'www.example.org'

FIN, SYN, RST, PSH, ACK = 1, 2, 4, 8, 16
SEGMENT = 1460
START = 0xffffff00              # the sequence numbers wrap around


def checksum(data):
    data += b'\0' * (len(data) & 1)
    total = sum(struct.unpack('>%dH' % (len(data) // 2), data))
    while total >> 16:
        total = (total & 0xffff) + (total >> 16)
    return total ^ 0xffff


class Connection:
    def __init__(self, port, seq):
        self.port = port
        self.expect = (seq + 1) & 0xffffffff
        self.request = b''
        self.data = None        # the answer
        self.acked = 0          # bytes of it that have arrived
        self.sent = 0
        self.window = 0
        self.time = 0
        self.repeats = 0        # how often it answered the same
        self.closed = False


class WebServer(threading.Thread):
    """Serves FILES, a dictionary of paths and complete answers. LOSS is a
    function that gets the number of a packet and returns how often it
    arrives; SWAP is every how many packets two change places."""

    def __init__(self, files, loss=lambda n: 1, swap=0):
        super().__init__(daemon=True)
        self.files = files
        self.loss = loss
        self.swap = swap
        self.held = None
        self.count = 0
        self.requests = []
        self.errors = []
        self.connections = {}
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.sock.bind(('127.0.0.1', 0))
        self.sock.settimeout(0.02)
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
            s.bind(('127.0.0.1', 0))
            self.peer = s.getsockname()
        self.done = False

    def netdev(self, name):
        return 'socket,id=%s,udp=127.0.0.1:%d,localaddr=127.0.0.1:%d' % (
            name, self.sock.getsockname()[1], self.peer[1])

    def __enter__(self):
        self.start()
        return self

    def __exit__(self, *args):
        self.done = True
        self.join()
        self.sock.close()

    def run(self):
        while not self.done:
            try:
                frame = self.sock.recv(4096)
            except (socket.timeout, OSError):
                frame = None
            if frame and self.arrives():
                self.receive(frame)
            for c in self.connections.values():
                self.push(c)

    def arrives(self):
        self.count += 1
        return self.loss(self.count)

    def transmit(self, frame):
        frames = [frame] * self.arrives()
        if self.swap and frames and self.count % self.swap == 0:
            self.held, old = frames[0], self.held
            frames = [old] if old else []
        elif self.held and frames:
            frames.append(self.held)
            self.held = None
        for f in frames:
            self.sock.sendto(f.ljust(60, b'\0'), self.peer)

    def send_ip(self, protocol, data, to=CLIENT):
        header = struct.pack('>BBHHHBBH', 0x45, 0, 20 + len(data), self.count
                             & 0xffff, 0x4000, 64, protocol, 0) + SERVER + to
        header = (header[:10] + struct.pack('>H', checksum(header)) +
                  header[12:])
        self.transmit(self.client + SERVER_MAC + b'\x08\0' + header + data)

    def send_udp(self, source, port, data, to=CLIENT):
        self.send_ip(17, struct.pack('>HHHH', source, port, 8 + len(data), 0) +
                     data, to)

    def receive(self, frame):
        kind, data = frame[12:14], frame[14:]
        self.client = frame[6:12]
        if kind == b'\x08\x06' and data[24:28] == SERVER and data[7] == 1:
            self.transmit(self.client + SERVER_MAC + kind + data[:7] + b'\2' +
                          SERVER_MAC + SERVER + data[8:18])
        if kind != b'\x08\0':
            return
        size, = struct.unpack('>H', data[2:4])
        protocol, body = data[9], data[20:size]
        if protocol == 17:
            source, port = struct.unpack('>HH', body[:4])
            if port == 67:
                self.dhcp(body[8:])
            elif port == 53:
                self.dns(source, body[8:])
        elif protocol == 6:
            pseudo = data[12:20] + struct.pack('>HH', 6, len(body))
            if checksum(pseudo + body):
                self.errors.append('wrong TCP checksum')
            self.tcp(body)

    def dhcp(self, data):
        kind = {1: 2, 3: 5}.get(data[data.index(b'\x35\1', 240) + 2])
        if not kind:
            return
        out = (b'\2\1\6\0' + data[4:8] + b'\0' * 8 + CLIENT + SERVER +
               b'\0' * 4 + data[28:44]).ljust(236, b'\0')
        out += (b'\x63\x82\x53\x63\x35\1' + bytes([kind]) + b'\x36\4' + SERVER +
                b'\1\4\xff\xff\xff\0\6\4' + SERVER + b'\x33\4\0\0\x0e\x10\xff')
        self.send_udp(67, 68, out, b'\xff' * 4)

    def dns(self, port, data):
        question = data[12:]
        labels = b''.join(bytes([len(x)]) + x
                          for x in NAME.encode().split(b'.')) + b'\0\0\1\0\1'
        if question != labels:          # no such name
            self.send_udp(53, port, data[:2] + b'\x81\x83\0\1\0\0\0\0\0\0' +
                          question)
            return
        # Another name, and the address of that
        cname = b'\xc0\x0c\0\5\0\1\0\0\0\x3c\0\6\3web\xc0\x10'
        address = b'\xc0\x2d\0\1\0\1\0\0\0\x3c\0\4' + SERVER
        self.send_udp(53, port, data[:2] + b'\x81\x80\0\1\0\2\0\0\0\0' +
                      question + cname + address)

    def send_tcp(self, c, seq, flags, data=b''):
        header = struct.pack('>HHIIBBHHH', 80, c.port, seq & 0xffffffff,
                             c.expect, 0x50, flags, 8192, 0, 0)
        pseudo = SERVER + CLIENT + struct.pack('>HH', 6, 20 + len(data))
        total = checksum(pseudo + header + data)
        self.send_ip(6, header[:16] + struct.pack('>H', total) + b'\0\0' + data)

    def tcp(self, body):
        port, to, seq, ack, size, flags, window = struct.unpack('>HHIIBBH',
                                                                body[:16])
        data = body[(size >> 4) * 4:]
        c = self.connections.get(port)
        if to != 80:
            self.send_ip(6, self.refuse(port, to, seq))
            return
        if flags & SYN:
            if not c or c.data is not None or c.closed:
                c = self.connections[port] = Connection(port, seq)
            self.send_tcp(c, START, SYN | ACK)
            return
        if not c:
            return
        c.window = window
        if seq == c.expect and data:
            c.expect = (seq + len(data)) & 0xffffffff
            c.request += data
        if c.request.endswith(b'\r\n\r\n') and c.data is None:
            words = c.request.split()
            self.requests.append(words[1].decode())
            if b'Host: ' not in c.request:
                self.errors.append('no Host')
            c.data = self.files.get(words[1].decode(),
                                    b'HTTP/1.1 404 Not Found\r\n\r\nNo\n')
        if c.data is None:
            c.closed = c.closed or bool(flags & RST)
            return
        got = (ack - START - 1) & 0xffffffff
        if c.acked < got <= len(c.data) + 1:
            c.acked = got
            c.sent = max(c.sent, got)
            c.time = time.monotonic()
            c.repeats = 0
        elif got == c.acked and not data and c.sent > c.acked:
            c.repeats += 1
            if c.repeats == 3:          # something is missing
                c.sent = c.acked
        if data and not c.sent:
            self.send_tcp(c, START + 1, ACK)
        if flags & (FIN | RST):
            c.closed = True

    @staticmethod
    def refuse(port, to, seq):
        header = struct.pack('>HHIIBBHHH', to, port, 0, (seq + 1) & 0xffffffff,
                             0x50, RST | ACK, 0, 0, 0)
        pseudo = SERVER + CLIENT + struct.pack('>HH', 6, 20)
        return (header[:16] + struct.pack('>H', checksum(pseudo + header)) +
                b'\0\0')

    def push(self, c):
        """Send what fits into the window, and again what got no answer."""
        if c.data is None or c.closed:
            return
        if c.sent > c.acked and time.monotonic() > c.time + 0.1:
            c.sent = c.acked
        while c.sent <= len(c.data) and c.sent - c.acked < c.window - SEGMENT:
            part = c.data[c.sent:c.sent + SEGMENT]
            last = c.sent + len(part) == len(c.data)
            self.send_tcp(c, START + 1 + c.sent, ACK | (FIN if last else 0),
                          part)
            if c.sent == c.acked:
                c.time = time.monotonic()
            c.sent += len(part) + last
