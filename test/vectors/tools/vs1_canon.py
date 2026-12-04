# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""What the vector generators share: the canonical encoding, made-up keys and the JSON writer."""
import hashlib
import json
import pathlib
import struct
import uuid

from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric.ed25519 import Ed25519PrivateKey
from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey

OUT = pathlib.Path(__file__).parent.parent / "vs1"
USER = uuid.UUID("00000000-0000-4000-8000-000000000001")
RAW = (serialization.Encoding.Raw, serialization.PublicFormat.Raw)


def sha(data):
    return hashlib.sha256(data).digest()


def enc(v):
    if isinstance(v, str):
        return v.encode()
    if isinstance(v, uuid.UUID):
        return v.bytes
    if isinstance(v, int):
        return struct.pack(">q", v)
    return v


def canon(*fields):
    return b"".join(struct.pack(">H", len(enc(f))) + enc(f) for f in fields)


def seed(n):
    return bytes(range(n, n + 32))


def ed(n):
    return Ed25519PrivateKey.from_private_bytes(seed(n))


def pub(key):
    return key.public_key().public_bytes(*RAW)


def xpub(n):
    return pub(X25519PrivateKey.from_private_bytes(seed(n)))


def write(name, value):
    lines = []
    for key, item in value.items():
        if isinstance(item, list):
            rows = ",\n".join("    " + json.dumps(x) for x in item)
            lines.append(f"  {json.dumps(key)}: [\n{rows}\n  ]")
        else:
            lines.append(f"  {json.dumps(key)}: {json.dumps(item)}")
    (OUT / name).write_text("{\n" + ",\n".join(lines) + "\n}\n")
