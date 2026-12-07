# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/no-manifest.json from the layout in docs/phone-keys.md. All keys are made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/no_manifest.py
"""
import uuid

from vs1_canon import USER, canon, ed, pub, sha, write

QSK, OTHER_KEY = ed(0x51), ed(0x52)
OTHER_USER = uuid.UUID("00000000-0000-4000-8000-000000000002")
AT = 1_796_000_000_000
MAX_AGE_MS = 300_000
CHALLENGE = bytes(range(0xC0, 0xE0))
OTHER_CHALLENGE = bytes(range(0xE0, 0x100))


def message(user, at, challenge=CHALLENGE, label="no-manifest", version=2):
    return canon("VS1", label, version, user, at, challenge)


def entry(name, user, at, now, signature, challenge=CHALLENGE):
    return {"name": name, "user_id": str(user), "issued_at_ms": str(at), "now_ms": str(now), "challenge": challenge.hex(),
            "signature": signature.hex()}


def accepted():
    rows = [("issued now", AT), ("five minutes behind the clock", AT + MAX_AGE_MS), ("five minutes ahead of the clock", AT - MAX_AGE_MS)]
    return [{**entry(n, USER, AT, now, QSK.sign(message(USER, AT))), "message": message(USER, AT).hex()} for n, now in rows]


def refused():
    good = QSK.sign(message(USER, AT))
    freshness = QSK.sign(canon("VS1", "sync-fresh", USER, sha(b""), AT))
    rows = [
        ("another account", OTHER_USER, AT, AT, good),
        ("another time", USER, AT + 1, AT, good),
        ("older than five minutes", USER, AT, AT + MAX_AGE_MS + 1, good),
        ("more than five minutes ahead", USER, AT, AT - MAX_AGE_MS - 1, good),
        ("signed by another key", USER, AT, AT, OTHER_KEY.sign(message(USER, AT))),
        ("version 1", USER, AT, AT, QSK.sign(message(USER, AT, version=1))),
        ("freshness statement of an empty manifest", USER, AT, AT, freshness),
        ("signature damaged", USER, AT, AT, bytes([good[0] ^ 1]) + good[1:]),
        ("signature one byte short", USER, AT, AT, good[:-1]),
        ("another challenge", USER, AT, AT, good, OTHER_CHALLENGE),
        ("signed for another challenge", USER, AT, AT, QSK.sign(message(USER, AT, OTHER_CHALLENGE))),
        ("signed without a challenge", USER, AT, AT, QSK.sign(canon("VS1", "no-manifest", 2, USER, AT))),
        ("challenge one byte short", USER, AT, AT, QSK.sign(message(USER, AT, CHALLENGE[:31])), CHALLENGE[:31]),
        ("challenge one byte long", USER, AT, AT, QSK.sign(message(USER, AT, CHALLENGE + b"\x00")), CHALLENGE + b"\x00"),
    ]
    return [entry(*row) for row in rows]


write("no-manifest.json", {
    "description": "The server's signed answer that it holds no manifest for an account, see docs/phone-keys.md. "
                   "message = canon(\"VS1\", \"no-manifest\", 2, user_id, issued_at_ms, challenge); challenge = the 32 random "
                   "bytes the phone sent with its request, any other length refused; signature = Ed25519 by the "
                   "queue-signing key over message. Valid only for the phone's own challenge and while "
                   "|now_ms - issued_at_ms| <= 300000. Each refused entry must fail verification against "
                   "queue_signing_public_key.",
    "queue_signing_seed": bytes(range(0x51, 0x51 + 32)).hex(),
    "queue_signing_public_key": pub(QSK).hex(),
    "max_age_ms": str(MAX_AGE_MS),
    "accepted": accepted(),
    "refused": refused(),
})
