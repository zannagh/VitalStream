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

from vs1_canon import USER, canon, ed, pub, seed, write, xpub


def seal(secret, salt, aad, plain):
    key = HKDF(hashes.SHA256(), 32, salt, aad).derive(secret)
    return salt + ChaCha20Poly1305(key).encrypt(bytes(12), plain, aad)


RK, CODE = seed(0x21), bytes(range(1, 21))
RID, OTHER = (uuid.UUID(f"00000000-0000-4000-8000-0000000000{x}") for x in ("cc", "02"))
IDENTITY, GROUP = ed(0x10), X25519PrivateKey.from_private_bytes(seed(0xA0))
WRONG = seed(0x66)
KEY = {"kind": "key", "user": USER, "epoch": 3, "target": "sleep", "group_epoch": 7, "public": pub(GROUP)}
IK_SLOT = {**KEY, "target": "identity", "group_epoch": 0, "public": pub(IDENTITY)}
RECOVERY = {"kind": "recovery", "user": USER, "rid": RID, "epoch": 3, "public": pub(IDENTITY)}


def context(slot):
    if slot["kind"] == "key":
        return canon("VS1", "key-seal", 2, slot["user"], slot["epoch"], slot["target"], slot["group_epoch"], slot["public"])
    return canon("VS1", "recovery-seal", 2, slot["user"], slot["rid"], slot["epoch"], slot["public"])


def described(slot):
    out = {"kind": slot["kind"], "user_id": str(slot["user"]), "key_epoch": str(slot["epoch"]), "public_key": slot["public"].hex()}
    if slot["kind"] == "key":
        return {**out, "target": slot["target"], "group_epoch": str(slot["group_epoch"])}
    return {**out, "recovery_id": str(slot["rid"])}


def accepted(name, slot, secret, plain, salt):
    aad = context(slot)
    return {"name": name, **described(slot), "secret": secret.hex(), "plain": plain.hex(), "salt": salt.hex(),
            "aad": aad.hex(), "sealed": seal(secret, salt, aad, plain).hex()}


def refused():
    """Each seal is well made for another slot or secret; opening it in `slot` must fail."""
    salt = seed(0x44)
    key, recovery = seal(RK, salt, context(KEY), seed(0xA0)), seal(CODE, salt, context(RECOVERY), RK)
    rows = []
    for name, over in {"another account": {"user": OTHER}, "another key epoch": {"epoch": 4}, "another group": {"target": "vitals"},
                       "another group epoch": {"group_epoch": 8}, "another public key": {"public": xpub(0xA1)}}.items():
        rows.append((f"group key in the slot of {name}", {**KEY, **over}, RK, key))
    for name, over in {"another account": {"user": OTHER}, "another recovery id": {"rid": OTHER}, "another key epoch": {"epoch": 4},
                       "another identity key": {"public": pub(ed(0x30))}}.items():
        rows.append((f"root key in the slot of {name}", {**RECOVERY, **over}, CODE, recovery))
    short, long = RK[:20], CODE + bytes(12)
    rows += [
        ("identity key that does not match", IK_SLOT, RK, seal(RK, salt, context(IK_SLOT), WRONG)),
        ("group key that does not match", KEY, RK, seal(RK, salt, context(KEY), WRONG)),
        ("another root key", KEY, WRONG, key),
        ("another recovery code", RECOVERY, bytes(20), recovery),
        ("key slot under 20 bytes", KEY, short, seal(short, salt, context(KEY), seed(0xA0))),
        ("recovery slot under 32 bytes", RECOVERY, long, seal(long, salt, context(RECOVERY), RK)),
        ("root key as a group key", KEY, RK, recovery),
        ("one byte short", KEY, RK, key[:-1]),
        ("one byte long", KEY, RK, key + b"\x00"),
        ("salt damaged", KEY, RK, bytes([key[0] ^ 1]) + key[1:]),
        ("ciphertext damaged", KEY, RK, key[:40] + bytes([key[40] ^ 1]) + key[41:]),
        ("tag damaged", KEY, RK, key[:-1] + bytes([key[-1] ^ 1])),
    ]
    return [{"name": n, **described(slot), "secret": secret.hex(), "sealed": sealed.hex()} for n, slot, secret, sealed in rows]


write("key-seal.json", {
    "description": "Key seals, see docs/phone-keys.md. sealed = salt(32) || ChaCha20-Poly1305 ciphertext(32) || tag(16). "
                   "A private key that does not match its slot (wrong_private_key) must not be sealed either.",
    "wrong_private_key": WRONG.hex(),
    "accepted": [accepted("identity key", IK_SLOT, RK, seed(0x10), seed(0x40)), accepted("group key", KEY, RK, seed(0xA0), seed(0x41)),
                 accepted("root key", RECOVERY, CODE, RK, seed(0x42))],
    "refused": refused()})
