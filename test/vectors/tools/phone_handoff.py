# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/phone-handoff.json: the pinned phone's signed handoff of its keys to a new phone, see docs/phone-keys.md.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/phone_handoff.py
"""
import hashlib
import uuid

from vs1_canon import USER, canon, ed, pub, seed, write

HANDOFF = uuid.UUID("00000000-0000-4000-8000-0000000000c1")
DEVICE = uuid.UUID("00000000-0000-4000-8000-0000000000c2")
NEW_UPLOAD = pub(ed(0x90))
ENC = bytes(range(0x10, 0x30))
CIPHERTEXT = bytes(range(0x40, 0x80))
UPLOAD = 0x70
AT_MS = 1_765_000_000_000


def entry(name, handoff=HANDOFF, device=DEVICE, new_upload=NEW_UPLOAD, ciphertext=CIPHERTEXT, signer=UPLOAD):
    sealed = hashlib.sha256(canon(ENC, ciphertext)).digest()
    message = canon("VS1", "phone-handoff", 2, USER, handoff, device, new_upload, sealed, AT_MS)
    return {"name": name, "upload_seed": seed(UPLOAD).hex(), "upload_public_key": pub(ed(UPLOAD)).hex(), "user_id": str(USER),
            "handoff_id": str(HANDOFF), "to_device_id": str(DEVICE), "to_upload_key": NEW_UPLOAD.hex(), "enc": ENC.hex(),
            "ciphertext": CIPHERTEXT.hex(), "at_ms": AT_MS, "message": message.hex(), "signature": ed(signer).sign(message).hex()}


def refused(name, **made):
    return {**entry(name), "signature": entry(name, **made)["signature"]}


write("phone-handoff.json", {
    "description": "The pinned phone's handoff of its keys to a new phone: an Ed25519 signature with its upload key over "
                   "canon(\"VS1\", \"phone-handoff\", 2, user_id, handoff_id, to_device_id, to_upload_key, "
                   "SHA-256(canon(enc, ciphertext)), at_ms). The phone (Swift) signs; the server (C#) checks it against the "
                   "pinned upload key and its own clock.",
    "accepted": [entry("a handoff")],
    "refused": [refused("signed for another handoff", handoff=uuid.UUID("00000000-0000-4000-8000-0000000000c3")),
                refused("signed for another device", device=uuid.UUID("00000000-0000-4000-8000-0000000000c4")),
                refused("signed for another upload key", new_upload=pub(ed(0x91))),
                refused("signed for other sealed keys", ciphertext=bytes(range(0x41, 0x81))),
                refused("signed by another key", signer=0x71)],
})
