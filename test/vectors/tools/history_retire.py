# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/history-retire.json: the pinned phone's signed retirement of a group's history under older epochs, after it
uploaded that history again under the group's current epoch (docs/phone-keys.md, "Sync under phone keys"). All keys are
made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/history_retire.py
"""
import uuid

from vs1_canon import USER, canon, ed, pub, seed, write

UPLOAD = 0x70
AT_MS = 1_796_000_000_000
RETIREMENT = uuid.UUID("00000000-0000-4000-8000-0000000000f7")


def entry(name, user=USER, retirement=RETIREMENT, group="activity", epoch=3, key_epoch=2, count=41, high_water=9001,
          at_ms=AT_MS, signer=UPLOAD):
    message = canon("VS1", "history-retire", 3, user, retirement, group, epoch, key_epoch, count, high_water, at_ms)
    return {"name": name, "upload_seed": seed(UPLOAD).hex(), "upload_public_key": pub(ed(UPLOAD)).hex(),
            "user_id": str(user), "retirement_id": str(retirement), "group": group, "group_epoch": epoch,
            "key_epoch": key_epoch, "count": count, "high_water_seq": high_water, "at_ms": at_ms,
            "message": message.hex(), "signature": ed(signer).sign(message).hex()}


def refused(name, **made):
    base = entry(name)
    return {**base, "signature": entry(name, **made)["signature"]}


write("history-retire.json", {
    "description": "The pinned phone's retirement of a group's history under older epochs: an Ed25519 signature with its "
                   "upload key over canon(\"VS1\", \"history-retire\", 3, user_id, retirement_id, group, group_epoch, key_epoch, "
                   "count, high_water_seq, at_ms). The phone "
                   "(Swift) signs once it uploaded the group's history again under group_epoch; the server (C#) checks it "
                   "against the pinned upload key and its own clock.",
    "accepted": [entry("a retirement")],
    "refused": [refused("signed for another group", group="vitals"),
                refused("signed for another epoch", epoch=4),
                refused("signed for another retirement", retirement=uuid.UUID("00000000-0000-4000-8000-0000000000f8")),
                refused("signed for another key epoch", key_epoch=3),
                refused("signed for another count", count=42),
                refused("signed for another high-water mark", high_water=9002),
                refused("signed for another account", user=uuid.UUID("00000000-0000-4000-8000-000000000002")),
                refused("signed at another time", at_ms=AT_MS + 1),
                refused("signed by another key", signer=0x71)],
})
