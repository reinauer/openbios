"""Certificates and signatures for the tests, made with OpenSSL.

Copyright (C) 2026 Stefan Reinauer

See the file "COPYING" for further information about
the copyright and warranty status of this work.
"""

import hashlib
import os
import struct
import subprocess
import uuid

import image

X509 = 'a5c059a1-94e4-4aa7-87b5-ab155c2bf072'
SHA256 = 'c1c41626-504c-4092-aca9-41f936934328'
X509_SHA256 = '3bd2a492-96c0-4079-b420-fcf98ef103ed'
PKCS7 = '4aafd29d-68df-49ee-8aa9-347d375665a7'

NV_BOOT_RUNTIME_AUTH = 0x27
APPEND = 0x40


def der(tag, *parts):
    body = b''.join(parts)
    n = len(body)
    size = (bytes([n]) if n < 128 else
            bytes([0x81, n]) if n < 256 else
            b'\x82' + struct.pack('>H', n))
    return bytes([tag]) + size + body


class Signing:
    """Keys and certificates in a directory, by their name."""

    def __init__(self, tool, path):
        self.tool, self.path = tool, path

    def run(self, *args, data=None):
        r = subprocess.run([self.tool, *args], cwd=self.path, input=data,
                           capture_output=True)
        assert r.returncode == 0, (args, r.stderr)
        return r.stdout

    def write(self, name, data):
        with open(os.path.join(self.path, name), 'wb') as f:
            f.write(data)

    def certificate(self, name, issuer=None, ca=True):
        """Returns the certificate in DER."""
        self.write('ext', b'basicConstraints=critical,CA:' +
                   (b'TRUE' if ca else b'FALSE'))
        self.run('req', '-newkey', 'rsa:2048', '-nodes', '-subj',
                 '/CN=' + name, '-keyout', name + '.key', '-out', 'csr')
        self.run('x509', '-req', '-in', 'csr', '-days', '1', '-extfile',
                 'ext', '-sha256', '-out', name + '.pem',
                 *(['-CA', issuer + '.pem', '-CAkey', issuer + '.key']
                   if issuer else ['-signkey', name + '.key']))
        return self.run('x509', '-in', name + '.pem', '-outform', 'DER')

    def android_key(self, name, bits=2048):
        """Makes a key, and returns the public one as Android has it."""
        self.run('genrsa', '-out', name + '.key', str(bits))
        n = int(self.run('rsa', '-in', name + '.key', '-noout',
                         '-modulus').split(b'=')[1], 16)
        return (struct.pack('>II', bits, -pow(n, -1, 1 << 32) % (1 << 32)) +
                n.to_bytes(bits // 8, 'big') +
                pow(2, 2 * bits, n).to_bytes(bits // 8, 'big'))

    def android_vbmeta(self, name, key, descriptors, flags=0, sha='sha256'):
        """An AVB structure with a signature"""
        size = (len(key) - 8) // 2
        algorithm = {256: 1, 512: 2}[size] + (3 if sha == 'sha512' else 0)
        aux = descriptors + key
        aux += bytes(-len(aux) % 64)
        head = (struct.pack('>4sIIQQI', b'AVB0', 1, 0, size, len(aux),
                            algorithm) +
                struct.pack('>QQQQQQQQ', 0, 0, 0, size, len(descriptors),
                            len(key), 0, 0) +
                struct.pack('>QQQI', 0, len(descriptors), 0, flags))
        head = head.ljust(256, b'\0')
        signature = self.run('dgst', '-' + sha, '-sign', name + '.key',
                             data=head + aux)
        return head + signature + aux

    def cms(self, data, signer, *args):
        return self.run('cms', '-sign', '-binary', '-outform', 'DER',
                        '-md', 'sha256', '-signer', signer + '.pem', '-inkey',
                        signer + '.key', *args, data=data)

    def program(self, app, *signers):
        """Sign a program of image.py, which has no signature yet."""
        assert len(app) % 8 == 0
        table = b''
        for signer in signers:
            digest = program_digest(app)
            content = (der(0x30, b'\6\x0a+\6\1\4\1\x827\2\1\x0f') +
                       der(0x30, der(0x30, b'\6\x09`\x86H\1e\3\4\2\1',
                                     b'\5\0'), der(4, digest)))
            data = self.cms(content, signer, '-nodetach', '-econtent_type',
                            '1.3.6.1.4.1.311.2.1.4')
            # OpenSSL makes a string of it, but this tag is not signed
            assert data.count(der(4, content)) == 1
            data = data.replace(der(4, content), der(0x30, content))
            table += (struct.pack('<IHH', 8 + len(data), 0x200, 2) +
                      data).ljust((len(data) + 15) & ~7, b'\0')
        return set_table(app, len(app), len(table)) + table

    def variable(self, name, lists, time, signer=None, group=image.GLOBAL,
                 append=False):
        """The value for a change of a list, signed or not. TIME is a number
        of minutes."""
        when = struct.pack('<HBBBBBBIhBB', 2026, 1, 1, time // 60, time % 60,
                           0, 0, 0, 0, 0, 0)
        attributes = NV_BOOT_RUNTIME_AUTH | (APPEND if append else 0)
        signed = (name.encode('utf-16le') + uuid.UUID(group).bytes_le +
                  struct.pack('<I', attributes) + when + lists)
        cert = self.cms(signed, signer, '-noattr') if signer else b''
        return (when + struct.pack('<IHH', 24 + len(cert), 0x200, 0xef1) +
                uuid.UUID(PKCS7).bytes_le + cert + lists)


def sig_list(kind, *entries):
    """A list of entries that all have the same size."""
    data = b''.join(uuid.UUID(int=1).bytes_le + e for e in entries)
    return (uuid.UUID(kind).bytes_le +
            struct.pack('<III', 28 + len(data), 0, 16 + len(entries[0])) +
            data)


def set_table(app, start, size):
    """Tell in a program where the signatures are."""
    return app[:232] + struct.pack('<II', start, size) + app[240:]


def program_digest(app):
    """Of a program without a signature."""
    return hashlib.sha256(app[:152] + app[156:232] + app[240:]).digest()
