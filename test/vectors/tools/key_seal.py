# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/key-seal.json from the layout in docs/phone-keys.md. All keys are made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/key_seal.py
"""
import uuid

from cryptography.hazmat.primitives import hashes
from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey
from cryptography.hazmat.primitives.ciphers.aead import ChaCha20Poly1305
from cryptography.hazmat.primitives.kdf.hkdf import HKDF

from vs1_canon import USER, canon, ed, pub, seed, write


def seal(secret, salt, aad, plain):
    key = HKDF(hashes.SHA256(), 32, salt, aad).derive(secret)
    return salt + ChaCha20Poly1305(key).encrypt(bytes(12), plain, aad)


def seals():
    rk, code, rid = seed(0x21), bytes(range(1, 21)), uuid.UUID("00000000-0000-4000-8000-0000000000cc")
    out = {"description": "Key seals, see docs/phone-keys.md. sealed = salt(32) || ChaCha20-Poly1305 ciphertext(32) || tag(16).",
           "root_key": rk.hex(), "recovery_code": code.hex(), "keys": [], "recovery": None}
    group = X25519PrivateKey.from_private_bytes(seed(0xA0))
    for n, (target, epoch, key, raw) in enumerate([("identity", 0, ed(0x10), seed(0x10)), ("sleep", 7, group, seed(0xA0))]):
        aad = canon("VS1", "key-seal", 2, USER, 3, target, epoch, pub(key))
        out["keys"].append({"user_id": str(USER), "key_epoch": "3", "target": target, "group_epoch": str(epoch),
                            "public_key": pub(key).hex(), "private_key": raw.hex(), "salt": seed(0x40 + n).hex(),
                            "aad": aad.hex(), "sealed": seal(rk, seed(0x40 + n), aad, raw).hex(),
                            "sealed_wrong_private": seal(rk, seed(0x40 + n), aad, seed(0x66)).hex()})
    aad = canon("VS1", "recovery-seal", 2, USER, rid, 3, pub(ed(0x10)))
    out["recovery"] = {"user_id": str(USER), "recovery_id": str(rid), "key_epoch": "3", "identity_public_key": pub(ed(0x10)).hex(),
                       "salt": seed(0x42).hex(), "aad": aad.hex(), "sealed": seal(code, seed(0x42), aad, rk).hex()}
    return out


write("key-seal.json", seals())
