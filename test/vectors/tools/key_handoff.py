# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/key-handoff.json: the old server keys sealed to the phone at the move, see docs/phone-keys.md.

The identity key handed over is the old server identity key of vs1/manifest.json (ik0), the key whose key-change
signature the "handover" manifest of vs1/phone-manifest.json carries. All keys are made up.
Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/key_handoff.py
"""
import uuid

from cryptography.hazmat.primitives.asymmetric.x25519 import X25519PrivateKey

from hpke import seal
from phone_manifest_base import OLD, OTHER
from vs1_canon import USER, canon, ed, pub, seed, sha, write

MOVE = uuid.UUID("00000000-0000-4000-8000-0000000000d1")
OTHER_MOVE = uuid.UUID("00000000-0000-4000-8000-0000000000d2")
COUNTER = 1
IDENTITY = seed(0)
PHONE_KEY = X25519PrivateKey.from_private_bytes(seed(0x80))
OTHER_PHONE_KEY = X25519PrivateKey.from_private_bytes(seed(0x84))
EPHEMERAL = X25519PrivateKey.from_private_bytes(seed(0x88))


def x(n):
    return seed(n)


def xpub_of(private):
    return X25519PrivateKey.from_private_bytes(private).public_key().public_bytes_raw()


# Every epoch of every group the server held; the newest of each is what its last manifest lists.
GROUPS = [("activity", 1, x(0x40)), ("activity", 2, x(0x41)), ("sleep", 1, x(0x42)),
          ("vitals", 1, x(0x43)), ("vitals", 2, x(0x44))]
CURRENT = [("activity", 2, xpub_of(x(0x41))), ("sleep", 1, xpub_of(x(0x42))), ("vitals", 2, xpub_of(x(0x44)))]


def info(user=USER, move=MOVE, counter=COUNTER, old_hash=sha(OLD), label="key-handoff"):
    return canon("VS1", label, 2, user, move, counter, old_hash)


def payload(identity=IDENTITY, groups=GROUPS, tail=b""):
    return canon(identity, canon(*[f for row in groups for f in row])) + tail


def sealed(plain=None, recipient=PHONE_KEY, **context):
    plain = payload() if plain is None else plain
    enc, ciphertext = seal(recipient.public_key().public_bytes_raw(), info(**context), plain, EPHEMERAL)
    return {"enc": enc.hex(), "ciphertext": ciphertext.hex()}


def refused(name, reason, value):
    return {"name": name, "reason": reason, **value}


def damaged():
    value = sealed()
    value["ciphertext"] = value["ciphertext"][:-2] + format(int(value["ciphertext"][-2:], 16) ^ 1, "02x")
    return value


REFUSED = [
    refused("sealed for another account", "unreadable", sealed(user=OTHER)),
    refused("sealed for another move", "unreadable", sealed(move=OTHER_MOVE)),
    refused("sealed for another old counter", "unreadable", sealed(counter=2)),
    refused("sealed for another old manifest", "unreadable", sealed(old_hash=sha(b"other"))),
    refused("sealed under another label", "unreadable", sealed(label="device")),
    refused("sealed to another phone key", "unreadable", sealed(recipient=OTHER_PHONE_KEY)),
    refused("ciphertext damaged", "unreadable", damaged()),
    refused("trailing byte after the payload", "malformed", sealed(payload(tail=b"\x00"))),
    refused("identity seed one byte short", "malformed", sealed(payload(identity=IDENTITY[:31]))),
    refused("group key one byte short", "malformed", sealed(payload(groups=[*GROUPS[:4], ("vitals", 2, x(0x44)[:31])]))),
    refused("groups out of order", "malformed", sealed(payload(groups=[GROUPS[2], *GROUPS[:2], *GROUPS[3:]]))),
    refused("one group epoch twice", "malformed", sealed(payload(groups=[GROUPS[0], *GROUPS]))),
    refused("group epoch 0", "malformed", sealed(payload(groups=[("activity", 0, x(0x45)), *GROUPS]))),
    refused("half a group entry", "malformed", sealed(canon(IDENTITY, canon(*[f for row in GROUPS for f in row], "zzz")))),
    refused("identity key that is not the pinned one", "identity_mismatch", sealed(payload(identity=seed(0x20)))),
    refused("a listed group missing", "group_mismatch", sealed(payload(groups=GROUPS[:2] + GROUPS[3:]))),
    refused("a listed group with another key", "group_mismatch", sealed(payload(groups=[*GROUPS[:4], ("vitals", 2, x(0x46))]))),
    refused("a group epoch newer than the manifest's", "group_mismatch",
            sealed(payload(groups=[*GROUPS, ("vitals", 3, x(0x47))]))),
    refused("a group the manifest does not list", "group_mismatch", sealed(payload(groups=[*GROUPS, ("workouts", 1, x(0x48))]))),
]

write("key-handoff.json", {
    "description": "The server's handoff of its keys to the phone at the move to phone keys, see docs/phone-keys.md. "
                   "HPKE base mode (DHKEM X25519 HKDF-SHA256, HKDF-SHA256, ChaCha20-Poly1305) to the phone's one-time "
                   "X25519 key, empty aad, info = canon(\"VS1\", \"key-handoff\", 2, user_id, move_id, old_counter, "
                   "SHA-256 of the last server manifest). payload = canon(identity seed 32, canon(name, group_epoch, "
                   "X25519 private key 32, ...)): every epoch of every group, names ascending, epochs ascending within "
                   "a name, each at least 1, nothing twice. The phone checks that the identity key's public key is the "
                   "one it pinned, and that the newest epoch of every group is exactly what the last server manifest "
                   "lists (current_groups), with no newer epoch and no other group. reason: unreadable, malformed, "
                   "identity_mismatch, group_mismatch. Synthetic: every key here is a fixed pattern.",
    "user_id": str(USER),
    "move_id": str(MOVE),
    "old_counter": str(COUNTER),
    "old_manifest_hash": sha(OLD).hex(),
    "phone_private_key": seed(0x80).hex(),
    "phone_public_key": PHONE_KEY.public_key().public_bytes_raw().hex(),
    "ephemeral_private_key": seed(0x88).hex(),
    "identity_public_key": pub(ed(0)).hex(),
    "current_groups": [{"group": g, "group_epoch": str(e), "public_key": k.hex()} for g, e, k in CURRENT],
    "info": info().hex(),
    "payload": payload().hex(),
    "identity_seed": IDENTITY.hex(),
    "groups": [{"group": g, "group_epoch": str(e), "private_key": k.hex()} for g, e, k in GROUPS],
    "sealed": sealed(),
    "refused": REFUSED,
})
print(len(REFUSED), "refused")
