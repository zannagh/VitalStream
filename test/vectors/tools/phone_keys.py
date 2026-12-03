# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""Writes vs1/phone-manifest.json from the layout in docs/phone-keys.md.

A third implementation, so the C# and Swift code are not checked against themselves. All keys are made up.
Run from the repository root: uv run --no-project --with cryptography python test/vectors/tools/phone_keys.py
"""
import json
import struct
import uuid

from vs1_canon import OUT, USER, canon, ed, pub, sha, write, xpub

NOW = 1767225600
DAY = 86_400_000
OTHER = uuid.UUID("00000000-0000-4000-8000-000000000002")
PHONE = uuid.UUID("00000000-0000-4000-8000-0000000000aa")
G1, G2 = (uuid.UUID(f"00000000-0000-4000-8000-0000000000{x}") for x in ("b1", "b2"))
NONE, GENESIS, HANDOVER, ROTATION, FOR_CAUSE = range(5)
ORDER_L = 2**252 + 27742317777372353535851937790883648493


V1 = json.loads((OUT / "manifest.json").read_text())
OLD = bytes.fromhex(V1["manifests"][0]["signed"])
OLD_GROUPS = [(g["group"], int(g["group_epoch"]), bytes.fromhex(g["public_key"])) for g in V1["manifests"][0]["groups"]]
OLD_IK, QSK = ed(0), bytes.fromhex(V1["keys"]["qsk0"]["public_key"])
IK1, IK2, IK3, UPLOAD = ed(0x10), ed(0x30), ed(0x50), ed(0x70)
SEALING = xpub(0x90)
SMALL = bytes([1]) + bytes(31)


def fingerprint(key):
    return sha(canon("VS1", "fingerprint", "phone-ik", pub(key)))


def groups(base, epoch):
    return [(g[0], epoch, xpub(base + i)) for i, g in enumerate(OLD_GROUPS)]


BASE = dict(suite="VS1", label="key-manifest", version=2, authority="phone", user=USER, epoch=1, counter=1,
            at=NOW * 1000 - 10_000, prev=b"", change=GENESIS, ik=IK1, old=None, signer=PHONE,
            phones=[(PHONE, SEALING, pub(UPLOAD))], groups=groups(0xA0, 1),
            grants=[(G1, sha(b"grant one")), (G2, sha(b"grant two"))])


def flat(rows):
    return canon(*[f for row in rows for f in row])


def change_message(f, ik_pub):
    return canon("VS1", "key-change", 2, f["user"], pub(f["old"]), ik_pub, f["epoch"], f["change"], f["prev"])


def make(**over):
    """Encodes and signs one manifest. `*_raw` overrides replace a field's bytes; `cross` its cross-signature."""
    f = {**BASE, **over}
    ik_pub = f.get("ik_pub", pub(f["ik"]))
    cross = b""
    if f["old"] is not None:
        cross = f.get("cross", f.get("cross_key", f["old"]).sign(change_message(f.get("cross_fields", f), ik_pub)))
    fields = [f["suite"], f["label"], f["version"], f["authority"], f["user"], f["epoch"], f["counter"], f["at"],
              f["prev"], f["change"], ik_pub, f.get("old_pub", pub(f["old"]) if f["old"] else b""), cross, f["signer"],
              flat(f["phones"]), flat(f["groups"]), flat(f["grants"])]
    for index, raw in f.get("raw", {}).items():
        fields[index] = raw
    body = canon(*fields) + f.get("tail", b"")
    return canon(body, f.get("signer_key", f["ik"]).sign(body))


def step(signed, **over):
    return dict(prev=sha(signed), **over)


m1 = make()
P2 = step(m1, counter=2, at=BASE["at"] + 1000, change=NONE)
m2 = make(**P2, groups=groups(0xA0, 1)[:1] + groups(0xC0, 2)[1:], grants=BASE["grants"][:1])
P3 = step(m2, counter=3, at=BASE["at"] + 2000, change=ROTATION, epoch=2, old=IK1, ik=IK2, groups=groups(0xD0, 3))
m3 = make(**P3)
m3c = make(**{**P3, "change": FOR_CAUSE})
m4 = make(**step(m3, counter=4, at=BASE["at"] + 3000, change=NONE, epoch=2, ik=IK2, groups=groups(0xD0, 3)))
PH = dict(prev=sha(OLD), counter=2, change=HANDOVER, epoch=2, old=OLD_IK, groups=groups(0xB0, 5))
h = make(**PH)
m2_without = make(**P2, groups=BASE["groups"][:1])


def marks(rows):
    return [{"group": g, "group_epoch": str(e), "public_key": k.hex()} for g, e, k in rows]


def pin(signed, ik, epoch, counter, at, rows, user=USER):
    return {"user_id": str(user), "identity_public_key": pub(ik).hex(), "key_epoch": str(epoch), "counter": str(counter),
            "signed_at_ms": str(at), "manifest_hash": sha(signed).hex(), "groups": marks(rows)}


PIN1 = pin(m1, IK1, 1, 1, BASE["at"], BASE["groups"])
PIN2 = pin(m2, IK1, 1, 2, P2["at"], groups(0xA0, 1)[:1] + groups(0xC0, 2)[1:])
PIN3 = pin(m3, IK2, 2, 3, P3["at"], P3["groups"])
PINW = pin(m2_without, IK1, 1, 2, P2["at"], BASE["groups"])
V1PIN = {"user_id": str(USER), "identity_public_key": pub(OLD_IK).hex(), "key_epoch": "1", "counter": "1",
         "manifest_hash": sha(OLD).hex(), "signed": OLD.hex()}


def first(key=IK1, epoch=1, counter=1, user=USER, print_=None):
    return {"user_id": str(user), "identity_fingerprint": (print_ or fingerprint(key)).hex(),
            "min_key_epoch": str(epoch), "min_counter": str(counter)}


checks = []


def check(name, expect, signed, **against):
    checks.append({"name": name, "expect": expect, **against, "signed": signed.hex()})


def bad(name, reason, signed, **against):
    check(name, reason, signed, **(against or {"first_use": first()}))


# Accepted.
check("first use of a new account", "ok", m1, first_use=first())
check("first use of a later manifest", "ok", m4, first_use=first(IK2, 2, 4))
check("next manifest", "ok", m2, pin=PIN1)
check("the identical manifest again", "ok", m2, pin=PIN2)
check("identity rotated", "rotated", m3, pin=PIN2)
check("identity rotated for cause", "confirm", m3c, pin=PIN2)
check("next manifest of the new key epoch", "ok", m4, pin=PIN3)
check("handover from server keys", "confirm", h, v1_pin=V1PIN)
check("a group left out, then listed again unchanged", "ok",
      make(**step(m2_without, counter=3, at=P2["at"], change=NONE)), pin=PINW)
check("signed one day ahead of the clock", "ok", make(at=NOW * 1000 + DAY), first_use=first())
# Versions and domain separation.
bad("version 3", "unknown_version", make(version=3))
bad("version 1 under the new label", "unknown_version", make(version=1))
bad("version 0", "unknown_version", make(version=0))
bad("version -1", "unknown_version", make(version=-1))
bad("old-format manifest at first use", "downgrade", OLD)
bad("old-format manifest against a new pin", "downgrade", OLD, pin=PIN1)
bad("old-format manifest signed by the new identity key", "downgrade",
    (lambda b: canon(b, IK1.sign(b)))(canon("VS1", "manifest", USER, 1, 9, pub(IK1), QSK, b"", b"", b"", 0)), pin=PIN1)
bad("other suite", "malformed", make(suite="VS2"))
bad("label of another signed message", "malformed", make(label="key-change"))
bad("authority is the server", "malformed", make(authority="server"))
bad("fingerprint made for the old role", "fingerprint_mismatch", m1,
    first_use=first(print_=sha(canon("VS1", "fingerprint", "ik", pub(IK1)))))
bad("fingerprint of another key", "fingerprint_mismatch", m1, first_use=first(IK2))
# Account, clock, signature.
bad("another account at first use", "wrong_user", m1, first_use=first(user=OTHER))
bad("another account against a pin", "wrong_user", make(**P2, user=OTHER), pin=PIN1)
bad("signed more than one day ahead of the clock", "clock_ahead", make(at=NOW * 1000 + DAY + 1))
bad("signature bit flipped", "bad_signature", m1[:-1] + bytes([m1[-1] ^ 1]))
s = int.from_bytes(m1[-32:], "little") + ORDER_L
bad("non-canonical signature (s + L)", "bad_signature", m1[:-32] + s.to_bytes(32, "little"))
bad("signed by another key", "bad_signature", make(signer_key=IK2))
bad("body bit flipped", "bad_signature", m1.replace(sha(b"grant one"), sha(b"grant 1")))
# Replay, rollback, chain.
bad("older manifest replayed", "rollback", m1, pin=PIN2)
bad("same counter, other content", "rollback", make(**P2), pin=PIN2)
bad("counter skipped", "gap", make(**{**P2, "counter": 3}), pin=PIN1)
bad("largest counter", "gap", make(**{**P2, "counter": 2**63 - 1}), pin=PIN1)
bad("previous hash of another manifest", "broken_chain", make(**{**P2, "prev": sha(b"fork")}), pin=PIN1)
bad("time goes backwards", "rollback", make(**{**P2, "at": BASE["at"] - 1}), pin=PIN1)
bad("first use below the known counter", "rollback", m1, first_use=first(counter=2))
bad("first use below the known key epoch", "rollback", m1, first_use=first(epoch=2))
bad("second genesis against a pin", "rollback", make(ik=IK2), pin=PIN1)
bad("identity key changed without a key change", "broken_chain", make(**P2, ik=IK2), pin=PIN1)
bad("key epoch changed without a key change", "broken_chain", make(**P2, epoch=2), pin=PIN1)
bad("rotation skips a key epoch", "broken_chain", make(**{**P3, "epoch": 3}), pin=PIN2)
bad("rotation keeps the key epoch", "broken_chain", make(**{**P3, "epoch": 2}),
    pin={**PIN2, "key_epoch": "2"})
bad("rotation from a key that is not pinned", "broken_chain", make(**{**P3, "old": IK3}), pin=PIN2)
bad("handover against a new pin", "broken_chain", make(**{**P3, "change": HANDOVER}), pin=PIN2)
# Cross-signature.
for label, over in {"made by the new key": {"cross_key": IK2}, "for another account": {"cross_fields": {**BASE, **P3, "user": OTHER}},
                    "for another key epoch": {"cross_fields": {**BASE, **P3, "epoch": 3}},
                    "for another kind of change": {"cross_fields": {**BASE, **P3, "change": FOR_CAUSE}},
                    "for another previous manifest": {"cross_fields": {**BASE, **P3, "prev": sha(m1)}},
                    "in the old format": {"cross": IK1.sign(canon("VS1", "ik-rotate", USER, pub(IK1), pub(IK2), 2, 0))}}.items():
    bad("cross-signature " + label, "bad_cross_signature", make(**P3, **over), pin=PIN2)
# Handover.
bad("handover for another old manifest", "broken_chain", make(**{**PH, "prev": sha(b"other")}), v1_pin=V1PIN)
bad("handover skips a counter", "gap", make(**{**PH, "counter": 3}), v1_pin=V1PIN)
bad("handover repeats the counter", "rollback", make(**{**PH, "counter": 1}), v1_pin=V1PIN)
bad("handover skips a key epoch", "broken_chain", make(**{**PH, "epoch": 3}), v1_pin=V1PIN)
bad("handover from a key that is not pinned", "broken_chain", make(**{**PH, "old": IK3}), v1_pin=V1PIN)
bad("handover marked as a rotation", "broken_chain", make(**{**PH, "change": ROTATION}), v1_pin=V1PIN)
bad("handover keeps an old group key", "group_rollback", make(**{**PH, "groups": OLD_GROUPS}), v1_pin=V1PIN)
bad("handover uses the queue-signing key", "broken_chain", make(**PH | {"phones": [(PHONE, SEALING, QSK)]}), v1_pin=V1PIN)
bad("handover of another account", "wrong_user", make(**PH, user=OTHER), v1_pin=V1PIN)
bad("old pin does not match the old manifest", "broken_chain", h, v1_pin={**V1PIN, "manifest_hash": sha(b"x").hex()})
bad("old-format manifest offered as the handover", "downgrade", OLD, v1_pin=V1PIN)
# Group keys.
bad("group epoch goes down", "group_rollback",
    make(**{**P3, "change": NONE, "old": None, "epoch": 1, "ik": IK1, "groups": groups(0xA0, 1)}), pin=PIN2)
bad("group key replaced in the same epoch", "group_rollback", make(**P2, groups=groups(0xC0, 1)), pin=PIN1)
bad("old group key under a higher epoch", "group_rollback", make(**P2, groups=groups(0xA0, 2)), pin=PIN1)
bad("rotation keeps a group epoch", "group_rollback", make(**{**P3, "groups": groups(0xD0, 2)}), pin=PIN2)
bad("a group left out, then listed with another key", "group_rollback",
    make(**step(m2_without, counter=3, at=P2["at"], change=NONE, groups=groups(0xC0, 1))), pin=PINW)
# Order, duplicates, lists.
g0, g1 = BASE["groups"][0], BASE["groups"][1]
for label, rows in {"groups out of order": [g1, g0], "duplicate group": [g0, g0], "unknown group": [("zzz", 1, g0[2])],
                    "group epoch 0": [(g0[0], 0, g0[2])], "group epoch -1": [(g0[0], -1, g0[2])],
                    "two groups with one key": [g0, (g1[0], 1, g0[2])], "group key of small order": [(g0[0], 1, SMALL)],
                    "group key with the top bit set": [(g0[0], 1, g0[2][:31] + bytes([g0[2][31] | 0x80]))],
                    "group key equals the phone's sealing key": [(g0[0], 1, SEALING)],
                    "group key one byte short": [(g0[0], 1, g0[2][:31])],
                    "half a group entry": [(g0[0], 1)]}.items():
    bad(label, "malformed", make(groups=rows))
a, b = BASE["grants"]
for label, rows in {"grants out of order": [b, a], "duplicate grant": [a, a], "two grants with one hash": [a, (G2, a[1])],
                    "grant hash one byte short": [(G1, a[1][:31])]}.items():
    bad(label, "malformed", make(grants=rows))
many = [(uuid.UUID(int=i + 1), sha(struct.pack(">I", i))) for i in range(257)]
check("256 grants", "ok", make(grants=many[:256]), first_use=first())
bad("257 grants", "malformed", make(grants=many))
row = BASE["phones"][0]
for label, rows in {"no phone": [], "two phones": [row, (G2, xpub(0xE0), pub(IK3))], "duplicate phone": [row, row],
                    "upload key of small order": [(PHONE, SEALING, SMALL)], "sealing key of small order": [(PHONE, SMALL, row[2])],
                    "upload key equals the identity key": [(PHONE, SEALING, pub(IK1))]}.items():
    bad(label, "malformed", make(phones=rows))
bad("signed by a phone that is not listed", "malformed", make(signer=G1))
bad("identity key of small order", "malformed", make(ik_pub=SMALL))
bad("previous key equals the identity key", "malformed", make(**{**P3, "ik": IK1}), pin=PIN2)
# Numbers, presence, trailing bytes.
for label, index, raw in [("version", 2, b"\x02"), ("key epoch", 5, b"\x01"), ("key epoch", 5, bytes(8) + b"\x01"),
                          ("counter", 6, b"\x00\x00\x00\x01"), ("time", 7, b""), ("change", 9, b"\x01"), ("change", 9, b"1")]:
    bad(f"{label} as {len(raw)} bytes ({raw.hex() or 'empty'})", "malformed", make(raw={index: raw}))
for label, over in {"key epoch 0": {"epoch": 0}, "negative key epoch": {"epoch": -1}, "counter 0": {"counter": 0},
                    "negative counter": {"counter": -(2**63)}, "time 0": {"at": 0}, "change 5": {"change": 5},
                    "change -1": {"change": -1}, "genesis with a previous hash": {"prev": sha(b"x")},
                    "genesis with counter 2": {"counter": 2}, "genesis in key epoch 2": {"epoch": 2},
                    "no change and no previous hash": {"change": NONE, "counter": 2},
                    "previous hash one byte short": {"change": NONE, "counter": 2, "prev": bytes(31)},
                    "genesis with a previous key": {"old": IK3},
                    "rotation without a previous key": {"change": ROTATION, "epoch": 2, "counter": 2, "prev": sha(m1)}}.items():
    bad(label, "malformed", make(**over))
bad("previous key without a signature", "malformed", make(**P3, cross=b""), pin=PIN2)
bad("signature without a previous key", "malformed", make(**P3, old_pub=b""), pin=PIN2)
bad("cross-signature one byte short", "malformed", make(**P3, cross=bytes(63)), pin=PIN2)
bad("trailing byte after the signature", "malformed", m1 + b"\x00")
bad("trailing byte in the body", "malformed", make(tail=b"\x00"))
bad("extra field in the body", "malformed", make(tail=canon(b"x")))
bad("truncated", "malformed", m1[:-1])
bad("empty", "malformed", b"")


def described(name, signed, **over):
    f = {**BASE, **over}
    return {"name": name, "user_id": str(f["user"]), "key_epoch": str(f["epoch"]), "counter": str(f["counter"]),
            "signed_at_ms": str(f["at"]), "previous_hash": f["prev"].hex(), "change": str(f["change"]),
            "identity_seed": f["ik"].private_bytes_raw().hex(),
            "previous_identity_seed": f["old"].private_bytes_raw().hex() if f["old"] else "",
            "signing_phone_id": str(f["signer"]),
            "phones": [{"phone_id": str(i), "sealing_key": x.hex(), "upload_key": e.hex()} for i, x, e in f["phones"]],
            "groups": marks(f["groups"]), "grants": [{"grant_id": str(i), "hash": x.hex()} for i, x in f["grants"]],
            "signed": signed.hex()}


names = [c["name"] for c in checks]
assert len(names) == len(set(names)), "check names repeat"
write("phone-manifest.json", {
    "description": "Phone-signed key manifests (version 2), see docs/phone-keys.md. expect: ok, rotated, confirm, or the refusal.",
    "now_unix": str(NOW),
    "manifests": [described("m1", m1), described("m2", m2, **P2, groups=groups(0xA0, 1)[:1] + groups(0xC0, 2)[1:], grants=BASE["grants"][:1]),
                  described("m3", m3, **P3), described("handover", h, **PH)],
    "checks": checks})
print(len(checks), "checks")
