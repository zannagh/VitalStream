# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/browser-grant.json from the layout in docs/web-reading.md. All keys are made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/browser_grant.py
"""
import uuid

from vs1_canon import USER, canon, ed, pub, write, xpub

IK, OTHER_IK = ed(0x61), ed(0x62)
OTHER_USER = uuid.UUID("00000000-0000-4000-8000-000000000002")
GRANT = uuid.UUID("00000000-0000-4000-8000-0000000000b1")
REQUEST = uuid.UUID("00000000-0000-4000-8000-0000000000c1")
ZERO = uuid.UUID(int=0)
RECEIVER = xpub(0x63)
AT = 1_796_000_000_000
DAY = 86_400_000
GROUPS = [("activity", 1), ("sleep", 2), ("vitals", 1)]
# Epochs stay within what every language holds exactly as a number (2^53 - 1, JavaScript's safe integers).
MAX_EPOCH = 2**53 - 1
BASE = dict(suite="VS1", label="key-grant", version=2, user=USER, grant=GRANT, kind="browser", access="read", epoch=1,
            receiver=RECEIVER, groups=GROUPS, request=REQUEST, issued=AT, expires=AT + 30 * DAY)
# The point of order 1 on Curve25519: of small order, so no Diffie-Hellman with it is secret.
SMALL_ORDER = bytes([1]) + bytes(31)


def body(**over):
    f = {**BASE, **over}
    groups = b"".join(canon(name, epoch) for name, epoch in f["groups"])
    return canon(f["suite"], f["label"], f["version"], f["user"], f["grant"], f["kind"], f["access"], f["epoch"],
                 f["receiver"], groups, f["request"], f["issued"], f["expires"])


def signed(key=IK, raw=None, **over):
    data = raw if raw is not None else body(**over)
    return canon(data, key.sign(data))


def fields(**over):
    f = {**BASE, **over}
    return {"grant_id": str(f["grant"]), "kind": f["kind"], "access": f["access"], "key_epoch": str(f["epoch"]),
            "receiver_public_key": f["receiver"].hex(), "groups": [{"group": g, "group_epoch": str(e)} for g, e in f["groups"]],
            "request_id": str(f["request"]), "issued_at_ms": str(f["issued"]), "expires_at_ms": str(f["expires"])}


def ok(name, now=AT, **over):
    return {"name": name, "now_ms": str(now), "signed": signed(**over).hex(), "grant": fields(**over)}


def bad(name, reason, data, now=AT, user=USER):
    return {"name": name, "reason": reason, "user_id": str(user), "now_ms": str(now), "signed": data.hex()}


def accepted():
    return [
        ok("thirty days, three groups"),
        ok("ninety days exactly", expires=AT + 90 * DAY),
        ok("one millisecond long, checked at its issue time", expires=AT + 1),
        ok("one group, signed a day ahead of the clock", now=AT - DAY, groups=[("location", 4)]),
        ok("checked one millisecond before it ends", now=AT + 30 * DAY - 1),
        ok("the largest epochs", epoch=MAX_EPOCH, groups=[("sleep", MAX_EPOCH)]),
        ok("every group", groups=[(g, 1) for g in sorted(["activity", "body", "clinical", "device", "location", "mindfulness",
                                                          "nutrition", "reproductive", "routes", "sleep", "symptoms", "vitals",
                                                          "workouts"])]),
    ]


def malformed():
    good = signed()
    data = body()
    rows = [
        ("signature one byte short", canon(data, IK.sign(data)[:-1])),
        ("a field after the signature", good + canon(b"")),
        ("the old manifest label", signed(label="manifest")),
        ("another label", signed(label="key-manifest")),
        ("kind api", signed(kind="api")),
        ("kind credential", signed(kind="credential")),
        ("access write", signed(access="write")),
        ("key epoch 0", signed(epoch=0)),
        ("receiver key 31 bytes", signed(receiver=RECEIVER[:31])),
        ("receiver key of small order", signed(receiver=SMALL_ORDER)),
        ("no groups", signed(groups=[])),
        ("groups out of order", signed(groups=[("sleep", 2), ("activity", 1)])),
        ("a group twice", signed(groups=[("sleep", 1), ("sleep", 2)])),
        ("an unknown group", signed(groups=[("activity", 1), ("weather", 1)])),
        ("group epoch 0", signed(groups=[("sleep", 0)])),
        ("zero grant id", signed(grant=ZERO)),
        ("zero request id", signed(request=ZERO)),
        ("issued at 0", signed(issued=0, expires=DAY)),
        ("an id 15 bytes long", signed(raw=data.replace(canon(GRANT), canon(GRANT.bytes[:15]), 1))),
        ("a field after expires at", signed(raw=data + canon(b"\x00"))),
        ("a group name that is not ASCII", signed(groups=[("sl\u00e9ep", 1)])),
        ("suite VS2", signed(suite="VS2")),
        ("key epoch 2^53", signed(epoch=MAX_EPOCH + 1)),
        ("group epoch 2^53", signed(groups=[("sleep", MAX_EPOCH + 1)])),
    ]
    return [bad(n, "malformed", d) for n, d in rows]


def refused():
    good = signed()
    sig = good[-64:]
    rows = [
        ("version 1", "unknown_version", signed(version=1), AT, USER),
        ("version 3", "unknown_version", signed(version=3), AT, USER),
        ("another account", "other_account", good, AT, OTHER_USER),
        ("signed by another identity key", "bad_signature", signed(key=OTHER_IK), AT, USER),
        ("signature damaged", "bad_signature", good[:-64] + bytes([sig[0] ^ 1]) + sig[1:], AT, USER),
        ("ends when it starts", "bad_lifetime", signed(expires=AT), AT, USER),
        ("ends before it starts", "bad_lifetime", signed(expires=AT - 1), AT, USER),
        ("ninety days and a millisecond", "bad_lifetime", signed(expires=AT + 90 * DAY + 1), AT, USER),
        ("signed more than a day ahead", "clock_ahead", good, AT - DAY - 1, USER),
        ("checked when it ends", "expired", good, AT + 30 * DAY, USER),
    ]
    return [bad(*row) for row in rows]


write("browser-grant.json", {
    "description": "A browser reader grant signed by the account's identity key, see docs/web-reading.md. "
                   "body = canon(\"VS1\", \"key-grant\", 2, user_id, grant_id, \"browser\", \"read\", key_epoch, "
                   "receiver_public_key, groups, request_id, issued_at_ms, expires_at_ms), groups = canon(name, group_epoch) "
                   "repeated; signed = canon(body, Ed25519 signature by the identity key over body). Each accepted entry "
                   "verifies against user_id and identity_public_key at now_ms and reads back as grant. Each refused entry "
                   "fails with its reason; key and group epochs are at most max_epoch (2^53 - 1); checks run in the order of the reasons: malformed or unknown_version, "
                   "other_account, bad_signature, bad_lifetime, clock_ahead, expired.",
    "user_id": str(USER),
    "identity_seed": bytes(range(0x61, 0x61 + 32)).hex(),
    "identity_public_key": pub(IK).hex(),
    "max_lifetime_ms": str(90 * DAY),
    "max_ahead_ms": str(DAY),
    "max_epoch": str(MAX_EPOCH),
    "accepted": accepted(),
    "refused": malformed() + refused(),
})
