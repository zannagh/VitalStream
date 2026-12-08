# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/passkey-removal.json: the pinned phone's signed removal of a passkey, see docs/phone-keys.md, passkeys.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/passkey_removal.py
"""
import uuid

from vs1_canon import USER, canon, ed, pub, seed, write

PASSKEY = uuid.UUID("00000000-0000-4000-8000-0000000000f1")
OTHER_PASSKEY = uuid.UUID("00000000-0000-4000-8000-0000000000f2")
UPLOAD = 0x70
AT_MS = 1_765_000_000_000


def entry(name, user=USER, passkey=PASSKEY, at_ms=AT_MS, signer=UPLOAD):
    message = canon("VS1", "passkey-removal", 2, user, passkey, at_ms)
    return {"name": name, "upload_seed": seed(UPLOAD).hex(), "upload_public_key": pub(ed(UPLOAD)).hex(),
            "user_id": str(user), "passkey_id": str(passkey), "at_ms": at_ms, "message": message.hex(),
            "signature": ed(signer).sign(message).hex()}


def refused(name, **made):
    base = entry(name)
    return {**base, "signature": entry(name, **made)["signature"]}


write("passkey-removal.json", {
    "description": "The pinned phone's removal of a passkey: an Ed25519 signature with its upload key over "
                   "canon(\"VS1\", \"passkey-removal\", 2, user_id, passkey_id, at_ms). The phone (Swift) signs; the "
                   "server (C#) checks it against the pinned upload key and its own clock.",
    "accepted": [entry("a removal")],
    "refused": [refused("signed for another passkey", passkey=OTHER_PASSKEY),
                refused("signed for another account", user=uuid.UUID("00000000-0000-4000-8000-000000000002")),
                refused("signed at another time", at_ms=AT_MS + 1),
                refused("signed by another key", signer=0x71)],
})
