# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/credential-grant.json from the layout in docs/phone-keys.md (API keys and webhooks). All keys are made up.

A credential grant has the layout of a browser grant (docs/web-reading.md) with kind "credential" and the re-approved
credential's id in field 10, and may run 366 days. Its access is "read", or "write" for a write client: the key field
then holds the client's Ed25519 signing key.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/credential_grant.py
"""
import hashlib
import pathlib
import struct
import uuid

from vs1_canon import USER, canon, ed, pub, write, xpub

SIGNER = pub(ed(0x65))

WORDS = (pathlib.Path(__file__).parents[3] / "src/VitalStream.Authentication/Passphrases/eff-large-wordlist.txt").read_text().split()
assert len(WORDS) == 7776

IK, OTHER_IK = ed(0x61), ed(0x62)
OTHER_USER = uuid.UUID("00000000-0000-4000-8000-000000000002")
GRANT = uuid.UUID("00000000-0000-4000-8000-0000000000d1")
CREDENTIAL = uuid.UUID("00000000-0000-4000-8000-0000000000e1")
ZERO = uuid.UUID(int=0)
RECEIVER = xpub(0x64)
AT = 1_796_000_000_000
DAY = 86_400_000
GROUPS = [("activity", 2), ("vitals", 2)]
BASE = dict(suite="VS1", label="key-grant", version=2, user=USER, grant=GRANT, kind="credential", access="read", epoch=2,
            receiver=RECEIVER, groups=GROUPS, credential=CREDENTIAL, issued=AT, expires=AT + 90 * DAY)


def body(**over):
    f = {**BASE, **over}
    groups = b"".join(canon(name, epoch) for name, epoch in f["groups"])
    return canon(f["suite"], f["label"], f["version"], f["user"], f["grant"], f["kind"], f["access"], f["epoch"],
                 f["receiver"], groups, f["credential"], f["issued"], f["expires"])


def signed(key=IK, **over):
    data = body(**over)
    return canon(data, key.sign(data))


def fields(**over):
    f = {**BASE, **over}
    return {"grant_id": str(f["grant"]), "kind": f["kind"], "access": f["access"], "key_epoch": str(f["epoch"]),
            "receiver_public_key": f["receiver"].hex(), "groups": [{"group": g, "group_epoch": str(e)} for g, e in f["groups"]],
            "credential_id": str(f["credential"]), "issued_at_ms": str(f["issued"]), "expires_at_ms": str(f["expires"])}


def ok(name, now=AT, **over):
    return {"name": name, "now_ms": str(now), "signed": signed(**over).hex(), "grant": fields(**over)}


def bad(name, reason, data, now=AT, user=USER):
    return {"name": name, "reason": reason, "user_id": str(user), "now_ms": str(now), "signed": data.hex()}


def accepted():
    return [
        ok("ninety days, two groups"),
        ok("a webhook's one group for 366 days", groups=[("sleep", 3)], expires=AT + 366 * DAY),
        ok("signed a day ahead of the clock", now=AT - DAY),
        ok("a write client's grant of one group", access="write", receiver=SIGNER, groups=[("vitals", 2)]),
    ]


def refused():
    good = signed()
    return [
        bad("kind browser", "malformed", signed(kind="browser")),
        bad("kind api", "malformed", signed(kind="api")),
        bad("access delete", "malformed", signed(access="delete")),
        bad("access write with a small-order key", "malformed", signed(access="write", receiver=bytes(32))),
        bad("zero credential id", "malformed", signed(credential=ZERO)),
        bad("no groups", "malformed", signed(groups=[])),
        bad("version 3", "unknown_version", signed(version=3)),
        bad("another account", "other_account", good, user=OTHER_USER),
        bad("signed by another identity key", "bad_signature", signed(key=OTHER_IK)),
        bad("366 days and a millisecond", "bad_lifetime", signed(expires=AT + 366 * DAY + 1)),
        bad("signed more than a day ahead", "clock_ahead", good, now=AT - DAY - 1),
        bad("checked when it ends", "expired", good, now=AT + 90 * DAY),
    ]


# The receiver key's eight words, as the phone shows them and the client tool prints them.
FINGERPRINT = hashlib.sha256(canon("VS1", "fingerprint", "api-receiver", RECEIVER)).digest()

write("credential-grant.json", {
    "description": "A credential grant signed by the account's identity key, see docs/phone-keys.md: the layout of "
                   "browser-grant.json with kind \"credential\" and the credential id in field 10. body = canon(\"VS1\", "
                   "\"key-grant\", 2, user_id, grant_id, \"credential\", access, key_epoch, receiver_public_key, groups, "
                   "credential_id, issued_at_ms, expires_at_ms), access \"read\", or \"write\" for a write client, whose "
                   "Ed25519 signing key is then in the key field. Each accepted entry verifies against user_id and "
                   "identity_public_key at now_ms and reads back as grant; each refused entry fails with its reason, in the "
                   "order of browser grants. A browser grant reader refuses every entry here as malformed. receiver_words: the eight "
                   "words of receiver_public_key, fingerprint = SHA-256(canon(\"VS1\", \"fingerprint\", \"api-receiver\", key)), "
                   "word i from bytes 4i..4i+3 as at pairing.",
    "user_id": str(USER),
    "identity_seed": bytes(range(0x61, 0x61 + 32)).hex(),
    "identity_public_key": pub(IK).hex(),
    "max_lifetime_ms": str(366 * DAY),
    "receiver_public_key": RECEIVER.hex(),
    "receiver_fingerprint": FINGERPRINT.hex(),
    "receiver_words": [WORDS[struct.unpack(">I", FINGERPRINT[4 * i:4 * i + 4])[0] % 7776] for i in range(8)],
    "accepted": accepted(),
    "refused": refused(),
})
