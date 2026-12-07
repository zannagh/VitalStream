# Copyright (c) 2026 zannagh.
# Licensed under the MIT License. See LICENSE in the project root for license information.
"""The made-up manifests of phone_keys.py and the pins that result from them."""
import json
import struct
import uuid

from vs1_canon import OUT, USER, canon, ed, pub, sha, write, xpub

NOW = 1767225600
DAY = 86_400_000
OTHER = uuid.UUID("00000000-0000-4000-8000-000000000002")
PHONE = uuid.UUID("00000000-0000-4000-8000-0000000000aa")
G1, G2 = (uuid.UUID(f"00000000-0000-4000-8000-0000000000{x}") for x in ("b1", "b2"))
NONE, GENESIS, HANDOVER, ROTATION, FOR_CAUSE, CORRECTION = range(6)
RECENT = 17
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


def cosign_message(body):
    """What the pinned phone's upload key signs to agree to a routine rotation."""
    return canon("VS1", "key-cosign", 2, sha(body))


def change_message(f, ik_pub):
    return canon("VS1", "key-change", 2, f["user"], pub(f["old"]), ik_pub, f["epoch"], f["change"], f["prev"])


MADE = {}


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
    signed = canon(body, f.get("signer_key", f["ik"]).sign(body))
    if {"cosign_key", "cosign", "cosign_body"} & f.keys():
        signed += canon(f.get("cosign", f.get("cosign_key", UPLOAD).sign(cosign_message(f.get("cosign_body", body)))))
    MADE[signed] = f
    return signed


def step(signed, **over):
    return dict(prev=sha(signed), **over)


m1 = make()
P2 = step(m1, counter=2, at=BASE["at"] + 1000, change=NONE)
m2 = make(**P2, groups=groups(0xA0, 1)[:1] + groups(0xC0, 2)[1:], grants=BASE["grants"][:1])
PHONES2 = [(PHONE, xpub(0x98), pub(ed(0x78)))]
P3 = step(m2, counter=3, at=BASE["at"] + 2000, change=ROTATION, epoch=2, old=IK1, ik=IK2, groups=groups(0xD0, 3), phones=PHONES2)
m3 = make(**P3)
m3c = make(**{**P3, "change": FOR_CAUSE})
m4 = make(**step(m3, counter=4, at=BASE["at"] + 3000, change=NONE, epoch=2, ik=IK2, groups=groups(0xD0, 3), phones=PHONES2))
PH = dict(prev=sha(OLD), counter=2, change=HANDOVER, epoch=2, old=OLD_IK, groups=groups(0xB0, 5))
h = make(**PH)
m2_without = make(**P2, groups=BASE["groups"][:1])


def marks(rows):
    return [{"group": g, "group_epoch": str(e), "public_key": k.hex()} for g, e, k in rows]


def content(f):
    """What a manifest says apart from its place in the chain and its time."""
    return {"ik": pub(f["ik"]), "phone": f["phones"][0], "groups": {g: (e, k) for g, e, k in f["groups"]}, "grants": dict(f["grants"])}


NOTHING = {"ik": None, "phone": None, "groups": {}, "grants": {}}


def old_content(ik, rows):
    return {**NOTHING, "ik": ik, "groups": {g: (e, k) for g, e, k in rows}}


def change_step(before, f):
    """What manifest `f` changed from `before`, as the owner is shown it."""
    now = content(f)
    names = sorted(n for n in {*before["groups"], *now["groups"]} if before["groups"].get(n) != now["groups"].get(n))
    ids = [sorted(str(i) for i in a["grants"] if a["grants"][i] != b["grants"].get(i)) for a, b in ((now, before), (before, now))]
    return {"counter": str(f["counter"]), "signed_at_ms": str(f["at"]), "change": str(f["change"]),
            "identity_changed": now["ik"] != before["ik"], "phone_changed": now["phone"] != before["phone"],
            "groups_changed": names, "grants_added": ids[0], "grants_removed": ids[1]}


def start(old_groups=(), used=(), epoch=1, before=None, floor=None):
    """The memory before the first manifest; a handover starts with what the old manifest listed."""
    return {"groups": {g: (e, k, epoch) for g, e, k in old_groups}, "used": set(used), "recent": [],
            "content": before or NOTHING, "floor": floor}


def after(memory, f):
    """The memory after manifest `f` was accepted: the newest key of each group and every public key ever seen."""
    rows = {**memory["groups"], **{g: (e, k, f["epoch"]) for g, e, k in f["groups"]}}
    keys = [pub(f["ik"])] + ([pub(f["old"])] if f["old"] else []) + [k for _, _, k in f["groups"]]
    keys += [k for p in f["phones"] for k in p[1:]]
    recent = memory["recent"]
    if f["change"] == CORRECTION:
        recent = [s for s in recent if int(s["signed_at_ms"]) <= f["at"] + DAY]
    return {"groups": rows, "used": memory["used"] | {sha(k) for k in keys},
            "recent": (recent + [change_step(memory["content"], f)])[-RECENT:], "content": content(f), "floor": memory["floor"]}


def pin(signed, memory):
    f = MADE[signed]
    phone = f["phones"][0]
    return {"user_id": str(f["user"]), "identity_public_key": pub(f["ik"]).hex(), "key_epoch": str(f["epoch"]),
            "counter": str(f["counter"]), "signed_at_ms": str(f["at"]), "manifest_hash": sha(signed).hex(),
            "phone": {"phone_id": str(phone[0]), "sealing_key": phone[1].hex(), "upload_key": phone[2].hex()},
            "groups": [{"group": g, "group_epoch": str(e), "public_key": k.hex(), "key_epoch": str(n)}
                       for g, (e, k, n) in sorted(memory["groups"].items())],
            "listed": marks(f["groups"]), "grants": [{"grant_id": str(i), "hash": x.hex()} for i, x in f["grants"]],
            "recent": memory["recent"], "not_before_ms": "" if memory["floor"] is None else str(memory["floor"]),
            "used_keys": sorted(h.hex() for h in memory["used"])}


def chain(*steps):
    memory = start()
    for signed in steps:
        memory = after(memory, MADE[signed])
    return pin(steps[-1], memory)


m3w = make(**{**P3, "groups": groups(0xD0, 3)[1:]})
P2B = step(m2, counter=3, at=P2["at"], change=NONE)
PIN3W = chain(m1, m2, m3w)
PIN1, PIN2, PIN3, PINW = chain(m1), chain(m1, m2), chain(m1, m2, m3), chain(m1, m2_without)
OLD_MEMORY = start(OLD_GROUPS, [sha(k) for k in [pub(OLD_IK), QSK] + [g[2] for g in OLD_GROUPS]], before=old_content(pub(OLD_IK), OLD_GROUPS),
                   floor=1 - DAY)
V1PIN = {"user_id": str(USER), "identity_public_key": pub(OLD_IK).hex(), "key_epoch": "1", "counter": "1",
         "manifest_hash": sha(OLD).hex(), "signed": OLD.hex()}


def first(key=IK1, epoch=1, counter=1, user=USER, print_=None):
    return {"user_id": str(user), "identity_fingerprint": (print_ or fingerprint(key)).hex(),
            "min_key_epoch": str(epoch), "min_counter": str(counter)}
