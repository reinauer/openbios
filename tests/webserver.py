"""A web server on a bad network, for a network card in QEMU.

It has an Ethernet of its own, and answers DHCP, ARP, DNS and TCP itself. So it
can lose packets, send them twice or in the wrong order, which QEMU's own
network never does. With IPv6, it is a router as well, and the web server is
behind it.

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
ROUTER6 = bytes.fromhex('fe80000000000000000000000000ab01')
SERVER6 = bytes.fromhex('20010db8000100000000000000000001')
PREFIX6 = bytes.fromhex('20010db8000200000000000000000000')
URL6 = '[2001:db8:1::1]'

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
    arrives; SWAP is every how many packets two change places. IP6 is 'only'
    for a network without IPv4, and 'both' for one where the name has nothing
    but an IPv6 address."""

    def __init__(self, files, loss=lambda n: 1, swap=0, ip6=None):
        super().__init__(daemon=True)
        self.files = files
        self.loss = loss
        self.swap = swap
        self.ip6 = ip6
        self.client6 = None     # the address
        self.groups = set()     # that it listens to
        self.neighbour = False  # has it told us its Ethernet address?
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
            if not frame and self.held:
                # Nothing else comes that could overtake it
                self.sock.sendto(self.held.ljust(60, b'\0'), self.peer)
                self.held = None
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

    def send_ip6(self, protocol, source, to, data):
        if protocol == 58:
            total = checksum(source + to + struct.pack('>II', len(data), 58) +
                             data)
            data = data[:2] + struct.pack('>H', total) + data[4:]
        self.transmit(self.client + SERVER_MAC + b'\x86\xdd' +
                      struct.pack('>IHBB', 0x60000000, len(data), protocol,
                                  255) + source + to + data)

    def receive6(self, data):
        size, protocol, hops = struct.unpack('>HBB', data[4:8])
        source, to, body = data[8:24], data[24:40], data[40:40 + size]
        if protocol == 0:
            self.report(source, to, hops, body)
            return
        if checksum(data[8:40] + struct.pack('>II', size, protocol) + body):
            self.errors.append('wrong checksum of protocol %d' % protocol)
        if protocol == 58:
            if hops != 255:
                self.errors.append('wrong hop limit')
            if body[0] == 133:          # who is a router?
                out = struct.pack('>BBHBBHII', 134, 0, 0, 64, 0, 1800, 0, 0)
                out += b'\1\1' + SERVER_MAC
                out += b'\3\4\x40\xc0' + b'\0\0\x0e\x10' * 2 + bytes(4)
                out += PREFIX6
                out += b'\x19\3\0\0\0\0\x0e\x10' + SERVER6
                self.send_ip6(58, ROUTER6, source, out)
            elif body[0] == 135 and body[8:24] == ROUTER6:
                self.send_ip6(58, ROUTER6, source, struct.pack(
                    '>BBHI', 136, 0, 0, 0xe0000000) + ROUTER6 + b'\2\1' +
                    SERVER_MAC)
            elif body[0] == 135:
                self.errors.append('no neighbour: ' + body[8:24].hex())
            elif body[0] == 136:
                if body[8:24] == self.client6 and body[26:32] == self.client:
                    self.neighbour = True
            return
        if to != SERVER6 or source[:8] != PREFIX6[:8]:
            self.errors.append('wrong address')
            return
        self.client6 = source
        if protocol == 17 and body[2:4] == b'\0\x35':
            self.dns(struct.unpack('>H', body[:2])[0], body[8:])
        elif protocol == 6:
            self.tcp(body)

    def report(self, source, to, hops, data):
        """The groups that the client listens to, MLD version 2"""
        body = data[8:]
        if (data[:8] != b'\x3a\0\5\2\0\0\1\0' or hops != 1 or
                to != bytes.fromhex('ff02' + '0' * 26 + '16') or
                body[:2] != b'\x8f\0' or body[6:12] != b'\0\1\4\0\0\0' or
                checksum(source + to + struct.pack('>II', len(body), 58) +
                         body)):
            self.errors.append('wrong report of groups: ' + data.hex())
        self.groups.add(body[12:28])

    def who_is_client(self):
        group = bytes.fromhex('ff0200000000000000000001ff') + self.client6[13:]
        if group not in self.groups:
            return              # like switches and access points that filter
        self.send_ip6(58, ROUTER6, group, struct.pack(
            '>BBHI', 135, 0, 0, 0) + self.client6 + b'\1\1' + SERVER_MAC)

    def pseudo(self, protocol, size):
        if self.ip6:
            return SERVER6 + self.client6 + struct.pack('>II', size, protocol)
        return SERVER + CLIENT + struct.pack('>HH', protocol, size)

    def send_ip(self, protocol, data, to=CLIENT):
        if protocol == 6 and self.ip6 or self.ip6 == 'only':
            self.send_ip6(protocol, SERVER6, self.client6, data)
            return
        header = struct.pack('>BBHHHBBH', 0x45, 0, 20 + len(data), self.count
                             & 0xffff, 0x4000, 64, protocol, 0) + SERVER + to
        header = (header[:10] + struct.pack('>H', checksum(header)) +
                  header[12:])
        self.transmit(self.client + SERVER_MAC + b'\x08\0' + header + data)

    def send_udp(self, source, port, data, to=CLIENT):
        header = struct.pack('>HHH', source, port, 8 + len(data))
        total = 0
        if self.ip6 == 'only':
            total = checksum(self.pseudo(17, 8 + len(data)) + header + b'\0\0' +
                             data) or 0xffff
        self.send_ip(17, header + struct.pack('>H', total) + data, to)

    def receive(self, frame):
        kind, data = frame[12:14], frame[14:]
        self.client = frame[6:12]
        if kind == b'\x86\xdd' and self.ip6:
            self.receive6(data)
        if self.ip6 == 'only':
            return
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
                          for x in NAME.encode().split(b'.')) + b'\0'
        kind = question[-4:]
        if question[:-4] == labels and kind != (
                b'\0\x1c\0\1' if self.ip6 else b'\0\1\0\1'):
            # There is the name, but not this kind of address
            self.send_udp(53, port, data[:2] + b'\x81\x80\0\1\0\0\0\0\0\0' +
                          question)
            return
        if question[:-4] != labels:     # no such name
            self.send_udp(53, port, data[:2] + b'\x81\x83\0\1\0\0\0\0\0\0' +
                          question)
            return
        # Another name, and the address of that
        cname = b'\xc0\x0c\0\5\0\1\0\0\0\x3c\0\6\3web\xc0\x10'
        address = (b'\xc0\x2d' + kind + b'\0\0\0\x3c' +
                   (b'\0\x10' + SERVER6 if self.ip6 else b'\0\4' + SERVER))
        self.send_udp(53, port, data[:2] + b'\x81\x80\0\1\0\2\0\0\0\0' +
                      question + cname + address)

    def send_tcp(self, c, seq, flags, data=b''):
        header = struct.pack('>HHIIBBHHH', 80, c.port, seq & 0xffffffff,
                             c.expect, 0x50, flags, 8192, 0, 0)
        pseudo = self.pseudo(6, 20 + len(data))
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
            if self.ip6:
                self.who_is_client()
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

    def refuse(self, port, to, seq):
        header = struct.pack('>HHIIBBHHH', to, port, 0, (seq + 1) & 0xffffffff,
                             0x50, RST | ACK, 0, 0, 0)
        pseudo = self.pseudo(6, 20)
        return (header[:16] + struct.pack('>H', checksum(pseudo + header)) +
                b'\0\0')

    def push(self, c):
        """Send what fits into the window, and again what got no answer."""
        if c.data is None or c.closed:
            return
        if c.sent > c.acked and time.monotonic() > c.time + 0.1:
            c.sent = c.acked
        size = SEGMENT - 20 if self.ip6 else SEGMENT
        while c.sent <= len(c.data) and c.sent - c.acked < c.window - size:
            part = c.data[c.sent:c.sent + size]
            last = c.sent + len(part) == len(c.data)
            self.send_tcp(c, START + 1 + c.sent, ACK | (FIN if last else 0),
                          part)
            if c.sent == c.acked:
                c.time = time.monotonic()
            c.sent += len(part) + last
