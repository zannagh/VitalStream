# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/phone-pin.json: the pin of the last accepted phone-signed manifest as bytes. All values are made up.

Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/phone_pin.py
"""
import struct
import uuid

from vs1_canon import USER, canon, ed, pub, seed, sha, write, xpub

PHONE, GRANT_A, GRANT_B = (uuid.UUID(f"00000000-0000-4000-8000-0000000000{x}") for x in ("a1", "b1", "b2"))


def step(counter, at, change, identity, phone, groups, added, removed):
    return {"counter": counter, "signed_at_ms": at, "change": change, "identity_changed": identity, "phone_changed": phone,
            "groups_changed": groups, "grants_added": added, "grants_removed": removed}


GENESIS = {
    "name": "first use: one group, nothing recent but the genesis",
    "user": USER, "identity_key": pub(ed(0x10)), "key_epoch": 1, "counter": 1, "signed_at_ms": 1_796_000_000_000,
    "manifest_hash": sha(b"manifest 1"),
    "phone": (PHONE, xpub(0x30), pub(ed(0x31))),
    "groups": [("sleep", 1, xpub(0xA0), 1)],
    "listed": [("sleep", 1, xpub(0xA0))],
    "grants": [],
    "recent": [step(1, 1_796_000_000_000, 1, True, True, ["sleep"], [], [])],
    "not_before_ms": None,
}
FULL = {
    "name": "after a handover and a rotation: groups, grants, recent steps and a lower bound",
    "user": USER, "identity_key": pub(ed(0x12)), "key_epoch": 4, "counter": 7, "signed_at_ms": 1_796_500_000_000,
    "manifest_hash": sha(b"manifest 7"),
    "phone": (PHONE, xpub(0x32), pub(ed(0x33))),
    "groups": [("activity", 2, xpub(0xA2), 4), ("sleep", 3, xpub(0xA3), 4), ("vitals", 1, xpub(0xA4), 3)],
    "listed": [("activity", 2, xpub(0xA2)), ("sleep", 3, xpub(0xA3))],
    "grants": [(GRANT_A, sha(b"grant a")), (GRANT_B, sha(b"grant b"))],
    "recent": [step(6, 1_796_400_000_000, 3, True, True, ["activity", "sleep"], [GRANT_A], []),
               step(7, 1_796_500_000_000, 0, False, False, [], [GRANT_B], [GRANT_A])],
    "not_before_ms": 1_795_000_000_000,
}


def used_keys(pin):
    keys = [pin["identity_key"], *pin["phone"][1:], *(g[2] for g in pin["groups"]), pub(ed(0x11)), xpub(0xA1)]
    return sorted({sha(k) for k in keys})


def count(n):
    return struct.pack(">H", 8) + struct.pack(">q", n)


def encode_step(s):
    return (canon(s["counter"], s["signed_at_ms"], s["change"], int(s["identity_changed"]), int(s["phone_changed"]))
            + count(len(s["groups_changed"])) + canon(*s["groups_changed"])
            + count(len(s["grants_added"])) + canon(*s["grants_added"])
            + count(len(s["grants_removed"])) + canon(*s["grants_removed"]))


def encode(pin, used, not_before_items=None):
    nb = not_before_items if not_before_items is not None else ([] if pin["not_before_ms"] is None else [pin["not_before_ms"]])
    out = canon(pin["user"], pin["identity_key"], pin["key_epoch"], pin["counter"], pin["signed_at_ms"], pin["manifest_hash"], *pin["phone"])
    out += count(len(pin["groups"])) + b"".join(canon(*g) for g in pin["groups"])
    out += count(len(pin["listed"])) + b"".join(canon(*g) for g in pin["listed"])
    out += count(len(pin["grants"])) + b"".join(canon(*g) for g in pin["grants"])
    out += count(len(pin["recent"])) + b"".join(encode_step(s) for s in pin["recent"])
    out += count(len(nb)) + canon(*nb)
    return out + count(len(used)) + canon(*used)


def described(pin):
    s = lambda v: str(v)
    return {
        "name": pin["name"], "user_id": s(pin["user"]), "identity_public_key": pin["identity_key"].hex(), "key_epoch": s(pin["key_epoch"]),
        "counter": s(pin["counter"]), "signed_at_ms": s(pin["signed_at_ms"]), "manifest_hash": pin["manifest_hash"].hex(),
        "phone": {"phone_id": s(pin["phone"][0]), "sealing_key": pin["phone"][1].hex(), "upload_key": pin["phone"][2].hex()},
        "groups": [{"group": g, "group_epoch": s(e), "public_key": k.hex(), "key_epoch": s(ke)} for g, e, k, ke in pin["groups"]],
        "listed": [{"group": g, "group_epoch": s(e), "public_key": k.hex()} for g, e, k in pin["listed"]],
        "grants": [{"grant_id": s(i), "hash": h.hex()} for i, h in pin["grants"]],
        "recent": [{**st, "counter": s(st["counter"]), "signed_at_ms": s(st["signed_at_ms"]), "change": s(st["change"]),
                    "grants_added": [s(g) for g in st["grants_added"]], "grants_removed": [s(g) for g in st["grants_removed"]]}
                   for st in pin["recent"]],
        "not_before_ms": "" if pin["not_before_ms"] is None else s(pin["not_before_ms"]),
        "used_keys": [k.hex() for k in used_keys(pin)],
        "encoded": encode(pin, used_keys(pin)).hex(),
    }


def refused():
    used = used_keys(FULL)
    good = encode(FULL, used)
    bad_step = dict(FULL["recent"][1])
    rows = [
        ("one empty field left over", good + b"\x00\x00"),
        ("last byte missing", good[:-1]),
        ("used keys out of order", encode(FULL, [used[1], used[0], *used[2:]])),
        ("a used key twice", encode(FULL, [used[0], *used])),
        ("two lower bounds", encode(FULL, used, [FULL["not_before_ms"], FULL["not_before_ms"] + 1])),
        ("a flag of 2", encode({**FULL, "recent": [FULL["recent"][0], {**bad_step, "identity_changed": 2}]}, used)),
        ("change 6", encode({**FULL, "recent": [FULL["recent"][0], {**bad_step, "change": 6}]}, used)),
        ("group name not UTF-8", encode({**FULL, "groups": [(b"\xff\xfe", 1, xpub(0xA2), 4), *FULL["groups"][1:]]}, used)),
    ]
    tail = count(len(used)) + canon(*used)
    rows.append(("negative count", good[:-len(tail)] + count(-1)))
    rows.append(("count past the end", good[:-len(tail)] + count(len(used) + 1) + canon(*used)))
    return [{"name": n, "encoded": e.hex()} for n, e in rows]


write("phone-pin.json", {
    "description": "The pin of the last accepted phone-signed manifest, as the phone's slot file and the server store it, "
                   "see docs/phone-keys.md. canon fields in order: user_id, identity_key, key_epoch, counter, signed_at_ms, "
                   "manifest_hash, phone id, sealing key, upload key; then lists, each an int64 count followed by its items: "
                   "groups (name, group_epoch, public_key, key_epoch), listed (name, group_epoch, public_key), grants (id, hash), "
                   "recent steps (counter, signed_at_ms, change, identity_changed 0/1, phone_changed 0/1, then lists of "
                   "groups_changed, grants_added, grants_removed), not_before_ms (0 or 1 item), used_keys (SHA-256, ascending, "
                   "distinct). Pins are described as in phone-manifest.json (not_before_ms empty when there is none). A reader encodes what it read again and refuses any difference.",
    "accepted": [described(GENESIS), described(FULL)],
    "refused": refused(),
})
