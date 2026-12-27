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


# --- SAE of WPA3, on the curve P-256 -------------------------------------

P = 2 ** 256 - 2 ** 224 + 2 ** 192 + 2 ** 96 - 1
Q = 0xffffffff00000000ffffffffffffffffbce6faada7179e84f3b9cac2fc632551
CURVE_B = 0x5ac635d8aa3a93e7b3ebbd55769886bc651d06b0cc53b0f63bce3c3e27d2604b


def _hash(key, data):
    return hmac.new(key, data, hashlib.sha256).digest()


def _bytes(*numbers):
    return b''.join(n.to_bytes(32, 'big') for n in numbers)


def _root(x):
    """Some y for x on the curve, or None."""
    square = (x ** 3 - 3 * x + CURVE_B) % P
    y = pow(square, (P + 1) // 4, P)
    return y if y * y % P == square else None


def point_add(a, b):
    if a is None or b is None:
        return a or b
    if a[0] == b[0]:
        if (a[1] + b[1]) % P == 0:
            return None
        slope = (3 * a[0] ** 2 - 3) * pow(2 * a[1], -1, P)
    else:
        slope = (b[1] - a[1]) * pow(b[0] - a[0], -1, P)
    x = (slope ** 2 - a[0] - b[0]) % P
    return x, (slope * (a[0] - x) - a[1]) % P


def point_mul(n, a):
    out = None
    while n:
        if n & 1:
            out = point_add(out, a)
        a = point_add(a, a)
        n >>= 1
    return out


def sae_loop(password, macs):
    """The password element of the first version: try numbers."""
    for count in range(1, 256):
        seed = _hash(max(macs) + min(macs), password + bytes([count]))
        x = int.from_bytes(kdf(seed, b'SAE Hunting and Pecking', _bytes(P),
                               32), 'big')
        if x < P and _root(x) is not None:
            y = _root(x)
            return x, y if (y ^ seed[-1]) & 1 == 0 else P - y


def _map_to_curve(u):
    z = P - 10
    m = (z * z * u ** 4 + z * u * u) % P
    if m:
        x = CURVE_B * pow(3, -1, P) * (1 + pow(m, -1, P)) % P
    else:
        x = CURVE_B * pow(-3 * z, -1, P) % P
    if _root(x) is None:
        x = z * u * u * x % P
    y = _root(x)
    return x, y if (y ^ u) & 1 == 0 else P - y


def sae_element(password, ssid):
    """What can be stored in place of the password: hash to element."""
    seed = _hash(ssid, password)
    points = []
    for info in (b'SAE Hash to Element u1 P1', b'SAE Hash to Element u2 P2'):
        first = _hash(seed, info + b'\1')
        value = first + _hash(seed, first + info + b'\2')
        points.append(_map_to_curve(int.from_bytes(value[:48], 'big') % P))
    return point_add(*points)


def sae_direct(element, macs):
    value = int.from_bytes(_hash(bytes(32), max(macs) + min(macs)), 'big')
    return point_mul(value % (Q - 1) + 1, element)


class SAE:
    def __init__(self, pwe, rand=None, mask=None):
        self.pwe = pwe
        self.rand = rand or int.from_bytes(os.urandom(32), 'big') % (Q - 9) + 4
        mask = mask or int.from_bytes(os.urandom(32), 'big') % (Q - 9) + 4
        x, y = point_mul(mask, pwe)
        self.scalar = (self.rand + mask) % Q
        self.commit = _bytes(self.scalar, x, P - y)

    def shared(self, peer):
        scalar, x, y = (int.from_bytes(peer[i:i + 32], 'big')
                        for i in (0, 32, 64))
        self.peer = peer
        k = point_mul(self.rand, point_add(point_mul(scalar, self.pwe),
                                           (x, y)))
        keys = kdf(_hash(bytes(32), _bytes(k[0])), b'SAE KCK and PMK',
                   _bytes((scalar + self.scalar) % Q), 64)
        self.kck, self.pmk = keys[:32], keys[32:]

    def confirm(self):
        return b'\1\0' + _hash(self.kck, b'\1\0' + self.commit + self.peer)

    def check(self, message):
        return message[2:34] == _hash(self.kck, message[:2] + self.peer +
                                      self.commit)


# --- The access point ----------------------------------------------------

def element(number, data):
    return bytes([number, len(data)]) + data


def rsn(akms, pairwise=4, group=4, capabilities=0, management=False):
    out = struct.pack('<H', 1) + RSN_OUI + bytes([group])
    out += struct.pack('<H', 1) + RSN_OUI + bytes([pairwise])
    out += struct.pack('<H', len(akms))
    for akm in akms:
        out += RSN_OUI + bytes([akm])
    out += struct.pack('<H', capabilities)
    if management:
        out += b'\0\0' + RSN_OUI + b'\6'
    return element(48, out)


class Network:
    """One access point: what it sends, and how far a station has come."""

    def __init__(self, ssid, bssid, channel=6, signal=50, password=None,
                 akms=(2,), pairwise=4, group=4, hidden=False, direct=True,
                 tokens=False, strict=False, declines=False):
        self.ssid = ssid.encode()
        self.bssid = bssid
        self.channel = channel
        self.signal = signal
        self.password = password and password.encode()
        self.rsn = b''
        if password:
            self.rsn = rsn(akms, pairwise, group,
                           0xc0 if akms == (8,) else 0x80 if 8 in akms else 0,
                           8 in akms)
            if 8 in akms and direct:
                self.rsn += element(244, b'\x20')
            self.pmk = hashlib.pbkdf2_hmac('sha1', self.password, self.ssid,
                                           4096, 32)
        self.offer = self.rsn            # in message 3
        self.hidden = hidden
        self.direct = direct             # SAE with hash to element
        self.tokens = tokens             # as a busy access point
        self.strict = strict             # keeps a protected connection
        self.held = False                # until it hears a goodbye
        self.held_until = None
        self.refused = 0
        self.declines = declines         # wants us to use another band
        self.igtk = os.urandom(16)
        self.igtk_pn = 0
        self.connections = []            # their methods, 0 if open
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
        self.sae = None
        self.key = getattr(self, 'pmk', None)
        self.management_pn = -1
        self.answers = []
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
            step, = struct.unpack('<H', frame[26:28])
            if step == 1:
                net.reset()
                net.station = frame[10:16]
            self.authenticate(net, frame[24:])
        elif frame[10:16] != net.station:
            return
        elif kind == 0x00 and net.state == 'authenticated':
            self.associate(net, frame[28:])
        elif kind in (0xc0, 0xd0) and net.state == 'connected':
            self.management(net, kind, frame)
        elif kind == 0x08 and net.state in ('associated', 'connected'):
            self.data(net, frame)

    def authenticate(self, net, body):
        algorithm, step, status = struct.unpack('<HHH', body[:6])
        if net.declines:
            net.refused += 1
            self.manage(net, 0xb0, struct.pack('<HHH', algorithm, step, 37))
            return
        if algorithm == 0 and step == 1:
            net.state = 'authenticated'
            self.manage(net, 0xb0, struct.pack('<HHH', 0, 2, 0))
        elif algorithm == 3 and step == 1:
            self.sae_commit(net, status, body[6:])
        elif algorithm == 3 and step == 2 and net.sae:
            if net.sae.check(body[6:]):
                net.state = 'authenticated'
                self.manage(net, 0xb0, struct.pack('<HHH', 3, 2, 0) +
                            net.sae.confirm())
            else:
                self.errors.append('wrong SAE proof')
                net.reset()

    def sae_commit(self, net, status, body):
        direct = status == 126
        if direct != net.direct:
            self.errors.append('SAE variant %d' % status)
            return
        token = b'a token to repeat'
        if net.tokens:
            if direct:
                there = body[98:] == element(255, b'\x5d' + token)
            else:
                there = body[2:-96] == token
                body = body[:2] + body[-96:]
            if not there:
                self.manage(net, 0xb0, struct.pack('<HHHH', 3, 1, 76, 19) +
                            (element(255, b'\x5d' + token) if direct else
                             token))
                return
        macs = [net.bssid, net.station]
        if direct:
            pwe = sae_direct(sae_element(net.password, net.ssid), macs)
        else:
            pwe = sae_loop(net.password, macs)
        net.sae = SAE(pwe)
        net.sae.shared(body[2:98])
        net.key = net.sae.pmk
        self.manage(net, 0xb0, struct.pack('<HHHH', 3, 1, status, 19) +
                    net.sae.commit)

    # Management frames under protection

    def protect_unicast(self, net, kind, body):
        net.pn += 1
        header = (struct.pack('<HH', kind, 0) + net.station + net.bssid +
                  net.bssid + b'\0\0')
        self.air(net, self.protect(header, net.ptk[32:48], net.pn, 0, body))

    def protect_broadcast(self, net, kind, body):
        net.igtk_pn += 1
        header = struct.pack('<HH', kind, 0) + BROADCAST + net.bssid * 2
        mmie = b'\x4c\x10\4\0' + net.igtk_pn.to_bytes(6, 'little')
        mic = cmac(net.igtk, header[:2] + header[4:] + body + mmie +
                   bytes(8))[:8]
        net.last_frame = header + b'\0\0' + body + mmie + mic
        self.air(net, net.last_frame)

    def management(self, net, kind, frame):
        if net.akm == 8:
            if not frame[1] & 0x40:
                self.errors.append('management frame not protected')
                return
            body = self.unprotect(net, frame, 0x10)
            if body is None:
                self.errors.append('cannot decrypt management frame')
                return
        else:
            body = frame[24:]
        if kind == 0xc0:
            net.held = False
            net.reset()
        else:
            net.answers.append(body)

    def unprotect(self, net, frame, priority):
        body = frame[24:]
        pn = bytes([body[7], body[6], body[5], body[4], body[1], body[0]])
        return ccm(net.ptk[32:48], bytes([priority]) + frame[10:16] + pn,
                   frame[:2] + frame[4:22] + b'\0\0', body[8:], True)

    def associate(self, net, body):
        items = {}
        while len(body) >= 2:
            items[body[0]] = body[2:2 + body[1]]
            body = body[2 + body[1]:]
        if net.held:
            # Ask the station of that connection, and forget it without answer
            now = time.monotonic()
            net.held_until = net.held_until or now + 1.024
            if now < net.held_until:
                net.refused += 1
                left = int((net.held_until - now) * 1e6 / 1024)
                self.manage(net, 0x10, struct.pack('<HHH', 0x431, 30, 0) +
                            element(1, b'\x82\x84\x8b\x96\x0c\x12\x18\x24') +
                            element(56, struct.pack('<BI', 3, left)))
            else:
                net.held, net.held_until = False, None
                self.manage(net, 0xc0, b'\x09\0')
                net.reset()
            return
        good = items.get(0) == net.ssid
        chosen = items.get(48)
        if net.rsn:
            good = good and chosen and chosen[6:12] == b'\1\0' + RSN_OUI + b'\4'
            if good:
                net.akm = chosen[17]
                good = (net.akm == 8) == bool(net.sae)
                if net.akm == 8:
                    good = good and chosen[18] & 0x80 and (
                        chosen[20:] == b'\0\0' + RSN_OUI + b'\6')
                good = good and bytes([net.akm]) in net.rsn[16:]
        self.manage(net, 0x10, struct.pack('<HHH', 0x431, 0 if good else 12,
                                           0xc001) +
                    element(1, b'\x82\x84\x8b\x96\x0c\x12\x18\x24'))
        if not good:
            self.errors.append('association: %r' % items)
            return
        net.state = 'associated' if net.rsn else 'connected'
        if not net.rsn:
            net.connections.append(0)
        net.my_rsn = chosen and element(48, chosen)
        if 244 in items:
            net.my_rsn += element(244, items[244])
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
        if net.akm == 8:
            data += (b'\xdd\x1c' + RSN_OUI + b'\x09\4\0' +
                     net.igtk_pn.to_bytes(6, 'little') + net.igtk)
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
            net.ptk = derive(net.key, b'Pairwise key expansion',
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
            if data[99:] != net.my_rsn:
                self.errors.append('RSN differs from the association')
            self.send_key(net, 0x13c8, net.anonce, self.group_kde(net))
        elif info & 8:                                      # message 4
            net.state = 'connected'
            net.connections.append(net.akm)
            net.held = net.strict and net.akm == 8
        else:
            net.rekeyed = True

    # Data

    def protect(self, header, key, pn, key_id, data):
        header = header[:1] + bytes([header[1] | 0x40]) + header[2:]
        number = pn.to_bytes(6, 'big')
        ccmp = bytes([number[5], number[4], 0, 0x20 | key_id << 6,
                      number[3], number[2], number[1], number[0]])
        priority = b'\0' if header[0] & 0xc else b'\x10'
        return header + ccmp + ccm(key, priority + header[10:16] + number,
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
            body = self.unprotect(net, frame, 0)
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
