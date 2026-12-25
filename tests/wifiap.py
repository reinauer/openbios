# A wireless access point for the tests
#
# Copyright (C) 2026 Stefan Reinauer
#
# See the file "COPYING" for further information about
# the copyright and warranty status of this work.
#
# The frames of 802.11 come and go in Ethernet frames, see
# fcode/wifi-radio.fth, and those in UDP packets from and to QEMU. Behind the
# access point is a host that answers ARP and ping.

import hashlib
import hmac
import os
import socket
import struct
import threading
import time

BROADCAST = b'\xff' * 6
RSN_OUI = b'\x00\x0f\xac'
HOST_MAC = b'\x02\x00\x00\x00\x00\x99'
HOST_IP = bytes([10, 0, 0, 1])


# --- AES, as in FIPS 197 -------------------------------------------------

def _tables():
    p = q = 1
    sbox = [0] * 256
    while True:
        p ^= (p << 1) ^ (0x11b if p & 0x80 else 0)
        p &= 0xff
        q ^= q << 1
        q ^= q << 2
        q ^= q << 4
        q &= 0xff
        if q & 0x80:
            q ^= 0x09
        x = q
        for i in range(1, 5):
            x ^= (q << i | q >> (8 - i)) & 0xff
        sbox[p] = x ^ 0x63
        if p == 1:
            break
    sbox[0] = 0x63
    return sbox


SBOX = _tables()


def _double(x):
    return (x << 1 ^ (0x1b if x & 0x80 else 0)) & 0xff


class AES:
    def __init__(self, key):
        w = [list(key[i:i + 4]) for i in range(0, 16, 4)]
        rcon = 1
        for i in range(4, 44):
            t = w[i - 1]
            if i % 4 == 0:
                t = [SBOX[x] for x in t[1:] + t[:1]]
                t[0] ^= rcon
                rcon = _double(rcon)
            w.append([a ^ b for a, b in zip(w[i - 4], t)])
        self.keys = [sum(w[i:i + 4], []) for i in range(0, 44, 4)]

    def encrypt(self, block):
        s = [a ^ b for a, b in zip(block, self.keys[0])]
        for n in range(1, 11):
            s = [SBOX[s[(i + i % 4 * 4) % 16]] for i in range(16)]
            if n < 10:
                out = []
                for c in range(0, 16, 4):
                    a = s[c:c + 4]
                    t = a[0] ^ a[1] ^ a[2] ^ a[3]
                    out += [a[i] ^ t ^ _double(a[i] ^ a[(i + 1) % 4])
                            for i in range(4)]
                s = out
            s = [a ^ b for a, b in zip(s, self.keys[n])]
        return bytes(s)


def _xor(a, b):
    return bytes(x ^ y for x, y in zip(a, b))


def ccm(key, nonce, aad, data, decrypt=False):
    """CCM with a tag of 8 bytes, as in CCMP. None if the tag is wrong."""
    aes = AES(key)

    def counter(n):
        return aes.encrypt(b'\x01' + nonce + struct.pack('>H', n))

    def crypt(text):
        return b''.join(_xor(text[i:i + 16], counter(i // 16 + 1))
                        for i in range(0, len(text), 16))

    plain = crypt(data[:-8]) if decrypt else data
    blocks = b'\x59' + nonce + struct.pack('>H', len(plain))
    for part in (struct.pack('>H', len(aad)) + aad, plain):
        blocks += part + bytes(-len(part) % 16)
    x = bytes(16)
    for i in range(0, len(blocks), 16):
        x = aes.encrypt(_xor(x, blocks[i:i + 16]))
    tag = _xor(x[:8], counter(0))
    if decrypt:
        return plain if tag == data[-8:] else None
    return crypt(plain) + tag


def key_wrap(kek, data):
    aes = AES(kek)
    a = b'\xa6' * 8
    r = [data[i:i + 8] for i in range(0, len(data), 8)]
    for j in range(6):
        for i in range(len(r)):
            b = aes.encrypt(a + r[i])
            a = _xor(b[:8], struct.pack('>Q', len(r) * j + i + 1))
            r[i] = b[8:]
    return a + b''.join(r)


def cmac(key, data):
    aes = AES(key)

    def shift(x):
        n = int.from_bytes(x, 'big') << 1
        return (n & (1 << 128) - 1 ^ (0x87 if n >> 128 else 0)).to_bytes(
            16, 'big')

    k = shift(aes.encrypt(bytes(16)))
    if not data or len(data) % 16:
        k = shift(k)
        data += b'\x80'
        data += bytes(-len(data) % 16)
    x = bytes(16)
    for i in range(0, len(data) - 16, 16):
        x = aes.encrypt(_xor(x, data[i:i + 16]))
    return aes.encrypt(_xor(_xor(x, data[-16:]), k))


def prf(key, label, data, size):
    out = b''
    while len(out) < size:
        out += hmac.new(key, label + b'\0' + data + bytes([len(out) // 20]),
                        hashlib.sha1).digest()
    return out[:size]


def kdf(key, label, data, size):
    out = b''
    while len(out) < size:
        out += hmac.new(key, struct.pack('<H', len(out) // 32 + 1) + label +
                        data + struct.pack('<H', size * 8),
                        hashlib.sha256).digest()
    return out[:size]


# --- The access point ----------------------------------------------------

def element(number, data):
    return bytes([number, len(data)]) + data


def rsn(akms, pairwise=4, group=4, capabilities=0):
    out = struct.pack('<H', 1) + RSN_OUI + bytes([group])
    out += struct.pack('<H', 1) + RSN_OUI + bytes([pairwise])
    out += struct.pack('<H', len(akms))
    for akm in akms:
        out += RSN_OUI + bytes([akm])
    return element(48, out + struct.pack('<H', capabilities))


class Network:
    """One access point: what it sends, and how far a station has come."""

    def __init__(self, ssid, bssid, channel=6, signal=50, password=None,
                 akms=(2,), pairwise=4, group=4, hidden=False):
        self.ssid = ssid.encode()
        self.bssid = bssid
        self.channel = channel
        self.signal = signal
        self.password = password and password.encode()
        self.rsn = b''
        if password:
            self.rsn = rsn(akms, pairwise, group,
                           0xc0 if akms == (8,) else 0x80 if 8 in akms else 0)
            self.pmk = hashlib.pbkdf2_hmac('sha1', self.password, self.ssid,
                                           4096, 32)
        self.offer = self.rsn            # in message 3
        self.hidden = hidden
        self.gtk = os.urandom(16)
        self.gtk_id = 1
        self.group_pn = 0
        self.reset()

    def reset(self):
        self.station = None
        self.state = 'none'
        self.ptk = None
        self.pn = 0
        self.replay = 0
        self.failures = 0
        self.last_pn = -1
        self.akm = 0


class AccessPoint(threading.Thread):
    """Serves NETWORKS to a QEMU. qemu_args() is the backend of its card."""

    def __init__(self, networks):
        super().__init__(daemon=True)
        self.networks = networks
        self.sock = socket.socket(socket.AF_INET, socket.SOCK_DGRAM)
        self.sock.bind(('127.0.0.1', 0))
        self.sock.settimeout(0.02)
        with socket.socket(socket.AF_INET, socket.SOCK_DGRAM) as s:
            s.bind(('127.0.0.1', 0))
            self.peer = s.getsockname()
        self.done = False
        self.pings = 0
        self.errors = []
        self.lock = threading.RLock()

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
        beacon = 0
        while not self.done:
            if time.monotonic() > beacon:
                beacon = time.monotonic() + 0.06
                for net in self.networks:
                    self.beacon(net)
            try:
                data = self.sock.recv(4096)
            except (socket.timeout, OSError):
                continue
            if data[12:14] != b'\x88\xb5':
                continue
            size, = struct.unpack('>H', data[16:18])
            with self.lock:
                self.receive(data[14], data[18:18 + size])

    def air(self, net, frame):
        data = (BROADCAST + b'\x02\0\0\0\0\x01\x88\xb5' +
                bytes([net.channel, net.signal]) +
                struct.pack('>H', len(frame)) + frame)
        try:
            self.sock.sendto(data.ljust(60, b'\0'), self.peer)
        except OSError:
            pass

    def manage(self, net, kind, body, to=None):
        self.air(net, struct.pack('<HH', kind, 0) + (to or net.station) +
                 net.bssid + net.bssid + b'\0\0' + body)

    def beacon(self, net):
        name = b'' if net.hidden else net.ssid
        self.manage(net, 0x80, struct.pack(
            '<QHH', int(time.monotonic() * 1e6), 100,
            0x431 if net.rsn else 0x421) + element(0, name) +
            element(1, b'\x82\x84\x8b\x96\x0c\x12\x18\x24') +
            element(3, bytes([net.channel])) + element(5, b'\0\1\0\0') +
            net.rsn, BROADCAST)

    def receive(self, channel, frame):
        for net in self.networks:
            if net.bssid == frame[4:10] and net.channel == channel:
                break
        else:
            return
        kind = frame[0] & 0xfc
        if kind == 0xb0:
            net.reset()
            net.station = frame[10:16]
            self.authenticate(net, frame[24:])
        elif frame[10:16] != net.station:
            return
        elif kind == 0x00 and net.state == 'authenticated':
            self.associate(net, frame[28:])
        elif kind == 0x08 and net.state in ('associated', 'connected'):
            self.data(net, frame)

    def authenticate(self, net, body):
        algorithm, step, status = struct.unpack('<HHH', body[:6])
        if algorithm == 0 and step == 1:
            net.state = 'authenticated'
            self.manage(net, 0xb0, struct.pack('<HHH', 0, 2, 0))

    def associate(self, net, body):
        items = {}
        while len(body) >= 2:
            items[body[0]] = body[2:2 + body[1]]
            body = body[2 + body[1]:]
        good = items.get(0) == net.ssid
        chosen = items.get(48)
        if net.rsn:
            good = good and chosen and chosen[6:12] == b'\1\0' + RSN_OUI + b'\4'
            if good:
                net.akm = chosen[17]
                good = bytes([net.akm]) in net.rsn[16:]
        self.manage(net, 0x10, struct.pack('<HHH', 0x431, 0 if good else 12,
                                           0xc001) +
                    element(1, b'\x82\x84\x8b\x96\x0c\x12\x18\x24'))
        if not good:
            self.errors.append('association: %r' % items)
            return
        net.state = 'associated' if net.rsn else 'connected'
        net.my_rsn = chosen
        if net.rsn:
            net.anonce = os.urandom(32)
            self.send_key(net, 0x88, net.anonce, b'')

    # Keys

    def mic(self, net, data):
        if net.akm == 2:
            return hmac.new(net.ptk[:16], data, hashlib.sha1).digest()[:16]
        return cmac(net.ptk[:16], data)

    def send_key(self, net, info, nonce, data):
        net.replay += 1
        info |= {2: 2, 6: 3, 8: 0}[net.akm]
        body = (b'\2' + struct.pack('>HHQ', info, 16, net.replay) + nonce +
                bytes(16) + net.group_pn.to_bytes(8, 'little') + bytes(8))
        packet = b'\2\3' + struct.pack('>H', len(body) + 18 + len(data)) + body
        end = struct.pack('>H', len(data)) + data
        mic = bytes(16)
        if info & 0x100:
            mic = self.mic(net, packet + mic + end)
        self.send_data(net, net.station, net.bssid, 0x888e, packet + mic + end)

    def group_kde(self, net):
        data = net.offer + b'\xdd\x16' + RSN_OUI + b'\1' + bytes(
            [net.gtk_id, 0]) + net.gtk
        if len(data) % 8:
            data += b'\xdd'
            data += bytes(-len(data) % 8)
        return key_wrap(net.ptk[16:32], data)

    def rekey(self, net):
        """New keys for the groups."""
        with self.lock:
            net.gtk = os.urandom(16)
            net.gtk_id ^= 3
            net.group_pn = 0
            self.send_key(net, 0x1380, bytes(32), self.group_kde(net))

    def eapol(self, net, data):
        info, = struct.unpack('>H', data[5:7])
        if data[9:17] != struct.pack('>Q', net.replay):
            return
        if not info & 0x200 and net.state == 'associated':  # message 2
            pair = sorted([net.bssid, net.station])
            nonces = sorted([net.anonce, data[17:49]])
            derive = prf if net.akm == 2 else kdf
            net.ptk = derive(net.pmk, b'Pairwise key expansion',
                             b''.join(pair + nonces), 48)
        if self.mic(net, data[:81] + bytes(16) + data[97:]) != data[81:97]:
            net.ptk = None
            self.errors.append('wrong MIC')
            net.failures += 1
            if net.failures < 4:
                self.send_key(net, 0x88, net.anonce, b'')
            else:                        # as real ones do, with that reason
                self.manage(net, 0xc0, struct.pack('<H', 15))
                net.reset()
            return
        if not info & 0x200:
            if data[99:] != element(48, net.my_rsn):
                self.errors.append('RSN differs from the association')
            self.send_key(net, 0x13c8, net.anonce, self.group_kde(net))
        elif info & 8:                                      # message 4
            net.state = 'connected'
        else:
            net.rekeyed = True

    # Data

    def protect(self, header, key, pn, key_id, data):
        header = header[:1] + bytes([header[1] | 0x40]) + header[2:]
        number = pn.to_bytes(6, 'big')
        ccmp = bytes([number[5], number[4], 0, 0x20 | key_id << 6,
                      number[3], number[2], number[1], number[0]])
        return header + ccmp + ccm(key, b'\0' + header[10:16] + number,
                                   header[:2] + header[4:22] + b'\0\0', data)

    def send_data(self, net, to, source, kind, data):
        data = b'\xaa\xaa\3\0\0\0' + struct.pack('>H', kind) + data
        header = b'\x08\x02\0\0' + to + net.bssid + source + b'\0\0'
        if net.state == 'connected' and net.rsn:
            if to[0] & 1:
                net.group_pn += 1
                frame = self.protect(header, net.gtk, net.group_pn,
                                     net.gtk_id, data)
            else:
                net.pn += 1
                frame = self.protect(header, net.ptk[32:48], net.pn, 0, data)
        else:
            frame = header + data
        net.last_frame = frame
        self.air(net, frame)

    def data(self, net, frame):
        body = frame[24:]
        if frame[1] & 0x40:
            if not net.ptk:
                return
            pn = bytes([body[7], body[6], body[5], body[4], body[1], body[0]])
            number = int.from_bytes(pn, 'big')
            if number <= net.last_pn:
                self.errors.append('packet number used again')
            net.last_pn = number
            body = ccm(net.ptk[32:48], b'\0' + frame[10:16] + pn,
                       frame[:2] + frame[4:22] + b'\0\0', body[8:], True)
            if body is None:
                self.errors.append('cannot decrypt')
                return
        elif net.rsn and net.state == 'connected':
            self.errors.append('not encrypted')
            return
        kind, = struct.unpack('>H', body[6:8])
        if kind == 0x888e:
            self.eapol(net, body[8:])
        elif net.state == 'connected':
            self.host(net, frame[16:22], frame[10:16], kind, body[8:])

    def host(self, net, to, source, kind, data):
        """The computer in the network behind the access point."""
        if kind == 0x0806 and data[24:28] == HOST_IP and data[7] == 1:
            self.send_data(net, source, HOST_MAC, kind, data[:7] + b'\2' +
                           HOST_MAC + HOST_IP + data[8:18])
        elif kind == 0x0800 and to == HOST_MAC and data[9] == 1:
            size, = struct.unpack('>H', data[2:4])
            icmp = b'\0\0\0\0' + data[24:size]
            total = sum(struct.unpack('>%dH' % (len(icmp) // 2), icmp))
            while total >> 16:
                total = (total & 0xffff) + (total >> 16)
            icmp = b'\0\0' + struct.pack('>H', total ^ 0xffff) + icmp[4:]
            self.pings += 1
            self.send_data(net, source, HOST_MAC, kind, data[:12] + HOST_IP +
                           data[12:16] + icmp)
