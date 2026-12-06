# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/browser-qr.json: the QR a browser shows for its approval, and its key's eight words (docs/web-reading.md).

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/browser_qr.py
"""
import base64
import hashlib
import json
import pathlib
import struct
import uuid

from vs1_canon import USER, canon, write, xpub

WORDS = (pathlib.Path(__file__).parents[3] / "src/VitalStream.Authentication/Passphrases/eff-large-wordlist.txt").read_text().split()
assert len(WORDS) == 7776
REQUEST = uuid.UUID("00000000-0000-4000-8000-0000000000c1")
KEY = xpub(0x63)
SECRET = bytes(range(0x81, 0x91))
SERVER = "https://vitalstream.example"
SMALL_ORDER = bytes([1]) + bytes(31)


def b64u(data):
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()


def payload(**over):
    fields = {"v": 1, "type": "vs-browser-reader", "server": SERVER, "account": str(USER), "request": str(REQUEST),
              "key": b64u(KEY), "secret": b64u(SECRET)}
    fields.update(over)
    return json.dumps({k: v for k, v in fields.items() if v is not None}, separators=(",", ":"))


def words(key):
    fingerprint = hashlib.sha256(canon("VS1", "fingerprint", "browser-reader", key)).digest()
    return fingerprint.hex(), [WORDS[struct.unpack(">I", fingerprint[4 * i:4 * i + 4])[0] % 7776] for i in range(8)]


def ok(name, text, key=KEY):
    fingerprint, listed = words(key)
    return {"name": name, "payload": text, "server": SERVER, "account": str(USER), "request": str(REQUEST),
            "key": key.hex(), "secret": SECRET.hex(), "fingerprint": fingerprint, "words": listed}


def bad(name, text):
    return {"name": name, "payload": text}


write("browser-qr.json", {
    "description": "The QR a browser shows so the phone can approve it: compact JSON with exactly the fields v (1), type "
                   "(\"vs-browser-reader\"), server (the origin the phone is paired with), account, request (UUIDs in "
                   "lowercase), key (the browser's X25519 public key, 32 bytes) and secret (16 bytes), the bytes in "
                   "base64url without padding. The phone takes the key from here, never from the server. The key's eight "
                   "words: fingerprint = SHA-256(canon(\"VS1\", \"fingerprint\", \"browser-reader\", key)), word i = the "
                   "big-endian u32 of bytes 4i..4i+3 mod 7776 in the EFF large wordlist, as at pairing. Each refused "
                   "payload must be refused.",
    "accepted": [
        ok("fields in the usual order", payload()),
        ok("fields in another order", json.dumps({"secret": b64u(SECRET), "key": b64u(KEY), "request": str(REQUEST),
                                                   "account": str(USER), "server": SERVER, "type": "vs-browser-reader", "v": 1})),
        ok("another key", payload(key=b64u(xpub(0x64))), key=xpub(0x64)),
    ],
    "refused": [
        bad("not JSON", "vs-browser-reader " + str(REQUEST)),
        bad("version 2", payload(v=2)),
        bad("a pairing code", payload(type="vs-pairing")),
        bad("an extra field", payload(groups=["location"])),
        bad("no secret", payload(secret=None)),
        bad("no server", payload(server=None)),
        bad("an account that is not a UUID", payload(account="me")),
        bad("a request id in upper case", payload(request=str(REQUEST).upper())),
        bad("a key with padding", payload(key=b64u(KEY) + "=")),
        bad("a key in standard base64", payload(key=base64.b64encode(KEY).decode().rstrip("="))),
        bad("a key 31 bytes long", payload(key=b64u(KEY[:31]))),
        bad("a key of small order", payload(key=b64u(SMALL_ORDER))),
        bad("a secret 15 bytes long", payload(secret=b64u(SECRET[:15]))),
        bad("a server that is not https", payload(server="http://vitalstream.example")),
        bad("a server with a path", payload(server=SERVER + "/x")),
        bad("version as text", payload(v="1")),
    ],
})
